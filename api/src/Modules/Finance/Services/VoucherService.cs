using Microsoft.EntityFrameworkCore;
using Platform.Modules.Core.Domain;
using Platform.Modules.Core.Services;
using Platform.Modules.Finance.Domain;
using Platform.Modules.Masters.Domain;
using Platform.SharedKernel.Auditing;
using Platform.SharedKernel.Domain;
using Platform.SharedKernel.Http;
using Platform.SharedKernel.Numbering;
using Platform.SharedKernel.Persistence;
using Platform.SharedKernel.Security;
using Platform.SharedKernel.Tenancy;

namespace Platform.Modules.Finance.Services;

public sealed record VoucherLineRequest(Guid AccountId, Guid? PartyId, Guid? ProjectId, decimal Debit, decimal Credit, string? Narration);

public sealed record VoucherRequest(VoucherType VoucherType, DateOnly VoucherDate, Guid CompanyId, string? Reference, string? Narration,
    IReadOnlyList<VoucherLineRequest> Lines, uint? RowVersion);

/// <summary>Drafts, posting and cancelling of manual vouchers. Methods that change a voucher expect the caller to hold a transaction.</summary>
public sealed class VoucherService(PlatformDbContext db, ChartOfAccounts charts, IAccessControl access, DocumentPeriods periods, INumberGenerator numbers, IAuditLog audit,
    ITenantContext context, TimeProvider clock)
{
    public const string AuditEntity = "JournalVoucher";

    /// <summary>A draft may be out of balance; everything else must already be right.</summary>
    public async Task<Validator> ValidateAsync(VoucherRequest r, CancellationToken ct)
    {
        var chart = await charts.LoadAsync(ct);
        var lines = r.Lines ?? [];
        var v = new Validator()
            .Must(Enum.IsDefined(r.VoucherType), "voucherType", "Pick a voucher type.")
            .Must(r.VoucherDate.Year is >= 2000 and <= 2100, "voucherDate", "Enter the date.")
            .MaxLength("reference", r.Reference, 100).MaxLength("narration", r.Narration, 1000)
            .Must(lines.Count is >= 1 and <= 200, "lines", "Enter between 1 and 200 lines.");
        if (!await db.Set<Company>().AnyAsync(c => c.Id == r.CompanyId, ct) || !await access.CanAccessCompanyAsync(r.CompanyId, ct)) v.Add("companyId", "Unknown company.");

        var projectIds = lines.Select(l => l.ProjectId).OfType<Guid>().Distinct().ToList();
        var projects = await db.Set<Project>().Where(p => projectIds.Contains(p.Id) && p.CompanyId == r.CompanyId).Select(p => p.Id).ToListAsync(ct);
        var parties = new Dictionary<PartyKind, HashSet<Guid>>();
        foreach (var kind in Enum.GetValues<PartyKind>())
        {
            var ids = lines.Where(l => l.PartyId is not null && chart.Find(l.AccountId)?.PartyKind == kind).Select(l => l.PartyId!.Value).Distinct().ToList();
            parties[kind] = ids.Count == 0 ? [] : (await PartyNames.Query(db, kind).Where(p => ids.Contains(p.Id)).Select(p => p.Id).ToListAsync(ct)).ToHashSet();
        }

        for (var i = 0; i < lines.Count; i++)
        {
            var (l, field) = (lines[i], $"lines[{i}]");
            var account = chart.Find(l.AccountId);
            if (account is null) v.Add($"{field}.accountId", "Pick an account.");
            else
            {
                if (account.Status != RecordStatus.Active) v.Add($"{field}.accountId", $"{account.Name} is inactive.");
                if (account.BankAccount is { } bank && bank.CompanyId != r.CompanyId) v.Add($"{field}.accountId", $"{account.Name} belongs to another company.");
                if (account.PartyKind is { } kind && (l.PartyId is not { } party || !parties[kind].Contains(party)))
                    v.Add($"{field}.partyId", $"Pick the {kind.ToString().ToLowerInvariant()}.");
                if (account.PartyKind is null && l.PartyId is not null) v.Add($"{field}.partyId", $"{account.Name} is not kept by party.");
            }

            if (l.ProjectId is { } project && !projects.Contains(project)) v.Add($"{field}.projectId", "Unknown project for this company.");
            if (l.Debit < 0 || l.Credit < 0 || (l.Debit > 0) == (l.Credit > 0)) v.Add($"{field}.amount", "Enter either a debit or a credit.");
            if (decimal.Round(l.Debit, 2) != l.Debit || decimal.Round(l.Credit, 2) != l.Credit) v.Add($"{field}.amount", "Use at most two decimals.");
            if (l.Debit >= 1_000_000_000_000m || l.Credit >= 1_000_000_000_000m) v.Add($"{field}.amount", "This amount is too large.");
            v.MaxLength($"{field}.narration", l.Narration, 500);
        }

        return v;
    }

    public void Apply(JournalVoucher voucher, VoucherRequest r)
    {
        voucher.VoucherType = r.VoucherType;
        voucher.VoucherDate = r.VoucherDate;
        voucher.CompanyId = r.CompanyId;
        voucher.Reference = Clean(r.Reference);
        voucher.Narration = Clean(r.Narration);
        voucher.Total = r.Lines.Sum(l => l.Debit);
        db.RemoveRange(voucher.Lines);
        voucher.Lines = [.. r.Lines.Select((l, i) => new JournalVoucherLine
        {
            VoucherId = voucher.Id, LineNo = i + 1, AccountId = l.AccountId, PartyId = l.PartyId, ProjectId = l.ProjectId, Debit = l.Debit, Credit = l.Credit,
            Narration = Clean(l.Narration),
        })];
        db.AddRange(voucher.Lines);
    }

    public async Task PostAsync(JournalVoucher voucher, CancellationToken ct)
    {
        Require(voucher.Status == VoucherStatus.Draft, "Only a draft can be posted.");
        var chart = await charts.LoadAsync(ct);
        var (debit, credit) = (voucher.Lines.Sum(l => l.Debit), voucher.Lines.Sum(l => l.Credit));
        Require(voucher.Lines.Count >= 2, "A voucher needs at least two lines.", "lines");
        Require(debit == credit, $"Debits are {debit:0.00} and credits {credit:0.00}. They must be equal.", "lines");
        var inactive = voucher.Lines.Select(l => chart.Find(l.AccountId)!).FirstOrDefault(a => a.Status != RecordStatus.Active);
        Require(inactive is null, $"{inactive?.Name} is inactive.", "lines");

        bool Money(JournalVoucherLine l) => chart.IsMoney(chart.Find(l.AccountId)!);
        switch (voucher.VoucherType)
        {
            case VoucherType.Payment:
                Require(voucher.Lines.Where(Money).Sum(l => l.Credit - l.Debit) > 0, "A payment must credit a cash or bank account.", "lines");
                break;
            case VoucherType.Receipt:
                Require(voucher.Lines.Where(Money).Sum(l => l.Debit - l.Credit) > 0, "A receipt must debit a cash or bank account.", "lines");
                break;
            case VoucherType.Contra:
                Require(voucher.Lines.All(Money), "A contra voucher moves money between cash and bank accounts only.", "lines");
                break;
            case VoucherType.Journal:
                Require(!voucher.Lines.Any(Money), "A journal cannot use a cash or bank account. Use a payment, receipt or contra voucher.", "lines");
                break;
        }

        var period = await periods.ContextAsync(voucher.CompanyId, null, voucher.VoucherDate, ct: ct);
        voucher.VoucherNo = await numbers.NextAsync(voucher.VoucherType switch
        {
            VoucherType.Payment => DocumentTypes.PaymentVoucher,
            VoucherType.Receipt => DocumentTypes.ReceiptVoucher,
            VoucherType.Contra => DocumentTypes.ContraVoucher,
            VoucherType.Opening => DocumentTypes.OpeningVoucher,
            _ => DocumentTypes.JournalVoucher,
        }, period, ct);
        voucher.Status = VoucherStatus.Posted;
        voucher.PostedAt = clock.GetUtcNow();
        voucher.PostedByName = context.UserName;
        audit.Record(AuditEntity, voucher.Id, AuditActions.Post, voucher.VoucherNo);
    }

    public async Task CancelAsync(JournalVoucher voucher, string? reason, CancellationToken ct)
    {
        Require(voucher.Status == VoucherStatus.Posted, "Only a posted voucher can be cancelled.");
        Require(!string.IsNullOrWhiteSpace(reason), "Give a reason for cancelling.", "remarks");
        Require(reason!.Trim().Length <= 500, "The reason can be up to 500 characters.", "remarks");
        await periods.EnsureOpenAsync(voucher.CompanyId, voucher.VoucherDate, ct);
        voucher.Status = VoucherStatus.Cancelled;
        voucher.CancelReason = reason.Trim();
        voucher.CancelledAt = clock.GetUtcNow();
        await db.Set<BankClearance>().Where(c => c.SourceType == LedgerSources.Voucher && c.SourceId == voucher.Id).ExecuteDeleteAsync(ct);
        audit.Record(AuditEntity, voucher.Id, AuditActions.Cancel, voucher.CancelReason);
    }

    private static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private static void Require(bool condition, string message, string? field = null)
    {
        if (!condition) throw new BusinessRuleException(message, field);
    }
}
