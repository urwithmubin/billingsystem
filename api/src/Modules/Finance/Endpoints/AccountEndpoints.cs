using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Platform.Modules.Core.Domain;
using Platform.Modules.Expenses.Domain;
using Platform.Modules.Finance.Domain;
using Platform.Modules.Finance.Services;
using Platform.Modules.Sales.Domain;
using Platform.SharedKernel.Domain;
using Platform.SharedKernel.Http;
using Platform.SharedKernel.Persistence;
using Platform.SharedKernel.Security;

namespace Platform.Modules.Finance.Endpoints;

public sealed record GroupDto(Guid Id, string Name, AccountNature Nature, Guid? ParentId, bool IsSystem, int Depth, uint RowVersion);

public sealed record GroupRequest(string Name, Guid ParentId, uint? RowVersion);

/// <param name="PostedByDocuments">Documents post here by themselves, so the account cannot be removed, moved or made inactive.</param>
public sealed record AccountDto(Guid Id, string Code, string Name, Guid GroupId, string GroupName, AccountNature Nature, PartyKind? PartyKind, bool IsMoney,
    bool PostedByDocuments, Guid? BankAccountId, Guid? BankCompanyId, string? BankLabel, string? Description, RecordStatus Status, decimal? Balance, uint RowVersion);

public sealed record AccountRequest(string Code, string Name, Guid GroupId, Guid? BankAccountId, string? Description, RecordStatus? Status, uint? RowVersion);

public sealed record ChartDto(List<GroupDto> Groups, List<AccountDto> Accounts);

public sealed record RuleDto(string Kind, string Key, Guid? CompanyId, Guid? AccountId);

public sealed record RuleOption(string Key, string Name);

public sealed record RulesDto(List<RuleDto> Rules, List<RuleOption> PaymentModes, List<RuleOption> ExpenseCategories, Guid CashAccountId, Guid BankAccountId);

public sealed record BankOption(Guid Id, Guid CompanyId, string CompanyName, string Label);

