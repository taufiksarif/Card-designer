using CardStudio.Render;
using System.Globalization;
using System.IO.Compression;
using System.Security;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace CardStudio.Model.Excel;

/// <summary>
/// One comparable text for every value read from or written to a workbook, so the reader, the Excel writer and the
/// checks always agree on whether two cells hold the same thing.
/// </summary>
public static class Cells
{
    /// <summary>Dates as yyyy-MM-dd (with the time when it has one), numbers without trailing zeros, TRUE/FALSE, text
    /// trimmed with line breaks as \n.</summary>
    public static string Canon(object v) => v switch
    {
        null => "",
        DBNull => "",
        DateTime d => d.TimeOfDay == TimeSpan.Zero ? d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : d.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
        double x => Number(x),
        float x => Number(x),
        decimal x => Number((double)x),
        int x => x.ToString(CultureInfo.InvariantCulture),
        long x => x.ToString(CultureInfo.InvariantCulture),
        short x => x.ToString(CultureInfo.InvariantCulture),
        bool b => b ? "TRUE" : "FALSE",
        _ => Text(Convert.ToString(v, CultureInfo.InvariantCulture)),
    };

    static string Number(double x) => x.ToString("0.###############", CultureInfo.InvariantCulture);
    static string Text(string s) => (s ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Trim();

    static readonly Regex Spaces = new(@"\s+", RegexOptions.Compiled);

    /// <summary>A row's key as every part of the app compares it: invisible characters gone, every dash a "-", spaces
    /// collapsed, upper case. "jtr54", "JTR54 " and a pasted "JTR54" with a zero-width space are the same row.</summary>
    public static string KeyOf(object v)
    {
        var s = Canon(v);
        var b = new StringBuilder(s.Length);
        foreach (var ch in s)
        {
            if (ch is '​' or '‌' or '‍' or '⁠' or '﻿') continue;
            b.Append(ch is '‐' or '‑' or '‒' or '–' or '—' or '―' or '−' ? '-' : ch == ' ' ? ' ' : ch);
        }
        return Spaces.Replace(b.ToString(), " ").Trim().ToUpperInvariant();
    }

    /// <summary>A value as the screen shows it: dates as this computer writes a short date.</summary>
    public static string Display(object v) => v switch
    {
        DateTime d => d.TimeOfDay == TimeSpan.Zero ? d.ToShortDateString() : d.ToShortDateString() + " " + d.ToShortTimeString(),
        _ => Canon(v),
    };

    /// <summary>Headings match ignoring letter case and extra spaces.</summary>
    public static bool Same(string a, string b) => string.Equals(Heading(a), Heading(b), StringComparison.OrdinalIgnoreCase);

    public static string Heading(string s) => Spaces.Replace(s ?? "", " ").Trim();

    /// <summary>Whether an Excel number format shows a date: a built-in date format, or a custom code with d, y, h or s
    /// outside quotes and brackets.</summary>
    public static bool IsDateFormat(int id, string code)
    {
        if (id is >= 14 and <= 22 or >= 45 and <= 47 or >= 27 and <= 36 or >= 50 and <= 58) return true;
        return code != null && IsDateCode(code);
    }

    public static bool IsDateCode(string code)
    {
        if (string.IsNullOrEmpty(code) || code.Equals("General", StringComparison.OrdinalIgnoreCase) || code == "@") return false;
        var b = new StringBuilder();
        bool quote = false, bracket = false;
        for (int i = 0; i < code.Length; i++)
        {
            char c = code[i];
            if (quote) { if (c == '"') quote = false; continue; }
            if (bracket) { if (c == ']') bracket = false; continue; }
            if (c == '"') { quote = true; continue; }
            if (c == '[') { bracket = true; continue; }
            if (c is '\\' or '_' or '*') { i++; continue; }
            b.Append(char.ToLowerInvariant(c));
        }
        var s = b.ToString();
        return s.IndexOfAny(new[] { 'd', 'y', 'h', 's' }) >= 0;
    }

    /// <summary>Text Excel would store as the same number (no leading zero, no exponent, up to 15 digits).</summary>
    public static bool PlainNumber(string s) => Regex.IsMatch(s ?? "", @"^-?(0|[1-9]\d{0,14})(\.\d+)?$");
}

/// <summary>A column of a data sheet: its heading and where it is.</summary>
public sealed class XColumn
{
    public string Name = "";
    /// <summary>Excel's column number (A = 1).</summary>
    public int Index;
    /// <summary>Every filled cell is a formula: left to Excel, never written.</summary>
    public bool Formula;
    public bool IsDate;
    /// <summary>The values of the column's own drop-down list in Excel (Data Validation), in its order; null when it has none.</summary>
    public List<string> Choices;
}

/// <summary>A row of a data sheet: its values in the order of <see cref="XSheet.Columns"/>.</summary>
public sealed class XRow
{
    public int Number;
    public object[] Values;
    public string Key = "";
    internal XSheet Sheet;
    public object this[string heading] { get { int c = Sheet.Col(heading); return c < 0 ? null : Values[c]; } }
    public string Text(string heading) => Cells.Canon(this[heading]);
}

/// <summary>A sheet whose header row has the key heading; its rows end at the table's end, else the last used row.</summary>
public sealed class XSheet
{
    public string Name = "";
    public int HeaderRow;
    public string Table;
    public string KeyHeading = "";
    public List<XColumn> Columns = new();
    public List<XRow> Rows = new();
    /// <summary>Keys on two rows or more: never written to (which row would it be?).</summary>
    public List<string> Duplicates = new();

