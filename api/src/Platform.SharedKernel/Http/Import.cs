using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using Microsoft.EntityFrameworkCore;
using Platform.SharedKernel.Domain;
using Platform.SharedKernel.Persistence;

namespace Platform.SharedKernel.Http;

/// <summary>
/// One column of an import file. <see cref="Example"/> fills the template's sample row. <see cref="Field"/> is the request
/// field that validation errors for this column are reported under, when it differs from the column name.
/// </summary>
public sealed record ImportColumn(string Name, bool Required = false, string? Hint = null, string? Example = null, string? Field = null);

/// <summary>How a master resource is read from a spreadsheet: its columns and how a row becomes a create request.</summary>
public sealed class CrudImport<TRequest>
{
    public required ImportColumn[] Columns { get; init; }
    public required Func<ImportRow, Task<TRequest>> Build { get; init; }
}

public sealed record ImportError(int Line, string Field, string Message);

public sealed record ImportResult(int Rows, int Created, int Skipped, List<string> SkippedCodes, List<ImportError> Errors, bool Applied, string? Note = null);

/// <summary>The downloadable template: the header row and one example row, as .xlsx (default) or CSV.</summary>
public static class ImportTemplate
{
    public static Microsoft.AspNetCore.Http.IResult File(IReadOnlyList<ImportColumn> columns, string name, string? format)
    {
        var headers = columns.Select(c => c.Name).ToList();
        var example = columns.Select(c => c.Example).ToList();
        if (format == "csv")
        {
            var csv = string.Join(',', headers) + "\r\n" + string.Join(',', example.Select(e => Cell(e ?? ""))) + "\r\n";
            return Microsoft.AspNetCore.Http.Results.File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv)).ToArray(), "text/csv; charset=utf-8", $"{name}-import.csv");
        }

        return Microsoft.AspNetCore.Http.Results.File(Xlsx.Table(headers, [example], name), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"{name}-import.xlsx");
    }

    private static string Cell(string value) => value.IndexOfAny([',', '"', '\n']) >= 0 ? $"\"{value.Replace("\"", "\"\"")}\"" : value;
}

/// <summary>
/// One spreadsheet row with typed readers. Problems are collected rather than thrown, so every bad cell in the file
/// is reported at once. References to other masters are looked up by code.
/// </summary>
public sealed class ImportRow(int line, IReadOnlyDictionary<string, string> values, PlatformDbContext db, Dictionary<string, Guid?> lookups, CancellationToken ct)
{
    public int Line { get; } = line;
    public List<ImportError> Errors { get; } = [];
    public PlatformDbContext Db { get; } = db;

    public string? Text(string column) => values.TryGetValue(column, out var v) && !string.IsNullOrWhiteSpace(v) ? v.Trim() : null;

    public string Required(string column)
    {
        var v = Text(column);
        if (v is null) Fail(column, "Required.");
        return v ?? "";
    }

    public decimal? Decimal(string column)
    {
        var v = Text(column)?.Replace(",", "").Replace("₹", "");
        if (v is null) return null;
        if (decimal.TryParse(v, NumberStyles.Number, CultureInfo.InvariantCulture, out var d)) return d;
        Fail(column, $"\"{v}\" is not a number.");
        return null;
    }

    public int? Int(string column)
    {
        var d = Decimal(column);
        if (d is null) return null;
        if (d == Math.Floor(d.Value) && d is >= int.MinValue and <= int.MaxValue) return (int)d.Value;
        Fail(column, "Must be a whole number.");
        return null;
    }

    public bool? Bool(string column)
    {
        var v = Text(column)?.ToLowerInvariant();
        return v switch
        {
            null => null,
            "yes" or "y" or "true" or "1" => true,
            "no" or "n" or "false" or "0" => false,
            _ => Invalid<bool?>(column, "Use Yes or No."),
        };
    }

