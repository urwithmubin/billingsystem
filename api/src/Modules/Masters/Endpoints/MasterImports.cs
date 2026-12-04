using Microsoft.EntityFrameworkCore;
using Platform.Modules.Core.Domain;
using Platform.Modules.Masters.Domain;
using Platform.SharedKernel.Domain;
using Platform.SharedKernel.Http;

namespace Platform.Modules.Masters.Endpoints;

/// <summary>
/// Spreadsheet layouts for bulk-loading masters at go-live. Other masters are referenced by their code, so codes such as
/// UOMs, tax categories and material subtypes must exist (or be imported first).
/// </summary>
public static class MasterImports
{
    public static readonly ImportColumn StatusColumn = new("Status", Hint: "Active or Inactive. Blank means Active.", Example: "Active");

    public static readonly ImportColumn[] AddressColumns =
    [
        new("Address line 1", Example: "12 MG Road"),
        new("Address line 2"),
        new("City", Example: "Bengaluru"),
        new("State", Hint: "State name or GST state code.", Example: "Karnataka"),
        new("PIN code", Example: "560001"),
        new("Country", Hint: "2-letter ISO code.", Example: "IN"),
    ];

    public static AddressModel Address(ImportRow row) => new(row.Text("Address line 1"), row.Text("Address line 2"), row.Text("City"),
        row.Text("State"), row.Text("PIN code"), row.Text("Country") ?? "IN");

    /// <summary>The company by code. Blank picks the tenant's only company, if it has exactly one.</summary>
    public static async Task<Guid> CompanyAsync(ImportRow row, string column = "Company code")
    {
        if (row.Text(column) is null)
        {
            var only = await row.Db.Set<Company>().AsNoTracking().OrderBy(c => c.Code).Select(c => c.Id).Take(2).ToListAsync();
            if (only.Count == 1) return only[0];
            row.Fail(column, "Required when there is more than one company.");
            return Guid.Empty;
        }

        return await row.LookupAsync(column, "company",
            (code, ct) => row.Db.Set<Company>().AsNoTracking().Where(c => c.Code == code).Select(c => (Guid?)c.Id).FirstOrDefaultAsync(ct)) ?? Guid.Empty;
    }

    public static readonly CrudImport<CustomerRequest> Customers = new()
    {
        Columns =
        [
            new("Code", true, Example: "CUST-001"),
            new("Legal name", true, Example: "Acme Infra Pvt Ltd"),
            new("Trade name", Example: "Acme"),
            new("Category", Example: "Corporate"),
            new("GSTIN", Example: "29ABCDE1234F1Z5", Field: "taxRegistrationNo"),
            new("PAN", Example: "ABCDE1234F", Field: "pan"),
            .. AddressColumns,
            new("Contact name", Example: "Ravi Kumar"),
            new("Email", Example: "accounts@acme.example"),
            new("Phone", Example: "9876543210"),
            new("Payment terms days", Hint: "0 to 365.", Example: "30"),
            new("Credit limit", Example: "500000"),
            new("Currency", Hint: "Currency code. Blank uses the company currency.", Example: "INR", Field: "currencyId"),
            new("TDS code", Hint: "Code of a tax deduction.", Field: "defaultTaxDeductionId"),
            new("Requires PO", Hint: "Yes or No.", Example: "No"),
            StatusColumn,
        ],
        Build = async row =>
        {
            var address = Address(row);
            var currency = await row.LookupAsync("Currency", "currency",
                (code, ct) => row.Db.Set<Currency>().AsNoTracking().Where(c => c.Code == code).Select(c => (Guid?)c.Id).FirstOrDefaultAsync(ct));
            return new CustomerRequest(row.Required("Code"), row.Required("Legal name"), row.Text("Trade name"), row.Text("Category"),
                row.Text("GSTIN"), row.Text("PAN"), address, address, row.Text("Contact name"), row.Text("Email"), row.Text("Phone"),
                row.Int("Payment terms days"), row.Decimal("Credit limit"), currency, await row.RefAsync<TaxDeduction>("TDS code"),
                row.Enum<RecordStatus>("Status"), null, row.Bool("Requires PO"));
        },
    };

