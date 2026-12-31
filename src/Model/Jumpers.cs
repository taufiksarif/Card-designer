using CardStudio.Render;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using CardStudio.Model.Excel;

namespace CardStudio.Model;

/// <summary>
/// The Database page's two workbooks, kept on OneDrive and shared with other people: the Jumper log (one row per
/// tag, found by its Serial Number) and the Jumper requests (one row per form response, found by its Id). The
/// workbooks are the master copy: the app keeps none of their rows, reads them itself (or through Excel while they
/// are open on this PC) and changes them only through Excel (<see cref="IBookWriter"/>), checking each cell still
/// holds what the user saw.
/// </summary>
public static class Jumpers
{
    public const string LogKey = "Serial Number", RequestKey = "Id";
    public const string TagCreated = "tag created", Issued = "Issued", Completed = "Completed";
    public static IBookWriter Writer = ExcelWriter.Shared;

    /// <summary>The workbook as Excel on this PC holds it when it is open there, else the file.</summary>
    public static XBook ReadBook(string path, string key, IBookWriter writer)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new UserError("No workbook is chosen.");
        CloudFiles.KeepWorkbook(path);
        var disk = Xlsx.Read(path, key);
        XBook live = null;
        try { live = writer?.ReadLive(path, disk, key); } catch { }
        // while Excel has it open its changes may not be in the file yet: judged once it is closed
        if (live == null && !ExcelWriter.IsOpenInExcel(path)) WrittenCells.Check(path, disk);
        return live ?? disk;
    }

    /// <summary>The data sheet to use when several have the key heading: the one with the table <paramref name="table"/>, else
    /// the one named like <paramref name="names"/>, else the one with the most rows. <paramref name="note"/> says which
    /// was taken when there was a choice, so nobody is left guessing.</summary>
    public static XSheet PickSheet(XBook book, string key, string[] names, string table, out string note)
    {
        note = null;
        var sheets = book.Sheets;
        if (sheets.Count <= 1) return sheets.FirstOrDefault();
        var pick = (table == null ? null : sheets.FirstOrDefault(sh => sh.Table != null && Cells.Same(sh.Table, table)))
                   ?? sheets.FirstOrDefault(sh => names.Any(n => Cells.Same(sh.Name, n)))
                   ?? sheets.OrderByDescending(sh => sh.Rows.Count).First();
        var others = sheets.Where(sh => sh != pick).Select(sh => "“" + sh.Name + "”").ToList();
        note = $"Using the sheet “{pick.Name}”; {string.Join(", ", others)} {(others.Count == 1 ? "has" : "have")} a “{key}” column too.";
        return pick;
    }
}

/// <summary>The Jumper log: No, Serial Number, Name, 8ID, Dept, Type, Status, date (found by heading).</summary>
public sealed class JumperLog
{
    public static readonly string[] Fields = { "No", "Serial Number", "Name", "8ID", "Dept", "Type", "Status", "date" };
    static readonly string[][] Aliases =
    {
        new[] { "No", "No.", "S.No", "Sl No", "Si No" }, new[] { "Serial Number", "Serial No", "Serial" }, new[] { "Name" },
        new[] { "8ID", "8-ID", "8 ID", "Employee ID", "Emp ID" }, new[] { "Dept", "Department" }, new[] { "Type", "Jumper Type" },
        new[] { "Status" }, new[] { "date", "Issued date", "Issue date" },
    };
    public const int No = 0, Serial = 1, Name = 2, Id8 = 3, Dept = 4, Type = 5, Status = 6, Date = 7;

    public string Path = "";
    public XBook Book;
    public XSheet Sheet;
    /// <summary>Which sheet was taken, when more than one has a Serial Number column; else null.</summary>
    public string SheetNote;
    /// <summary>Each field's place in <see cref="XSheet.Columns"/>, or -1 when the sheet has no such heading.</summary>
    public int[] Cols = new int[Fields.Length];

    public List<XRow> Rows => Sheet.Rows;
    public int Count => Sheet.Rows.Count;
    public bool Live => Book.Live;
    public string Heading(int field) => Cols[field] < 0 ? Fields[field] : Sheet.Columns[Cols[field]].Name;
    public List<string> MissingHeadings => Enumerable.Range(0, Fields.Length).Where(f => Cols[f] < 0 && f != No).Select(f => Fields[f]).ToList();

    public static JumperLog Load(string path, IBookWriter writer) => From(Jumpers.ReadBook(path, Jumpers.LogKey, writer), path);

    public static JumperLog From(XBook book, string path)
    {
        var sheet = Jumpers.PickSheet(book, Jumpers.LogKey, new[] { "Serial Number", "Jumper log", "Log" }, null, out var note)
                    ?? throw new UserError($"{System.IO.Path.GetFileName(path)} has no sheet with a “{Jumpers.LogKey}” heading. Choose the Jumper log workbook.");
        var log = new JumperLog { Path = path, Book = book, Sheet = sheet, SheetNote = note };
        for (int f = 0; f < Fields.Length; f++)
            log.Cols[f] = Aliases[f].Select(a => sheet.Col(a)).FirstOrDefault(c => c >= 0, -1);
        return log;
    }

    public object Raw(int i, int field) => Cols[field] < 0 ? null : Rows[i].Values[Cols[field]];
    public string Text(int i, int field) => Cells.Canon(Raw(i, field));
    public string Cell(int i, int field) => Cells.Display(Raw(i, field));
    public string SerialAt(int i) => Text(i, Serial);
    public bool Editable(int field) => field >= Name && Cols[field] >= 0 && !Sheet.Columns[Cols[field]].Formula;

    public int Find(string serial)
    {
        var k = Cells.KeyOf(serial);
        return Rows.FindIndex(r => r.Key == k);
    }