    /// <summary>yyyy-mm-dd, dd-mm-yyyy, dd/mm/yyyy, or an Excel date serial.</summary>
    public DateOnly? Date(string column)
    {
        var v = Text(column);
        if (v is null) return null;
        if (DateOnly.TryParseExact(v, ["yyyy-MM-dd", "dd-MM-yyyy", "dd/MM/yyyy", "d/M/yyyy", "d-M-yyyy", "dd-MMM-yyyy", "dd MMM yyyy"],
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) return d;
        if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var serial) && serial is > 1 and < 100000)
            return DateOnly.FromDayNumber(new DateOnly(1899, 12, 30).DayNumber + (int)serial);
        return Invalid<DateOnly?>(column, $"\"{v}\" is not a date. Use yyyy-mm-dd.");
    }

    public TEnum? Enum<TEnum>(string column) where TEnum : struct, System.Enum
    {
        var v = Text(column);
        if (v is null) return null;
        if (System.Enum.TryParse<TEnum>(v.Replace(" ", ""), true, out var e) && System.Enum.IsDefined(e)) return e;
        return Invalid<TEnum?>(column, $"Use one of: {string.Join(", ", System.Enum.GetNames<TEnum>())}.");
    }

    /// <summary>The id of the master with this code, or an error if there is none.</summary>
    public Task<Guid?> RefAsync<T>(string column, bool required = false) where T : Entity, ICoded =>
        LookupAsync(column, Export.Humanize(typeof(T).Name).ToLowerInvariant(),
            (code, token) => Db.Set<T>().AsNoTracking().Where(e => e.Code == code).Select(e => (Guid?)e.Id).FirstOrDefaultAsync(token), required);

    /// <summary>Looks a code up once per file with <paramref name="find"/>; reports "No {label} with code …" when it is missing.</summary>
    public async Task<Guid?> LookupAsync(string column, string label, Func<string, CancellationToken, Task<Guid?>> find, bool required = false)
    {
        var code = Text(column);
        if (code is null)
        {
            if (required) Fail(column, "Required.");
            return null;
        }

        code = Codes.Normalize(code);
        var key = $"{label}:{code}";
        if (!lookups.TryGetValue(key, out var id))
        {
            id = await find(code, ct);
            lookups[key] = id;
        }

        if (id is null) Fail(column, $"No {label} with code \"{code}\".");
        return id;
    }

    public void Fail(string column, string message) => Errors.Add(new ImportError(Line, column, message));

    private T Invalid<T>(string column, string message)
    {
        Fail(column, message);
        return default!;
    }
}

/// <summary>Reads the first sheet of an .xlsx file, or a CSV file, into rows keyed by the header row (case-insensitive).</summary>
public static class SpreadsheetReader
{
    public const int MaxRows = 5000;

