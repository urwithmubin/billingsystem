using Platform.Modules.Core.Domain;
using Platform.SharedKernel.Domain;

namespace Platform.Modules.Finance.Domain;

/// <summary>What a balance means: the first three make the balance sheet, the last two the profit and loss account.</summary>
public enum AccountNature
{
    Asset = 1,
    Liability = 2,
    Equity = 3,
    Income = 4,
    Expense = 5,
}

/// <summary>Who a control account is kept for. Every line posted to one names the customer, vendor or employee.</summary>
public enum PartyKind
{
    Customer = 1,
    Vendor = 2,
    Employee = 3,
}

/// <summary>A heading of the balance sheet or the profit and loss account. Groups nest; a child has its parent's nature.</summary>
public sealed class AccountGroup : TenantEntity
{
    public required string Name { get; set; }
    public AccountNature Nature { get; set; }
    public Guid? ParentId { get; set; }

    /// <summary>One of <see cref="GroupKeys"/> for the standard groups, which reports refer to; null for the tenant's own.</summary>
    public string? SystemKey { get; set; }
    public int SortOrder { get; set; }
}

/// <summary>A ledger account. The chart is shared by the tenant's companies; every posting names its company.</summary>
public sealed class LedgerAccount : TenantEntity
{
    public required string Code { get; set; }
    public required string Name { get; set; }
    public Guid GroupId { get; set; }
    public AccountGroup? Group { get; set; }

    /// <summary>One of <see cref="AccountKeys"/> for accounts that documents post to; null for the tenant's own.</summary>
    public string? SystemKey { get; set; }
    public PartyKind? PartyKind { get; set; }

    /// <summary>The company bank account this ledger is the book of.</summary>
    public Guid? BankAccountId { get; set; }
    public CompanyBankAccount? BankAccount { get; set; }
    public string? Description { get; set; }
    public RecordStatus Status { get; set; } = RecordStatus.Active;
}

public static class RuleKinds
{
    /// <summary>Key is the payment mode number; the account money is received into.</summary>
    public const string MoneyIn = "money-in";

    /// <summary>Key is the payment mode number; the account money is paid from.</summary>
    public const string MoneyOut = "money-out";

    /// <summary>Key is the expense category id.</summary>
    public const string ExpenseCategory = "expense-category";
}

/// <summary>Which account a kind of document line posts to. Payment modes can differ by company; a null company covers the rest.</summary>
public sealed class PostingRule : TenantEntity
{
    public required string Kind { get; set; }
    public required string Key { get; set; }
    public Guid? CompanyId { get; set; }
    public Guid AccountId { get; set; }
    public LedgerAccount? Account { get; set; }
}

public enum VoucherType
{
    Journal = 1,
    Payment = 2,
    Receipt = 3,
    Contra = 4,
    Opening = 5,
}

public enum VoucherStatus
{
    Draft = 1,
    Posted = 2,
    Cancelled = 3,
}

/// <summary>
/// An entry made by hand, for what no document covers: salaries, rent, depreciation, bank transfers, opening balances.
/// A posted voucher cannot be edited; it is cancelled with a reason and entered again.
/// </summary>
public sealed class JournalVoucher : TenantEntity
{
    public VoucherType VoucherType { get; set; }

    /// <summary>Issued when posted.</summary>
    public string? VoucherNo { get; set; }
    public DateOnly VoucherDate { get; set; }
    public Guid CompanyId { get; set; }
    public Company? Company { get; set; }

    /// <summary>Cheque number, bank reference or the like.</summary>
    public string? Reference { get; set; }
    public string? Narration { get; set; }
    public decimal Total { get; set; }
    public VoucherStatus Status { get; set; } = VoucherStatus.Draft;
    public string CreatedByName { get; set; } = "";
    public string? PostedByName { get; set; }
    public DateTimeOffset? PostedAt { get; set; }
    public DateTimeOffset? CancelledAt { get; set; }
    public string? CancelReason { get; set; }
    public List<JournalVoucherLine> Lines { get; set; } = [];
}

public sealed class JournalVoucherLine : TenantEntity
{
    public Guid VoucherId { get; set; }
    public int LineNo { get; set; }
    public Guid AccountId { get; set; }
    public LedgerAccount? Account { get; set; }

    /// <summary>The customer, vendor or employee, when the account is a control account.</summary>
    public Guid? PartyId { get; set; }
    public Guid? ProjectId { get; set; }
    public decimal Debit { get; set; }
    public decimal Credit { get; set; }
    public string? Narration { get; set; }
}

/// <summary>The day a book entry appeared on the bank statement.</summary>
public sealed class BankClearance : TenantEntity
{
    public Guid AccountId { get; set; }
    public required string SourceType { get; set; }
    public Guid SourceId { get; set; }
    public DateOnly ClearedOn { get; set; }
}
