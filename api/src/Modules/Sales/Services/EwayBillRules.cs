using System.Text.RegularExpressions;
using Platform.Modules.Core.Domain;
using Platform.Modules.Sales.Domain;

namespace Platform.Modules.Sales.Services;

/// <summary>The invoice or challan an e-way bill is for.</summary>
public sealed record EwayDocument(string Type, string Number, DateOnly Date, string? SellerTaxNo, string SellerName, Address Seller, string BuyerName, string? BuyerTaxNo,
    Address Buyer, decimal GrossTotal, IReadOnlyList<EwayItem> Items, IReadOnlyList<EwayTax> Taxes);

public sealed record EwayItem(int LineNo, bool IsGoods, string Description, string? Hsn, decimal Quantity, string? Uom, decimal TaxableAmount, decimal LineTotal);

public sealed record EwayTax(int LineNo, string Code, decimal Rate, decimal Amount);

/// <summary>CGST rule 138: when an e-way bill is due, how long it lasts, and the file the government portal reads.</summary>
public static partial class EwayBillRules
{
    /// <summary>An e-way bill is needed above this value (some states set a higher one for movement inside the state).</summary>
    public const decimal Threshold = 50_000m;

    /// <summary>The portal refuses documents older than this.</summary>
    public const int MaxDocumentAgeDays = 180;

    public const int Others = 8;

    public static readonly IReadOnlyDictionary<int, string> SubSupplyTypes = new Dictionary<int, string>
    {
        [1] = "Supply", [3] = "Export", [4] = "Job work", [5] = "For own use", [8] = "Others", [9] = "SKD, CKD or lots", [10] = "Line sales",
        [11] = "Recipient not known", [12] = "Exhibition or fairs",
    };

    /// <summary>One day for every 200 km or part of it (20 km for over-dimensional cargo); a day ends at midnight of the next date.</summary>
    public static DateOnly ValidUntil(DateOnly generated, int distanceKm, bool overDimensional) =>
        generated.AddDays(Math.Max(1, (int)Math.Ceiling(distanceKm / (overDimensional ? 20m : 200m))));

    private static readonly Dictionary<string, int> StateCodes = new()
    {
        ["jammu and kashmir"] = 1, ["himachal pradesh"] = 2, ["punjab"] = 3, ["chandigarh"] = 4, ["uttarakhand"] = 5, ["haryana"] = 6, ["delhi"] = 7, ["new delhi"] = 7,
        ["rajasthan"] = 8, ["uttar pradesh"] = 9, ["bihar"] = 10, ["sikkim"] = 11, ["arunachal pradesh"] = 12, ["nagaland"] = 13, ["manipur"] = 14, ["mizoram"] = 15,
        ["tripura"] = 16, ["meghalaya"] = 17, ["assam"] = 18, ["west bengal"] = 19, ["jharkhand"] = 20, ["odisha"] = 21, ["chhattisgarh"] = 22, ["madhya pradesh"] = 23,
        ["gujarat"] = 24, ["dadra and nagar haveli and daman and diu"] = 26, ["maharashtra"] = 27, ["karnataka"] = 29, ["goa"] = 30, ["lakshadweep"] = 31, ["kerala"] = 32,
        ["tamil nadu"] = 33, ["puducherry"] = 34, ["andaman and nicobar islands"] = 35, ["telangana"] = 36, ["andhra pradesh"] = 37, ["ladakh"] = 38,
    };

    /// <summary>GST state code from a state name, or from the code itself ("29").</summary>
    public static int? StateCode(string? state)
    {
        if (string.IsNullOrWhiteSpace(state)) return null;
        var name = Spaces().Replace(state.Trim().ToLowerInvariant().Replace("&", "and"), " ");
        if (int.TryParse(name, out var code)) return StateCodes.ContainsValue(code) ? code : null;
        return StateCodes.TryGetValue(name, out code) ? code : null;
    }