    public static DateTime? DateOf(object v) => v switch
    {
        DateTime d => d.Date,
        string s when DateTime.TryParse(s, CultureInfo.CurrentCulture, DateTimeStyles.AllowWhiteSpaces, out var d) => d.Date,
        _ => null,
    };

    /// <summary>The values used in a column, the most used spelling of each, A–Z.</summary>
    public List<string> Choices(int field)
    {
        var seen = new Dictionary<string, Dictionary<string, int>>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < Count; i++)
        {
            var v = Text(i, field);
            if (v == "") continue;
            if (!seen.TryGetValue(v, out var spellings)) seen[v] = spellings = new(StringComparer.Ordinal);
            spellings[v] = spellings.GetValueOrDefault(v) + 1;
        }
        return seen.Values.Select(s => s.OrderByDescending(x => x.Value).ThenBy(x => x.Key, StringComparer.Ordinal).First().Key)
            .OrderBy(x => x, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>The values to offer: the column's own drop-down list in Excel when it has one (its spelling is what
    /// Excel accepts), else the values used in it.</summary>
    public List<string> Offered(int field) => Cols[field] >= 0 && Sheet.Columns[Cols[field]].Choices is { Count: > 0 } list ? list : Choices(field);

    /// <summary>A value as the column's Excel list spells it, else as the column already spells it (most often), e.g.
    /// "Issued", or as given.</summary>
    public string Spelling(int field, string value) =>
        Offered(field).Concat(Choices(field)).FirstOrDefault(c => string.Equals(c, value, StringComparison.OrdinalIgnoreCase)) ?? value;

    // ── Filtering ──

    public sealed class Filter
    {
        public string Search = "", Name = "", EmployeeId = "", Serial = "";
        public string Dept, Type, Status;
        public DateTime? From, To;
        public bool IsEmpty => Search.Trim() == "" && Name.Trim() == "" && EmployeeId.Trim() == "" && Serial.Trim() == "" && Dept == null && Type == null && Status == null && From == null && To == null;
    }

    static bool Has(string value, string part) => part.Trim() == "" || value.Contains(part.Trim(), StringComparison.CurrentCultureIgnoreCase);
    static bool Same(string value, string chosen) => chosen == null || string.Equals(value, chosen, StringComparison.CurrentCultureIgnoreCase);

    public bool Matches(int i, Filter f)
    {
        if (!Has(Text(i, Name), f.Name) || !Has(Text(i, Id8), f.EmployeeId) || !Has(SerialAt(i), f.Serial)) return false;
        if (!Same(Text(i, Dept), f.Dept) || !Same(Text(i, Type), f.Type) || !Same(Text(i, Status), f.Status)) return false;
        if (f.From != null || f.To != null)
        {
            var d = DateOf(Raw(i, Date));
            if (d == null || (f.From != null && d < f.From.Value.Date) || (f.To != null && d > f.To.Value.Date)) return false;
        }
        if (f.Search.Trim() != "" && !Enumerable.Range(0, Fields.Length).Any(c => Has(Cell(i, c), f.Search))) return false;
        return true;
    }

    public List<int> Shown(Filter f) => Enumerable.Range(0, Count).Where(i => f == null || f.IsEmpty || Matches(i, f)).ToList();

    // ── Serials ──

    /// <summary>The next free serials: after the highest serial of the log's main series (JTR53 → JTR54; JTR99 →
    /// JTS01), or from <paramref name="first"/>; a serial already in the log is skipped.</summary>
    public List<string> NextSerials(int count, string first = null)
    {
        var taken = new HashSet<string>(Rows.Select(r => r.Key));
        string s;
        if (Serials.Valid(first)) s = first.Trim().ToUpperInvariant();
        else
        {
            var valid = Enumerable.Range(0, Count).Select(SerialAt).Select(x => x.ToUpperInvariant()).Where(Serials.Valid).ToList();
            if (valid.Count == 0) s = "JTA01";
            else
            {
                var main = valid.GroupBy(x => (Serials.Prefix(x), Serials.Digits(x))).OrderByDescending(g => g.Count()).First();
                s = Serials.At(main.OrderByDescending(Serials.Index).First(), 1);
            }
        }
        var list = new List<string>();
        for (int guard = 0; list.Count < count && guard < count + 100000; guard++)
        {
            if (!taken.Contains(Cells.KeyOf(s))) list.Add(s);
            s = Serials.At(s, 1);
        }
        return list;
    }

    // ── Printing ──

    /// <summary>The rows to print, as the print dialog's spreadsheet: each card's number is its Serial Number. The
    /// columns are the eight fields (8ID also as "Employee ID") and any other column of the log.</summary>
    public DataSource ToDataSource(IReadOnlyList<int> positions)
    {
        var headers = Fields.ToList();
        headers.Insert(Id8 + 1, "Employee ID");
        var extra = Sheet.Columns.Select((c, i) => (c, i)).Where(x => !Cols.Contains(x.i)).ToList();
        headers.AddRange(extra.Select(x => x.c.Name));
        var rows = positions.Select(i =>
        {
            var v = Enumerable.Range(0, Fields.Length).Select(f => Cell(i, f)).ToList();
            v.Insert(Id8 + 1, Cell(i, Id8));
            v.AddRange(extra.Select(x => Cells.Display(Rows[i].Values[x.i])));
            return v.ToArray();
        }).ToList();
        var d = DataSource.FromRows(Path, Sheet.Name, headers, rows);
        d.CardNumberColumn = Fields[Serial];
        return d;
    }
}

/// <summary>The Jumper requests (form responses): found by Id; quantities in the "… Type Quantity" columns.</summary>
public sealed class JumperRequests
{
    public string Path = "";
    public XBook Book;
    public XSheet Sheet;
    /// <summary>Which sheet was taken, when more than one has an Id column; else null.</summary>
    public string SheetNote;
    public List<XRow> Rows => Sheet.Rows;
    public bool Live => Book.Live;

