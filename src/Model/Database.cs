using System.Globalization;
using System.IO.Compression;
using System.Security;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using CardStudio.Render;

namespace CardStudio.Model;

/// <summary>
/// The card database: one row per card issued, in the layout of the user's Excel sheet (No, Serial Number, Name,
/// Employee ID, Dept, Type, Status, date). "No" is the row's position and the serial follows from the first serial
/// and the position, so both are always in an unbroken sequence: rows are never taken out of the middle (a card no
/// longer used is marked "Void"), only the last rows can be deleted. Kept in "Card Studio Data\Database", saved
/// after each change; importing a sheet keeps a backup of the rows it replaces.
/// </summary>
public sealed class CardDatabase
{
    public static readonly string[] Headers = { "No", "Serial Number", "Name", "Employee ID", "Dept", "Type", "Status", "date" };
    public const string SheetName = "Database";
    public const string DefaultFirstSerial = "JTA01";

    public sealed class Row
    {
        public string Name = "", EmployeeId = "", Dept = "", Type = "", Status = "";
        /// <summary>A date as yyyy-MM-dd, or text that isn't a date as it was typed.</summary>
        public string Date = "";
        public Row Copy() => (Row)MemberwiseClone();
    }

    public string FirstSerial = DefaultFirstSerial;
    public readonly List<Row> Rows = new();

    public static string Dir => Path.Combine(Storage.DataDir, "Database");
    public static string FilePath => Path.Combine(Dir, "database.json");
    static string BackupDir => Path.Combine(Dir, "Backups");
    public const int MaxBackups = 20;

    public string SerialAt(int index) => Serials.At(FirstSerial, index);

    // ── Cells: the grid, the filters, the spreadsheet and data merge all read a row through these ──

    /// <summary>A cell as shown (dates as the computer shows a short date).</summary>
    public string Cell(int index, int column)
    {
        var r = Rows[index];
        return column switch
        {
            0 => (index + 1).ToString(CultureInfo.CurrentCulture),
            1 => SerialAt(index),
            2 => r.Name, 3 => r.EmployeeId, 4 => r.Dept, 5 => r.Type, 6 => r.Status,
            7 => ShowDate(r.Date),
            _ => "",
        };
    }

    /// <summary>Changes a cell (No and Serial Number follow from the position and can't be changed).</summary>
    public void SetCell(int index, int column, string value)
    {
        var r = Rows[index];
        value = (value ?? "").Trim();
        switch (column)
        {
            case 2: r.Name = value; break;
            case 3: r.EmployeeId = value; break;
            case 4: r.Dept = value; break;
            case 5: r.Type = value; break;
            case 6: r.Status = value; break;
            case 7: r.Date = ParseDate(value); break;
        }
    }

    public static bool Editable(int column) => column >= 2;

    public static string ShowDate(string stored) =>
        DateTime.TryParseExact(stored, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d.ToShortDateString() : stored ?? "";

    /// <summary>A typed or imported date to yyyy-MM-dd (as the computer writes dates, or ISO); other text is kept.</summary>
    public static string ParseDate(string text)
    {
        text = (text ?? "").Trim();
        if (text == "") return "";
        if (DateTime.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var iso)) return iso.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (DateTime.TryParse(text, CultureInfo.CurrentCulture, DateTimeStyles.AllowWhiteSpaces, out var d)) return d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        return text;
    }

