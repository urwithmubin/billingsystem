using Microsoft.EntityFrameworkCore;
using Platform.Modules.Core.Domain;
using Platform.Modules.Core.Services;
using Platform.Modules.Expenses.Domain;
using Platform.Modules.Expenses.Endpoints;
using Platform.Modules.Masters.Domain;
using Platform.Modules.Masters.Services;
using Platform.Modules.People.Domain;
using Platform.Modules.Workflow.Domain;
using Platform.Modules.Workflow.Services;
using Platform.SharedKernel.Auditing;
using Platform.SharedKernel.Domain;
using Platform.SharedKernel.Http;
using Platform.SharedKernel.Numbering;
using Platform.SharedKernel.Persistence;
using Platform.SharedKernel.Security;
using Platform.SharedKernel.Tenancy;

namespace Platform.Modules.Expenses.Services;

/// <summary>
/// Rules for expenses, travel requests, advances and reimbursements (PRD sections 20 and 22).
/// Everyone with expenses.manage raises their own documents; people who can view, approve or pay expenses see
/// everyone's, and only they may raise documents for other employees or vendors.
/// </summary>
public sealed class ClaimService(
    PlatformDbContext db,
    IAccessControl access,
    ITenantContext context,
    TaxCalculator taxes,
    DocumentPeriods periods,
    INumberGenerator numbers,
    ApprovalEngine approvals,
    IAuditLog audit,
    TimeProvider clock)
{
    private bool? seesAll;
    private Guid? myEmployeeId;
    private bool myEmployeeLoaded;

    // ---------- Visibility ----------

    public async Task<bool> SeesAllAsync(CancellationToken ct) =>
        seesAll ??= await access.HasPermissionAsync(Permissions.Expenses.View, ct)
                    || await access.HasPermissionAsync(Permissions.Expenses.Approve, ct)
                    || await access.HasPermissionAsync(Permissions.Expenses.Pay, ct);

    public async Task<Guid?> MyEmployeeIdAsync(CancellationToken ct)
    {
        if (myEmployeeLoaded) return myEmployeeId;
        myEmployeeId = context.UserId is { } userId
            ? await db.Set<Employee>().Where(e => e.UserId == userId).Select(e => (Guid?)e.Id).SingleOrDefaultAsync(ct)
            : null;
        myEmployeeLoaded = true;
        return myEmployeeId;
    }

    /// <summary>Documents the user may see: all within their companies, or only their own.</summary>
    public async Task<IQueryable<T>> VisibleAsync<T>(CancellationToken ct) where T : ClaimDocument
    {
        var q = db.Set<T>().AsQueryable();
        var allowed = await access.AllowedCompanyIdsAsync(ct);
        if (allowed is not null) q = q.Where(d => allowed.Contains(d.CompanyId));
        if (await SeesAllAsync(ct)) return q;
        var me = await MyEmployeeIdAsync(ct);
        var userId = context.UserId;
        return q.Where(d => (me != null && d.EmployeeId == me) || d.CreatedBy == userId);
    }

    /// <summary>Checks the company and resolves the employee a document is for (defaults to the signed-in user's).</summary>
    private async Task<Employee?> ResolveEmployeeAsync(Validator v, Guid companyId, Guid? employeeId, bool required, CancellationToken ct)
    {
        if (!await db.Set<Company>().AnyAsync(c => c.Id == companyId, ct) || !await access.CanAccessCompanyAsync(companyId, ct))
        {
            v.Add("companyId", "Unknown company.");
            return null;
        }

        var me = await MyEmployeeIdAsync(ct);
        var id = employeeId ?? me;
        if (id is null)
        {
            if (required) v.Add("employeeId", "Pick an employee. Your sign-in is not linked to an employee record.");
            return null;
        }

        if (id != me && !await SeesAllAsync(ct))
        {
            v.Add("employeeId", "You can only raise this for yourself.");
            return null;
        }

        var employee = await db.Set<Employee>().AsNoTracking().SingleOrDefaultAsync(e => e.Id == id, ct);
        if (employee is null || employee.CompanyId != companyId) v.Add("employeeId", "Unknown employee for this company.");
        else if (employee.Status != RecordStatus.Active) v.Add("employeeId", $"{employee.Code} is inactive.");
        return employee;
    }

    private async Task<Project?> CheckProjectAsync(Validator v, Guid companyId, Guid? projectId, CancellationToken ct)
    {
        if (projectId is null) return null;
        var project = await db.Set<Project>().AsNoTracking().SingleOrDefaultAsync(p => p.Id == projectId, ct);
        if (project is null || project.CompanyId != companyId) v.Add("projectId", "Unknown project for this company.");
        else if (project.ProjectStatus is ProjectStatus.Cancelled or ProjectStatus.Completed) v.Add("projectId", $"{project.Code} is {project.ProjectStatus.ToString().ToLowerInvariant()}.");
        return project;
    }

    // ---------- Expenses ----------

    public async Task<Validator> ApplyExpenseAsync(Expense expense, ExpenseRequest r, CancellationToken ct)
    {
        var v = new Validator().MaxLength("billNo", r.BillNo, 100).MaxLength("remarks", r.Remarks, 1000);
        if (expense.Status != ClaimStatus.Draft) v.Add("status", "Only draft expenses can be edited.");

        Employee? employee = null;
        Vendor? vendor = null;
        if (r.PayeeType == PayeeType.Employee)
        {
            employee = await ResolveEmployeeAsync(v, r.CompanyId, r.EmployeeId, required: true, ct);
        }
        else if (r.PayeeType == PayeeType.Vendor)
        {
            if (!await SeesAllAsync(ct)) v.Add("payeeType", "Only finance users can record vendor expenses.");
            if (!await access.CanAccessCompanyAsync(r.CompanyId, ct)) v.Add("companyId", "Unknown company.");
            vendor = r.VendorId is { } vendorId ? await db.Set<Vendor>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == vendorId, ct) : null;
            if (vendor is null) v.Add("vendorId", "Pick a vendor.");
            else if (vendor.Status != RecordStatus.Active) v.Add("vendorId", $"{vendor.Code} is inactive.");
        }
        else
        {
            v.Add("payeeType", "Pick employee or vendor.");
        }

        if (!v.IsValid) return v;
        var project = await CheckProjectAsync(v, r.CompanyId, r.ProjectId, ct);
        if (r.CostCenterId is { } cc && !await db.Set<CostCenter>().AnyAsync(c => c.Id == cc, ct)) v.Add("costCenterId", "Unknown cost center.");

        if (r.AdvanceId is { } advanceId)
        {
            var advance = await db.Set<Advance>().AsNoTracking().SingleOrDefaultAsync(a => a.Id == advanceId, ct);
            if (employee is null || advance is null || advance.EmployeeId != employee.Id) v.Add("advanceId", "Pick an advance paid to this employee.");
            else if (advance.Status != ClaimStatus.Paid) v.Add("advanceId", "Only paid, unsettled advances can be settled against.");
        }

        var lines = r.Lines ?? [];
        if (lines.Count == 0) v.Add("lines", "Add at least one line.");
        var categoryIds = lines.Select(l => l.CategoryId).Distinct().ToList();
        var categories = await db.Set<ExpenseCategory>().AsNoTracking().Where(c => categoryIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, ct);
        var newLines = new List<ExpenseLine>();
        for (var i = 0; i < lines.Count; i++)
        {
            var l = lines[i];
            var f = $"lines[{i}]";
            if (!categories.TryGetValue(l.CategoryId, out var category)) { v.Add($"{f}.categoryId", "Pick a category."); continue; }
            if (category.Status != RecordStatus.Active) v.Add($"{f}.categoryId", $"{category.Name} is inactive.");
            if (category.RequiresProject && project is null) v.Add("projectId", $"{category.Name} expenses must name a project.");
            var description = string.IsNullOrWhiteSpace(l.Description) ? category.Name : l.Description.Trim();
            v.MaxLength($"{f}.description", description, 500).Must(l.Amount > 0, $"{f}.amount", "Must be greater than zero.");
            newLines.Add(new ExpenseLine
            {
                ExpenseId = expense.Id,
                LineNo = i + 1,
                CategoryId = category.Id,
                Description = description,
                SpentOn = l.SpentOn,
                Amount = TaxCalculator.Round(l.Amount),
                TaxCategoryId = l.TaxCategoryId ?? category.TaxCategoryId,
            });
        }

        if (!v.IsValid) return v;
        await periods.EnsureOpenAsync(r.CompanyId, r.DocumentDate, ct);

        expense.DocumentDate = r.DocumentDate;
        expense.CompanyId = r.CompanyId;
        expense.PayeeType = r.PayeeType;
        expense.EmployeeId = employee?.Id;
        expense.VendorId = vendor?.Id;
        expense.ProjectId = project?.Id;
        expense.CostCenterId = r.CostCenterId ?? employee?.CostCenterId;
        expense.AdvanceId = employee is null ? null : r.AdvanceId;
        expense.BillNo = vendor is null ? null : r.BillNo?.Trim();
        expense.Remarks = r.Remarks?.Trim();
        if (vendor is not null)
        {
            var companyState = await db.Set<Company>().Where(c => c.Id == r.CompanyId).Select(c => c.Address.State).SingleAsync(ct);
            expense.SupplyType = TaxCalculator.DetermineSupplyType(companyState, vendor.Address.State);
        }
        else
        {
            expense.SupplyType = SupplyType.IntraState;
        }

        db.RemoveRange(expense.Lines);
        expense.Lines.Clear();
        expense.Lines.AddRange(newLines);
        foreach (var line in newLines) db.Add(line);

        IReadOnlyList<Guid> deductionIds = r.DeductionIds
            ?? (expense.TaxLines.Count == 0 && vendor?.DefaultTaxDeductionId is { } d ? [d] : CurrentDeductions(expense));
        await CalculateAsync(expense, vendor is null ? [] : deductionIds, ct);
        return v;
    }

    public async Task CalculateAsync(Expense expense, IReadOnlyList<Guid> deductionIds, CancellationToken ct)
    {
        var result = await taxes.CalculateAsync(expense.DocumentDate, expense.SupplyType, TaxApplicability.Expense,
            expense.Lines.Select(l => new TaxLineInput(l.LineNo, l.Amount, l.TaxCategoryId)).ToList(), deductionIds.Distinct().ToList(), ct);

        db.RemoveRange(expense.TaxLines);
        expense.TaxLines.Clear();
        foreach (var (applied, kind) in result.Additions.Select(a => (a, ExpenseTaxKind.Addition)).Concat(result.Deductions.Select(d => (d, ExpenseTaxKind.Deduction))))
        {
            var row = new ExpenseTaxLine
            {
                ExpenseId = expense.Id, LineNo = applied.LineNo, Kind = kind, TaxId = applied.TaxId, Code = applied.Code, Name = applied.Name,
                Rate = applied.Rate, BaseAmount = applied.BaseAmount, Amount = applied.Amount,
            };
            expense.TaxLines.Add(row);
            db.Add(row);
        }

        foreach (var line in expense.Lines)
        {
            line.TaxAmount = result.Additions.Where(a => a.LineNo == line.LineNo).Sum(a => a.Amount);
            line.LineTotal = line.Amount + line.TaxAmount;
        }

        expense.TaxableTotal = expense.Lines.Sum(l => l.Amount);
        expense.TaxTotal = result.TotalAdditions;
        expense.GrossTotal = expense.TaxableTotal + expense.TaxTotal;
        expense.DeductionTotal = result.TotalDeductions;
        expense.NetTotal = expense.GrossTotal - expense.DeductionTotal;
    }

    private static List<Guid> CurrentDeductions(Expense expense) =>
        expense.TaxLines.Where(t => t.Kind == ExpenseTaxKind.Deduction).Select(t => t.TaxId).Distinct().ToList();

    public async Task SubmitExpenseAsync(Expense expense, CancellationToken ct)
    {
        Require(expense.Status == ClaimStatus.Draft, "Only draft expenses can be submitted.");
        await CalculateAsync(expense, CurrentDeductions(expense), ct);
        Require(expense.NetTotal > 0, "The expense total must be greater than zero.");
        if (expense.AdvanceId is { } advanceId)
        {
            Require(await db.Set<Advance>().AnyAsync(a => a.Id == advanceId && a.Status == ClaimStatus.Paid, ct),
                "The advance is no longer open for settlement. Remove it from the expense.", "advanceId");
        }

        await SubmitAsync(expense, ApprovalKind.Expense, DocumentTypes.Expense, $"Expense for {await PayeeNameAsync(expense, ct)}", expense.NetTotal, ct);
    }

    /// <summary>
    /// Records a payment against a vendor bill: the full balance by default, or an instalment. The bill is partially paid
    /// until the payments reach its net amount. Employee expenses are paid through a reimbursement or settled against an advance.
    /// </summary>
    public async Task PayExpenseAsync(Expense expense, ClaimActionRequest r, CancellationToken ct)
    {
        Require(expense.PayeeType == PayeeType.Vendor, "Employee expenses are paid through a reimbursement or settled against their advance.");
        if (!await access.HasPermissionAsync(Permissions.Expenses.Pay, ct)) throw new PermissionDeniedException(Permissions.Expenses.Pay);
        Require(expense.Status is ClaimStatus.Approved or ClaimStatus.PartiallyPaid, "Only approved or partially paid bills can be paid.");
        Require(r.PaymentMode is not null, "Pick how it was paid.", "paymentMode");
        Require(r.PaymentReference is null || r.PaymentReference.Length <= 100, "At most 100 characters.", "paymentReference");
        var balance = expense.NetTotal - expense.PaidAmount;
        var amount = TaxCalculator.Round(r.Amount ?? balance);
        Require(amount > 0, "Must be greater than zero.", "amount");
        Require(amount <= balance, $"Only {balance:0.00} is left to pay on this bill.", "amount");
        var paidOn = r.PaidOn ?? Today();
        Require(paidOn >= expense.DocumentDate, "The payment date is before the bill date.", "paidOn");
        await periods.EnsureOpenAsync(expense.CompanyId, paidOn, ct);

        var numbering = await periods.ContextAsync(expense.CompanyId, null, paidOn, ct: ct);
        var payment = new VendorPayment
        {
            ExpenseId = expense.Id, PaymentNo = await numbers.NextAsync(DocumentTypes.VendorPayment, numbering, ct), PaidOn = paidOn, Amount = amount,
            Mode = r.PaymentMode!.Value, Reference = r.PaymentReference?.Trim(),
        };
        db.Add(payment);
        expense.PaidAmount += amount;
        expense.PaidOn = paidOn;
        expense.PaymentMode = payment.Mode;
        expense.PaymentReference = payment.Reference ?? payment.PaymentNo;
        expense.Status = expense.PaidAmount >= expense.NetTotal ? ClaimStatus.Paid : ClaimStatus.PartiallyPaid;
        audit.Record("Expense", expense.Id, AuditActions.Pay, $"{payment.PaymentNo} {amount:0.00}");
    }

    private async Task<string> PayeeNameAsync(Expense expense, CancellationToken ct) =>
        expense.PayeeType == PayeeType.Vendor
            ? await db.Set<Vendor>().Where(x => x.Id == expense.VendorId).Select(x => x.LegalName).SingleAsync(ct)
            : await db.Set<Employee>().Where(x => x.Id == expense.EmployeeId).Select(x => x.Name).SingleAsync(ct);

    // ---------- Travel requests ----------

    public async Task<Validator> ApplyTravelAsync(TravelRequest travel, TravelRequestRequest r, CancellationToken ct)
    {
        var v = new Validator().Required("purpose", r.Purpose, 500).Required("fromLocation", r.FromLocation, 150).Required("toLocation", r.ToLocation, 150)
            .MaxLength("remarks", r.Remarks, 1000)
            .Must(r.ReturnOn >= r.DepartOn, "returnOn", "Must be on or after the departure date.")
            .Must(r.EstimatedCost >= 0, "estimatedCost", "Cannot be negative.");
        if (travel.Status != ClaimStatus.Draft) v.Add("status", "Only draft travel requests can be edited.");
        var employee = await ResolveEmployeeAsync(v, r.CompanyId, r.EmployeeId, required: true, ct);
        if (!v.IsValid) return v;
        var project = await CheckProjectAsync(v, r.CompanyId, r.ProjectId, ct);
        if (!v.IsValid) return v;
        await periods.EnsureOpenAsync(r.CompanyId, r.DocumentDate, ct);

        travel.DocumentDate = r.DocumentDate;
        travel.CompanyId = r.CompanyId;
        travel.EmployeeId = employee!.Id;
        travel.ProjectId = project?.Id;
        travel.Purpose = r.Purpose.Trim();
        travel.FromLocation = r.FromLocation.Trim();
        travel.ToLocation = r.ToLocation.Trim();
        travel.DepartOn = r.DepartOn;
        travel.ReturnOn = r.ReturnOn;
        travel.EstimatedCost = TaxCalculator.Round(r.EstimatedCost);
        travel.Remarks = r.Remarks?.Trim();
        return v;
    }

    public async Task SubmitTravelAsync(TravelRequest travel, CancellationToken ct)
    {
        Require(travel.Status == ClaimStatus.Draft, "Only draft travel requests can be submitted.");
        await SubmitAsync(travel, ApprovalKind.TravelRequest, DocumentTypes.TravelRequest, $"Travel {travel.FromLocation} → {travel.ToLocation}", travel.EstimatedCost, ct);
    }

    public Task CompleteTravelAsync(TravelRequest travel, CancellationToken ct)
    {
        Require(travel.Status == ClaimStatus.Approved, "Only approved travel can be marked completed.");
        travel.Status = ClaimStatus.Completed;
        audit.Record("TravelRequest", travel.Id, AuditActions.Update, "Completed");
        return Task.CompletedTask;
    }

    // ---------- Advances ----------

    public async Task<Validator> ApplyAdvanceAsync(Advance advance, AdvanceRequest r, CancellationToken ct)
    {
        var v = new Validator().Required("purpose", r.Purpose, 500).MaxLength("remarks", r.Remarks, 1000)
            .Must(r.Amount > 0, "amount", "Must be greater than zero.");
        if (advance.Status != ClaimStatus.Draft) v.Add("status", "Only draft advances can be edited.");
        var employee = await ResolveEmployeeAsync(v, r.CompanyId, r.EmployeeId, required: true, ct);
        if (!v.IsValid) return v;
        var project = await CheckProjectAsync(v, r.CompanyId, r.ProjectId, ct);
        if (r.TravelRequestId is { } travelId)
        {
            var travel = await db.Set<TravelRequest>().AsNoTracking().SingleOrDefaultAsync(t => t.Id == travelId, ct);
            if (travel is null || travel.EmployeeId != employee!.Id) v.Add("travelRequestId", "Pick a travel request of this employee.");
            else if (travel.Status is not (ClaimStatus.Approved or ClaimStatus.Completed)) v.Add("travelRequestId", "The travel request is not approved yet.");
        }

        if (!v.IsValid) return v;
        await periods.EnsureOpenAsync(r.CompanyId, r.DocumentDate, ct);

        advance.DocumentDate = r.DocumentDate;
        advance.CompanyId = r.CompanyId;
        advance.EmployeeId = employee!.Id;
        advance.ProjectId = project?.Id;
        advance.TravelRequestId = r.TravelRequestId;
        advance.Purpose = r.Purpose.Trim();
        advance.Amount = TaxCalculator.Round(r.Amount);
        advance.RequiredBy = r.RequiredBy;
        advance.Remarks = r.Remarks?.Trim();
        return v;
    }

    public async Task SubmitAdvanceAsync(Advance advance, CancellationToken ct)
    {
        Require(advance.Status == ClaimStatus.Draft, "Only draft advances can be submitted.");
        var open = await db.Set<Advance>().CountAsync(a => a.EmployeeId == advance.EmployeeId && a.Id != advance.Id
            && (a.Status == ClaimStatus.Submitted || a.Status == ClaimStatus.Approved || a.Status == ClaimStatus.Paid), ct);
        Require(open < 3, "This employee already has three advances that are not settled. Settle one first.");
        await SubmitAsync(advance, ApprovalKind.Advance, DocumentTypes.Advance, $"Advance: {advance.Purpose}", advance.Amount, ct);
    }

    public Task PayAdvanceAsync(Advance advance, ClaimActionRequest r, CancellationToken ct) => PayAsync(advance, r, "Advance", ct);

    /// <summary>
    /// Settles a paid advance against the employee's approved expenses linked to it. A balance left over is refunded
    /// by the employee; expenses beyond the advance become an approved reimbursement.
    /// </summary>
    public async Task SettleAdvanceAsync(Advance advance, ClaimActionRequest r, CancellationToken ct)
    {
        Require(advance.Status == ClaimStatus.Paid, "Only paid advances can be settled.");
        if (!await access.HasPermissionAsync(Permissions.Expenses.Pay, ct)) throw new PermissionDeniedException(Permissions.Expenses.Pay);

        var linked = await db.Set<Expense>().Where(e => e.AdvanceId == advance.Id && e.Status != ClaimStatus.Cancelled && e.Status != ClaimStatus.Rejected)
            .ToListAsync(ct);
        var pending = linked.Where(e => e.Status != ClaimStatus.Approved).ToList();
        Require(pending.Count == 0,
            $"Expenses against this advance are still {pending.FirstOrDefault()?.Status.ToString().ToLowerInvariant()}: {string.Join(", ", pending.Select(e => e.DocumentNo ?? "draft"))}. " +
            "Approve, reject or cancel them first.");

        var today = Today();
        var total = linked.Sum(e => e.NetTotal);
        foreach (var expense in linked)
        {
            expense.Status = ClaimStatus.Settled;
            expense.PaidOn = today;
            expense.PaymentReference = advance.DocumentNo;
            var row = new AdvanceSettlement { AdvanceId = advance.Id, ExpenseId = expense.Id, AdjustedAmount = expense.NetTotal };
            advance.Settlements.Add(row);
            db.Add(row);
        }

        advance.SettledExpenses = total;
        advance.RefundAmount = Math.Max(0, advance.Amount - total);
        advance.AdditionalAmount = Math.Max(0, total - advance.Amount);
        if (advance.RefundAmount > 0)
        {
            Require(!string.IsNullOrWhiteSpace(r.PaymentReference),
                $"The employee owes back {advance.RefundAmount:0.00}. Enter the refund reference (receipt or bank reference).", "paymentReference");
            advance.RefundReference = r.PaymentReference!.Trim();
        }

        if (advance.AdditionalAmount > 0)
        {
            var claim = new Reimbursement
            {
                DocumentDate = today,
                CompanyId = advance.CompanyId,
                EmployeeId = advance.EmployeeId,
                ProjectId = advance.ProjectId,
                AdvanceId = advance.Id,
                Amount = advance.AdditionalAmount,
                Remarks = $"Expenses beyond advance {advance.DocumentNo}",
                Status = ClaimStatus.Approved,
                ApprovedAt = clock.GetUtcNow(),
            };
            claim.DocumentNo = await NextNumberAsync(claim, DocumentTypes.Reimbursement, ct);
            db.Add(claim);
        }

        advance.Status = ClaimStatus.Settled;
        advance.SettledOn = today;
        audit.Record("Advance", advance.Id, AuditActions.Settle, r.Remarks);
    }

    // ---------- Reimbursements ----------

    public async Task<Reimbursement> CreateReimbursementAsync(ReimbursementRequest r, CancellationToken ct)
    {
        var expense = await (await VisibleAsync<Expense>(ct)).SingleOrDefaultAsync(e => e.Id == r.ExpenseId, ct)
                      ?? throw new BusinessRuleException("Pick one of your approved expenses.", "expenseId");
        Require(expense.PayeeType == PayeeType.Employee, "Vendor expenses are paid directly, not reimbursed.", "expenseId");
        Require(expense.AdvanceId is null, "This expense is settled against an advance.", "expenseId");
        Require(expense.Status == ClaimStatus.Approved, "Only approved expenses can be claimed.", "expenseId");
        Require(!await db.Set<Reimbursement>().AnyAsync(x => x.ExpenseId == expense.Id && x.Status != ClaimStatus.Cancelled && x.Status != ClaimStatus.Rejected, ct),
            "This expense already has a reimbursement claim.", "expenseId");

        var claim = new Reimbursement
        {
            DocumentDate = Today(),
            CompanyId = expense.CompanyId,
            EmployeeId = expense.EmployeeId,
            ProjectId = expense.ProjectId,
            ExpenseId = expense.Id,
            Amount = expense.NetTotal,
            Remarks = r.Remarks?.Trim(),
        };
        db.Add(claim);
        return claim;
    }

    public async Task SubmitReimbursementAsync(Reimbursement claim, CancellationToken ct)
    {
        Require(claim.Status == ClaimStatus.Draft, "Only draft claims can be submitted.");
        await SubmitAsync(claim, ApprovalKind.Reimbursement, DocumentTypes.Reimbursement, "Reimbursement claim", claim.Amount, ct);
    }

    public async Task PayReimbursementAsync(Reimbursement claim, ClaimActionRequest r, CancellationToken ct)
    {
        await PayAsync(claim, r, "Reimbursement", ct);
        if (claim.ExpenseId is { } expenseId)
        {
            var expense = await db.Set<Expense>().SingleAsync(e => e.Id == expenseId, ct);
            expense.Status = ClaimStatus.Paid;
            expense.PaidOn = claim.PaidOn;
            expense.PaymentMode = claim.PaymentMode;
            expense.PaymentReference = claim.DocumentNo;
        }
    }

    // ---------- Shared workflow ----------

    private async Task SubmitAsync(ClaimDocument doc, ApprovalKind kind, string documentType, string summary, decimal amount, CancellationToken ct)
    {
        await periods.EnsureOpenAsync(doc.CompanyId, doc.DocumentDate, ct);
        doc.DocumentNo ??= await NextNumberAsync(doc, documentType, ct);
        doc.RejectReason = null;
        await approvals.SubmitAsync(kind, doc, await SubjectAsync(doc, summary, amount, ct), ct);
        doc.Status = ClaimStatus.Submitted;
        audit.Record(doc.GetType().Name, doc.Id, AuditActions.Submit);
    }

    private async Task<string> NextNumberAsync(ClaimDocument doc, string documentType, CancellationToken ct)
    {
        var projectCode = doc.ProjectId is null ? null : await db.Set<Project>().Where(p => p.Id == doc.ProjectId).Select(p => p.Code).SingleAsync(ct);
        var numbering = await periods.ContextAsync(doc.CompanyId, null, doc.DocumentDate, projectCode, null, ct);
        return await numbers.NextAsync(documentType, numbering, ct);
    }

    public async Task ApproveAsync(ClaimDocument doc, ApprovalKind kind, decimal amount, string? remarks, CancellationToken ct)
    {
        Require(doc.Status == ClaimStatus.Submitted, "Only submitted documents can be approved.");
        if (await approvals.ApproveAsync(kind, doc, await SubjectAsync(doc, Summary(doc), amount, ct), remarks, ct))
        {
            doc.Status = ClaimStatus.Approved;
            doc.ApprovedAt = clock.GetUtcNow();
        }

        audit.Record(doc.GetType().Name, doc.Id, AuditActions.Approve, remarks);
    }

    public async Task ReturnAsync(ClaimDocument doc, ApprovalKind kind, string? remarks, CancellationToken ct)
    {
        Require(doc.Status == ClaimStatus.Submitted, "Only submitted documents can be returned.");
        await approvals.ReturnAsync(kind, doc, remarks, ct);
        doc.Status = ClaimStatus.Draft;
        audit.Record(doc.GetType().Name, doc.Id, AuditActions.Return, remarks);
    }

    public async Task RejectAsync(ClaimDocument doc, ApprovalKind kind, string? remarks, CancellationToken ct)
    {
        Require(doc.Status == ClaimStatus.Submitted, "Only submitted documents can be rejected.");
        await approvals.RejectAsync(kind, doc, remarks, ct);
        doc.Status = ClaimStatus.Rejected;
        doc.RejectReason = remarks!.Trim();
        audit.Record(doc.GetType().Name, doc.Id, AuditActions.Reject, remarks);
    }

    /// <summary>Cancels a document that has not been paid or settled. Cancelling an advance needs it unpaid.</summary>
    public async Task CancelAsync(ClaimDocument doc, ApprovalKind kind, string? reason, CancellationToken ct)
    {
        Require(!string.IsNullOrWhiteSpace(reason), "Give a reason for cancelling.", "remarks");
        Require(doc.Status is ClaimStatus.Draft or ClaimStatus.Submitted or ClaimStatus.Approved or ClaimStatus.Rejected,
            $"A {doc.Status.ToString().ToLowerInvariant()} document cannot be cancelled.");
        if (doc is Advance advance)
        {
            Require(!await db.Set<Expense>().AnyAsync(e => e.AdvanceId == advance.Id && e.Status != ClaimStatus.Cancelled, ct),
                "Expenses are linked to this advance. Cancel them or remove the advance from them first.");
        }

        if (doc is Expense expense)
        {
            Require(!await db.Set<Reimbursement>().AnyAsync(x => x.ExpenseId == expense.Id && x.Status != ClaimStatus.Cancelled && x.Status != ClaimStatus.Rejected, ct),
                "A reimbursement claim is open for this expense. Cancel the claim first.");
        }

        await approvals.CloseAsync(kind, doc, reason, ct);
        doc.Status = ClaimStatus.Cancelled;
        doc.CancelReason = reason!.Trim();
        audit.Record(doc.GetType().Name, doc.Id, AuditActions.Cancel, doc.CancelReason);
    }

    private async Task PayAsync(ClaimDocument doc, ClaimActionRequest r, string entity, CancellationToken ct)
    {
        if (!await access.HasPermissionAsync(Permissions.Expenses.Pay, ct)) throw new PermissionDeniedException(Permissions.Expenses.Pay);
        Require(doc.Status == ClaimStatus.Approved, "Only approved documents can be paid.");
        Require(r.PaymentMode is not null, "Pick how it was paid.", "paymentMode");
        Require(r.PaymentReference is null || r.PaymentReference.Length <= 100, "At most 100 characters.", "paymentReference");
        var paidOn = r.PaidOn ?? Today();
        Require(paidOn >= doc.DocumentDate, "The payment date is before the document date.", "paidOn");
        await periods.EnsureOpenAsync(doc.CompanyId, paidOn, ct);
        doc.PaidOn = paidOn;
        doc.PaymentMode = r.PaymentMode;
        doc.PaymentReference = r.PaymentReference?.Trim();
        doc.Status = ClaimStatus.Paid;
        audit.Record(entity, doc.Id, AuditActions.Pay, doc.PaymentReference);
    }

    /// <summary>Claims route by the employee's department (falling back to the project's) and by project.</summary>
    private async Task<ApprovalSubject> SubjectAsync(ClaimDocument doc, string summary, decimal amount, CancellationToken ct)
    {
        var department = doc.EmployeeId is null ? null
            : await db.Set<Employee>().Where(e => e.Id == doc.EmployeeId).Select(e => e.Department).SingleOrDefaultAsync(ct);
        if (string.IsNullOrWhiteSpace(department) && doc.ProjectId is not null)
        {
            department = await db.Set<Project>().Where(p => p.Id == doc.ProjectId).Select(p => p.Department).SingleOrDefaultAsync(ct);
        }

        return new ApprovalSubject(doc.DocumentNo, summary, amount, doc.CompanyId, department, doc.ProjectId);
    }

    private static string Summary(ClaimDocument doc) => doc switch
    {
        TravelRequest t => $"Travel {t.FromLocation} → {t.ToLocation}",
        Advance a => $"Advance: {a.Purpose}",
        Reimbursement => "Reimbursement claim",
        _ => "Expense",
    };

    private DateOnly Today() => DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);

    private static void Require(bool condition, string message, string? field = null)
    {
        if (!condition) throw new BusinessRuleException(message, field);
    }
}