    public const string PersonHeading = "Requested For (Name)", PersonIdHeading = "Requested For (8-ID)", DeptHeading = "Department", SerialHeading = "Serial Number", StatusHeading = "Status";

    public static JumperRequests Load(string path, IBookWriter writer) => From(Jumpers.ReadBook(path, Jumpers.RequestKey, writer), path);

    public static JumperRequests From(XBook book, string path)
    {
        var sheet = Jumpers.PickSheet(book, Jumpers.RequestKey, new[] { "Sheet1", "Form1", "Requests", "Jumper request" }, "Jumpers", out var note)
                    ?? throw new UserError($"{System.IO.Path.GetFileName(path)} has no sheet with an “{Jumpers.RequestKey}” heading. Choose the Jumper request workbook.");
        return new JumperRequests { Path = path, Book = book, Sheet = sheet, SheetNote = note };
    }

    /// <summary>The first of these headings the sheet has, or null.</summary>
    public string HeadingOf(params string[] names) => names.Select(n => Sheet.Col(n)).Where(c => c >= 0).Select(c => Sheet.Columns[c].Name).FirstOrDefault();
    public string Text(XRow r, params string[] names) => HeadingOf(names) is { } h ? r.Text(h) : "";
    public object Raw(XRow r, params string[] names) => HeadingOf(names) is { } h ? r[h] : null;

    public string Person(XRow r) => Text(r, PersonHeading, "Requested For", "Name");
    public string PersonId(XRow r) => Text(r, PersonIdHeading, "Requested For (8ID)", "8ID", "8-ID");
    public string Dept(XRow r) => Text(r, DeptHeading, "Dept");
    public string Status(XRow r) => Text(r, StatusHeading);
    public string SerialText(XRow r) => Text(r, SerialHeading);
    public object When(XRow r) => Raw(r, "Date") ?? Raw(r, "Start time");
    public bool IsDone(XRow r) => string.Equals(Status(r), Jumpers.Completed, StringComparison.OrdinalIgnoreCase);

    static readonly Regex QuantityHeading = new(@"^(.+?)\s*Quantity$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>How many tags of each type the request asks for ("Pin Type Quantity" → Pin Type).</summary>
    public List<(string Type, int Count)> Quantities(XRow r)
    {
        var list = new List<(string, int)>();
        foreach (var c in Sheet.Columns)
        {
            var m = QuantityHeading.Match(c.Name);
            if (!m.Success) continue;
            var v = r[c.Name];
            int n = v is double d ? (int)Math.Round(d) : int.TryParse(Cells.Canon(v), out var k) ? k : 0;
            if (n > 0) list.Add((m.Groups[1].Value.Trim(), Math.Min(n, 500)));
        }
        return list;
    }

    public int Total(XRow r) => Quantities(r).Sum(q => q.Count);

    public XRow Find(string id)
    {
        var k = Cells.KeyOf(id);
        return Rows.FirstOrDefault(r => r.Key == k);
    }

    /// <summary>A status as the Status column already spells it, or as given.</summary>
    public string Spelling(string value)
    {
        var col = Sheet.Col(StatusHeading);
        if (col < 0) return value;
        if (Sheet.Columns[col].Choices?.FirstOrDefault(c => string.Equals(c, value, StringComparison.OrdinalIgnoreCase)) is { } listed) return listed;
        return Rows.Select(r => Cells.Canon(r.Values[col])).Where(v => string.Equals(v, value, StringComparison.OrdinalIgnoreCase))
            .GroupBy(v => v, StringComparer.Ordinal).OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault() ?? value;
    }
}

/// <summary>Serials written in a request's Serial Number cell: "JTR54–JTR73, JTR80".</summary>
public static class SerialList
{
    public static string Format(IEnumerable<string> serials)
    {
        var list = serials.Select(s => s.Trim().ToUpperInvariant()).Where(s => s != "").Distinct().ToList();
        var parts = new List<string>();
        for (int i = 0; i < list.Count;)
        {
            int j = i;
            while (j + 1 < list.Count && Serials.Valid(list[j]) && Serials.Valid(list[j + 1]) && Serials.Digits(list[j]) == Serials.Digits(list[j + 1])
                   && Serials.At(list[j], 1) == list[j + 1]) j++;
            parts.Add(j == i ? list[i] : j == i + 1 ? list[i] + ", " + list[j] : list[i] + "–" + list[j]);
            i = j + 1;
        }
        return string.Join(", ", parts);
    }

    static readonly Regex RangePart = new(@"^([A-Za-z]+\d+)\s*[-‐‑‒–—―−]\s*([A-Za-z]+\d+)$", RegexOptions.Compiled);
    static readonly Regex Token = new(@"[A-Za-z]+\d+", RegexOptions.Compiled);