    public static readonly CrudImport<VendorRequest> Vendors = new()
    {
        Columns =
        [
            new("Code", true, Example: "VEN-001"),
            new("Legal name", true, Example: "Sharma Steel Traders"),
            new("Trade name"),
            new("Vendor type", Hint: "ServiceProvider, MaterialSupplier or Both.", Example: "MaterialSupplier"),
            new("GSTIN", Example: "27ABCDE1234F1Z5", Field: "taxRegistrationNo"),
            new("PAN", Example: "ABCDE1234F", Field: "pan"),
            .. AddressColumns,
            new("Contact name"),
            new("Email"),
            new("Phone"),
            new("Payment terms days", Hint: "0 to 365.", Example: "45"),
            new("Bank account name"),
            new("Bank account no"),
            new("IFSC", Field: "bankIfsc"),
            new("Bank name"),
            new("TDS code", Hint: "Code of a tax deduction.", Field: "defaultTaxDeductionId"),
            StatusColumn,
        ],
        Build = async row => new VendorRequest(row.Required("Code"), row.Required("Legal name"), row.Text("Trade name"), row.Enum<VendorType>("Vendor type"),
            row.Text("GSTIN"), row.Text("PAN"), Address(row), row.Text("Contact name"), row.Text("Email"), row.Text("Phone"), row.Int("Payment terms days"),
            row.Text("Bank account name"), row.Text("Bank account no"), row.Text("IFSC"), row.Text("Bank name"), await row.RefAsync<TaxDeduction>("TDS code"),
            null, row.Enum<RecordStatus>("Status"), null),
    };

    public static readonly CrudImport<MaterialRequest> Materials = new()
    {
        Columns =
        [
            new("Code", true, Example: "MAT-0001"),
            new("Name", true, Example: "TMT bar 12 mm"),
            new("Description"),
            new("Subtype code", true, Hint: "Code of a material subtype.", Example: "STEEL", Field: "materialSubtypeId"),
            new("Base UOM", true, Hint: "UOM code.", Example: "KG", Field: "baseUomId"),
            new("HSN code", Example: "7214", Field: "hsnCode"),
            new("Tax category", Hint: "Tax category code.", Field: "taxCategoryId"),
            new("Stockable", Hint: "Yes or No. Blank means Yes.", Example: "Yes"),
            new("Can purchase", Hint: "Yes or No.", Example: "Yes"),
            new("Can sell", Hint: "Yes or No.", Example: "No"),
            new("Can issue", Hint: "Yes or No.", Example: "Yes"),
            new("Reorder level", Example: "500"),
            new("Standard rate", Example: "62.50"),
            StatusColumn,
        ],
        Build = async row => new MaterialRequest(row.Required("Code"), row.Required("Name"), row.Text("Description"),
            await row.RefAsync<MaterialSubtype>("Subtype code", true) ?? Guid.Empty, await row.RefAsync<Uom>("Base UOM", true) ?? Guid.Empty,
            row.Text("HSN code"), await row.RefAsync<TaxCategory>("Tax category"), row.Bool("Stockable"), row.Bool("Can purchase"), row.Bool("Can sell"),
            row.Bool("Can issue"), row.Decimal("Reorder level"), row.Decimal("Standard rate"), null, row.Enum<RecordStatus>("Status"), null),
    };

    public static readonly CrudImport<ServiceRequest> Services = new()
    {
        Columns =
        [
            new("Code", true, Example: "SRV-001"),
            new("Name", true, Example: "Electrical installation"),
            new("Description"),
            new("Subcategory code", true, Hint: "Code of a service subcategory.", Example: "ELEC", Field: "serviceSubcategoryId"),
            new("SAC code", Example: "995461", Field: "sacCode"),
            new("Default UOM", Hint: "UOM code.", Example: "NOS", Field: "defaultUomId"),
            new("Standard rate", Example: "1500"),
            new("Tax category", Hint: "Tax category code.", Field: "taxCategoryId"),
            StatusColumn,
        ],
        Build = async row => new ServiceRequest(row.Required("Code"), row.Required("Name"), row.Text("Description"),
            await row.RefAsync<ServiceSubcategory>("Subcategory code", true) ?? Guid.Empty, row.Text("SAC code"), await row.RefAsync<Uom>("Default UOM"),
            row.Decimal("Standard rate"), await row.RefAsync<TaxCategory>("Tax category"), row.Enum<RecordStatus>("Status"), null),
    };

    public static readonly CrudImport<ProjectRequest> Projects = new()
    {
        Columns =
        [
            new("Code", true, Example: "PRJ-001"),
            new("Name", true, Example: "Whitefield office fit-out"),
            new("Company code", Hint: "Blank uses your only company.", Field: "companyId"),
            new("Customer code", Example: "CUST-001", Field: "customerId"),
            new("Cost center code", Field: "costCenterId"),
            new("Department"),
            new("Start date", Hint: "yyyy-mm-dd or dd/mm/yyyy.", Example: "2026-04-01"),
            new("End date", Example: "2027-03-31"),
            new("Budget amount", Example: "2500000"),
            new("Project status", Hint: "Planned, Active, OnHold, Completed or Cancelled.", Example: "Active"),
            StatusColumn,
        ],
        Build = async row => new ProjectRequest(row.Required("Code"), row.Required("Name"), await CompanyAsync(row),
            await row.RefAsync<Customer>("Customer code"), null, await row.RefAsync<CostCenter>("Cost center code"), row.Text("Department"),
            row.Date("Start date"), row.Date("End date"), row.Decimal("Budget amount"), row.Enum<ProjectStatus>("Project status"),
            row.Enum<RecordStatus>("Status"), null),
    };
}