/// <summary>Chart of accounts and the rules that decide which account a document posts to.</summary>
internal static class AccountEndpoints
{
    public static void Map(IEndpointRouteBuilder api)
    {
        const string view = Permissions.Finance.View, vouchers = Permissions.Finance.VouchersManage, manage = Permissions.Finance.AccountsManage;
        var group = api.MapGroup("/finance").WithTags("Finance");

        // With balances=true each account carries its balance up to today, debit positive.
        group.MapGet("/accounts", async (bool? balances, string? format, Books books, TimeProvider clock, CancellationToken ct) =>
        {
            var chart = await books.ChartAsync(ct);
            Dictionary<Guid, decimal>? totals = null;
            if (balances == true)
            {
                var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
                var yearStart = await books.YearStartAsync(null, today, ct);
                var profit = chart.IdsOf(AccountNature.Income, AccountNature.Expense);
                totals = await (await books.PostingsAsync(null, ct)).Where(p => p.Date <= today && (p.Date >= yearStart || !profit.Contains(p.AccountId)))
                    .GroupBy(p => p.AccountId).Select(g => new { g.Key, Balance = g.Sum(p => p.Debit - p.Credit) }).ToDictionaryAsync(x => x.Key, x => x.Balance, ct);
            }

            var accounts = chart.Accounts.Select(a => ToDto(chart, a, totals is null ? null : totals.GetValueOrDefault(a.Id))).ToList();
            return Export.File(accounts, format, "chart-of-accounts") ?? Results.Ok(new ChartDto(Groups(chart), accounts));
        }).RequirePermission(view, vouchers, manage);

        group.MapPost("/accounts", async (AccountRequest r, PlatformDbContext db, ChartOfAccounts charts, CancellationToken ct) =>
        {
            var chart = await charts.LoadAsync(ct);
            var v = await ValidateAsync(r, null, chart, db, ct);
            if (!v.IsValid) return Results.ValidationProblem(v.Errors);
            var account = new LedgerAccount { Code = Codes.Normalize(r.Code), Name = r.Name.Trim() };
            Apply(account, r);
            db.Add(account);
            await db.SaveChangesAsync(ct);
            return Results.Created($"/api/v1/finance/accounts/{account.Id}", ToDto(chart, account, null));
        }).RequirePermission(manage);

        group.MapPut("/accounts/{id:guid}", async (Guid id, AccountRequest r, PlatformDbContext db, ChartOfAccounts charts, CancellationToken ct) =>
        {
            var chart = await charts.LoadAsync(ct);
            var account = await db.Set<LedgerAccount>().SingleOrDefaultAsync(a => a.Id == id, ct);
            if (account is null) return Results.NotFound();
            Concurrency.Expect(db, account, r.RowVersion);
            var v = await ValidateAsync(r, account, chart, db, ct);
            if (!v.IsValid) return Results.ValidationProblem(v.Errors);
            account.Code = Codes.Normalize(r.Code);
            account.Name = r.Name.Trim();
            Apply(account, r);
            await db.SaveChangesAsync(ct);
            return Results.Ok(ToDto(chart, account, null));
        }).RequirePermission(manage);

        group.MapDelete("/accounts/{id:guid}", async (Guid id, PlatformDbContext db, CancellationToken ct) =>
        {
            var account = await db.Set<LedgerAccount>().SingleOrDefaultAsync(a => a.Id == id, ct);
            if (account is null) return Results.NotFound();
            if (account.SystemKey is not null) throw new BusinessRuleException("Documents post to this account by themselves, so it cannot be deleted.");
            if (await InUseAsync(db, id, ct)) throw new BusinessRuleException("This account is used by vouchers or posting rules. Make it inactive instead.");
            db.Remove(account);
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        }).RequirePermission(manage);

        group.MapPost("/groups", async (GroupRequest r, PlatformDbContext db, ChartOfAccounts charts, CancellationToken ct) =>
        {
            var chart = await charts.LoadAsync(ct);
            var v = await ValidateAsync(r, null, chart, db, ct);
            if (!v.IsValid) return Results.ValidationProblem(v.Errors);
            var parent = chart.Group(r.ParentId);
            var added = new AccountGroup { Name = r.Name.Trim(), ParentId = parent.Id, Nature = parent.Nature, SortOrder = 1000 };
            db.Add(added);
            await db.SaveChangesAsync(ct);
            return Results.Created($"/api/v1/finance/groups/{added.Id}", new GroupDto(added.Id, added.Name, added.Nature, added.ParentId, false, 0, added.RowVersion));
        }).RequirePermission(manage);

        // Standard groups can be renamed but not moved: the reports are laid out by them.
        group.MapPut("/groups/{id:guid}", async (Guid id, GroupRequest r, PlatformDbContext db, ChartOfAccounts charts, CancellationToken ct) =>
        {
            var chart = await charts.LoadAsync(ct);
            var g = await db.Set<AccountGroup>().SingleOrDefaultAsync(x => x.Id == id, ct);
            if (g is null) return Results.NotFound();
            Concurrency.Expect(db, g, r.RowVersion);
            var v = await ValidateAsync(r, g, chart, db, ct);
            if (!v.IsValid) return Results.ValidationProblem(v.Errors);
            g.Name = r.Name.Trim();
            if (g.SystemKey is null) g.ParentId = r.ParentId;
            await db.SaveChangesAsync(ct);
            return Results.Ok(new GroupDto(g.Id, g.Name, g.Nature, g.ParentId, g.SystemKey is not null, 0, g.RowVersion));
        }).RequirePermission(manage);

        group.MapDelete("/groups/{id:guid}", async (Guid id, PlatformDbContext db, CancellationToken ct) =>
        {
            var g = await db.Set<AccountGroup>().SingleOrDefaultAsync(x => x.Id == id, ct);
            if (g is null) return Results.NotFound();
            if (g.SystemKey is not null) throw new BusinessRuleException("The standard groups cannot be deleted.");
            if (await db.Set<LedgerAccount>().AnyAsync(a => a.GroupId == id, ct) || await db.Set<AccountGroup>().AnyAsync(x => x.ParentId == id, ct))
                throw new BusinessRuleException("Move the accounts and groups inside it first.");
            db.Remove(g);
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        }).RequirePermission(manage);

        // Company bank accounts a ledger can be kept for.
        group.MapGet("/bank-options", async (PlatformDbContext db, IAccessControl access, CancellationToken ct) =>
        {
            var q = db.Set<CompanyBankAccount>().AsNoTracking();
            if (await access.AllowedCompanyIdsAsync(ct) is { } allowed) q = q.Where(b => allowed.Contains(b.CompanyId));
            return (await q.Include(b => b.Company).OrderBy(b => b.Company!.LegalName).ThenBy(b => b.BankName).ToListAsync(ct))
                .Select(b => new BankOption(b.Id, b.CompanyId, b.Company!.LegalName, Label(b))).ToList();
        }).RequirePermission(manage);

        group.MapGet("/posting-rules", async (PlatformDbContext db, ChartOfAccounts charts, CancellationToken ct) =>
        {
            var chart = await charts.LoadAsync(ct);
            var rules = await db.Set<PostingRule>().AsNoTracking().Select(r => new RuleDto(r.Kind, r.Key, r.CompanyId, r.AccountId)).ToListAsync(ct);
            var categories = await db.Set<ExpenseCategory>().AsNoTracking().OrderBy(c => c.Name).Select(c => new RuleOption(c.Id.ToString(), c.Name)).ToListAsync(ct);
            return new RulesDto(rules, [.. Enum.GetValues<PaymentMode>().Select(m => new RuleOption(((int)m).ToString(), m.ToString()))], categories,
                chart[AccountKeys.Cash].Id, chart[AccountKeys.Bank].Id);
        }).RequirePermission(view, manage);

        // Saves the rules sent and leaves the rest. A payment mode without an account goes back to the default.
        group.MapPut("/posting-rules", async (List<RuleDto> rules, PlatformDbContext db, ChartOfAccounts charts, IAccessControl access, CancellationToken ct) =>
        {
            var chart = await charts.LoadAsync(ct);
            var companies = await db.Set<Company>().Select(c => c.Id).ToListAsync(ct);
            var modes = Enum.GetValues<PaymentMode>().Select(m => ((int)m).ToString()).ToHashSet();
            var categories = (await db.Set<ExpenseCategory>().Select(c => c.Id.ToString()).ToListAsync(ct)).ToHashSet();
            var v = new Validator();
            foreach (var r in rules)
            {
                var account = r.AccountId is { } id ? chart.Find(id) : null;
                var name = account?.Name;
                if (r.AccountId is not null && account is not { Status: RecordStatus.Active }) v.Add("accountId", "Pick an active account.");
                if (r.Kind is RuleKinds.MoneyIn or RuleKinds.MoneyOut)
                {
                    v.Must(modes.Contains(r.Key), "key", "Unknown payment mode.");
                    v.Must(r.CompanyId is not { } c || (companies.Contains(c) && await access.CanAccessCompanyAsync(c, ct)), "companyId", "Unknown company.");
                    v.Must(account is null || chart.IsMoney(account), "accountId", $"{name} is not a cash or bank account.");
                    if (account?.BankAccount is { } bank && bank.CompanyId != r.CompanyId && (r.CompanyId is not null || companies.Count > 1))
                        v.Add("accountId", $"{name} belongs to one company. Set it for that company only.");
                }
                else if (r.Kind == RuleKinds.ExpenseCategory)
                {
                    v.Must(categories.Contains(r.Key) && r.CompanyId is null, "key", "Unknown expense category.");
                    v.Must(account is not null, "accountId", "Pick an account.");
                    v.Must(account is null || (account.PartyKind is null && !chart.IsMoney(account)), "accountId", $"{name} cannot take expenses.");
                }
                else v.Add("kind", "Unknown rule.");
            }

            if (!v.IsValid) return Results.ValidationProblem(v.Errors);
            var existing = await db.Set<PostingRule>().ToDictionaryAsync(r => (r.Kind, r.Key, r.CompanyId), ct);
            foreach (var r in rules.DistinctBy(r => (r.Kind, r.Key, r.CompanyId)))
            {
                var current = existing.GetValueOrDefault((r.Kind, r.Key, r.CompanyId));
                if (r.AccountId is not { } accountId)
                {
                    if (current is not null) db.Remove(current);
                }
                else if (current is null) db.Add(new PostingRule { Kind = r.Kind, Key = r.Key, CompanyId = r.CompanyId, AccountId = accountId });
                else current.AccountId = accountId;
            }

            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        }).RequirePermission(manage);
    }