    public static List<string> Parse(string text)
    {
        var list = new List<string>();
        foreach (var raw in Regex.Split(text ?? "", @"[,;\n/&]+|\band\b", RegexOptions.IgnoreCase))
        {
            var part = raw.Trim();
            if (part == "") continue;
            var m = RangePart.Match(part);
            if (m.Success && Serials.Valid(m.Groups[1].Value) && Serials.Valid(m.Groups[2].Value)
                && Serials.Digits(m.Groups[1].Value) == Serials.Digits(m.Groups[2].Value))
            {
                var a = m.Groups[1].Value.ToUpperInvariant(); var b = m.Groups[2].Value.ToUpperInvariant();
                long n = Serials.Index(b) - Serials.Index(a);
                if (n >= 0 && n < 5000 && Serials.At(a, (int)n) == b) { for (int i = 0; i <= n; i++) list.Add(Serials.At(a, i)); continue; }
            }
            foreach (Match t in Token.Matches(part)) list.Add(t.Value.ToUpperInvariant());
        }
        return list.Distinct().ToList();
    }
}

/// <summary>
/// Changes waiting to go into a workbook (Excel busy, or the change made while printing), kept in
/// "Card Studio Data\Database\pending.json" so a crash can't lose them, and written by <see cref="Flush"/>.
/// </summary>
public static class Pending
{
    public sealed class Item
    {
        public string Path = "", Sheet = "", KeyHeading = "", Key = "", Column = "";
        /// <summary>What the cell held when the change was made (Canon): a cell holding anything else is a conflict.</summary>
        public string Was = "";
        public string Value = "";
        public bool IsDate;
        public DateTime Added = DateTime.Now;
        /// <summary>Only in <see cref="WrittenCells"/>: what the cell held before.</summary>
        internal List<string> Before;
        public object Typed => IsDate && DateTime.TryParseExact(Value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : Value;
        public bool SameCell(Item o) => string.Equals(Path, o.Path, StringComparison.OrdinalIgnoreCase) && Cells.Same(Sheet, o.Sheet) && Cells.KeyOf(Key) == Cells.KeyOf(o.Key) && Cells.Same(Column, o.Column);
        public string CellId => $"{System.IO.Path.GetFullPath(Path).ToLowerInvariant()}|{Cells.Heading(Sheet).ToLowerInvariant()}|{Cells.KeyOf(Key)}|{Cells.Heading(Column).ToLowerInvariant()}";
    }

    /// <summary>What this app last wrote into each cell (Canon), this session. A change made before the screen showed an
    /// earlier write of ours (a second edit of the same cell, typed while the first was going in) carries the value from
    /// before that write; finding our own value in the cell is then no conflict.</summary>
    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> ownWrites = new();

    public static string FilePath => System.IO.Path.Combine(Storage.DataDir, "Database", "pending.json");
    static readonly object gate = new();
    static readonly object flushing = new();

    public static Item Make(string path, XSheet sheet, string keyHeading, string key, string column, object was, object value) => new()
    {
        Path = path, Sheet = sheet.Name, KeyHeading = keyHeading, Key = key, Column = column, Was = Cells.Canon(was),
        Value = Cells.Canon(value), IsDate = value is DateTime,
    };

    public static List<Item> Load() { lock (gate) return LoadFrom(FilePath); }

    internal static List<Item> LoadFrom(string file)
    {
        try
        {
            if (!File.Exists(file)) return new List<Item>();
            var list = new List<Item>();
            if (JsonNode.Parse(File.ReadAllText(file)) is JsonArray a)
                foreach (var n in a.OfType<JsonObject>())
                {
                    static string S(JsonNode x) => x is JsonValue v && v.TryGetValue(out string s) ? s : "";
                    list.Add(new Item
                    {
                        Path = S(n["path"]), Sheet = S(n["sheet"]), KeyHeading = S(n["keyHeading"]), Key = S(n["key"]), Column = S(n["column"]),
                        Was = S(n["was"]), Value = S(n["value"]), IsDate = n["isDate"] is JsonValue dv && dv.TryGetValue(out bool b) && b,
                        Added = DateTime.TryParse(S(n["added"]), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var t) ? t : DateTime.Now,
                        Before = n["before"] is JsonArray ba ? ba.Select(S).ToList() : null,
                    });
                }
            return list;
        }
        catch { return new List<Item>(); }
    }

    static void Save(List<Item> list) => SaveTo(FilePath, list);

    internal static void SaveTo(string file, List<Item> list)
    {
        var a = new JsonArray();
        foreach (var i in list)
        {
            var o = new JsonObject
            {
                ["path"] = i.Path, ["sheet"] = i.Sheet, ["keyHeading"] = i.KeyHeading, ["key"] = i.Key, ["column"] = i.Column,
                ["was"] = i.Was, ["value"] = i.Value, ["isDate"] = i.IsDate, ["added"] = i.Added.ToString("o", CultureInfo.InvariantCulture),
            };
            if (i.Before != null) o["before"] = new JsonArray(i.Before.Select(b => (JsonNode)JsonValue.Create(b)).ToArray());
            a.Add(o);
        }
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(file));
        Storage.WriteAtomic(file, a.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }

    /// <summary>Adds changes (saved at once). A newer change to a cell already waiting replaces its value and keeps
    /// what the cell held first.</summary>
    public static void Add(IEnumerable<Item> items)
    {
        lock (gate)
        {
            var list = Load();
            foreach (var it in items)
            {
                var old = list.FindIndex(o => o.SameCell(it));
                if (old >= 0) { it.Was = list[old].Was; list[old] = it; }
                else list.Add(it);
            }
            Save(list);
        }
    }

    static void Remove(IEnumerable<Item> done)
    {
        lock (gate)
        {
            var list = Load();
            foreach (var d in done) list.RemoveAll(o => o.SameCell(d) && o.Value == d.Value);
            Save(list);
        }
    }

    public sealed class Result
    {
        public int Written;
        public List<string> Problems = new();
        /// <summary>Changes still waiting (Excel busy): tried again later.</summary>
        public int Waiting;
        public string Note;
    }

