using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using CardStudio.Render;

namespace CardStudio.Model;

/// <summary>Reads the first sheet of a .csv or .xlsx file (first row = column names), as TeamWork's importer does.</summary>
public static class TableReader
{
    public record Sheet(string Name, List<string> Headers, List<string[]> Rows);

    public static List<Sheet> Read(string path) =>
        Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".xlsx" or ".xlsm" => ReadXlsx(path),
            ".csv" or ".txt" => new() { ReadCsv(path) },
            ".xls" => throw new UserError("Old Excel files (.xls) can't be read. In Excel use File → Save As → \"Excel Workbook (.xlsx)\" or \"CSV\", then choose that file."),
            _ => throw new UserError("Choose an Excel (.xlsx) or CSV file."),
        };

    static Sheet ToSheet(string name, List<string[]> all)
    {
        all = all.Where(r => r.Any(c => !string.IsNullOrWhiteSpace(c))).ToList();
        if (all.Count == 0) return new Sheet(name, new(), new());
        int width = all.Max(r => r.Length);
        var headers = Enumerable.Range(0, width).Select(i => i < all[0].Length && all[0][i].Trim() != "" ? all[0][i].Trim() : $"Column {i + 1}").ToList();
        var rows = all.Skip(1).Select(r => Enumerable.Range(0, width).Select(i => i < r.Length ? r[i]?.Trim() ?? "" : "").ToArray()).ToList();
        return new Sheet(name, headers, rows);
    }

    // CSV: comma, semicolon or tab; quoted fields; UTF-8 or Windows-1252
    static Sheet ReadCsv(string path)
    {
        var bytes = File.ReadAllBytes(path);
        string text;
        try { text = new UTF8Encoding(false, true).GetString(bytes); }
        catch (DecoderFallbackException) { text = Encoding.Latin1.GetString(bytes); }
        text = text.TrimStart('﻿');
        var firstLine = text.Split('\n')[0];
        char sep = new[] { ',', ';', '\t' }.OrderByDescending(c => firstLine.Count(x => x == c)).First();
        var rows = new List<string[]>(); var row = new List<string>(); var cell = new StringBuilder(); bool q = false;
        for (int i = 0; i < text.Length; i++)
        {
            char ch = text[i];
            if (q)
            {
                if (ch == '"') { if (i + 1 < text.Length && text[i + 1] == '"') { cell.Append('"'); i++; } else q = false; }
                else cell.Append(ch);
            }
            else if (ch == '"') q = true;
            else if (ch == sep) { row.Add(cell.ToString()); cell.Clear(); }
            else if (ch == '\n') { row.Add(cell.ToString().TrimEnd('\r')); cell.Clear(); rows.Add(row.ToArray()); row.Clear(); }
            else cell.Append(ch);
        }
        if (cell.Length > 0 || row.Count > 0) { row.Add(cell.ToString().TrimEnd('\r')); rows.Add(row.ToArray()); }
        return ToSheet(Path.GetFileName(path), rows);
    }

    // XLSX: Office Open XML, a zip of XML parts
    static List<Sheet> ReadXlsx(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var zip = new ZipArchive(fs, ZipArchiveMode.Read);
        XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        XNamespace rel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        XNamespace pr = "http://schemas.openxmlformats.org/package/2006/relationships";
        XDocument Load(string name) { var e = zip.GetEntry(name); if (e == null) return null; using var s = e.Open(); return XDocument.Load(s); }

        var shared = new List<string>();
        var sst = Load("xl/sharedStrings.xml");
        if (sst != null)
            foreach (var si in sst.Root.Elements(ns + "si"))
                shared.Add(string.Concat(si.Descendants(ns + "t").Select(t => t.Value)));

        var wb = Load("xl/workbook.xml") ?? throw new UserError("That file is not a valid Excel workbook.");
        bool date1904 = (string)wb.Root.Element(ns + "workbookPr")?.Attribute("date1904") is "1" or "true";
        var dateStyles = DateStyles(Load("xl/styles.xml"), ns);
        var rels = Load("xl/_rels/workbook.xml.rels");
        var targets = rels?.Root.Elements(pr + "Relationship").ToDictionary(r => (string)r.Attribute("Id"), r => (string)r.Attribute("Target")) ?? new();
        var result = new List<Sheet>();
        foreach (var sh in wb.Root.Element(ns + "sheets")?.Elements(ns + "sheet") ?? Enumerable.Empty<XElement>())
        {
            var rid = (string)sh.Attribute(rel + "id");
            if (rid == null || !targets.TryGetValue(rid, out var target)) continue;
            var part = target.StartsWith("/") ? target.TrimStart('/') : "xl/" + target;
            var doc = Load(part);
            if (doc == null) continue;
            var rows = new List<string[]>();
            foreach (var r in doc.Root.Element(ns + "sheetData")?.Elements(ns + "row") ?? Enumerable.Empty<XElement>())
            {
                var cells = new Dictionary<int, string>();
                int next = 0;
                foreach (var c in r.Elements(ns + "c"))
                {
                    var refAttr = (string)c.Attribute("r");
                    int col = refAttr != null ? ColIndex(refAttr) : next;
                    next = col + 1;
                    var t = (string)c.Attribute("t");
                    string v = t == "inlineStr" ? string.Concat(c.Descendants(ns + "t").Select(x => x.Value)) : (string)c.Element(ns + "v") ?? "";
                    if (t == "s" && int.TryParse(v, out var si) && si < shared.Count) v = shared[si];
                    else if (t == "b") v = v == "1" ? "TRUE" : "FALSE";
                    else if (t == "d") v = DateTime.TryParse(v, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var iso) ? ShowDate(iso) : v;
                    else if ((t is null or "n") && v != "")
                        v = ShowNumber(v, int.TryParse((string)c.Attribute("s"), out var st) && dateStyles.TryGetValue(st, out var kind) ? kind : DateKind.None, date1904);
                    cells[col] = v;
                }
                var arr = new string[cells.Count == 0 ? 0 : cells.Keys.Max() + 1];
                for (int i = 0; i < arr.Length; i++) arr[i] = cells.TryGetValue(i, out var x) ? x : "";
                rows.Add(arr);
            }
            result.Add(ToSheet((string)sh.Attribute("name"), rows));
        }
        if (result.Count == 0) throw new UserError("No sheets with data were found in that workbook.");
        return result;
    }

    enum DateKind { None, Date, Time }

    /// <summary>The cell styles (index into cellXfs) whose number format shows a date or a time: Excel stores those as
    /// day numbers (45000 = 15 March 2023), so they are turned back into dates as Excel shows them.</summary>
    static Dictionary<int, DateKind> DateStyles(XDocument styles, XNamespace ns)
    {
        var result = new Dictionary<int, DateKind>();
        if (styles?.Root == null) return result;
        var custom = new Dictionary<int, string>();
        foreach (var f in styles.Root.Element(ns + "numFmts")?.Elements(ns + "numFmt") ?? Enumerable.Empty<XElement>())
            if (int.TryParse((string)f.Attribute("numFmtId"), out var fid)) custom.TryAdd(fid, (string)f.Attribute("formatCode") ?? "");
        int i = 0;
        foreach (var xf in styles.Root.Element(ns + "cellXfs")?.Elements(ns + "xf") ?? Enumerable.Empty<XElement>())
        {
            int id = int.TryParse((string)xf.Attribute("numFmtId"), out var n) ? n : 0;
            var kind = custom.TryGetValue(id, out var code) ? KindOf(code)
                : id is (>= 14 and <= 17) or 22 or (>= 27 and <= 36) or (>= 50 and <= 58) ? DateKind.Date   // built-in date formats
                : id is (>= 18 and <= 21) or 45 or 46 or 47 ? DateKind.Time
                : DateKind.None;
            if (kind != DateKind.None) result[i] = kind;
            i++;
        }
        return result;
    }

    static DateKind KindOf(string formatCode)
    {
        // drop quoted text, escaped characters, padding and [colour]/[$-locale] parts (not [h] [mm] [ss]), then look
        // for date or time letters
        var code = Regex.Replace(formatCode ?? "", @"""[^""]*""|\\.|_.|\*.|\[(?![hms]+\])[^\]]*\]", "", RegexOptions.IgnoreCase)
            .Split(';')[0].ToLowerInvariant();
        if (code.Contains("general")) return DateKind.None;
        bool time = code.Contains('h') || code.Contains('s');
        bool date = code.IndexOfAny(new[] { 'd', 'y' }) >= 0 || (code.Contains('m') && !time);
        return date ? DateKind.Date : time ? DateKind.Time : DateKind.None;
    }

    static string ShowDate(DateTime d) => d.TimeOfDay == TimeSpan.Zero ? d.ToShortDateString() : d.ToString("g");

    /// <summary>A number cell as Excel shows it: a date for date-formatted cells, otherwise without the float noise
    /// of the stored value (0.1 + 0.2 is stored as 0.30000000000000004).</summary>
    static string ShowNumber(string raw, DateKind kind, bool date1904)
    {
        if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var x)) return raw;
        if (kind != DateKind.None && x is >= 0 and < 2958466)
        {
            try
            {
                var d = DateTime.FromOADate(x + (date1904 ? 1462 : 0));
                d = new DateTime((d.Ticks + TimeSpan.TicksPerSecond / 2) / TimeSpan.TicksPerSecond * TimeSpan.TicksPerSecond);   // to the second
                if (kind == DateKind.Time && x < 1) return d.ToShortTimeString();
                return ShowDate(d);
            }
            catch (ArgumentException) { }
        }
        if (raw.IndexOfAny(new[] { '.', 'E', 'e' }) < 0) return raw;   // whole numbers stay exactly as stored (long IDs)
        return x.ToString("G15", CultureInfo.InvariantCulture);
    }

    static int ColIndex(string cellRef)
    {
        int n = 0;
        foreach (var ch in cellRef) { if (!char.IsLetter(ch)) break; n = n * 26 + (char.ToUpperInvariant(ch) - 'A' + 1); }
        return n - 1;
    }
}

/// <summary>
/// Data merge: a spreadsheet whose rows become cards. A text, QR or barcode item shows a column with {{Column name}}
/// (names ignore case, spaces and punctuation, so {{First name}} matches "FIRST_NAME"). A picture item shows the
/// picture file named in a column when its text is {{Column}} (a file name next to the spreadsheet, or a full path).
/// </summary>
public sealed class DataSource
{
    public string Path, SheetName;
    /// <summary>The column that gives each card its number (the card database's Serial Number), or null: then a
    /// card-number item shows the print dialog's counter.</summary>
    public string CardNumberColumn;
    public List<string> Headers;
    public List<string[]> Rows;
    readonly Dictionary<string, int> columns = new();
    readonly Dictionary<string, string> pictures = new(StringComparer.OrdinalIgnoreCase);

    public static DataSource Open(string path)
    {
        var sheet = TableReader.Read(path).FirstOrDefault(s => s.Rows.Count > 0) ?? throw new UserError("That file has no rows of data under its first (header) row.");
        var d = new DataSource { Path = path, SheetName = sheet.Name, Headers = sheet.Headers, Rows = sheet.Rows };
        for (int i = 0; i < d.Headers.Count; i++) d.columns.TryAdd(Key(d.Headers[i]), i);
        return d;
    }

    /// <summary>Rows that aren't read from a file (the card database). Pictures named in them are looked for next to
    /// <paramref name="path"/>.</summary>
    public static DataSource FromRows(string path, string sheetName, List<string> headers, List<string[]> rows)
    {
        var d = new DataSource { Path = path, SheetName = sheetName, Headers = headers, Rows = rows };
        for (int i = 0; i < d.Headers.Count; i++) d.columns.TryAdd(Key(d.Headers[i]), i);
        return d;
    }

    public static string Key(string name) => new(name.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());

    public bool HasColumn(string name) => columns.ContainsKey(Key(name));

    /// <summary>A row's value for a column (null when there is no such column).</summary>
    public string Value(int row, string column) =>
        columns.TryGetValue(Key(column), out int i) && row >= 0 && row < Rows.Count ? (i < Rows[row].Length ? Rows[row][i] : "") : null;

    static readonly Regex Token = new(@"^\s*\{\{\s*([^}]+?)\s*\}\}\s*$", RegexOptions.Compiled);

    /// <summary>The column a picture item takes its picture from: its text, when that is a single {{Column}}.</summary>
    public string PictureColumn(Element el)
    {
        if (el.Type != "image") return null;
        var m = Token.Match(el.Text ?? "");
        return m.Success && HasColumn(m.Groups[1].Value) ? m.Groups[1].Value : null;
    }

    /// <summary>The picture for an item on a row's card: the file named in its column, or null to keep the design's.
    /// <paramref name="problem"/> says why a named file couldn't be used.</summary>
    public string Picture(Element el, int row, out string problem)
    {
        problem = null;
        var column = PictureColumn(el);
        if (column == null) return null;
        var name = Value(row, column);
        if (string.IsNullOrWhiteSpace(name)) return null;
        var path = System.IO.Path.IsPathRooted(name) ? name : System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Path) ?? "", name);
        lock (pictures)
        {
            if (pictures.TryGetValue(path, out var known)) return known;
            if (!File.Exists(path)) { problem = $"picture not found: {name}"; return null; }
            try { return pictures[path] = Images.ImportFile(path); }   // one string per file, so it is drawn from one cache
            catch { problem = $"not a picture: {name}"; return null; }
        }
    }

    /// <summary>Whether a side shows anything from the spreadsheet (otherwise it prints the same on every card).</summary>
    public bool UsedOn(Project p, int side) =>
        p.Elements[side].Any(e => PictureColumn(e) != null || Numbering.Tokens(e.Text).Any(HasColumn));
}
