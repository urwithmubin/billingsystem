using System.Globalization;
using System.IO.Compression;
using System.Reflection;
using System.Security;
using System.Text;
using Microsoft.AspNetCore.Http;

namespace Platform.SharedKernel.Http;

/// <summary>
/// Minimal Excel (.xlsx) writer for report rows: one sheet, bold frozen header, real numbers and dates,
/// thousands-separated amounts. Written with System.IO.Compression so no third-party licence is needed.
/// </summary>
public static class Xlsx
{
    private const string Ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    public static IResult File<T>(IEnumerable<T> rows, string fileName, string sheetName = "Report") =>
        Results.File(Build(rows, sheetName), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", fileName);

    public static byte[] Build<T>(IEnumerable<T> rows, string sheetName = "Report")
    {
        var props = typeof(T).GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => Export.IsSimple(p.PropertyType)).ToArray();
        var sheet = new StringBuilder();
        sheet.Append($"""<?xml version="1.0" encoding="UTF-8" standalone="yes"?><worksheet xmlns="{Ns}">""");
        sheet.Append("""<sheetViews><sheetView workbookViewId="0"><pane ySplit="1" topLeftCell="A2" activePane="bottomLeft" state="frozen"/></sheetView></sheetViews>""");
        sheet.Append("<cols>");
        for (var c = 0; c < props.Length; c++) sheet.Append($"""<col min="{c + 1}" max="{c + 1}" width="{Width(props[c])}" customWidth="1"/>""");
        sheet.Append("</cols><sheetData>");

        sheet.Append("""<row r="1">""");
        for (var c = 0; c < props.Length; c++) sheet.Append(Text(Ref(c, 1), Export.Header(props[c].Name), style: 1));
        sheet.Append("</row>");

        var r = 1;
        foreach (var row in rows)
        {
            r++;
            sheet.Append($"""<row r="{r}">""");
            for (var c = 0; c < props.Length; c++) sheet.Append(Cell(Ref(c, r), props[c].GetValue(row)));
            sheet.Append("</row>");
        }

        sheet.Append("</sheetData>");
        if (props.Length > 0) sheet.Append($"""<autoFilter ref="A1:{Ref(props.Length - 1, Math.Max(r, 1))}"/>""");
        sheet.Append("</worksheet>");
        return Package(sheet.ToString(), sheetName);
    }

    /// <summary>A sheet of text cells with a bold header row, e.g. an import template.</summary>
    public static byte[] Table(IReadOnlyList<string> headers, IEnumerable<IReadOnlyList<string?>> rows, string sheetName)
    {
        var sheet = new StringBuilder();
        sheet.Append($"""<?xml version="1.0" encoding="UTF-8" standalone="yes"?><worksheet xmlns="{Ns}">""");
        sheet.Append("""<sheetViews><sheetView workbookViewId="0"><pane ySplit="1" topLeftCell="A2" activePane="bottomLeft" state="frozen"/></sheetView></sheetViews><cols>""");
        for (var c = 0; c < headers.Count; c++) sheet.Append($"""<col min="{c + 1}" max="{c + 1}" width="{Math.Max(12, Math.Min(40, headers[c].Length + 4))}" customWidth="1"/>""");
        sheet.Append("</cols><sheetData><row r=\"1\">");
        for (var c = 0; c < headers.Count; c++) sheet.Append(Text(Ref(c, 1), headers[c], style: 1));
        sheet.Append("</row>");
        var r = 1;
        foreach (var row in rows)
        {
            r++;
            sheet.Append($"""<row r="{r}">""");
            for (var c = 0; c < row.Count; c++) if (row[c] is { } text) sheet.Append(Text(Ref(c, r), text));
            sheet.Append("</row>");
        }

        sheet.Append("</sheetData></worksheet>");
        return Package(sheet.ToString(), sheetName);
    }