    /// <summary>Writes every waiting change through the writer, one workbook sheet at a time. Changes Excel couldn't
    /// take now stay waiting; a cell someone changed meanwhile (a conflict), a missing row, a formula or a serial on two
    /// rows is reported and dropped, never overwritten.</summary>
    public static Result Flush(IBookWriter writer)
    {
        var res = new Result();
        lock (flushing)
        {
            var all = Load();
            foreach (var g in all.GroupBy(i => (i.Path.ToLowerInvariant(), i.Sheet, i.KeyHeading)))
            {
                var items = g.ToList();
                var edits = items.Select(i => new CellEdit(i.Key, i.Column, i.Was, i.Typed)).ToList();
                WriteResult w;
                try { w = writer.Write(items[0].Path, items[0].Sheet, items[0].KeyHeading, edits); }
                catch (Exception ex) when (ex is LockedException or IOException or UserError)
                {
                    res.Waiting += items.Count;
                    res.Problems.Add($"{System.IO.Path.GetFileName(items[0].Path)}: {ex.Message} {items.Count} change{(items.Count == 1 ? "" : "s")} will be written when it can.");
                    continue;
                }
                catch (Exception ex)
                {
                    ErrorLog.Write(ex, "Writing a workbook");
                    // anything else: the changes stay waiting and the other workbooks are still written
                    res.Waiting += items.Count;
                    res.Problems.Add($"{System.IO.Path.GetFileName(items[0].Path)} could not be written: {ex.Message} {items.Count} change{(items.Count == 1 ? "" : "s")} will be tried again.");
                    continue;
                }
                var done = new List<Item>();
                Item ItemOf(CellEdit e) => items[edits.IndexOf(e)];
                // a conflict with the value this app itself wrote last: written again, with that value as the one seen
                var ours = w.Conflicts.Where(c => ownWrites.TryGetValue(ItemOf(c.Edit).CellId, out var mine) && mine == c.Now).ToList();
                if (ours.Count > 0)
                {
                    var retry = ours.Select(c => c.Edit with { Was = c.Now }).ToList();
                    var retryItems = ours.Select(c => ItemOf(c.Edit)).ToList();
                    try
                    {
                        var again = writer.Write(items[0].Path, items[0].Sheet, items[0].KeyHeading, retry);
                        w.Conflicts.RemoveAll(c => ours.Contains(c));
                        Item RetryOf(CellEdit e) => retryItems[retry.IndexOf(e)];
                        foreach (var (e, v) in again.Written) w.Written.Add((edits[items.IndexOf(RetryOf(e))], v));
                        foreach (var c in again.Conflicts) w.Conflicts.Add((edits[items.IndexOf(RetryOf(c.Edit))], c.Now));
                        foreach (var e in again.Missing) w.Missing.Add(edits[items.IndexOf(RetryOf(e))]);
                        foreach (var e in again.Duplicates) w.Duplicates.Add(edits[items.IndexOf(RetryOf(e))]);
                        foreach (var e in again.Formulas) w.Formulas.Add(edits[items.IndexOf(RetryOf(e))]);
                        foreach (var e in again.Altered) w.Altered.Add(edits[items.IndexOf(RetryOf(e))]);
                    }
                    catch (Exception ex) when (ex is LockedException or IOException)
                    {
                        // they stay waiting, with the value now in the cell as the one seen
                        w.Conflicts.RemoveAll(c => ours.Contains(c));
                        lock (gate)
                        {
                            var list = Load();
                            foreach (var c in ours) foreach (var o in list.Where(o => o.SameCell(ItemOf(c.Edit)))) o.Was = c.Now;
                            Save(list);
                        }
                        res.Waiting += ours.Count;
                    }
                }
                foreach (var (e, _) in w.Written) { done.Add(ItemOf(e)); res.Written++; ownWrites[ItemOf(e).CellId] = Cells.Canon(e.Value); }
                WrittenCells.Remember(w.Written.Select(x => ItemOf(x.Edit)));
                foreach (var (e, now) in w.Conflicts) { done.Add(ItemOf(e)); res.Problems.Add($"{e.Key} {e.Column}: someone changed it to “{now}” in Excel, so “{Cells.Canon(e.Value)}” was not written."); }
                foreach (var e in w.Missing) { done.Add(ItemOf(e)); res.Problems.Add($"{e.Key}: {(e.Column)} could not be found in {System.IO.Path.GetFileName(items[0].Path)} (row or heading gone)."); }
                foreach (var e in w.Duplicates) { done.Add(ItemOf(e)); res.Problems.Add($"{e.Key} is on two rows, so its {e.Column} was not written: correct it in Excel."); }
                foreach (var e in w.Formulas) { done.Add(ItemOf(e)); res.Problems.Add($"{e.Key} {e.Column} is a formula, left to Excel."); }
                foreach (var e in w.Altered) { done.Add(ItemOf(e)); res.Problems.Add($"{e.Key} {e.Column}: Excel stored “{Cells.Canon(e.Value)}” differently."); }
                if (w.Note != null) res.Note = w.Note;
                Remove(done);
            }
        }
        if (res.Written > 0 || res.Problems.Count > 0) LastReport = (DateTime.Now, res);
        return res;
    }

    /// <summary>The last flush that wrote something or had a problem (shown when the Database window opens).</summary>
    public static (DateTime At, Result Result)? LastReport;

    static int backgroundFlush;
    /// <summary>Off in the test modes.</summary>
    public static bool BackgroundAllowed = true;

    /// <summary>Writes the waiting changes on a worker thread unless a background flush is already running (from the main
    /// window, so changes go in while the Database window is closed too). <paramref name="done"/> runs on that thread.</summary>
    public static void FlushInBackground(IBookWriter writer, Action<Result> done = null)
    {
        if (!BackgroundAllowed || (Load().Count == 0 && !WrittenCells.Any) || Interlocked.CompareExchange(ref backgroundFlush, 1, 0) != 0) return;
        Task.Run(() =>
        {
            try
            {
                WrittenCells.CheckAll();   // a change Excel lost waits again
                if (Load().Count == 0) return;
                var r = Flush(writer); done?.Invoke(r);
            }
            catch (Exception ex) { ErrorLog.Write(ex, "Waiting changes"); }
            finally { Interlocked.Exchange(ref backgroundFlush, 0); }
        });
    }