    /// <summary>What still has to be filled in, here or on the masters, before the portal would accept the bill.</summary>
    public static List<string> Missing(EwayBill bill, EwayDocument doc)
    {
        var missing = new List<string>();
        void Need(bool ok, string message)
        {
            if (!ok) missing.Add(message);
        }

        Need(IsGstin(doc.SellerTaxNo), "Your company's (or branch's) GSTIN: 15 characters.");
        Need(doc.BuyerTaxNo is null || IsGstin(doc.BuyerTaxNo), "The customer's GSTIN is not 15 characters. Leave it empty for an unregistered customer.");
        Need(doc.Number.Length <= 16, $"The document number {doc.Number} is {doc.Number.Length} characters. GST allows 16: shorten its pattern under Settings, Numbering.");
        Need(StateCode(doc.Buyer.State) is not null, "The state in the customer's billing address.");
        foreach (var (label, a) in new[] { ("dispatch", bill.DispatchAddress), ("delivery", bill.DeliveryAddress) })
        {
            Need(!string.IsNullOrWhiteSpace(a.City), $"The city in the {label} address.");
            Need(StateCode(a.State) is not null, $"The state in the {label} address.");
            Need(Pin().IsMatch(a.PostalCode?.Replace(" ", "") ?? ""), $"The 6-digit PIN code in the {label} address.");
        }

        var goods = doc.Items.Where(i => i.IsGoods).ToList();
        Need(goods.Count > 0, "The document has no goods. An e-way bill is for goods only.");
        foreach (var i in goods.Where(i => !Hsn().IsMatch(i.Hsn ?? ""))) missing.Add($"An HSN code of 4 to 8 digits for {i.Description}.");
        Need(bill.DistanceKm is > 0 and <= 4000, "The distance in km, up to 4,000.");
        Need(bill.SubSupplyType != 1 || doc.Type == "INV", "A challan cannot use the purpose Supply. Pick another purpose.");
        Need(bill.SubSupplyType != Others || !string.IsNullOrWhiteSpace(bill.SubSupplyDescription), "A few words on the purpose, because it is Others.");
        Need(bill.TransporterId is null || IsGstin(bill.TransporterId), "The transporter id must be 15 characters.");
        if (bill.TransportMode is TransportMode.Road) Need(!string.IsNullOrWhiteSpace(bill.VehicleNo), "The vehicle number, for transport by road.");
        else if (bill.TransportMode is not null) Need(!string.IsNullOrWhiteSpace(bill.TransportDocNo) && bill.TransportDocDate is not null, "The transport document number and date.");
        else Need(bill.TransporterId is not null, "The transport mode, or the transporter id when the transporter will add the vehicle.");
        return missing;
    }