    /// <summary>Reads the multipart "file" of an import request, or returns the problem to send back.</summary>
    public static async Task<(List<Dictionary<string, string>> Rows, Microsoft.AspNetCore.Http.IResult? Problem)> ReadUploadAsync(
        Microsoft.AspNetCore.Http.HttpRequest http, CancellationToken ct)
    {
        static Microsoft.AspNetCore.Http.IResult Bad(string title) => Microsoft.AspNetCore.Http.Results.Problem(title: title, statusCode: 400);
        if (!http.HasFormContentType) return ([], Bad("Upload the file as multipart/form-data."));
        var form = await http.ReadFormAsync(ct);
        var file = form.Files.GetFile("file");
        if (file is null || file.Length == 0) return ([], Bad("Choose a .xlsx or .csv file."));
        if (file.Length > 5 * 1024 * 1024) return ([], Bad("The file is larger than 5 MB. Split it."));

        await using var stream = file.OpenReadStream();
        var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer, ct);
        buffer.Position = 0;
        return (Read(buffer, file.FileName), null);
    }

    public static List<Dictionary<string, string>> Read(Stream stream, string fileName)
    {
        var rows = fileName.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase) ? ReadXlsx(stream) : ReadCsv(stream);
        if (rows.Count == 0) throw new BusinessRuleException("The file is empty.");
        var headers = rows[0].Select(h => h.Trim()).ToArray();
        var result = new List<Dictionary<string, string>>();
        foreach (var cells in rows.Skip(1))
        {
            if (cells.All(string.IsNullOrWhiteSpace)) continue;
            var row = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (var c = 0; c < headers.Length; c++)
            {
                if (headers[c].Length > 0) row[headers[c]] = c < cells.Count ? cells[c] : "";
            }

            result.Add(row);
            if (result.Count > MaxRows) throw new BusinessRuleException($"Import up to {MaxRows} rows at a time.");
        }

        return result;
    }

    private static List<List<string>> ReadCsv(Stream stream)
    {
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        var text = reader.ReadToEnd();
        var firstLine = text.Split('\n', 2)[0];
        var separator = firstLine.Count(c => c == ';') > firstLine.Count(c => c == ',') ? ';' : ',';
        var rows = new List<List<string>>();
        var row = new List<string>();
        var cell = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            if (quoted)
            {
                if (ch == '"' && i + 1 < text.Length && text[i + 1] == '"') { cell.Append('"'); i++; }
                else if (ch == '"') quoted = false;
                else cell.Append(ch);
            }
            else if (ch == '"') quoted = true;
            else if (ch == separator) { row.Add(cell.ToString()); cell.Clear(); }
            else if (ch == '\n' || ch == '\r')
            {
                if (ch == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                row.Add(cell.ToString());
                cell.Clear();
                rows.Add(row);
                row = [];
            }
            else cell.Append(ch);
        }

        if (cell.Length > 0 || row.Count > 0)
        {
            row.Add(cell.ToString());
            rows.Add(row);
        }

        return rows;
    }

    private static List<List<string>> ReadXlsx(Stream stream)
    {
        XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        XNamespace rel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        try
        {
            using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
            var shared = new List<string>();
            if (zip.GetEntry("xl/sharedStrings.xml") is { } sst)
            {
                using var s = sst.Open();
                shared.AddRange(XDocument.Load(s).Root!.Elements(ns + "si").Select(si => string.Concat(si.Descendants(ns + "t").Select(t => t.Value))));
            }

            // The first sheet in workbook order, wherever it is stored.
            var sheetPath = "xl/worksheets/sheet1.xml";
            if (zip.GetEntry("xl/workbook.xml") is { } wb && zip.GetEntry("xl/_rels/workbook.xml.rels") is { } rels)
            {
                using var w = wb.Open();
                using var r = rels.Open();
                var firstId = XDocument.Load(w).Root!.Element(ns + "sheets")?.Elements(ns + "sheet").FirstOrDefault()?.Attribute(rel + "id")?.Value;
                var target = XDocument.Load(r).Root!.Elements().FirstOrDefault(e => e.Attribute("Id")?.Value == firstId)?.Attribute("Target")?.Value;
                if (target is not null) sheetPath = target.StartsWith('/') ? target.TrimStart('/') : $"xl/{target}";
            }

            var entry = zip.GetEntry(sheetPath) ?? throw new BusinessRuleException("The workbook has no sheet.");
            using var sheet = entry.Open();
            var rows = new List<List<string>>();
            foreach (var r in XDocument.Load(sheet).Descendants(ns + "row"))
            {
                var cells = new List<string>();
                foreach (var c in r.Elements(ns + "c"))
                {
                    var index = ColumnIndex(c.Attribute("r")?.Value) ?? cells.Count;
                    while (cells.Count < index) cells.Add("");
                    var type = c.Attribute("t")?.Value;
                    var value = type switch
                    {
                        "s" => int.TryParse(c.Element(ns + "v")?.Value, out var i) && i < shared.Count ? shared[i] : "",
                        "inlineStr" => string.Concat(c.Descendants(ns + "t").Select(t => t.Value)),
                        _ => c.Element(ns + "v")?.Value ?? "",
                    };
                    cells.Add(value);
                }

                rows.Add(cells);
            }

            return rows;
        }
        catch (InvalidDataException)
        {
            throw new BusinessRuleException("This is not a valid .xlsx file. Save it as Excel Workbook or CSV.");
        }
    }

    private static int? ColumnIndex(string? reference)
    {
        if (string.IsNullOrEmpty(reference)) return null;
        var n = 0;
        foreach (var ch in reference.TakeWhile(char.IsLetter)) n = n * 26 + (char.ToUpperInvariant(ch) - 'A' + 1);
        return n - 1;
    }
}