    public static string Describe(Result r) =>
        r.Problems.Count == 0 ? (r.Note ?? "") : string.Join(" ", r.Problems.Take(4)) + (r.Problems.Count > 4 ? $" (and {r.Problems.Count - 4} more)" : "");
}

/// <summary>
/// The cells this app changed and has not yet seen in the workbook file, with what they held before ("Card Studio
/// Data\Database\written.json"). A file that shows the old value again has lost the change (Excel closed without saving,
/// an older copy won in OneDrive): it goes back to the waiting changes. Any other value is someone's own: left alone.
/// </summary>
public static class WrittenCells
{
    public static string FilePath => System.IO.Path.Combine(Storage.DataDir, "Database", "written.json");
    static readonly object gate = new();

    public static bool Any { get { lock (gate) return Pending.LoadFrom(FilePath).Count > 0; } }

    public static void Remember(IEnumerable<Pending.Item> written)
    {
        lock (gate)
        {
            var list = Pending.LoadFrom(FilePath);
            bool changed = list.RemoveAll(i => DateTime.Now - i.Added > TimeSpan.FromDays(30)) > 0;
            foreach (var w in written)
            {
                var old = list.Find(o => o.SameCell(w));
                var before = new List<string>(old?.Before ?? new List<string>());
                if (old != null) before.Add(old.Value);
                before.Add(w.Was);
                before.RemoveAll(b => b == w.Value);
                if (before.Count == 0) continue;
                if (old != null) list.Remove(old);
                list.Add(new Pending.Item
                {
                    Path = w.Path, Sheet = w.Sheet, KeyHeading = w.KeyHeading, Key = w.Key, Column = w.Column, Was = w.Was, Value = w.Value, IsDate = w.IsDate,
                    Before = before.Distinct().ToList(),
                });
                changed = true;
            }
            if (changed) Pending.SaveTo(FilePath, list);
        }
    }

    /// <summary>Compares the remembered cells with the workbook file as it is now. Returns how many changes were lost
    /// (they wait to be written again).</summary>
    public static int Check(string path, XBook disk)
    {
        lock (gate)
        {
            var list = Pending.LoadFrom(FilePath);
            var lost = new List<Pending.Item>();
            bool changed = false;
            foreach (var i in list.Where(i => string.Equals(i.Path, path, StringComparison.OrdinalIgnoreCase)).ToList())
            {
                var sheet = disk.Sheets.FirstOrDefault(s => Cells.Same(s.Name, i.Sheet) && Cells.Same(s.KeyHeading, i.KeyHeading));
                if (sheet == null) continue;
                var rows = sheet.Rows.Where(r => r.Key == Cells.KeyOf(i.Key)).ToList();
                if (rows.Count == 0) continue;
                int col = sheet.Col(i.Column);
                var now = col < 0 ? null : Cells.Canon(rows[0].Values[col]);
                if (now != null && rows.Count == 1 && now != i.Value && i.Before?.Contains(now) == true)
                    lost.Add(new Pending.Item { Path = i.Path, Sheet = i.Sheet, KeyHeading = i.KeyHeading, Key = i.Key, Column = i.Column, Was = now, Value = i.Value, IsDate = i.IsDate });
                list.Remove(i);
                changed = true;
            }
            // a newer change to the cell is waiting already: that one counts
            var waiting = Pending.Load();
            lost.RemoveAll(l => waiting.Any(l.SameCell));
            if (lost.Count > 0) Pending.Add(lost);
            if (changed) Pending.SaveTo(FilePath, list);
            return lost.Count;
        }
    }

    /// <summary>Checks every workbook with remembered cells, unless Excel on this PC has it open.</summary>
    public static void CheckAll()
    {
        List<(string Path, string Key)> books;
        lock (gate) books = Pending.LoadFrom(FilePath).Select(i => (i.Path, i.KeyHeading)).Distinct().ToList();
        foreach (var (path, key) in books)
            if (!ExcelWriter.IsOpenInExcel(path))
                try { Check(path, Xlsx.Read(path, key)); } catch (Exception ex) when (ex is IOException or UserError or InvalidDataException or UnauthorizedAccessException) { }   // next time
    }
}

/// <summary>Making tags, marking printed tags issued and checking the workbooks: what the Database page does.</summary>
public static class JumperWork
{
    public sealed record NewRow(string Name, string Id8, string Dept, string Type);

