using System.Reflection;

namespace Platform.SharedKernel.Security;

/// <summary>
/// Every permission the API checks. Roles are per tenant and hold any subset of these codes.
/// Tenant admins implicitly hold all of them.
/// </summary>
public static class Permissions
{
    public static class Setup
    {
        [Describe("Setup", "View companies, branches and financial years")] public const string CompaniesView = "setup.companies.view";
        [Describe("Setup", "Create and edit companies, branches and financial years")] public const string CompaniesManage = "setup.companies.manage";
        [Describe("Setup", "View users and roles")] public const string UsersView = "setup.users.view";
        [Describe("Setup", "Create and edit users, roles and access")] public const string UsersManage = "setup.users.manage";
        [Describe("Setup", "Edit document numbering rules")] public const string NumberingManage = "setup.numbering.manage";
        [Describe("Setup", "Configure approval levels")] public const string WorkflowManage = "setup.workflow.manage";
    }

    public static class Audit
    {
        [Describe("Audit", "View the audit trail")] public const string View = "audit.view";
    }

    public static class Masters
    {
        [Describe("Masters", "View customers, vendors, materials, services, taxes")] public const string View = "masters.view";
        [Describe("Masters", "Create and edit master data")] public const string Manage = "masters.manage";
    }

    public static class Projects
    {
        [Describe("Projects", "View projects and cost centers")] public const string View = "projects.view";
        [Describe("Projects", "Create and edit projects and cost centers")] public const string Manage = "projects.manage";
    }

    public static class Store
    {
        [Describe("Store", "View stock and movements")] public const string View = "store.view";
        [Describe("Store", "Record receipts, issues, transfers and returns")] public const string Manage = "store.manage";
        [Describe("Store", "Approve stock adjustments")] public const string ApproveAdjustment = "store.adjustments.approve";
    }

    public static class Sales
    {
        [Describe("Sales", "View quotes, sales orders, challans, invoices and receipts")] public const string View = "sales.view";
        [Describe("Sales", "Create and edit quotes, sales orders, delivery challans and e-way bills")] public const string OrdersManage = "sales.orders.manage";
        [Describe("Sales", "Create and edit draft invoices")] public const string InvoicesManage = "sales.invoices.manage";
        [Describe("Sales", "Approve and post invoices")] public const string InvoicesApprove = "sales.invoices.approve";
        [Describe("Sales", "Cancel posted invoices")] public const string InvoicesCancel = "sales.invoices.cancel";
        [Describe("Sales", "Bill beyond the remaining PO/WO value")] public const string OverBill = "sales.invoices.overbill";
        [Describe("Sales", "Record and allocate receipts")] public const string ReceiptsManage = "sales.receipts.manage";
    }

    public static class Expenses
    {
        [Describe("Expenses", "View all expenses")] public const string View = "expenses.view";
        [Describe("Expenses", "Create and submit expenses")] public const string Manage = "expenses.manage";
        [Describe("Expenses", "Approve expenses, travel, advances and reimbursements")] public const string Approve = "expenses.approve";
        [Describe("Expenses", "Mark advances and reimbursements as paid")] public const string Pay = "expenses.pay";
    }

    public static class Employees
    {
        [Describe("Employees", "View employees and project allocations")] public const string View = "employees.view";
        [Describe("Employees", "Create and edit employees, cost rates and allocations")] public const string Manage = "employees.manage";
    }

    public static class Reports
    {
        [Describe("Reports", "View dashboards and reports")] public const string View = "reports.view";
    }

    public static class Finance
    {
        [Describe("Finance", "View the books: day book, ledgers, trial balance and financial statements")] public const string View = "finance.view";
        [Describe("Finance", "Enter, post and cancel vouchers, and reconcile bank accounts")] public const string VouchersManage = "finance.vouchers.manage";
        [Describe("Finance", "Edit the chart of accounts and posting rules, and close financial years")] public const string AccountsManage = "finance.accounts.manage";
    }

    public static class Accounting
    {
        [Describe("Accounting", "Map ledgers and export vouchers to the accounting system")] public const string Export = "accounting.export";
    }

    public sealed record Definition(string Code, string Group, string Description);

    /// <summary>All permission codes, read once from the constants above.</summary>
    public static IReadOnlyList<Definition> All { get; } = typeof(Permissions)
        .GetNestedTypes()
        .SelectMany(t => t.GetFields(BindingFlags.Public | BindingFlags.Static))
        .Where(f => f.IsLiteral && f.GetCustomAttribute<DescribeAttribute>() is not null)
        .Select(f =>
        {
            var d = f.GetCustomAttribute<DescribeAttribute>()!;
            return new Definition((string)f.GetRawConstantValue()!, d.Group, d.Description);
        })
        .ToList();

    public static bool Exists(string code) => All.Any(p => p.Code == code);
}

[AttributeUsage(AttributeTargets.Field)]
internal sealed class DescribeAttribute(string group, string description) : Attribute
{
    public string Group { get; } = group;
    public string Description { get; } = description;
}
