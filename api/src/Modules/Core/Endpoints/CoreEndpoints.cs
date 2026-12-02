using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Platform.Modules.Core.Domain;
using Platform.SharedKernel.Domain;
using Platform.SharedKernel.Http;
using Platform.SharedKernel.Persistence;

namespace Platform.Modules.Core.Endpoints;

internal static class CoreEndpoints
{
    public static void Map(IEndpointRouteBuilder api)
    {
        api.MapGet("/currencies", ListCurrencies).WithTags("Currencies");

        var companies = api.MapGroup("/companies").WithTags("Companies");
        companies.MapGet("/", ListCompanies);
        companies.MapGet("/{id:guid}", GetCompany).WithName("GetCompany");
        companies.MapPost("/", CreateCompany);
        companies.MapPut("/{id:guid}", UpdateCompany);

        companies.MapGet("/{companyId:guid}/branches", ListBranches).WithTags("Branches");
        companies.MapPost("/{companyId:guid}/branches", CreateBranch).WithTags("Branches");
        api.MapPut("/branches/{id:guid}", UpdateBranch).WithTags("Branches");

        companies.MapGet("/{companyId:guid}/financial-years", ListFinancialYears).WithTags("Financial years");
        companies.MapPost("/{companyId:guid}/financial-years", CreateFinancialYear).WithTags("Financial years");
    }

    private static async Task<List<CurrencyDto>> ListCurrencies(PlatformDbContext db, CancellationToken ct) =>
        await db.Set<Currency>().OrderBy(c => c.Code)
            .Select(c => new CurrencyDto(c.Id, c.Code, c.Name, c.Symbol, c.DecimalPlaces))
            .ToListAsync(ct);

    private static IQueryable<CompanyDto> ProjectCompanies(IQueryable<Company> q) =>
        q.Select(c => new CompanyDto(
            c.Id, c.Code, c.LegalName, c.TradeName, c.TaxRegistrationNo, c.Pan, c.BaseCurrencyId,
            c.BaseCurrency!.Code, c.TimeZone, c.DateFormat,
            new AddressDto(c.Address.Line1, c.Address.Line2, c.Address.City, c.Address.State, c.Address.PostalCode, c.Address.Country),
            c.Email, c.Phone, c.InvoiceFooter, c.Status, c.Branches.Count, c.RowVersion));

    private static async Task<PagedResult<CompanyDto>> ListCompanies([AsParameters] PageQuery page, PlatformDbContext db, CancellationToken ct)
    {
        var q = db.Set<Company>().AsNoTracking();
        if (!string.IsNullOrWhiteSpace(page.Search))
        {
            var term = $"%{page.Search.Trim()}%";
            q = q.Where(c => EF.Functions.ILike(c.Code, term) || EF.Functions.ILike(c.LegalName, term));
        }

        return await ProjectCompanies(q.OrderBy(c => c.Code)).ToPagedAsync(page, ct);
    }

    private static async Task<Results<Ok<CompanyDto>, NotFound>> GetCompany(Guid id, PlatformDbContext db, CancellationToken ct)
    {
        var dto = await ProjectCompanies(db.Set<Company>().AsNoTracking().Where(c => c.Id == id)).SingleOrDefaultAsync(ct);
        return dto is null ? TypedResults.NotFound() : TypedResults.Ok(dto);
    }

    private static async Task<Results<CreatedAtRoute<CompanyDto>, ValidationProblem>> CreateCompany(
        CompanyRequest request, PlatformDbContext db, CancellationToken ct)
    {
        var v = await ValidateCompany(request, db, null, ct);
        if (!v.IsValid)
        {
            return TypedResults.ValidationProblem(v.Errors);
        }

        var company = new Company { Code = Codes.Normalize(request.Code), LegalName = request.LegalName.Trim() };
        ApplyCompany(company, request);
        db.Add(company);
        await db.SaveChangesAsync(ct);

        var dto = await ProjectCompanies(db.Set<Company>().AsNoTracking().Where(c => c.Id == company.Id)).SingleAsync(ct);
        return TypedResults.CreatedAtRoute(dto, "GetCompany", new { id = company.Id });
    }