    /// <summary>Adds rows to the log on the next free serials, with the status "tag created", through Excel. When a
    /// serial was just taken on another PC the serials are worked out again once. Returns the serials added.</summary>
    public static List<string> AddRows(string logPath, IReadOnlyList<NewRow> rows, string firstSerial, IBookWriter writer, out string note)
    {
        note = null;
        for (int attempt = 0; attempt < 2; attempt++)
        {
            var log = JumperLog.Load(logPath, writer);
            if (log.MissingHeadings.Count > 0) throw new UserError($"The Jumper log has no heading {string.Join(", ", log.MissingHeadings.Select(h => "“" + h + "”"))}. Add it in Excel first.");
            // the serials from the one asked for (a serial taken meanwhile is skipped), else after the log's newest
            var serials = log.NextSerials(rows.Count, firstSerial);
            var status = log.Spelling(JumperLog.Status, Jumpers.TagCreated);
            var dicts = rows.Select((r, i) => (IReadOnlyDictionary<string, object>)new Dictionary<string, object>
            {
                [log.Heading(JumperLog.Serial)] = serials[i], [log.Heading(JumperLog.Name)] = r.Name, [log.Heading(JumperLog.Id8)] = r.Id8,
                [log.Heading(JumperLog.Dept)] = r.Dept, [log.Heading(JumperLog.Type)] = r.Type, [log.Heading(JumperLog.Status)] = status,
            }).ToList();
            var res = writer.Append(logPath, log.Sheet.Name, log.Heading(JumperLog.Serial), dicts, log.Cols[JumperLog.No] >= 0 ? log.Heading(JumperLog.No) : null);
            if (res.Taken.Count == 0)
            {
                note = res.Altered.Count == 0 ? res.Note
                    : string.Join(" ", new[] { res.Note, $"Excel stored {string.Join(", ", res.Altered.Take(4))}{(res.Altered.Count > 4 ? $" and {res.Altered.Count - 4} more" : "")} differently from what was asked: check {(res.Altered.Count == 1 ? "it" : "them")} in the Jumper log." }.Where(s => s != null));
                return serials;
            }
        }
        throw new UserError("Those serials were just taken on another computer. Try again: the next free serials will be used.");
    }

    /// <summary>The log rows for a request: one per tag it asks for, with the person, their 8ID and department.</summary>
    public static List<NewRow> RowsFor(JumperRequests req, XRow r) =>
        req.Quantities(r).SelectMany(q => Enumerable.Repeat(new NewRow(req.Person(r), req.PersonId(r), req.Dept(r), q.Type), q.Count)).ToList();

    /// <summary>Makes the tags a request asks for: rows in the log ("tag created"), then the request's Status
    /// "tag created" and its Serial Number the serials. Returns the serials; the request's change goes through the
    /// waiting changes (<see cref="Pending"/>), so a busy request workbook is written later.</summary>
    public static List<string> MakeTags(string logPath, string requestPath, string requestId, string firstSerial, IBookWriter writer, out string note)
    {
        var req = JumperRequests.Load(requestPath, writer);
        var row = req.Find(requestId) ?? throw new UserError($"Request {requestId} is not in the request workbook any more.");
        if (req.Sheet.Duplicates.Contains(row.Key)) throw new UserError($"Request Id {requestId} is on two rows of the request workbook. Correct it in Excel first.");
        var rows = RowsFor(req, row);
        if (rows.Count == 0) throw new UserError($"Request {requestId} asks for no jumpers (every quantity is 0).");
        var serials = AddRows(logPath, rows, firstSerial, writer, out var logNote);

        var items = new List<Pending.Item>();
        var statusHeading = req.HeadingOf(JumperRequests.StatusHeading);
        var serialHeading = req.HeadingOf(JumperRequests.SerialHeading);
        if (statusHeading != null)
            items.Add(Pending.Make(requestPath, req.Sheet, Jumpers.RequestKey, row.Key, statusHeading, row[statusHeading], req.Spelling(Jumpers.TagCreated)));
        if (serialHeading != null)
        {
            // serials from earlier tags of this request that are in the log stay listed
            var log = JumperLog.Load(logPath, writer);
            var earlier = SerialList.Parse(req.SerialText(row)).Where(s => log.Find(s) >= 0 && !serials.Contains(s));
            items.Add(Pending.Make(requestPath, req.Sheet, Jumpers.RequestKey, row.Key, serialHeading, row[serialHeading], SerialList.Format(earlier.Concat(serials))));
        }
        Pending.Add(items);
        var flushed = Pending.Flush(writer);
        note = string.Join(" ", new[] { logNote, Pending.Describe(flushed) }.Where(s => !string.IsNullOrEmpty(s)));
        return serials;
    }

    /// <summary>The changes for tags that printed correctly: Status "Issued" and the date in the log, and "Completed"
    /// on each request whose tags are now all issued.</summary>
    public static List<Pending.Item> PrintedChanges(JumperLog log, JumperRequests req, IEnumerable<int> positions, DateTime day)
    {
        var items = new List<Pending.Item>();
        var issued = log.Spelling(JumperLog.Status, Jumpers.Issued);
        var printed = new HashSet<string>();
        foreach (var i in positions.Distinct())
        {
            if (i < 0 || i >= log.Count) continue;
            var key = log.Rows[i].Key;
            if (key == "") continue;
            printed.Add(key);
            items.Add(Pending.Make(log.Path, log.Sheet, log.Heading(JumperLog.Serial), log.SerialAt(i), log.Heading(JumperLog.Status), log.Raw(i, JumperLog.Status), issued));
            if (log.Cols[JumperLog.Date] >= 0)
                items.Add(Pending.Make(log.Path, log.Sheet, log.Heading(JumperLog.Serial), log.SerialAt(i), log.Heading(JumperLog.Date), log.Raw(i, JumperLog.Date), day.Date));
        }
        if (req?.HeadingOf(JumperRequests.StatusHeading) is { } statusHeading)
            foreach (var r in req.Rows)
            {
                var listed = SerialList.Parse(req.SerialText(r)).Select(Cells.KeyOf).ToList();
                if (listed.Count == 0 || !listed.Any(printed.Contains) || req.IsDone(r) || req.Sheet.Duplicates.Contains(r.Key)) continue;
                bool all = listed.All(k => printed.Contains(k) || (log.Find(k) is var at && at >= 0 && string.Equals(log.Text(at, JumperLog.Status), Jumpers.Issued, StringComparison.OrdinalIgnoreCase)));
                if (all) items.Add(Pending.Make(req.Path, req.Sheet, Jumpers.RequestKey, r.Key, statusHeading, r[statusHeading], req.Spelling(Jumpers.Completed)));
            }
        return items;
    }