    public static DateTime? DateOf(string stored) =>
        DateTime.TryParseExact(stored, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;

    /// <summary>The values used in a column (Dept, Type, Status), the most used spelling of each, A–Z.</summary>
    public List<string> Choices(int column)
    {
        var seen = new Dictionary<string, Dictionary<string, int>>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < Rows.Count; i++)
        {
            var v = Cell(i, column);
            if (v == "") continue;
            if (!seen.TryGetValue(v, out var spellings)) seen[v] = spellings = new(StringComparer.Ordinal);
            spellings[v] = spellings.GetValueOrDefault(v) + 1;
        }
        return seen.Values.Select(s => s.OrderByDescending(x => x.Value).ThenBy(x => x.Key, StringComparer.Ordinal).First().Key)
            .OrderBy(x => x, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>A status as it is already spelled in the database (e.g. "issued"), or as given.</summary>
    public string Spelling(int column, string value) =>
        Choices(column).FirstOrDefault(c => string.Equals(c, value, StringComparison.OrdinalIgnoreCase)) ?? value;

    // ── Filtering ──

    public sealed class Filter
    {
        public string Search = "", Name = "", EmployeeId = "", Serial = "";
        /// <summary>Dept, Type and Status: the value chosen (any letter case), or null for all.</summary>
        public string Dept, Type, Status;
        public DateTime? From, To;
        public bool IsEmpty => Search.Trim() == "" && Name.Trim() == "" && EmployeeId.Trim() == "" && Serial.Trim() == "" && Dept == null && Type == null && Status == null && From == null && To == null;
    }

    static bool Has(string value, string part) => part.Trim() == "" || value.Contains(part.Trim(), StringComparison.CurrentCultureIgnoreCase);
    static bool Same(string value, string chosen) => chosen == null || string.Equals(value, chosen, StringComparison.CurrentCultureIgnoreCase);

    public bool Matches(int index, Filter f)
    {
        var r = Rows[index];
        if (!Has(r.Name, f.Name) || !Has(r.EmployeeId, f.EmployeeId) || !Has(SerialAt(index), f.Serial)) return false;
        if (!Same(r.Dept, f.Dept) || !Same(r.Type, f.Type) || !Same(r.Status, f.Status)) return false;
        if (f.From != null || f.To != null)
        {
            var d = DateOf(r.Date);
            if (d == null || (f.From != null && d < f.From.Value.Date) || (f.To != null && d > f.To.Value.Date)) return false;
        }
        if (f.Search.Trim() != "" && !Enumerable.Range(0, Headers.Length).Any(c => Has(Cell(index, c), f.Search))) return false;
        return true;
    }

    /// <summary>The positions of the rows a filter shows, in order.</summary>
    public List<int> Shown(Filter f) => Enumerable.Range(0, Rows.Count).Where(i => f == null || f.IsEmpty || Matches(i, f)).ToList();

    // ── Adding and deleting ──

    /// <summary>Adds rows at the end (their serials continue the sequence); returns the position of the first.</summary>
    public int Add(int count, Row template)
    {
        int first = Rows.Count;
        for (int i = 0; i < count; i++) Rows.Add(template?.Copy() ?? new Row());
        return first;
    }

    /// <summary>Whether the rows at these positions are the last rows (the only ones that can be deleted).</summary>
    public bool AreLast(IEnumerable<int> positions)
    {
        var set = positions.Distinct().OrderBy(i => i).ToList();
        return set.Count > 0 && set[^1] == Rows.Count - 1 && set[^1] - set[0] == set.Count - 1;
    }

    public void DeleteLast(int count)
    {
        count = Math.Clamp(count, 0, Rows.Count);
        Rows.RemoveRange(Rows.Count - count, count);
    }

    // ── Saving ──

    public string ToJson()
    {
        var rows = new JsonArray();
        foreach (var r in Rows)
            rows.Add(new JsonObject { ["name"] = r.Name, ["employeeId"] = r.EmployeeId, ["dept"] = r.Dept, ["type"] = r.Type, ["status"] = r.Status, ["date"] = r.Date });
        return new JsonObject { ["firstSerial"] = FirstSerial, ["rows"] = rows }.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }

    public static CardDatabase FromJson(string json)
    {
        var db = new CardDatabase();
        if (JsonNode.Parse(json) is not JsonObject o) return db;
        static string S(JsonNode n) => n is JsonValue v && v.TryGetValue(out string s) ? s : "";
        if (S(o["firstSerial"]) is { Length: > 0 } fs && Serials.Valid(fs)) db.FirstSerial = fs;
        if (o["rows"] is JsonArray rows)
            foreach (var n in rows.OfType<JsonObject>())
                db.Rows.Add(new Row { Name = S(n["name"]), EmployeeId = S(n["employeeId"]), Dept = S(n["dept"]), Type = S(n["type"]), Status = S(n["status"]), Date = S(n["date"]) });
        return db;
    }

    /// <summary>The saved database, or an empty one.</summary>
    public static CardDatabase Load()
    {
        try { return File.Exists(FilePath) ? FromJson(File.ReadAllText(FilePath)) : new CardDatabase(); }
        catch (Exception ex) { throw new UserError("The card database can't be read: " + ex.Message); }
    }

    public void Save()
    {
        Directory.CreateDirectory(Dir);
        Storage.WriteAtomic(FilePath, ToJson());
    }

    /// <summary>Copies the saved database into Database\Backups (before an import or a delete replaces rows); the
    /// newest <see cref="MaxBackups"/> are kept. Returns the backup's path, or null when there was nothing to keep.</summary>
    public static string Backup(string why)
    {
        if (!File.Exists(FilePath)) return null;
        Directory.CreateDirectory(BackupDir);
        var path = Path.Combine(BackupDir, $"database-{DateTime.Now:yyyyMMdd-HHmmss-fff}-{why}.json");
        File.Copy(FilePath, path, true);
        foreach (var old in Directory.EnumerateFiles(BackupDir, "database-*.json").OrderByDescending(f => Path.GetFileName(f), StringComparer.Ordinal).Skip(MaxBackups))
            try { File.Delete(old); } catch { }
        return path;
    }

    // ── Data merge: the rows to print, as a spreadsheet the print dialog reads ──

    public const string DataName = "Card database";

    /// <summary>The rows to print, as the print dialog's spreadsheet. Each card's number is its Serial Number, so a
    /// card-number item (the Jumper Tag's "Serial number") prints the row's serial, not the print dialog's counter.</summary>
    public DataSource ToDataSource(IReadOnlyList<int> positions)
    {
        var d = DataSource.FromRows(Path.Combine(Dir, DataName), SheetName, Headers.ToList(),
            positions.Select(i => Enumerable.Range(0, Headers.Length).Select(c => Cell(i, c)).ToArray()).ToList());
        d.CardNumberColumn = Headers[1];
        return d;
    }

    /// <summary>Marks printed rows issued, dated today.</summary>
    public void MarkIssued(IEnumerable<int> positions, DateTime day)
    {
        var issued = Spelling(6, "issued");
        var date = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        foreach (var i in positions) if (i >= 0 && i < Rows.Count) { Rows[i].Status = issued; Rows[i].Date = date; }
    }

    // ── Import ──

    /// <summary>A sheet read for import, checked: the rows and how their serials run.</summary>
    public sealed class Import
    {
        public List<Row> Rows = new();
        /// <summary>The serial of each row as it was in the sheet ("" when blank).</summary>
        public List<string> SheetSerials = new();
        public string FirstSerial;
        /// <summary>Breaks in the serial sequence, e.g. "JTA05 → JTQ62".</summary>
        public List<string> Gaps = new();
        /// <summary>Whether the rows can keep their serials by filling the gaps with empty rows (serials only go up).</summary>
        public bool CanKeepSerials;
        /// <summary>Empty rows needed to keep the serials.</summary>
        public int Filler;
        /// <summary>Values whose letter case was made the same, e.g. "service → Service".</summary>
        public List<string> Normalised = new();
        public string SheetName;
    }

    /// <summary>Reads a workbook for import: the first sheet must have exactly the eight headers, in order.</summary>
    public static Import ReadImport(string path)
    {
        var sheets = TableReader.Read(path);
        var sheet = sheets.FirstOrDefault(s => string.Equals(s.Name, SheetName, StringComparison.OrdinalIgnoreCase)) ?? sheets[0];
        for (int c = 0; c < Headers.Length; c++)
        {
            var found = c < sheet.Headers.Count ? sheet.Headers[c] : "(nothing)";
            if (!string.Equals(found.Trim(), Headers[c], StringComparison.Ordinal))
                throw new UserError($"Column {(char)('A' + c)} of the sheet “{sheet.Name}” must be headed “{Headers[c]}”, but it is “{found}”.\n\nThe headers must be exactly: {string.Join(", ", Headers)}.");
        }
        if (sheet.Headers.Count > Headers.Length && sheet.Rows.Any(r => r.Skip(Headers.Length).Any(v => v != "")))
            throw new UserError($"The sheet “{sheet.Name}” has data after column H ({sheet.Headers[Headers.Length]}). Only the eight columns {string.Join(", ", Headers)} can be imported.");

        var im = new Import { SheetName = sheet.Name };
        foreach (var r in sheet.Rows)
        {
            string V(int c) => c < r.Length ? (r[c] ?? "").Trim() : "";
            im.Rows.Add(new Row { Name = V(2), EmployeeId = V(3), Dept = V(4), Type = V(5), Status = V(6), Date = ParseDate(V(7)) });
            im.SheetSerials.Add(V(1).ToUpperInvariant());
        }
        if (im.Rows.Count == 0) throw new UserError($"The sheet “{sheet.Name}” has no rows under its header row.");

        // the same value spelled with other letter case becomes its most used spelling (on a tie, the first seen)
        foreach (var (get, set) in new (Func<Row, string>, Action<Row, string>)[] { (r => r.Dept, (r, v) => r.Dept = v), (r => r.Type, (r, v) => r.Type = v), (r => r.Status, (r, v) => r.Status = v) })
        {
            var best = im.Rows.Select(get).Where(v => v != "").GroupBy(v => v, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.GroupBy(v => v, StringComparer.Ordinal).OrderByDescending(x => x.Count()).First().Key, StringComparer.OrdinalIgnoreCase);
            foreach (var r in im.Rows)
            {
                var v = get(r);
                if (v == "" || best[v] == v) continue;
                var note = $"{v} → {best[v]}";
                if (!im.Normalised.Contains(note)) im.Normalised.Add(note);
                set(r, best[v]);
            }
        }

        // how the serials run: the first one starts the sequence; a jump is a gap
        int firstWith = im.SheetSerials.FindIndex(s => s != "");
        if (firstWith < 0 || !Serials.Valid(im.SheetSerials[firstWith])) { im.FirstSerial = DefaultFirstSerial; im.CanKeepSerials = false; return im; }
        var start = Serials.Index(im.SheetSerials[firstWith]) - firstWith;
        if (start < 0) { im.FirstSerial = im.SheetSerials[firstWith]; im.CanKeepSerials = false; return im; }
        var prefix = Serials.Prefix(im.SheetSerials[firstWith]);
        im.FirstSerial = Serials.FromIndex(prefix, Serials.Digits(im.SheetSerials[firstWith]), start);
        im.CanKeepSerials = true;
        long expected = start;
        string previous = null;
        for (int i = 0; i < im.Rows.Count; i++)
        {
            var s = im.SheetSerials[i];
            if (s != "")
            {
                if (!Serials.Valid(s) || Serials.Prefix(s) != prefix) { im.CanKeepSerials = false; im.Gaps.Add($"{previous ?? "start"} → {s}"); }
                else
                {
                    long at = Serials.Index(s);
                    if (at != expected)
                    {
                        im.Gaps.Add($"{previous ?? "start"} → {s}");
                        if (at < expected) im.CanKeepSerials = false; else im.Filler += (int)Math.Min(int.MaxValue, at - expected);
                        expected = at;
                    }
                }
                previous = s;
            }
            else previous = Serials.FromIndex(prefix, Serials.Digits(im.SheetSerials[firstWith]), expected);
            expected++;
        }
        if (im.Filler > 50000) im.CanKeepSerials = false;
        return im;
    }

    /// <summary>Puts imported rows in place of all rows. With <paramref name="keepSerials"/> each row keeps its serial
    /// (empty rows fill the gaps); otherwise the rows are numbered in order from the first serial.</summary>
    public void Replace(Import im, bool keepSerials)
    {
        Rows.Clear();
        FirstSerial = im.FirstSerial;
        if (!keepSerials || !im.CanKeepSerials) { Rows.AddRange(im.Rows); return; }
        long start = Serials.Index(FirstSerial);
        for (int i = 0; i < im.Rows.Count; i++)
        {
            var s = im.SheetSerials[i];
            if (s != "") { long at = Serials.Index(s) - start; while (Rows.Count < at) Rows.Add(new Row()); }
            Rows.Add(im.Rows[i]);
        }
    }

    // ── Export: the sheet laid out as the user's own workbook ──

    static readonly double[] ColumnWidths = { 9.140625, 19.140625, 33, 17.42578125, 15.42578125, 31.42578125, 34.85546875, 12.5703125 };
    const string SheetFont = "TKE Type";

    /// <summary>Writes the rows at these positions (all, or the ones a filter shows) to an .xlsx file laid out as the
    /// original sheet: sheet "Database", the eight headers, column widths, a frozen header row with filter buttons,
    /// everything centred and the date as a short date.</summary>
    public void Export(string path, IReadOnlyList<int> positions)
    {
        var shared = new List<string>(); var sharedIndex = new Dictionary<string, int>(StringComparer.Ordinal);
        int S(string s) { if (!sharedIndex.TryGetValue(s, out var i)) { i = shared.Count; shared.Add(s); sharedIndex[s] = i; } return i; }
        static string Col(int c) => ((char)('A' + c)).ToString();
        static string X(string s) => SecurityElement.Escape(s);

        var sheet = new StringBuilder();
        int lastRow = positions.Count + 1;
        sheet.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\r\n");
        sheet.Append("<worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\">");
        sheet.Append($"<dimension ref=\"A1:H{lastRow}\"/>");
        sheet.Append("<sheetViews><sheetView tabSelected=\"1\" workbookViewId=\"0\"><pane ySplit=\"1\" topLeftCell=\"A2\" activePane=\"bottomLeft\" state=\"frozen\"/><selection pane=\"bottomLeft\" activeCell=\"A2\" sqref=\"A2\"/></sheetView></sheetViews>");
        sheet.Append("<sheetFormatPr defaultColWidth=\"9.140625\" defaultRowHeight=\"14.25\"/><cols>");
        for (int c = 0; c < ColumnWidths.Length; c++)
            sheet.Append($"<col min=\"{c + 1}\" max=\"{c + 1}\" width=\"{ColumnWidths[c].ToString(CultureInfo.InvariantCulture)}\" style=\"1\"{(c > 0 ? " customWidth=\"1\"" : "")}/>");
        sheet.Append("<col min=\"9\" max=\"16384\" width=\"9.140625\" style=\"1\"/></cols><sheetData>");
        sheet.Append("<row r=\"1\" spans=\"1:8\">");
        for (int c = 0; c < Headers.Length; c++) sheet.Append($"<c r=\"{Col(c)}1\" s=\"1\" t=\"s\"><v>{S(Headers[c])}</v></c>");
        sheet.Append("</row>");
        for (int n = 0; n < positions.Count; n++)
        {
            int i = positions[n], r = n + 2;
            var row = Rows[i];
            sheet.Append($"<row r=\"{r}\" spans=\"1:8\">");
            sheet.Append($"<c r=\"A{r}\" s=\"1\"><v>{i + 1}</v></c>");
            sheet.Append($"<c r=\"B{r}\" s=\"1\" t=\"s\"><v>{S(SerialAt(i))}</v></c>");
            void Text(int c, string v)
            {
                if (v == "") return;
                // whole numbers (an employee ID like 12345678) are numbers, as in the original sheet; not with a leading 0
                if (c == 3 && v.Length <= 15 && v.All(char.IsAsciiDigit) && (v.Length == 1 || v[0] != '0')) sheet.Append($"<c r=\"{Col(c)}{r}\" s=\"1\"><v>{v}</v></c>");
                else sheet.Append($"<c r=\"{Col(c)}{r}\" s=\"1\" t=\"s\"><v>{S(v)}</v></c>");
            }
            Text(2, row.Name); Text(3, row.EmployeeId); Text(4, row.Dept); Text(5, row.Type); Text(6, row.Status);
            if (DateOf(row.Date) is { } d) sheet.Append($"<c r=\"H{r}\" s=\"3\"><v>{d.ToOADate().ToString(CultureInfo.InvariantCulture)}</v></c>");
            else if (row.Date != "") sheet.Append($"<c r=\"H{r}\" s=\"1\" t=\"s\"><v>{S(row.Date)}</v></c>");
            sheet.Append("</row>");
        }
        sheet.Append("</sheetData>");
        sheet.Append($"<autoFilter ref=\"A1:H{lastRow}\"/>");
        sheet.Append("<pageMargins left=\"0.7\" right=\"0.7\" top=\"0.75\" bottom=\"0.75\" header=\"0.3\" footer=\"0.3\"/></worksheet>");

        var sst = new StringBuilder();
        sst.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\r\n");
        sst.Append($"<sst xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" count=\"{shared.Count}\" uniqueCount=\"{shared.Count}\">");
        foreach (var s in shared) sst.Append(s.Length > 0 && (char.IsWhiteSpace(s[0]) || char.IsWhiteSpace(s[^1])) ? $"<si><t xml:space=\"preserve\">{X(s)}</t></si>" : $"<si><t>{X(s)}</t></si>");
        sst.Append("</sst>");

        const string head = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\r\n";
        var parts = new Dictionary<string, string>
        {
            ["[Content_Types].xml"] = head + "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">"
                + "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/>"
                + "<Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/>"
                + "<Override PartName=\"/xl/worksheets/sheet1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>"
                + "<Override PartName=\"/xl/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml\"/>"
                + "<Override PartName=\"/xl/sharedStrings.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sharedStrings+xml\"/>"
                + "<Override PartName=\"/docProps/core.xml\" ContentType=\"application/vnd.openxmlformats-package.core-properties+xml\"/>"
                + "<Override PartName=\"/docProps/app.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.extended-properties+xml\"/></Types>",
            ["_rels/.rels"] = head + "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">"
                + "<Relationship Id=\"rId3\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/extended-properties\" Target=\"docProps/app.xml\"/>"
                + "<Relationship Id=\"rId2\" Type=\"http://schemas.openxmlformats.org/package/2006/relationships/metadata/core-properties\" Target=\"docProps/core.xml\"/>"
                + "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"xl/workbook.xml\"/></Relationships>",
            ["docProps/app.xml"] = head + "<Properties xmlns=\"http://schemas.openxmlformats.org/officeDocument/2006/extended-properties\"><Application>Card Studio</Application></Properties>",
            ["docProps/core.xml"] = head + "<cp:coreProperties xmlns:cp=\"http://schemas.openxmlformats.org/package/2006/metadata/core-properties\" xmlns:dc=\"http://purl.org/dc/elements/1.1/\" xmlns:dcterms=\"http://purl.org/dc/terms/\" xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\">"
                + $"<dcterms:created xsi:type=\"dcterms:W3CDTF\">{DateTime.UtcNow:yyyy-MM-ddTHH:mm:ssZ}</dcterms:created><dcterms:modified xsi:type=\"dcterms:W3CDTF\">{DateTime.UtcNow:yyyy-MM-ddTHH:mm:ssZ}</dcterms:modified></cp:coreProperties>",
            ["xl/workbook.xml"] = head + "<workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\">"
                + "<workbookPr defaultThemeVersion=\"124226\"/><bookViews><workbookView xWindow=\"-120\" yWindow=\"-120\" windowWidth=\"20730\" windowHeight=\"11040\"/></bookViews>"
                + $"<sheets><sheet name=\"{SheetName}\" sheetId=\"1\" r:id=\"rId1\"/></sheets>"
                + $"<definedNames><definedName name=\"_xlnm._FilterDatabase\" localSheetId=\"0\" hidden=\"1\">{SheetName}!$A$1:$H${lastRow}</definedName></definedNames><calcPr calcId=\"191029\"/></workbook>",
            ["xl/_rels/workbook.xml.rels"] = head + "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">"
                + "<Relationship Id=\"rId3\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles\" Target=\"styles.xml\"/>"
                + "<Relationship Id=\"rId4\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/sharedStrings\" Target=\"sharedStrings.xml\"/>"
                + "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet1.xml\"/></Relationships>",
            ["xl/styles.xml"] = head + "<styleSheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">"
                + $"<fonts count=\"2\"><font><sz val=\"11\"/><color theme=\"1\"/><name val=\"Calibri\"/><family val=\"2\"/><scheme val=\"minor\"/></font><font><sz val=\"11\"/><color theme=\"1\"/><name val=\"{SheetFont}\"/><family val=\"2\"/></font></fonts>"
                + "<fills count=\"2\"><fill><patternFill patternType=\"none\"/></fill><fill><patternFill patternType=\"gray125\"/></fill></fills>"
                + "<borders count=\"1\"><border><left/><right/><top/><bottom/><diagonal/></border></borders>"
                + "<cellStyleXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\"/></cellStyleXfs>"
                + "<cellXfs count=\"4\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\"/>"
                + "<xf numFmtId=\"0\" fontId=\"1\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyFont=\"1\" applyAlignment=\"1\"><alignment horizontal=\"center\" vertical=\"center\"/></xf>"
                + "<xf numFmtId=\"15\" fontId=\"1\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyNumberFormat=\"1\" applyFont=\"1\" applyAlignment=\"1\"><alignment horizontal=\"center\" vertical=\"center\"/></xf>"
                + "<xf numFmtId=\"14\" fontId=\"1\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyNumberFormat=\"1\" applyFont=\"1\" applyAlignment=\"1\"><alignment horizontal=\"center\" vertical=\"center\"/></xf></cellXfs>"
                + "<cellStyles count=\"1\"><cellStyle name=\"Normal\" xfId=\"0\" builtinId=\"0\"/></cellStyles><dxfs count=\"0\"/><tableStyles count=\"0\" defaultTableStyle=\"TableStyleMedium2\" defaultPivotStyle=\"PivotStyleLight16\"/></styleSheet>",
            ["xl/worksheets/sheet1.xml"] = sheet.ToString(),
            ["xl/sharedStrings.xml"] = sst.ToString(),
        };

        var tmp = path + ".tmp";
        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write))
        using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
            foreach (var (name, text) in parts)
            {
                var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
                using var w = new StreamWriter(entry.Open(), new UTF8Encoding(false));
                w.Write(text);
            }
        if (File.Exists(path)) File.Delete(path);
        File.Move(tmp, path);
    }
}

