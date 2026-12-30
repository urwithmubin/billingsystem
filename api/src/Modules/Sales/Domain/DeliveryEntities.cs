using Platform.Modules.Core.Domain;
using Platform.SharedKernel.Domain;

namespace Platform.Modules.Sales.Domain;

/// <summary>Why goods move without a tax invoice (CGST rule 55).</summary>
public enum ChallanType
{
    /// <summary>A sale whose invoice follows.</summary>
    Supply = 1,
    JobWork = 2,
    SupplyOnApproval = 3,
    LiquidGas = 4,
    Other = 5,
}

public enum ChallanStatus
{
    Draft = 1,
    Issued = 2,
    Delivered = 3,

    /// <summary>The goods came back.</summary>
    Returned = 4,
    Cancelled = 5,

    /// <summary>Never stored: a challan with an invoice is reported as invoiced.</summary>
    Invoiced = 6,
}

public enum TransportMode
{
    Road = 1,
    Rail = 2,
    Air = 3,
    Ship = 4,
}

/// <summary>Goods sent to a customer. It records the delivery only: stock is moved by a material issue in the store.</summary>
public sealed class DeliveryChallan : SalesDocument
{
    public string? ChallanNo { get; set; }
    public DateOnly ChallanDate { get; set; }
    public ChallanType ChallanType { get; set; } = ChallanType.Supply;
    public string? ReferenceNo { get; set; }
    public Guid? CustomerOrderId { get; set; }
    public CustomerOrder? CustomerOrder { get; set; }
    public Guid? InvoiceId { get; set; }
    public Invoice? Invoice { get; set; }
    public TransportMode? TransportMode { get; set; }
    public string? TransporterName { get; set; }
    public string? VehicleNo { get; set; }
    public string? TransportDocNo { get; set; }
    public ChallanStatus Status { get; set; } = ChallanStatus.Draft;
    public DateOnly? DeliveredOn { get; set; }
    public string? CloseReason { get; set; }
    public List<ChallanLine> Lines { get; set; } = [];
    public List<ChallanTax> TaxLines { get; set; } = [];
}

public sealed class ChallanLine : SalesDocumentLine;

public sealed class ChallanTax : SalesDocumentTax;

public enum EwayBillStatus
{
    /// <summary>Details are being filled in; the government portal has not issued a number.</summary>
    Draft = 1,
    Generated = 2,
    Cancelled = 3,

    /// <summary>Never stored: a generated bill past its validity is reported as expired.</summary>
    Expired = 4,
}

/// <summary>
/// The e-way bill for one posted invoice or issued challan. The number is issued by the government portal: the app
/// prepares the upload file and records the number that comes back.
/// </summary>
public sealed class EwayBill : TenantEntity
{
    public Guid CompanyId { get; set; }
    public Company? Company { get; set; }
    public Guid? InvoiceId { get; set; }
    public Invoice? Invoice { get; set; }
    public Guid? ChallanId { get; set; }
    public DeliveryChallan? Challan { get; set; }

    /// <summary>The portal's sub-supply code: 1 supply, 3 export, 4 job work, 5 own use, 8 others and so on.</summary>
    public int SubSupplyType { get; set; } = 1;
    public string? SubSupplyDescription { get; set; }

    /// <summary>Where the goods leave from.</summary>
    public Address DispatchAddress { get; set; } = new();

    /// <summary>Where the goods go.</summary>
    public Address DeliveryAddress { get; set; } = new();
    public TransportMode? TransportMode { get; set; }
    public int DistanceKm { get; set; }
    public string? TransporterId { get; set; }
    public string? TransporterName { get; set; }
    public string? VehicleNo { get; set; }
    public bool OverDimensional { get; set; }
    public string? TransportDocNo { get; set; }
    public DateOnly? TransportDocDate { get; set; }
    public string? EwayBillNo { get; set; }
    public DateOnly? GeneratedOn { get; set; }
    public DateOnly? ValidUntil { get; set; }
    public EwayBillStatus Status { get; set; } = EwayBillStatus.Draft;
    public string? CancelReason { get; set; }
}