    // ── Check workbooks ──

    public sealed class Issue
    {
        public string Kind = "", Where = "", Detail = "";
        /// <summary>The change that fixes it, or null: for a person to correct in Excel.</summary>
        public Pending.Item Fix;
    }

    public static List<Issue> Check(JumperLog log, JumperRequests req)
    {
        var list = new List<Issue>();
        var logName = System.IO.Path.GetFileName(log.Path);
        foreach (var d in log.Sheet.Duplicates)
            list.Add(new Issue { Kind = "Serial on two rows", Where = d, Detail = $"Rows {string.Join(", ", log.Rows.Where(r => r.Key == d).Select(r => r.Number))} of {logName}. Correct one of them in Excel; the app won't write to either." });
        // (a row with nothing but its No is one prepared for later)
        foreach (var e in log.Rows.Where(r => r.Key == "" && Enumerable.Range(0, r.Values.Length).Any(c => c != log.Cols[JumperLog.No] && Cells.Canon(r.Values[c]) != ""))) list.Add(new Issue { Kind = "No serial", Where = $"Row {e.Number}", Detail = $"A row of {logName} without a Serial Number." });

        if (log.Cols[JumperLog.No] >= 0)
            for (int i = 0; i < log.Count; i++)
            {
                var want = (double)(log.Rows[i].Number - log.Sheet.HeaderRow);
                if (log.Text(i, JumperLog.No) == Cells.Canon(want) || log.Rows[i].Key == "" || log.Sheet.Duplicates.Contains(log.Rows[i].Key)) continue;
                list.Add(new Issue
                {
                    Kind = "No out of sequence", Where = log.SerialAt(i),
                    Detail = log.Text(i, JumperLog.No) == "" ? $"No is empty; its place is {want}." : $"No is {log.Text(i, JumperLog.No)}; its place is {want}.",
                    Fix = Pending.Make(log.Path, log.Sheet, log.Heading(JumperLog.Serial), log.SerialAt(i), log.Heading(JumperLog.No), log.Raw(i, JumperLog.No), want),
                });
            }

        foreach (var field in new[] { JumperLog.Status, JumperLog.Dept, JumperLog.Type })
        {
            if (log.Cols[field] < 0) continue;
            var choices = log.Choices(field);
            var inExcel = log.Sheet.Columns[log.Cols[field]].Choices ?? new List<string>();
            for (int i = 0; i < log.Count; i++)
            {
                var v = log.Text(i, field);
                if (v == "" || log.Rows[i].Key == "" || log.Sheet.Duplicates.Contains(log.Rows[i].Key)) continue;
                var listed = inExcel.Contains(v) ? v : inExcel.FirstOrDefault(c => string.Equals(c, v, StringComparison.OrdinalIgnoreCase));
                var best = listed ?? choices.First(c => string.Equals(c, v, StringComparison.OrdinalIgnoreCase));
                if (best == v) continue;
                list.Add(new Issue
                {
                    Kind = $"{log.Heading(field)} spelled another way", Where = log.SerialAt(i), Detail = $"“{v}” → “{best}”, as {(listed != null ? "its drop-down list in Excel spells it" : "most rows spell it")}.",
                    Fix = Pending.Make(log.Path, log.Sheet, log.Heading(JumperLog.Serial), log.SerialAt(i), log.Heading(field), log.Raw(i, field), best),
                });
            }
        }

        if (req != null)
        {
            var reqName = System.IO.Path.GetFileName(req.Path);
            foreach (var d in req.Sheet.Duplicates)
                list.Add(new Issue { Kind = "Request Id on two rows", Where = "Request " + d, Detail = $"Rows {string.Join(", ", req.Rows.Where(r => r.Key == d).Select(r => r.Number))} of {reqName}." });
            var statusHeading = req.HeadingOf(JumperRequests.StatusHeading);
            foreach (var r in req.Rows)
            {
                var text = req.SerialText(r);
                var listed = SerialList.Parse(text);
                if (listed.Count == 0) continue;
                var missing = listed.Where(s => log.Find(s) < 0).ToList();
                if (missing.Count > 0)
                    list.Add(new Issue { Kind = "Serial not in the log", Where = "Request " + r.Key, Detail = $"{SerialList.Format(missing)} (from “{text}”) {(missing.Count == 1 ? "is" : "are")} not in {logName}." });
                int total = req.Total(r);
                if (total > 0 && total != listed.Count)
                    list.Add(new Issue { Kind = "Quantity and serials differ", Where = "Request " + r.Key, Detail = $"It asks for {total} jumper{(total == 1 ? "" : "s")}, its Serial Number lists {listed.Count}." });
                if (statusHeading != null && missing.Count == 0 && !req.IsDone(r) && !req.Sheet.Duplicates.Contains(r.Key)
                    && listed.All(s => string.Equals(log.Text(log.Find(s), JumperLog.Status), Jumpers.Issued, StringComparison.OrdinalIgnoreCase)))
                    list.Add(new Issue
                    {
                        Kind = "Request finished", Where = "Request " + r.Key, Detail = $"Every tag ({SerialList.Format(listed)}) is issued; its Status is “{req.Status(r)}”.",
                        Fix = Pending.Make(req.Path, req.Sheet, Jumpers.RequestKey, r.Key, statusHeading, r[statusHeading], req.Spelling(Jumpers.Completed)),
                    });
            }
        }
        return list;
    }
}

/// <summary>
/// Serial numbers such as JTA01: letters, then a number of fixed width. The number runs 01 to 99; after 99 the last
/// letter moves on and the number starts again at 01 (JTA99 → JTB01 … JTR99 → JTS01 … JTZ99 → JUA01).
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