/// <summary>
/// Serial numbers such as JTA01: letters, then a number of fixed width. The number runs 01 to 99; after 99 the last
/// letter moves on and the number starts again at 01 (JTA99 → JTB01 … JTZ99 → JUA01).
/// </summary>
public static class Serials
{
    static readonly Regex Shape = new(@"^([A-Za-z]*?)([A-Za-z])(\d{1,6})$", RegexOptions.Compiled);

    public static bool Valid(string s)
    {
        var m = Shape.Match((s ?? "").Trim());
        return m.Success && int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture) >= 1;
    }

    /// <summary>The letters before the one that counts (JT in JTA01).</summary>
    public static string Prefix(string s) => Shape.Match(s.Trim()).Groups[1].Value.ToUpperInvariant();
    public static int Digits(string s) => Shape.Match(s.Trim()).Groups[3].Value.Length;
    static long PerLetter(int digits) => (long)Math.Pow(10, digits) - 1;

    /// <summary>The position of a serial in its sequence: JTA01 = 0, JTA99 = 98, JTB01 = 99.</summary>
    public static long Index(string s)
    {
        var m = Shape.Match(s.Trim());
        int digits = m.Groups[3].Value.Length;
        long letter = char.ToUpperInvariant(m.Groups[2].Value[0]) - 'A';
        return letter * PerLetter(digits) + long.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture) - 1;
    }

    public static string FromIndex(string prefix, int digits, long index)
    {
        long per = PerLetter(digits);
        long letter = index / per, number = index % per + 1;
        // past Z the prefix's last letter moves on too, like an odometer
        var letters = (prefix + "A").ToCharArray();
        long carry = letter;
        for (int i = letters.Length - 1; i >= 0 && carry > 0; i--)
        {
            long v = letters[i] - 'A' + carry;
            letters[i] = (char)('A' + v % 26);
            carry = v / 26;
        }
        var lead = carry > 0 ? new string('A', (int)Math.Min(carry, 3)) : "";
        return lead + new string(letters) + number.ToString(new string('0', digits), CultureInfo.InvariantCulture);
    }

    /// <summary>The serial <paramref name="offset"/> places after <paramref name="first"/>.</summary>
    public static string At(string first, int offset)
    {
        if (!Valid(first)) return "";
        var m = Shape.Match(first.Trim());
        string prefix = m.Groups[1].Value.ToUpperInvariant();
        int digits = m.Groups[3].Value.Length;
        long start = (char.ToUpperInvariant(m.Groups[2].Value[0]) - 'A') * PerLetter(digits) + long.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture) - 1;
        return FromIndex(prefix, digits, start + offset);
    }
}