    public int Col(string heading) => Columns.FindIndex(c => Cells.Same(c.Name, heading));
    public int KeyCol => Col(KeyHeading);

    internal void Finish()
    {
        int k = KeyCol;
        foreach (var r in Rows) { r.Sheet = this; r.Key = k < 0 ? "" : Cells.KeyOf(r.Values[k]); }
        Duplicates = Rows.Where(r => r.Key != "").GroupBy(r => r.Key).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
    }
}

public sealed class XBook
{
    public string Path = "";
    public List<XSheet> Sheets = new();
    /// <summary>Read through Excel, which has the workbook open on this PC (its typing not yet saved included).</summary>
    public bool Live;
    public DateTime Stamp;
    public long Size;
    public DateTime ReadAt = DateTime.Now;

    /// <summary>A hash of every value, to see whether what Excel holds changed.</summary>
    public string Fingerprint()
    {
        using var h = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
        foreach (var s in Sheets)
        {
            foreach (var c in s.Columns) if (c.Choices != null) h.AppendData(Encoding.UTF8.GetBytes(string.Join("\u0002", c.Choices) + "\u0003"));
            foreach (var r in s.Rows)
            {
                h.AppendData(Encoding.UTF8.GetBytes(r.Number + "\u0001"));
                foreach (var v in r.Values) h.AppendData(Encoding.UTF8.GetBytes(Cells.Canon(v) + "\u0002"));
            }
        }
        return Convert.ToHexString(h.GetHashAndReset());
    }
}

/// <summary>A formula cell for test workbooks: the formula and the value Excel last worked out.</summary>
public sealed record XFormula(string Formula, object Cached);

/// <summary>
/// Reads an .xlsx itself (no Excel needed, works while the file is open in Excel or being synced), keeping each cell's
/// type: text, number, TRUE/FALSE, or a date when its number format shows a date.
/// </summary>
public static class Xlsx
{
    static readonly XNamespace M = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    static readonly XNamespace PR = "http://schemas.openxmlformats.org/package/2006/relationships";

    static readonly object cacheLock = new();
    static readonly Dictionary<string, XBook> cache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Forgets the cached read of a file (after a test rewrote it within the same second).</summary>
    public static void Forget(string path)
    {
        var full = System.IO.Path.GetFullPath(path) + "|";
        lock (cacheLock) foreach (var k in cache.Keys.Where(k => k.StartsWith(full, StringComparison.OrdinalIgnoreCase)).ToList()) cache.Remove(k);
    }

