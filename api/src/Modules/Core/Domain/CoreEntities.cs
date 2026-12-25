using Platform.SharedKernel.Domain;

namespace Platform.Modules.Core.Domain;

/// <summary>A customer of the platform (one subscribing business). Not tenant-owned itself.</summary>
public sealed class Tenant : Entity
{
    public required string Code { get; set; }
    public required string Name { get; set; }
    public TenantStatus Status { get; set; } = TenantStatus.Active;
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>Subscription plan; null means unlimited (see <c>Subscriptions.Plan</c>).</summary>
    public Guid? PlanId { get; set; }

    /// <summary>Last day of the paid (or trial) period; null means it does not expire.</summary>
    public DateOnly? SubscriptionEndsOn { get; set; }

    /// <summary>Days after the end date with full access before the account turns read-only.</summary>
    public int GraceDays { get; set; } = 15;
}

public enum TenantStatus
{
    Active = 1,
    Suspended = 2,
    Closed = 3,
}

/// <summary>Platform-wide ISO 4217 currency reference list, shared by all tenants.</summary>
public sealed class Currency : Entity
{
    public required string Code { get; set; }
    public required string Name { get; set; }
    public string? Symbol { get; set; }
    public short DecimalPlaces { get; set; } = 2;
}

public sealed class Address
{
    public string? Line1 { get; set; }
    public string? Line2 { get; set; }
    public string? City { get; set; }
    public string? State { get; set; }
    public string? PostalCode { get; set; }
    public string? Country { get; set; }
}

public sealed class Company : TenantEntity
{
    public required string Code { get; set; }
    public required string LegalName { get; set; }
    public string? TradeName { get; set; }
    public string? TaxRegistrationNo { get; set; }
    public string? Pan { get; set; }
    public Guid BaseCurrencyId { get; set; }
    public Currency? BaseCurrency { get; set; }
    public string TimeZone { get; set; } = "Asia/Kolkata";
    public string DateFormat { get; set; } = "dd-MM-yyyy";
    public Address Address { get; set; } = new();
    public string? Email { get; set; }
    public string? Phone { get; set; }
    public string? InvoiceFooter { get; set; }
    public RecordStatus Status { get; set; } = RecordStatus.Active;
    public List<Branch> Branches { get; set; } = [];
}

public sealed class Branch : TenantEntity
{
    public Guid CompanyId { get; set; }
    public Company? Company { get; set; }
    public required string Code { get; set; }
    public required string Name { get; set; }
    public string? TaxRegistrationNo { get; set; }
    public Address Address { get; set; } = new();
    public RecordStatus Status { get; set; } = RecordStatus.Active;
}

/// <summary>A bank account of the company. One company can have several, each ticked for receipts, payments or both.</summary>
public sealed class CompanyBankAccount : TenantEntity
{
    public Guid CompanyId { get; set; }
    public Company? Company { get; set; }
    public required string BankName { get; set; }
    public string? BranchName { get; set; }
    public required string AccountName { get; set; }
    public required string AccountNo { get; set; }
    public string? Ifsc { get; set; }

    /// <summary>Customers pay into this account: it is printed on the company's invoices.</summary>
    public bool UseForReceipts { get; set; }

    /// <summary>The company pays vendors and employees from this account.</summary>
    public bool UseForPayments { get; set; }
    public RecordStatus Status { get; set; } = RecordStatus.Active;
}

public sealed class FinancialYear : TenantEntity
{
    public Guid CompanyId { get; set; }
    public Company? Company { get; set; }

    /// <summary>Short label used in document numbers, e.g. "2026-27".</summary>
    public required string Code { get; set; }
    public DateOnly StartDate { get; set; }
    public DateOnly EndDate { get; set; }
    public bool IsClosed { get; set; }
}