    private static async Task<Results<Ok<CompanyDto>, NotFound, ValidationProblem>> UpdateCompany(
        Guid id, CompanyRequest request, PlatformDbContext db, CancellationToken ct)
    {
        var company = await db.Set<Company>().SingleOrDefaultAsync(c => c.Id == id, ct);
        if (company is null)
        {
            return TypedResults.NotFound();
        }

        var v = await ValidateCompany(request, db, id, ct);
        if (!v.IsValid)
        {
            return TypedResults.ValidationProblem(v.Errors);
        }

        Concurrency.Expect(db, company, request.RowVersion);
        company.Code = Codes.Normalize(request.Code);
        company.LegalName = request.LegalName.Trim();
        ApplyCompany(company, request);
        await db.SaveChangesAsync(ct);

        var dto = await ProjectCompanies(db.Set<Company>().AsNoTracking().Where(c => c.Id == id)).SingleAsync(ct);
        return TypedResults.Ok(dto);
    }

    private static void ApplyCompany(Company company, CompanyRequest r)
    {
        company.TradeName = r.TradeName?.Trim();
        company.TaxRegistrationNo = r.TaxRegistrationNo?.Trim().ToUpperInvariant();
        company.Pan = r.Pan?.Trim().ToUpperInvariant();
        company.BaseCurrencyId = r.BaseCurrencyId;
        company.TimeZone = string.IsNullOrWhiteSpace(r.TimeZone) ? company.TimeZone : r.TimeZone.Trim();
        company.DateFormat = string.IsNullOrWhiteSpace(r.DateFormat) ? company.DateFormat : r.DateFormat.Trim();
        (r.Address ?? new AddressDto(null, null, null, null, null, null)).ApplyTo(company.Address);
        company.Email = r.Email?.Trim();
        company.Phone = r.Phone?.Trim();
        company.InvoiceFooter = r.InvoiceFooter;
        company.Status = r.Status ?? company.Status;
    }

    private static async Task<Validator> ValidateCompany(CompanyRequest r, PlatformDbContext db, Guid? existingId, CancellationToken ct)
    {
        var v = new Validator()
            .Code("code", r.Code)
            .Required("legalName", r.LegalName)
            .MaxLength("tradeName", r.TradeName, 200)
            .MaxLength("taxRegistrationNo", r.TaxRegistrationNo, 30)
            .MaxLength("pan", r.Pan, 20)
            .MaxLength("email", r.Email, 254)
            .MaxLength("phone", r.Phone, 30)
            .Must(r.Address?.Country is null || r.Address.Country.Trim().Length == 2, "address.country", "Use a 2-letter ISO country code.");

        if (r.TimeZone is not null && !TimeZoneInfo.TryFindSystemTimeZoneById(r.TimeZone, out _))
        {
            v.Add("timeZone", "Unknown time zone.");
        }

        if (!await db.Set<Currency>().AnyAsync(c => c.Id == r.BaseCurrencyId, ct))
        {
            v.Add("baseCurrencyId", "Unknown currency.");
        }

        if (!string.IsNullOrWhiteSpace(r.Code))
        {
            var code = Codes.Normalize(r.Code);
            if (await db.Set<Company>().AnyAsync(c => c.Code == code && c.Id != existingId, ct))
            {
                v.Add("code", "Another company already uses this code.");
            }
        }

        return v;
    }

    private static IQueryable<BranchDto> ProjectBranches(IQueryable<Branch> q) =>
        q.Select(b => new BranchDto(
            b.Id, b.CompanyId, b.Code, b.Name, b.TaxRegistrationNo,
            new AddressDto(b.Address.Line1, b.Address.Line2, b.Address.City, b.Address.State, b.Address.PostalCode, b.Address.Country),
            b.Status, b.RowVersion));

    private static async Task<Results<Ok<List<BranchDto>>, NotFound>> ListBranches(Guid companyId, PlatformDbContext db, CancellationToken ct)
    {
        if (!await db.Set<Company>().AnyAsync(c => c.Id == companyId, ct))
        {
            return TypedResults.NotFound();
        }

        var items = await ProjectBranches(db.Set<Branch>().AsNoTracking().Where(b => b.CompanyId == companyId).OrderBy(b => b.Code)).ToListAsync(ct);
        return TypedResults.Ok(items);
    }

    private static async Task<Results<Created<BranchDto>, NotFound, ValidationProblem>> CreateBranch(
        Guid companyId, BranchRequest request, PlatformDbContext db, CancellationToken ct)
    {
        if (!await db.Set<Company>().AnyAsync(c => c.Id == companyId, ct))
        {
            return TypedResults.NotFound();
        }

        var v = await ValidateBranch(request, companyId, db, null, ct);
        if (!v.IsValid)
        {
            return TypedResults.ValidationProblem(v.Errors);
        }

        var branch = new Branch { CompanyId = companyId, Code = Codes.Normalize(request.Code), Name = request.Name.Trim() };
        ApplyBranch(branch, request);
        db.Add(branch);
        await db.SaveChangesAsync(ct);

        var dto = await ProjectBranches(db.Set<Branch>().AsNoTracking().Where(b => b.Id == branch.Id)).SingleAsync(ct);
        return TypedResults.Created($"/api/v1/branches/{branch.Id}", dto);
    }