    /// <summary>
    /// The JSON file for "Generate bulk" on ewaybillgst.gov.in. Goods lines are listed; services on the same invoice are
    /// part of the invoice value as "other value".
    /// </summary>
    public static object PortalFile(EwayBill bill, EwayDocument doc)
    {
        var goods = doc.Items.Where(i => i.IsGoods).ToList();
        decimal Tax(string kind, int? line = null) => doc.Taxes.Where(t => Kind(t.Code) == kind && (line is null ? goods.Any(g => g.LineNo == t.LineNo) : t.LineNo == line)).Sum(t => t.Amount);
        decimal Rate(string kind, int line) => doc.Taxes.Where(t => Kind(t.Code) == kind && t.LineNo == line).Sum(t => t.Rate);
        var sameBuyer = Same(bill.DeliveryAddress, doc.Buyer);
        var sameSeller = Same(bill.DispatchAddress, doc.Seller);
        return new
        {
            version = "1.0.0621",
            billLists = new[]
            {
                new Dictionary<string, object?>
                {
                    ["userGstin"] = doc.SellerTaxNo, ["supplyType"] = "O", ["subSupplyType"] = bill.SubSupplyType, ["subSupplyDesc"] = bill.SubSupplyDescription ?? "",
                    ["docType"] = doc.Type, ["docNo"] = doc.Number, ["docDate"] = Date(doc.Date),
                    ["transType"] = (sameBuyer, sameSeller) switch { (true, true) => 1, (false, true) => 2, (true, false) => 3, _ => 4 },
                    ["fromGstin"] = doc.SellerTaxNo, ["fromTrdName"] = Cut(doc.SellerName, 100), ["fromAddr1"] = Cut(bill.DispatchAddress.Line1, 120),
                    ["fromAddr2"] = Cut(bill.DispatchAddress.Line2, 120), ["fromPlace"] = Cut(bill.DispatchAddress.City, 50), ["fromPincode"] = PinCode(bill.DispatchAddress),
                    ["fromStateCode"] = int.Parse(doc.SellerTaxNo![..2]), ["actualFromStateCode"] = StateCode(bill.DispatchAddress.State),
                    ["toGstin"] = doc.BuyerTaxNo ?? "URP", ["toTrdName"] = Cut(doc.BuyerName, 100), ["toAddr1"] = Cut(bill.DeliveryAddress.Line1, 120),
                    ["toAddr2"] = Cut(bill.DeliveryAddress.Line2, 120), ["toPlace"] = Cut(bill.DeliveryAddress.City, 50), ["toPincode"] = PinCode(bill.DeliveryAddress),
                    ["toStateCode"] = StateCode(doc.Buyer.State), ["actualToStateCode"] = StateCode(bill.DeliveryAddress.State),
                    ["totalValue"] = goods.Sum(g => g.TaxableAmount), ["cgstValue"] = Tax("CGST"), ["sgstValue"] = Tax("SGST"), ["igstValue"] = Tax("IGST"),
                    ["cessValue"] = Tax("CESS"), ["TotNonAdvolVal"] = 0, ["OthValue"] = doc.GrossTotal - goods.Sum(g => g.LineTotal), ["totInvValue"] = doc.GrossTotal,
                    ["transMode"] = bill.TransportMode is { } mode ? (int)mode : "", ["transDistance"] = bill.DistanceKm, ["transporterName"] = bill.TransporterName ?? "",
                    ["transporterId"] = bill.TransporterId ?? "", ["transDocNo"] = bill.TransportDocNo ?? "",
                    ["transDocDate"] = bill.TransportDocDate is { } d ? Date(d) : "", ["vehicleNo"] = bill.VehicleNo ?? "", ["vehicleType"] = bill.OverDimensional ? "O" : "R",
                    ["mainHsnCode"] = int.Parse(goods.MaxBy(g => g.TaxableAmount)!.Hsn!),
                    ["itemList"] = goods.Select((g, i) => new Dictionary<string, object?>
                    {
                        ["itemNo"] = i + 1, ["productName"] = Cut(g.Description, 100), ["productDesc"] = Cut(g.Description, 100), ["hsnCode"] = int.Parse(g.Hsn!),
                        ["quantity"] = g.Quantity, ["qtyUnit"] = UnitCode(g.Uom), ["taxableAmount"] = g.TaxableAmount, ["sgstRate"] = Rate("SGST", g.LineNo),
                        ["cgstRate"] = Rate("CGST", g.LineNo), ["igstRate"] = Rate("IGST", g.LineNo), ["cessRate"] = Rate("CESS", g.LineNo), ["cessNonAdvol"] = 0,
                    }).ToList(),
                },
            },
        };
    }

    public static bool IsGstin(string? value) => value is not null && Gstin().IsMatch(value);

    /// <summary>Our unit codes in the portal's list of units; anything else is "OTH".</summary>
    private static string UnitCode(string? uom) => uom?.ToUpperInvariant() switch
    {
        "PCS" or "NOS" or "BOX" or "SET" or "MTR" or "SQM" or "LTR" or "BAG" or "ROL" or "PAC" or "DOZ" or "TON" or "KGS" or "BDL" or "CTN" or "SQF" or "CBM" or "MLT" or "DRM" or "BTL"
            => uom.ToUpperInvariant(),
        "KG" => "KGS",
        "GRAM" or "GM" or "GMS" => "GMS",
        "PC" or "PIECE" => "PCS",
        "M" or "METER" => "MTR",
        "MT" or "TONNE" => "MTS",
        "L" or "LITRE" => "LTR",
        _ => "OTH",
    };

    private static string Kind(string code) => code.ToUpperInvariant() switch
    {
        var c when c.StartsWith("CGST") => "CGST",
        var c when c.StartsWith("SGST") || c.StartsWith("UTGST") => "SGST",
        var c when c.StartsWith("IGST") => "IGST",
        _ => "CESS",
    };

    private static bool Same(Address a, Address b) =>
        string.Equals($"{a.Line1}|{a.City}|{a.PostalCode}|{a.State}", $"{b.Line1}|{b.City}|{b.PostalCode}|{b.State}", StringComparison.OrdinalIgnoreCase);

    private static int PinCode(Address a) => int.Parse(a.PostalCode!.Replace(" ", ""));

    private static string Date(DateOnly d) => d.ToString("dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture);

    private static string Cut(string? text, int max) => text is null ? "" : text.Length <= max ? text : text[..max];

    [GeneratedRegex(@"^\d{2}[0-9A-Z]{13}$")]
    private static partial Regex Gstin();

    [GeneratedRegex(@"^[1-9]\d{5}$")]
    private static partial Regex Pin();

    [GeneratedRegex(@"^\d{4,8}$")]
    private static partial Regex Hsn();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}