    private static async Task<Validator> ValidateAsync(AccountRequest r, LedgerAccount? current, Chart chart, PlatformDbContext db, CancellationToken ct)
    {
        var v = new Validator().Code("code", r.Code).Required("name", r.Name, 150).MaxLength("description", r.Description, 500);
        var id = current?.Id;
        var target = chart.Groups.SingleOrDefault(g => g.Id == r.GroupId);
        if (target is null) v.Add("groupId", "Pick a group.");
        else if (current is not null && current.GroupId != r.GroupId)
        {
            if (current.SystemKey is not null) v.Add("groupId", "Documents post to this account by themselves, so it stays in its group.");
            else if (chart.Group(current.GroupId).Nature != target.Nature && await InUseAsync(db, current.Id, ct))
                v.Add("groupId", $"This account is in use. Pick another group of the same kind ({chart.Group(current.GroupId).Nature.ToString().ToLowerInvariant()}).");
            else if (chart.IsMoney(current) != IsMoneyGroup(chart, r.GroupId) && await InUseAsync(db, current.Id, ct))
                v.Add("groupId", "This account is in use, so it cannot move in or out of cash and bank.");
        }

        if (current?.SystemKey is not null && r.Status == RecordStatus.Inactive) v.Add("status", "Documents post to this account by themselves, so it stays active.");
        else if (current is not null && r.Status == RecordStatus.Inactive && await db.Set<PostingRule>().AnyAsync(x => x.AccountId == current.Id, ct))
            v.Add("status", "A posting rule uses this account. Point the rule elsewhere first.");
        if (r.BankAccountId is { } bankId)
        {
            v.Must(target is null || chart.Path(target.Id).Any(g => g.SystemKey == GroupKeys.Bank), "bankAccountId", "Only accounts in the bank group can be linked.");
            if (!await db.Set<CompanyBankAccount>().AnyAsync(b => b.Id == bankId, ct)) v.Add("bankAccountId", "Unknown bank account.");
            else if (chart.Accounts.FirstOrDefault(a => a.BankAccountId == bankId && a.Id != id) is { } other) v.Add("bankAccountId", $"{other.Name} is already the ledger for it.");
        }

        if (!string.IsNullOrWhiteSpace(r.Code) && chart.Accounts.Any(a => a.Id != id && a.Code == Codes.Normalize(r.Code))) v.Add("code", "This code is already in use.");
        if (!string.IsNullOrWhiteSpace(r.Name) && chart.Accounts.Any(a => a.Id != id && a.Name.Equals(r.Name.Trim(), StringComparison.OrdinalIgnoreCase)))
            v.Add("name", "Another account has this name.");
        return v;
    }