    private static async Task<Results<Ok<BranchDto>, NotFound, ValidationProblem>> UpdateBranch(
        Guid id, BranchRequest request, PlatformDbContext db, CancellationToken ct)
    {
        var branch = await db.Set<Branch>().SingleOrDefaultAsync(b => b.Id == id, ct);
        if (branch is null)
        {
            return TypedResults.NotFound();
        }

        var v = await ValidateBranch(request, branch.CompanyId, db, id, ct);
        if (!v.IsValid)
        {
            return TypedResults.ValidationProblem(v.Errors);
        }

        Concurrency.Expect(db, branch, request.RowVersion);
        branch.Code = Codes.Normalize(request.Code);
        branch.Name = request.Name.Trim();
        ApplyBranch(branch, request);
        await db.SaveChangesAsync(ct);

        var dto = await ProjectBranches(db.Set<Branch>().AsNoTracking().Where(b => b.Id == id)).SingleAsync(ct);
        return TypedResults.Ok(dto);
    }

    private static void ApplyBranch(Branch branch, BranchRequest r)
    {
        branch.TaxRegistrationNo = r.TaxRegistrationNo?.Trim().ToUpperInvariant();
        (r.Address ?? new AddressDto(null, null, null, null, null, null)).ApplyTo(branch.Address);
        branch.Status = r.Status ?? branch.Status;
    }

    private static async Task<Validator> ValidateBranch(BranchRequest r, Guid companyId, PlatformDbContext db, Guid? existingId, CancellationToken ct)
    {
        var v = new Validator()
            .Code("code", r.Code)
            .Required("name", r.Name)
            .MaxLength("taxRegistrationNo", r.TaxRegistrationNo, 30);

        if (!string.IsNullOrWhiteSpace(r.Code))
        {
            var code = Codes.Normalize(r.Code);
            if (await db.Set<Branch>().AnyAsync(b => b.CompanyId == companyId && b.Code == code && b.Id != existingId, ct))
            {
                v.Add("code", "Another branch of this company already uses this code.");
            }
        }

        return v;
    }

    private static async Task<Results<Ok<List<FinancialYearDto>>, NotFound>> ListFinancialYears(Guid companyId, PlatformDbContext db, CancellationToken ct)
    {
        if (!await db.Set<Company>().AnyAsync(c => c.Id == companyId, ct))
        {
            return TypedResults.NotFound();
        }

        var items = await db.Set<FinancialYear>().AsNoTracking()
            .Where(f => f.CompanyId == companyId)
            .OrderByDescending(f => f.StartDate)
            .Select(f => new FinancialYearDto(f.Id, f.CompanyId, f.Code, f.StartDate, f.EndDate, f.IsClosed))
            .ToListAsync(ct);
        return TypedResults.Ok(items);
    }

    private static async Task<Results<Created<FinancialYearDto>, NotFound, ValidationProblem>> CreateFinancialYear(
        Guid companyId, FinancialYearRequest request, PlatformDbContext db, CancellationToken ct)
    {
        if (!await db.Set<Company>().AnyAsync(c => c.Id == companyId, ct))
        {
            return TypedResults.NotFound();
        }

        var v = new Validator()
            .Required("code", request.Code, 20)
            .Must(request.EndDate > request.StartDate, "endDate", "Must be after the start date.");

        if (v.IsValid && await db.Set<FinancialYear>().AnyAsync(
                f => f.CompanyId == companyId && f.StartDate <= request.EndDate && request.StartDate <= f.EndDate, ct))
        {
            v.Add("startDate", "Overlaps an existing financial year.");
        }

        if (!v.IsValid)
        {
            return TypedResults.ValidationProblem(v.Errors);
        }

        var fy = new FinancialYear { CompanyId = companyId, Code = request.Code.Trim(), StartDate = request.StartDate, EndDate = request.EndDate };
        db.Add(fy);
        await db.SaveChangesAsync(ct);
        return TypedResults.Created(
            $"/api/v1/companies/{companyId}/financial-years/{fy.Id}",
            new FinancialYearDto(fy.Id, fy.CompanyId, fy.Code, fy.StartDate, fy.EndDate, fy.IsClosed));
    }
}
