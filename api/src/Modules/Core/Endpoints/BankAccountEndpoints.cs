using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Platform.Modules.Core.Domain;
using Platform.SharedKernel.Domain;
using Platform.SharedKernel.Http;
using Platform.SharedKernel.Persistence;
using Platform.SharedKernel.Security;

namespace Platform.Modules.Core.Endpoints;

public sealed record BankAccountDto(
    Guid Id,
    Guid CompanyId,
    string BankName,
    string? BranchName,
    string AccountName,
    string AccountNo,
    string? Ifsc,
    bool UseForReceipts,
    bool UseForPayments,
    RecordStatus Status,
    uint RowVersion);

public sealed record BankAccountRequest(
    string BankName,
    string? BranchName,
    string AccountName,
    string AccountNo,
    string? Ifsc,
    bool UseForReceipts,
    bool UseForPayments,
    RecordStatus? Status,
    uint? RowVersion);

/// <summary>Bank accounts of a company. Those ticked for receipts are printed on its invoices.</summary>
internal static class BankAccountEndpoints
{
    public static void Map(IEndpointRouteBuilder api)
    {
        const string view = Permissions.Setup.CompaniesView, manage = Permissions.Setup.CompaniesManage;
        api.MapGet("/companies/{companyId:guid}/bank-accounts", List).WithTags("Bank accounts").RequirePermission(view, manage);
        api.MapPost("/companies/{companyId:guid}/bank-accounts", Create).WithTags("Bank accounts").RequirePermission(manage);
        api.MapPut("/bank-accounts/{id:guid}", Update).WithTags("Bank accounts").RequirePermission(manage);
    }

    private static BankAccountDto ToDto(CompanyBankAccount b) => new(
        b.Id, b.CompanyId, b.BankName, b.BranchName, b.AccountName, b.AccountNo, b.Ifsc, b.UseForReceipts, b.UseForPayments, b.Status, b.RowVersion);

    private static async Task<Results<Ok<List<BankAccountDto>>, NotFound>> List(Guid companyId, PlatformDbContext db, IAccessControl access, CancellationToken ct)
    {
        if (!await (await CoreEndpoints.VisibleCompanies(db, access, ct)).AnyAsync(c => c.Id == companyId, ct))
        {
            return TypedResults.NotFound();
        }

        var items = await db.Set<CompanyBankAccount>().AsNoTracking().Where(b => b.CompanyId == companyId).OrderBy(b => b.CreatedAt).ToListAsync(ct);
        return TypedResults.Ok(items.Select(ToDto).ToList());
    }

    private static async Task<Results<Created<BankAccountDto>, NotFound, ValidationProblem>> Create(
        Guid companyId, BankAccountRequest request, PlatformDbContext db, IAccessControl access, CancellationToken ct)
    {
        if (!await (await CoreEndpoints.VisibleCompanies(db, access, ct)).AnyAsync(c => c.Id == companyId, ct))
        {
            return TypedResults.NotFound();
        }

        var v = await Validate(request, companyId, db, null, ct);
        if (!v.IsValid)
        {
            return TypedResults.ValidationProblem(v.Errors);
        }

        var account = new CompanyBankAccount { CompanyId = companyId, BankName = "", AccountName = "", AccountNo = "" };
        Apply(account, request);
        db.Add(account);
        await db.SaveChangesAsync(ct);
        return TypedResults.Created($"/api/v1/bank-accounts/{account.Id}", ToDto(account));
    }

    private static async Task<Results<Ok<BankAccountDto>, NotFound, ValidationProblem>> Update(
        Guid id, BankAccountRequest request, PlatformDbContext db, IAccessControl access, CancellationToken ct)
    {
        var account = await db.Set<CompanyBankAccount>().SingleOrDefaultAsync(b => b.Id == id, ct);
        if (account is null || !await access.CanAccessCompanyAsync(account.CompanyId, ct))
        {
            return TypedResults.NotFound();
        }

        var v = await Validate(request, account.CompanyId, db, id, ct);
        if (!v.IsValid)
        {
            return TypedResults.ValidationProblem(v.Errors);
        }

        Concurrency.Expect(db, account, request.RowVersion);
        Apply(account, request);
        await db.SaveChangesAsync(ct);
        return TypedResults.Ok(ToDto(account));
    }

    private static void Apply(CompanyBankAccount b, BankAccountRequest r)
    {
        b.BankName = r.BankName.Trim();
        b.BranchName = Blank(r.BranchName);
        b.AccountName = r.AccountName.Trim();
        b.AccountNo = NormalizeAccountNo(r.AccountNo);
        b.Ifsc = Blank(r.Ifsc)?.ToUpperInvariant();
        b.UseForReceipts = r.UseForReceipts;
        b.UseForPayments = r.UseForPayments;
        b.Status = r.Status ?? b.Status;
    }

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>Account numbers are often typed in groups; stored without the spaces so the same one is not added twice.</summary>
    private static string NormalizeAccountNo(string value) => string.Concat(value.Where(c => !char.IsWhiteSpace(c))).ToUpperInvariant();

    private static async Task<Validator> Validate(BankAccountRequest r, Guid companyId, PlatformDbContext db, Guid? existingId, CancellationToken ct)
    {
        var v = new Validator()
            .Required("bankName", r.BankName, 100)
            .MaxLength("branchName", r.BranchName, 100)
            .Required("accountName", r.AccountName)
            .Required("accountNo", r.AccountNo, 40)
            .MaxLength("ifsc", r.Ifsc, 20)
            .Must(r.UseForReceipts || r.UseForPayments, "useForReceipts", "Tick receipt, payment or both.");

        if (!string.IsNullOrWhiteSpace(r.AccountNo))
        {
            var number = NormalizeAccountNo(r.AccountNo);
            v.Must(number.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '/'), "accountNo", "Use letters, digits, '-' or '/' only.");
            if (await db.Set<CompanyBankAccount>().AnyAsync(b => b.CompanyId == companyId && b.AccountNo == number && b.Id != existingId, ct))
            {
                v.Add("accountNo", "This company already has an account with this number.");
            }
        }

        return v;
    }
}