    private static bool IsMoneyGroup(Chart chart, Guid groupId) => chart.Path(groupId).Any(g => g.SystemKey is GroupKeys.Bank or GroupKeys.Cash);

    private static async Task<Validator> ValidateAsync(GroupRequest r, AccountGroup? current, Chart chart, PlatformDbContext db, CancellationToken ct)
    {
        var v = new Validator().Required("name", r.Name, 150);
        if (!string.IsNullOrWhiteSpace(r.Name) && chart.Groups.Any(g => g.Id != current?.Id && g.Name.Equals(r.Name.Trim(), StringComparison.OrdinalIgnoreCase)))
            v.Add("name", "Another group has this name.");
        if (current?.SystemKey is not null) return v;
        var parent = chart.Groups.SingleOrDefault(g => g.Id == r.ParentId);
        if (parent is null) v.Add("parentId", "Pick the group it goes under.");
        else if (current is not null)
        {
            if (parent.Nature != current.Nature) v.Add("parentId", $"Pick another group of the same kind ({current.Nature.ToString().ToLowerInvariant()}).");
            else if (chart.Path(parent.Id).Any(g => g.Id == current.Id)) v.Add("parentId", "A group cannot go under itself.");
            else if (current.ParentId is { } was && IsMoneyGroup(chart, was) != IsMoneyGroup(chart, parent.Id)
                     && await db.Set<LedgerAccount>().AnyAsync(a => a.GroupId == current.Id, ct))
                v.Add("parentId", "It holds accounts, so it cannot move in or out of cash and bank.");
        }

        return v;
    }

    private static void Apply(LedgerAccount a, AccountRequest r)
    {
        a.GroupId = r.GroupId;
        a.BankAccountId = r.BankAccountId;
        a.Description = string.IsNullOrWhiteSpace(r.Description) ? null : r.Description.Trim();
        a.Status = r.Status ?? a.Status;
    }

    private static async Task<bool> InUseAsync(PlatformDbContext db, Guid id, CancellationToken ct) =>
        await db.Set<JournalVoucherLine>().AnyAsync(l => l.AccountId == id, ct) || await db.Set<PostingRule>().AnyAsync(r => r.AccountId == id, ct);

    private static List<GroupDto> Groups(Chart chart)
    {
        var result = new List<GroupDto>();
        void Add(Guid? parent, int depth)
        {
            foreach (var g in chart.Groups.Where(g => g.ParentId == parent))
            {
                result.Add(new GroupDto(g.Id, g.Name, g.Nature, g.ParentId, g.SystemKey is not null, depth, g.RowVersion));
                Add(g.Id, depth + 1);
            }
        }

        Add(null, 0);
        return result;
    }

    private static AccountDto ToDto(Chart chart, LedgerAccount a, decimal? balance)
    {
        var g = chart.Group(a.GroupId);
        return new AccountDto(a.Id, a.Code, a.Name, a.GroupId, g.Name, g.Nature, a.PartyKind, chart.IsMoney(a), a.SystemKey is not null, a.BankAccountId,
            a.BankAccount?.CompanyId, a.BankAccount is null ? null : Label(a.BankAccount), a.Description, a.Status, balance, a.RowVersion);
    }

    /// <summary>Bank and the last four digits; the full number is not needed to tell accounts apart.</summary>
    private static string Label(CompanyBankAccount b) => $"{b.BankName} ending {(b.AccountNo.Length > 4 ? b.AccountNo[^4..] : b.AccountNo)}";
}