    /// <summary>The workbook's data sheets (those whose header row has <paramref name="keyHeading"/>). A file being saved
    /// is tried again five times; the same unchanged file is read once.</summary>
    public static XBook Read(string path, string keyHeading)
    {
        var ext = System.IO.Path.GetExtension(path).ToLowerInvariant();
        if (ext is not (".xlsx" or ".xlsm")) throw new UserError($"{System.IO.Path.GetFileName(path)} is not an Excel workbook (.xlsx).");
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                var fi = new FileInfo(path);
                if (!fi.Exists) throw new FileNotFoundException($"{System.IO.Path.GetFileName(path)} is not there any more.", path);
                var key = fi.FullName + "|" + keyHeading;
                lock (cacheLock)
                    if (cache.TryGetValue(key, out var hit) && hit.Stamp == fi.LastWriteTimeUtc && hit.Size == fi.Length) return hit;
                var book = ReadOnce(fi.FullName, keyHeading);
                book.Stamp = fi.LastWriteTimeUtc; book.Size = fi.Length;
                lock (cacheLock) cache[key] = book;
                return book;
            }
            catch (Exception ex) when (ex is IOException and not FileNotFoundException or InvalidDataException && attempt < 4) { Thread.Sleep(400); }
        }
    }

    static XBook ReadOnce(string path, string keyHeading)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var zip = new ZipArchive(fs, ZipArchiveMode.Read);
        XDocument Part(string name)
        {
            var e = zip.GetEntry(name.TrimStart('/'));
            if (e == null) return null;
            using var s = e.Open();
            return XDocument.Load(s);
        }
        static string Join(string dir, string target)
        {
            if (target.StartsWith('/')) return target.TrimStart('/');
            var parts = (dir + "/" + target).Split('/').ToList();
            for (int i = 0; i < parts.Count; i++)
                if (parts[i] == "..") { parts.RemoveAt(i); if (i > 0) parts.RemoveAt(--i); i--; }
                else if (parts[i] == "." || parts[i] == "") { parts.RemoveAt(i); i--; }
            return string.Join("/", parts);
        }

        var shared = new List<string>();
        if (Part("xl/sharedStrings.xml") is { } sst)
            foreach (var si in sst.Root.Elements(M + "si"))
                shared.Add(Unescape(string.Concat(si.Descendants(M + "t").Where(t => !t.Ancestors(M + "rPh").Any()).Select(t => t.Value))));

        var wb = Part("xl/workbook.xml") ?? throw new InvalidDataException("not a workbook");
        var pr = wb.Root.Element(M + "workbookPr");
        bool date1904 = pr != null && ((string)pr.Attribute("date1904") is "1" or "true");
        var rels = Part("xl/_rels/workbook.xml.rels")?.Root.Elements(PR + "Relationship").ToDictionary(e => (string)e.Attribute("Id"), e => (string)e.Attribute("Target")) ?? new();

        // styles: which cell styles show dates
        var dateStyle = new List<bool>();
        if (Part("xl/styles.xml") is { } st)
        {
            var custom = st.Root.Element(M + "numFmts")?.Elements(M + "numFmt").ToDictionary(e => (int)e.Attribute("numFmtId"), e => (string)e.Attribute("formatCode")) ?? new();
            foreach (var xf in st.Root.Element(M + "cellXfs")?.Elements(M + "xf") ?? Enumerable.Empty<XElement>())
            {
                int id = (int?)xf.Attribute("numFmtId") ?? 0;
                dateStyle.Add(Cells.IsDateFormat(id, custom.GetValueOrDefault(id)));
            }
        }

        var book = new XBook { Path = path };
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var n in wb.Root.Element(M + "definedNames")?.Elements(M + "definedName") ?? Enumerable.Empty<XElement>()) names[(string)n.Attribute("name") ?? ""] = n.Value;
        var lists = new ExcelLists(names);
        var validated = new List<(XSheet Sheet, XDocument Doc)>();
        foreach (var sh in wb.Root.Element(M + "sheets")?.Elements(M + "sheet") ?? Enumerable.Empty<XElement>())
        {
            var rid = (string)sh.Attribute(R + "id");
            if (rid == null || !rels.TryGetValue(rid, out var target)) continue;
            var partName = Join("xl", target);
            var doc = Part(partName);
            if (doc == null) continue;

            // every cell: row → column → (value, formula)
            var grid = new SortedDictionary<int, SortedDictionary<int, (object V, bool F)>>();
            foreach (var row in doc.Root.Element(M + "sheetData")?.Elements(M + "row") ?? Enumerable.Empty<XElement>())
            {
                int rn = (int?)row.Attribute("r") ?? (grid.Count == 0 ? 1 : grid.Keys.Last() + 1);
                var cells = new SortedDictionary<int, (object, bool)>();
                int lastCol = 0;
                foreach (var c in row.Elements(M + "c"))
                {
                    var rf = (string)c.Attribute("r");
                    int col = rf != null ? ColumnOf(rf) : lastCol + 1;
                    lastCol = col;
                    var v = Value(c, shared, dateStyle, date1904);
                    bool f = c.Element(M + "f") != null;
                    if (v != null || f) cells[col] = (v, f);
                }
                if (cells.Count > 0) grid[rn] = cells;
            }

            // tables of this sheet
            var tables = new List<(string Name, int R1, int C1, int R2, int C2, int Totals)>();
            var sheetDir = partName[..partName.LastIndexOf('/')];
            var relsName = sheetDir + "/_rels/" + partName[(partName.LastIndexOf('/') + 1)..] + ".rels";
            if (Part(relsName) is { } srels)
                foreach (var rel in srels.Root.Elements(PR + "Relationship").Where(e => ((string)e.Attribute("Type") ?? "").EndsWith("/table")))
                    if (Part(Join(sheetDir, (string)rel.Attribute("Target"))) is { } t && Range((string)t.Root.Attribute("ref")) is { } rg)
                        tables.Add(((string)t.Root.Attribute("displayName") ?? (string)t.Root.Attribute("name"), rg.R1, rg.C1, rg.R2, rg.C2, (int?)t.Root.Attribute("totalsRowCount") ?? 0));

            lists.Add((string)sh.Attribute("name") ?? "", (r, c) => grid.TryGetValue(r, out var cs) && cs.TryGetValue(c, out var v) ? v.V : null,
                grid.Count == 0 ? 0 : grid.Keys.Last(), tables.Select(t => (t.Name, t.R1, t.C1, t.R2 - t.Totals, t.C2)).ToList());

            var sheet = new XSheet { Name = (string)sh.Attribute("name") ?? "", KeyHeading = keyHeading };
            string HeadingAt(int r, int c) => grid.TryGetValue(r, out var cs) && cs.TryGetValue(c, out var v) ? Cells.Heading(Cells.Canon(v.V)) : "";
            bool HasKey(int r, int c1, int c2) => Enumerable.Range(c1, c2 - c1 + 1).Any(c => Cells.Same(HeadingAt(r, c), keyHeading));

            int headerRow, firstCol, lastCol2, lastRow;
            var table = tables.FirstOrDefault(t => HasKey(t.R1, t.C1, t.C2));
            if (table.Name != null)
            {
                sheet.Table = table.Name;
                headerRow = table.R1; firstCol = table.C1; lastCol2 = table.C2; lastRow = table.R2 - table.Totals;
            }
            else
            {
                var filled = grid.Where(kv => kv.Value.Values.Any(x => Cells.Canon(x.V) != "")).Select(kv => kv.Key).ToList();
                if (filled.Count == 0) continue;
                var firstRows = filled.Take(20).ToList();
                int maxCol = grid.Values.SelectMany(r => r.Keys).DefaultIfEmpty(1).Max();
                headerRow = firstRows.FirstOrDefault(r => HasKey(r, 1, maxCol), firstRows[0]);
                firstCol = 1; lastCol2 = maxCol;
                lastRow = filled.Last();
            }
            if (!HasKey(headerRow, firstCol, lastCol2)) continue;   // not a data sheet: no key heading
            sheet.HeaderRow = headerRow;
            for (int c = firstCol; c <= lastCol2; c++)
            {
                var h = HeadingAt(headerRow, c);
                if (h != "") sheet.Columns.Add(new XColumn { Name = h, Index = c });
            }
            if (sheet.Columns.Count < 2) continue;

            var formulaSeen = new int[sheet.Columns.Count]; var filledSeen = new int[sheet.Columns.Count]; var dateSeen = new int[sheet.Columns.Count];
            for (int r = headerRow + 1; r <= lastRow; r++)
            {
                if (!grid.TryGetValue(r, out var cs)) continue;
                var values = new object[sheet.Columns.Count];
                bool any = false;
                for (int i = 0; i < sheet.Columns.Count; i++)
                    if (cs.TryGetValue(sheet.Columns[i].Index, out var cell))
                    {
                        values[i] = cell.V;
                        if (Cells.Canon(cell.V) != "") { any = true; filledSeen[i]++; if (cell.V is DateTime) dateSeen[i]++; }
                        if (cell.F) formulaSeen[i]++;
                    }
                if (any) sheet.Rows.Add(new XRow { Number = r, Values = values });
            }
            for (int i = 0; i < sheet.Columns.Count; i++)
            {
                sheet.Columns[i].Formula = formulaSeen[i] > 0 && formulaSeen[i] >= filledSeen[i];
                sheet.Columns[i].IsDate = filledSeen[i] > 0 ? dateSeen[i] == filledSeen[i] : Regex.IsMatch(sheet.Columns[i].Name, @"\bdate\b", RegexOptions.IgnoreCase);
            }
            sheet.Finish();
            book.Sheets.Add(sheet);
            validated.Add((sheet, doc));
        }
        // last, as a list may be on a sheet further on
        foreach (var (sheet, doc) in validated) lists.Fill(sheet, doc);
        return book;
    }

    static object Value(XElement c, List<string> shared, List<bool> dateStyle, bool date1904)
    {
        var t = (string)c.Attribute("t");
        var v = c.Element(M + "v")?.Value;
        switch (t)
        {
            case "s": return v != null && int.TryParse(v, out var i) && i >= 0 && i < shared.Count ? shared[i] : null;
            case "str": return v == null ? null : Unescape(v);
            case "inlineStr": return Unescape(string.Concat(c.Element(M + "is")?.Descendants(M + "t").Where(x => !x.Ancestors(M + "rPh").Any()).Select(x => x.Value) ?? Enumerable.Empty<string>()));
            case "e": return v;
            case "b": return v == "1" || v == "true";
            case "d": return v != null && DateTime.TryParse(v, CultureInfo.InvariantCulture, DateTimeStyles.None, out var iso) ? iso : v;
        }
        if (v == null || !double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var d)) return v;
        int s = (int?)c.Attribute("s") ?? 0;
        if (s >= 0 && s < dateStyle.Count && dateStyle[s] && d > 0 && d < 2958466) return FromSerial(d, date1904);
        return d;
    }

    public static DateTime FromSerial(double d, bool date1904)
    {
        var dt = DateTime.FromOADate(d + (date1904 ? 1462 : 0));
        return new DateTime((long)Math.Round(dt.Ticks / (double)TimeSpan.TicksPerSecond) * TimeSpan.TicksPerSecond);
    }

    static readonly Regex Escaped = new("_x([0-9A-Fa-f]{4})_", RegexOptions.Compiled);
    static string Unescape(string s) => s == null ? null : Escaped.Replace(s, m => ((char)Convert.ToInt32(m.Groups[1].Value, 16)).ToString());

    /// <summary>A cell reference's column: B12 → 2.</summary>
    public static int ColumnOf(string reference)
    {
        int c = 0;
        foreach (var ch in reference) { if (!char.IsLetter(ch)) break; c = c * 26 + (char.ToUpperInvariant(ch) - 'A' + 1); }
        return c;
    }

    public static string ColumnName(int col)
    {
        var s = "";
        while (col > 0) { int m = (col - 1) % 26; s = (char)('A' + m) + s; col = (col - 1) / 26; }
        return s;
    }

    static (int R1, int C1, int R2, int C2)? Range(string reference)
    {
        if (string.IsNullOrEmpty(reference)) return null;
        var p = reference.Replace("$", "").Split(':');
        static (int R, int C) One(string x) => (int.Parse(new string(x.SkipWhile(char.IsLetter).ToArray()), CultureInfo.InvariantCulture), ColumnOf(x));
        var a = One(p[0]); var b = p.Length > 1 ? One(p[1]) : a;
        return (a.R, a.C, b.R, b.C);
    }

    // ── Writing small workbooks (tests, and a fake writer that behaves like Excel saving the file) ──

    public sealed record WSheet(string Name, IList<string> Headers, IList<object[]> Rows, string Table = null, int HeaderRow = 1, string Title = null, IList<(string Cells, string Formula)> Lists = null);

    /// <summary>Writes a plain workbook: each sheet's headings in <see cref="WSheet.HeaderRow"/> (an optional title
    /// above), its rows under them, optionally as an Excel table. Dates get a date format.</summary>
    public static void Write(string path, IList<WSheet> sheets, bool date1904 = false, Dictionary<string, string> names = null)
    {
        static string X(string s) => SecurityElement.Escape(s);
        static string Inline(string text) => $"<is><t xml:space=\"preserve\">{X(text.Replace("\n", "\r\n"))}</t></is>";
        string CellXml(string reference, object v)
        {
            switch (v)
            {
                case null: return "";
                case XFormula f: return $"<c r=\"{reference}\"{(f.Cached is string ? " t=\"str\"" : "")}><f>{X(f.Formula)}</f>{(f.Cached == null ? "" : $"<v>{X(Cells.Canon(f.Cached))}</v>")}</c>";
                case string s: return s == "" ? "" : $"<c r=\"{reference}\" t=\"inlineStr\">{Inline(s)}</c>";
                case bool b: return $"<c r=\"{reference}\" t=\"b\"><v>{(b ? 1 : 0)}</v></c>";
                case DateTime d: return $"<c r=\"{reference}\" s=\"{(d.TimeOfDay == TimeSpan.Zero ? 1 : 2)}\"><v>{(d.ToOADate() - (date1904 ? 1462 : 0)).ToString(CultureInfo.InvariantCulture)}</v></c>";
                default: return $"<c r=\"{reference}\"><v>{Convert.ToDouble(v, CultureInfo.InvariantCulture).ToString("R", CultureInfo.InvariantCulture)}</v></c>";
            }
        }
        const string head = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\r\n";
        var parts = new Dictionary<string, string>();
        var types = new StringBuilder(head + "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/>"
            + "<Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/><Override PartName=\"/xl/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml\"/>");
        var wbSheets = new StringBuilder(); var wbRels = new StringBuilder();
        int tableNo = 0;
        for (int s = 0; s < sheets.Count; s++)
        {
            var sh = sheets[s];
            var x = new StringBuilder(head + "<worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"><sheetData>");
            if (sh.Title != null && sh.HeaderRow > 1) x.Append($"<row r=\"1\">{CellXml("A1", sh.Title)}</row>");
            x.Append($"<row r=\"{sh.HeaderRow}\">");
            for (int c = 0; c < sh.Headers.Count; c++) x.Append(CellXml(ColumnName(c + 1) + sh.HeaderRow, sh.Headers[c]));
            x.Append("</row>");
            for (int r = 0; r < sh.Rows.Count; r++)
            {
                int rn = sh.HeaderRow + 1 + r;
                x.Append($"<row r=\"{rn}\">");
                for (int c = 0; c < sh.Rows[r].Length; c++) x.Append(CellXml(ColumnName(c + 1) + rn, sh.Rows[r][c]));
                x.Append("</row>");
            }
            x.Append("</sheetData>");
            var lists = sh.Lists == null ? "" : $"<dataValidations count=\"{sh.Lists.Count}\">" + string.Concat(sh.Lists.Select(l => $"<dataValidation type=\"list\" allowBlank=\"1\" sqref=\"{l.Cells}\"><formula1>{X(l.Formula)}</formula1></dataValidation>")) + "</dataValidations>";
            int lastRow = sh.HeaderRow + Math.Max(1, sh.Rows.Count);
            var refText = $"A{sh.HeaderRow}:{ColumnName(sh.Headers.Count)}{lastRow}";
            if (sh.Table != null)
            {
                tableNo++;
                x.Append(lists + "<tableParts count=\"1\"><tablePart r:id=\"rId1\"/></tableParts>");
                parts[$"xl/worksheets/_rels/sheet{s + 1}.xml.rels"] = head + $"<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/table\" Target=\"../tables/table{tableNo}.xml\"/></Relationships>";
                var cols = string.Concat(sh.Headers.Select((h, i) => $"<tableColumn id=\"{i + 1}\" name=\"{X(h)}\"/>"));
                parts[$"xl/tables/table{tableNo}.xml"] = head + $"<table xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" id=\"{tableNo}\" name=\"{X(sh.Table)}\" displayName=\"{X(sh.Table)}\" ref=\"{refText}\" totalsRowShown=\"0\"><autoFilter ref=\"{refText}\"/><tableColumns count=\"{sh.Headers.Count}\">{cols}</tableColumns><tableStyleInfo name=\"TableStyleMedium2\" showFirstColumn=\"0\" showLastColumn=\"0\" showRowStripes=\"1\" showColumnStripes=\"0\"/></table>";
                types.Append($"<Override PartName=\"/xl/tables/table{tableNo}.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.table+xml\"/>");
            }
            else x.Append($"<autoFilter ref=\"{refText}\"/>" + lists);
            x.Append("</worksheet>");
            parts[$"xl/worksheets/sheet{s + 1}.xml"] = x.ToString();
            types.Append($"<Override PartName=\"/xl/worksheets/sheet{s + 1}.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>");
            wbSheets.Append($"<sheet name=\"{X(sh.Name)}\" sheetId=\"{s + 1}\" r:id=\"rId{s + 1}\"/>");
            wbRels.Append($"<Relationship Id=\"rId{s + 1}\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet{s + 1}.xml\"/>");
        }
        wbRels.Append($"<Relationship Id=\"rId{sheets.Count + 1}\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles\" Target=\"styles.xml\"/>");
        types.Append("</Types>");
        parts["[Content_Types].xml"] = types.ToString();
        parts["_rels/.rels"] = head + "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"xl/workbook.xml\"/></Relationships>";
        parts["xl/workbook.xml"] = head + "<workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\">"
            + (date1904 ? "<workbookPr date1904=\"1\"/>" : "<workbookPr/>") + $"<sheets>{wbSheets}</sheets>{(names == null ? "" : "<definedNames>" + string.Concat(names.Select(n => $"<definedName name=\"{X(n.Key)}\">{X(n.Value)}</definedName>")) + "</definedNames>")}</workbook>";
        parts["xl/_rels/workbook.xml.rels"] = head + $"<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">{wbRels}</Relationships>";
        parts["xl/styles.xml"] = head + "<styleSheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><numFmts count=\"1\"><numFmt numFmtId=\"164\" formatCode=\"dd mmm yyyy hh:mm\"/></numFmts>"
            + "<fonts count=\"1\"><font><sz val=\"11\"/><name val=\"Calibri\"/></font></fonts><fills count=\"2\"><fill><patternFill patternType=\"none\"/></fill><fill><patternFill patternType=\"gray125\"/></fill></fills>"
            + "<borders count=\"1\"><border><left/><right/><top/><bottom/><diagonal/></border></borders><cellStyleXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\"/></cellStyleXfs>"
            + "<cellXfs count=\"3\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\"/><xf numFmtId=\"14\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyNumberFormat=\"1\"/><xf numFmtId=\"164\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyNumberFormat=\"1\"/></cellXfs>"
            + "<cellStyles count=\"1\"><cellStyle name=\"Normal\" xfId=\"0\" builtinId=\"0\"/></cellStyles></styleSheet>";

        var tmp = path + ".tmp";
        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write))
        using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
            foreach (var (name, text) in parts)
            {
                var entry = zip.CreateEntry(name, CompressionLevel.Fastest);
                using var w = new StreamWriter(entry.Open(), new UTF8Encoding(false));
                w.Write(text);
            }
        File.Move(tmp, path, true);
    }
}