    private static byte[] Package(string sheetXml, string sheetName)
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            Add(zip, "[Content_Types].xml", """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/><Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/><Override PartName="/xl/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"/></Types>""");
            Add(zip, "_rels/.rels", """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/></Relationships>""");
            Add(zip, "xl/workbook.xml", $"""<?xml version="1.0" encoding="UTF-8" standalone="yes"?><workbook xmlns="{Ns}" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"><sheets><sheet name="{Escape(SafeSheet(sheetName))}" sheetId="1" r:id="rId1"/></sheets></workbook>""");
            Add(zip, "xl/_rels/workbook.xml.rels", """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/><Relationship Id="rId2" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles" Target="styles.xml"/></Relationships>""");
            // Styles: 0 default, 1 bold header, 2 date, 3 amount #,##0.00
            Add(zip, "xl/styles.xml", $"""<?xml version="1.0" encoding="UTF-8" standalone="yes"?><styleSheet xmlns="{Ns}"><numFmts count="1"><numFmt numFmtId="164" formatCode="yyyy-mm-dd"/></numFmts><fonts count="2"><font><sz val="11"/><name val="Calibri"/></font><font><b/><sz val="11"/><name val="Calibri"/></font></fonts><fills count="2"><fill><patternFill patternType="none"/></fill><fill><patternFill patternType="gray125"/></fill></fills><borders count="1"><border/></borders><cellStyleXfs count="1"><xf/></cellStyleXfs><cellXfs count="4"><xf/><xf fontId="1" applyFont="1"/><xf numFmtId="164" applyNumberFormat="1"/><xf numFmtId="4" applyNumberFormat="1"/></cellXfs></styleSheet>""");
            Add(zip, "xl/worksheets/sheet1.xml", sheetXml);
        }

        return stream.ToArray();
    }

    private static string Cell(string reference, object? value) => value switch
    {
        null => "",
        decimal d => $"""<c r="{reference}" s="3"><v>{d.ToString(CultureInfo.InvariantCulture)}</v></c>""",
        int or long or short or double or float => $"""<c r="{reference}"><v>{Convert.ToString(value, CultureInfo.InvariantCulture)}</v></c>""",
        DateOnly d => $"""<c r="{reference}" s="2"><v>{d.DayNumber - new DateOnly(1899, 12, 30).DayNumber}</v></c>""",
        DateTimeOffset d => Text(reference, d.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)),
        bool b => Text(reference, b ? "Yes" : "No"),
        Enum e => Text(reference, Export.Humanize(e.ToString())),
        _ => Text(reference, value.ToString() ?? ""),
    };

    private static string Text(string reference, string text, int style = 0) =>
        $"""<c r="{reference}" t="inlineStr"{(style > 0 ? $" s=\"{style}\"" : "")}><is><t xml:space="preserve">{Escape(text)}</t></is></c>""";

    private static string Ref(int column, int row)
    {
        var name = "";
        for (var c = column + 1; c > 0; c = (c - 1) / 26) name = (char)('A' + (c - 1) % 26) + name;
        return $"{name}{row}";
    }

    private static int Width(PropertyInfo p)
    {
        var t = Nullable.GetUnderlyingType(p.PropertyType) ?? p.PropertyType;
        return t == typeof(decimal) ? 15 : t == typeof(DateOnly) ? 12 : t == typeof(Guid) ? 38 : Math.Max(12, Math.Min(40, Export.Header(p.Name).Length + 4));
    }

    private static string SafeSheet(string name)
    {
        var clean = new string(name.Where(ch => !"[]:*?/\\".Contains(ch)).ToArray());
        return clean.Length is 0 ? "Report" : clean[..Math.Min(31, clean.Length)];
    }

    // Strip characters XML 1.0 cannot carry, then escape.
    private static string Escape(string text) =>
        SecurityElement.Escape(new string(text.Where(ch => ch is '\t' or '\n' or '\r' || ch >= ' ').ToArray())) ?? "";

    private static void Add(ZipArchive zip, string path, string content)
    {
        using var writer = new StreamWriter(zip.CreateEntry(path, CompressionLevel.Fastest).Open(), new UTF8Encoding(false));
        writer.Write(content);
    }
}

/// <summary>Picks CSV or Excel for a report download, and shared column helpers.</summary>
public static class Export
{
    /// <summary>Returns a file for <c>format=csv</c> or <c>format=xlsx</c>, otherwise null (the caller returns JSON).</summary>
    public static IResult? File<T>(IEnumerable<T> rows, string? format, string baseName) => format?.ToLowerInvariant() switch
    {
        "csv" => Csv.File(rows, $"{baseName}.csv"),
        "xlsx" => Xlsx.File(rows, $"{baseName}.xlsx", baseName),
        _ => null,
    };

    internal static bool IsSimple(Type t)
    {
        t = Nullable.GetUnderlyingType(t) ?? t;
        return t.IsPrimitive || t.IsEnum || t == typeof(string) || t == typeof(decimal) || t == typeof(DateOnly) || t == typeof(DateTimeOffset);
    }

    /// <summary>"CustomerTaxNo" → "Customer tax no".</summary>
    internal static string Header(string name) => Humanize(name);

    internal static string Humanize(string name)
    {
        var sb = new StringBuilder();
        for (var i = 0; i < name.Length; i++)
        {
            var ch = name[i];
            if (i > 0 && char.IsUpper(ch) && (char.IsLower(name[i - 1]) || (i + 1 < name.Length && char.IsLower(name[i + 1])))) sb.Append(' ').Append(char.ToLowerInvariant(ch));
            else sb.Append(ch);
        }

        return sb.ToString();
    }
}
