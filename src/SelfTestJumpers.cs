using CardStudio.Model;
using CardStudio.Model.Excel;
using CardStudio.Render;

namespace CardStudio;

/// <summary>
/// A stand-in for Excel in the tests: it changes the workbook file itself (read with <see cref="Xlsx"/>, written
/// back plainly), with the same rules as the real writer: rows by key, conflicts against what was seen, nothing on
/// a key on two rows, and nothing added when a key is already there.
/// </summary>
sealed class FileWriter : IBookWriter
{
    public int Writes, Appends;
    /// <summary>Excel busy: every call fails as the real writer does then.</summary>
    public bool Busy;
    /// <summary>Runs just before rows are added (another PC adding a row meanwhile).</summary>
    public Action<string> BeforeAppend;

    public XBook ReadLive(string path, XBook disk, string keyHeading) => null;

    static object Typed(object v) => v is string s && Cells.PlainNumber(s.Trim()) ? double.Parse(s.Trim(), System.Globalization.CultureInfo.InvariantCulture) : v is string t && t.Trim() == "" ? null : v;

    static void Save(XBook b)
    {
        Xlsx.Write(b.Path, b.Sheets.Select(s => new Xlsx.WSheet(s.Name, s.Columns.Select(c => c.Name).ToList(), s.Rows.Select(r => r.Values).ToList(), s.Table, s.HeaderRow)).ToList());
        Xlsx.Forget(b.Path);
    }

    public WriteResult Write(string path, string sheet, string keyHeading, IReadOnlyList<CellEdit> edits)
    {
        if (Busy) throw new LockedException("Excel is busy (test).");
        Xlsx.Forget(path);
        var b = Xlsx.Read(path, keyHeading);
        var s = b.Sheets.First(x => Cells.Same(x.Name, sheet));
        var res = new WriteResult();
        bool changed = false;
        foreach (var e in edits)
        {
            int col = s.Col(e.Column);
            var rows = s.Rows.Where(r => r.Key == Cells.KeyOf(e.Key)).ToList();
            if (col < 0 || rows.Count == 0) { res.Missing.Add(e); continue; }
            if (rows.Count > 1) { res.Duplicates.Add(e); continue; }
            var now = Cells.Canon(rows[0].Values[col]);
            if (now == Cells.Canon(e.Value)) { res.Written.Add((e, e.Value)); continue; }
            if (now != Cells.Canon(e.Was)) { res.Conflicts.Add((e, now)); continue; }
            rows[0].Values[col] = Typed(e.Value);
            res.Written.Add((e, e.Value));
            changed = true;
        }
        if (changed) { Save(b); Writes++; }
        return res;
    }

    public AppendResult Append(string path, string sheet, string keyHeading, IReadOnlyList<IReadOnlyDictionary<string, object>> rows, string numberHeading)
    {
        if (Busy) throw new LockedException("Excel is busy (test).");
        BeforeAppend?.Invoke(path);
        Xlsx.Forget(path);
        var b = Xlsx.Read(path, keyHeading);
        var s = b.Sheets.First(x => Cells.Same(x.Name, sheet));
        var res = new AppendResult();
        foreach (var r in rows)
            if (s.Rows.Any(x => x.Key == Cells.KeyOf(r[keyHeading]))) res.Taken.Add(Cells.Canon(r[keyHeading]));
        if (res.Taken.Count > 0) return res;
        int last = s.Rows.Count == 0 ? s.HeaderRow : s.Rows.Max(x => x.Number);
        foreach (var r in rows)
        {
            var values = new object[s.Columns.Count];
            foreach (var (h, v) in r) { int c = s.Col(h); if (c >= 0) values[c] = Typed(v); }
            last++;
            if (numberHeading != null && s.Col(numberHeading) is var nc && nc >= 0) values[nc] = (double)(last - s.HeaderRow);
            s.Rows.Add(new XRow { Number = last, Values = values });
            res.Added.Add((Cells.Canon(r[keyHeading]), last));
        }
        Save(b);
        Appends++;
        return res;
    }
}

static class JumperFixtures
{
    public static readonly string[] LogHeaders = { "No", "Serial Number", "Name", "8ID", "Dept", "Type", "Status", "date" };
    public static readonly string[] RequestHeaders =
    {
        "Id", "Start time", "Completion time", "Email", "Name", "Date", "Department", "Requested For (Name)", "Requested For (8-ID)", "Requestor Designation",
        "Jumper Service Request", "Serial Number", "Jumper Type", "Pin Type Quantity", "Probe Type Quantity", "Clip Type Quantity", "Status",
    };

    public static object[] LogRow(double? no, string serial, string name, object id, string dept, string type, string status, object date) =>
        new object[] { no, serial, name, id, dept, type, status, date };

    /// <summary>A Jumper log laid out as the user's (sheet "Serial Number", no table, No blank on the newest rows).</summary>
    public static void WriteLog(string path, IList<object[]> rows) =>
        Xlsx.Write(path, new[] { new Xlsx.WSheet("Serial Number", LogHeaders, rows) });

    public static object[] Request(double id, DateTime when, string person, object id8, string dept, string serials, int pin, int probe, int clip, string status) =>
        new object[] { id, when, null, "test@123", "Requester", when.Date, dept, person, id8, "Technician", "New", serials, "[\"Pin Type\",\"Probe Type\"]", (double)pin, (double)probe, (double)clip, status };

    /// <summary>A Jumper request workbook as the user's: one sheet with the table "Jumpers".</summary>
    public static void WriteRequests(string path, IList<object[]> rows) =>
        Xlsx.Write(path, new[] { new Xlsx.WSheet("Sheet1", RequestHeaders, rows, Table: "Jumpers") });

    /// <summary>A busier pair for the screenshots and the timing: <paramref name="count"/> tags and a dozen requests.</summary>
    public static void WriteBusy(string logPath, string requestPath, int count)
    {
        string[] names = { "Aisyah Rahman", "Benjamin Tan", "Chong Wei Ming", "Deepa Nair", "Elaine Goh", "Farid Ismail", "Grace Lim", "Hafiz Osman", "Irene Wong", "Jason Lee", "Kumar Pillai", "Lina Yusof" };
        string[] depts = { "Service", "New Installation", "Modernisation", "Quality Control" };
        string[] kinds = { "Pin Type", "Probe Type", "Clip Type" };
        string[] states = { "Issued", "Issued", "tag created", "Returned", "Replaced", "Resigned" };
        var rows = new List<object[]>();
        for (int i = 0; i < count; i++)
            rows.Add(LogRow(i >= count - 3 ? null : i + 1, Serials.At("JTQ40", i), names[i % names.Length], 12345600.0 + i * 7, depts[i % 4], kinds[i % 3],
                i == 20 ? "issued" : states[i % 6], i % 6 == 2 ? null : new DateTime(2026, 11, 1).AddDays(i % 40)));   // a few slips, as in a real log
        WriteLog(logPath, rows);
        var reqs = new List<object[]>();
        int next = 0;
        for (int i = 0; i < 12; i++)
        {
            bool done = i < 8, made = i == 8;
            int pin = i % 3 + 1, probe = i % 2, clip = i == 9 ? 1 : 0, total = pin + probe + clip;
            string serials = done || made ? SerialList.Format(Enumerable.Range(next, total).Select(k => Serials.At("JTQ40", k))) : "";
            if (done || made) next += total;
            reqs.Add(Request(i + 1, new DateTime(2026, 11, 3, 9, 30, 0).AddDays(i * 3), names[(i * 5) % names.Length], 30070700.0 + i, depts[i % 4],
                serials, pin, probe, clip, done ? "Completed" : made ? "tag created" : ""));
        }
        WriteRequests(requestPath, reqs);
    }
}

/// <summary>
/// The writer with real Excel, only on renamed copies of the user's workbooks (never the files themselves):
/// <c>CardStudio.exe --excel &lt;scratch dir&gt; &lt;Jumper log&gt; &lt;Jumper request&gt;</c>.
/// </summary>
static class ExcelTest
{
    static readonly List<string> log = new();
    static int failures;
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out int pid);
    static void Check(bool ok, string what) { log.Add((ok ? "PASS " : "FAIL ") + what); if (!ok) failures++; }

    public static int Run(string dir, string logSource, string requestSource)
    {
        Directory.CreateDirectory(dir);
        Storage.OverrideDir = Path.Combine(dir, "data");
        if (Directory.Exists(Storage.OverrideDir)) Directory.Delete(Storage.OverrideDir, true);
        var started = DateTime.Now;
        // Excel processes this test started (the person's own Excel, open before, is left alone)
        int OursRunning() => System.Diagnostics.Process.GetProcessesByName("EXCEL").Count(p => { try { return p.StartTime >= started.AddSeconds(-1); } catch { return false; } });
        string lp = Path.Combine(dir, "excel-test-log-copy.xlsx"), rp = Path.Combine(dir, "excel-test-request-copy.xlsx");
        File.Copy(logSource, lp, true); File.Copy(requestSource, rp, true);
        var w = ExcelWriter.Shared;
        ExcelWriter.TraceForTests = t => { lock (log) log.Add("INFO " + t); };
        try
        {
            var before = JumperLog.Load(lp, w);
            int count = before.Count;
            var next = before.NextSerials(2);
            var added = JumperWork.AddRows(lp, new[] { new JumperWork.NewRow("Excel Test", "30070737", "New Installation", "Pin Type"), new JumperWork.NewRow("Excel Test", "0042", "Service", "Probe Type") }, null, w, out var note);
            Xlsx.Forget(lp);
            var after = JumperLog.Load(lp, null);
            int a0 = after.Find(added[0]), a1 = after.Find(added[1]);
            Check(added.SequenceEqual(next) && after.Count == count + 2 && a0 == count && a1 == count + 1, $"Excel adds the rows at the end on the next serials ({string.Join(", ", added)}, {after.Count} rows)");
            Check(after.Text(a0, JumperLog.Status) == "tag created" && after.Raw(a0, JumperLog.Id8) is 30070737.0 && after.Raw(a1, JumperLog.Id8) is "0042"
                  && after.Text(a1, JumperLog.No) == Cells.Canon((double)(after.Rows[a1].Number - after.Sheet.HeaderRow)),
                $"the rows have the status, the 8ID as a number (a leading zero kept as text) and No = their place ({after.Text(a1, JumperLog.No)})");

            // typed values, each read back from the saved file
            var key = added[0];
            var tests = new (string Column, object Value, string Expect)[]
            {
                ("Name", "2-15", "2-15"), ("Dept", "- no power", "- no power"), ("Type", "1E5", "1E5"), ("Status", "50%", "50%"),
                ("8ID", "TRUE", "TRUE"), ("Name", "line one\nline two", "line one\nline two"), ("date", new DateTime(2026, 12, 15), "2026-12-15"), ("8ID", "0501234567", "0501234567"),
            };
            foreach (var (col, value, expect) in tests)
            {
                var cur = JumperLog.Load(lp, null);
                Xlsx.Forget(lp);
                cur = JumperLog.Load(lp, null);
                int at = cur.Find(key);
                int f = Array.FindIndex(JumperLog.Fields, x => Cells.Same(x, col));
                var res = w.Write(lp, cur.Sheet.Name, "Serial Number", new[] { new CellEdit(key, cur.Heading(f), cur.Raw(at, f), value) });
                Xlsx.Forget(lp);
                var back = JumperLog.Load(lp, null);
                var got = back.Text(back.Find(key), f);
                Check(res.Written.Count == 1 && got == expect, $"“{Cells.Canon(value).Replace("\n", "↵")}” goes into {col} and reads back the same ({got.Replace("\n", "↵")})");
            }
            var c1 = JumperLog.Load(lp, null);
            var conflict = w.Write(lp, c1.Sheet.Name, "Serial Number", new[] { new CellEdit(key, "Name", "not what is there", "x") });
            var missing = w.Write(lp, c1.Sheet.Name, "Serial Number", new[] { new CellEdit("NOPE999", "Name", "", "x") });
            var dupKey = c1.Sheet.Duplicates.FirstOrDefault();
            Check(conflict.Conflicts.Count == 1 && missing.Missing.Count == 1, "a cell holding something else is a conflict; a missing row is reported");
            if (dupKey != null)
                Check(w.Write(lp, c1.Sheet.Name, "Serial Number", new[] { new CellEdit(dupKey, "Status", "", "x") }).Duplicates.Count == 1, $"a serial on two rows ({dupKey}) is never written");

            // a request: Make tags marks it in the table
            var req = JumperRequests.Load(rp, null);
            var reqLog = JumperLog.Load(lp, null);
            var target = req.Rows.Last(r => req.Total(r) > 0 && SerialList.Parse(req.SerialText(r)).All(x => reqLog.Find(x) < 0));
            int want = req.Total(target);
            var made = JumperWork.MakeTags(lp, rp, target.Key, null, w, out var makeNote);
            Xlsx.Forget(rp); Xlsx.Forget(lp);
            var req2 = JumperRequests.Load(rp, null);
            var t2 = req2.Find(target.Key);
            Check(made.Count == want && req2.Status(t2) == req2.Spelling("tag created") && SerialList.Parse(req2.SerialText(t2)).SequenceEqual(made) && req2.Rows.Count == req.Rows.Count,
                $"Make tags for request {target.Key}: {made.Count} tags, the request's Status and Serial Number written in its table ({req2.Status(t2)}, {req2.SerialText(t2)}){(string.IsNullOrEmpty(makeNote) ? "" : " " + makeNote)}");
            var lg = JumperLog.Load(lp, null);
            Pending.Add(JumperWork.PrintedChanges(lg, req2, made.Select(lg.Find).ToList(), DateTime.Today));
            var fl = Pending.Flush(w);
            Xlsx.Forget(rp); Xlsx.Forget(lp);
            var req3 = JumperRequests.Load(rp, null);
            Check(fl.Problems.Count == 0 && req3.Status(req3.Find(target.Key)) == req3.Spelling("Completed"), $"printing them makes them Issued and the request Completed ({Pending.Describe(fl)})");

            // a table with prepared rows (numbered, nothing else) and Excel's own lists: the rows are filled first, then added
            {
                var pp = Path.Combine(dir, "excel-test-prepared.xlsx");
                Xlsx.Write(pp, new[]
                {
                    new Xlsx.WSheet("Serial Number", JumperFixtures.LogHeaders, new List<object[]>
                    {
                        JumperFixtures.LogRow(1, "JTR54", "Ann", 1.0, "Service", "Pin Type", "Issued", null), JumperFixtures.LogRow(2, "JTR55", "Bo", 2.0, "Service", "Pin Type", "Issued", null),
                        new object[] { 3.0, null, null, null, null, null, null, null }, new object[] { 4.0, null, null, null, null, null, null, null },
                    }, Table: "Tags", Lists: SelfTestExcel.Lists),
                    new Xlsx.WSheet("Data", new[] { "Kind", "Day" }, new List<object[]> { new object[] { "Pin Type", "Mon" }, new object[] { "Clip Type", "Tue" } }),
                    new Xlsx.WSheet("States sheet", new[] { "State" }, new List<object[]> { new object[] { "Tag Created" }, new object[] { "Issued" } }, Table: "States"),
                }, names: new() { ["Kinds"] = "Data!$A$2:$A$9" });
                var put = JumperWork.AddRows(pp, Enumerable.Repeat(new JumperWork.NewRow("Di", "0042", "Service", "Clip Type"), 3).ToList(), null, w, out var putNote);
                Xlsx.Forget(pp);
                var pl = JumperLog.Load(pp, null);
                Check(putNote == null && string.Join(",", pl.Rows.Select(r => $"{r.Number}:{r.Key}")) == "2:JTR54,3:JTR55,4:JTR56,5:JTR57,6:JTR58" && string.Join("", pl.Rows.Select(r => Cells.Canon(r.Values[0]))) == "12345",
                    $"new tags fill the prepared rows of the table, then go under them ({string.Join(", ", pl.Rows.Select(r => $"row {r.Number} {r.Key} No {Cells.Canon(r.Values[0])}"))}) {putNote}");
                Check(pl.Text(2, JumperLog.Status) == "Tag Created" && pl.Offered(JumperLog.Type).SequenceEqual(new[] { "Pin Type", "Clip Type" }), "the lists saved by Excel itself are read, and the Status is spelled as its list spells it");
            }

            // open in Excel as a person would: typing not yet saved is read live, and a write goes into the open workbook
            w.Stop();
            Thread.Sleep(3000);
            log.Add($"INFO Excel started by the test still running after the writer stopped: {OursRunning()}");
            {
                Thread.Sleep(1500);
                dynamic app = Activator.CreateInstance(Type.GetTypeFromProgID("Excel.Application"));
                app.Visible = false; app.DisplayAlerts = false;
                GetWindowThreadProcessId(new IntPtr((int)app.Hwnd), out int testExcel);
                dynamic wb = app.Workbooks.Open(lp, 0, false);
                try
                {
                    var disk = JumperLog.Load(lp, null);
                    int at = disk.Find(key);
                    int row = disk.Rows[at].Number, col = disk.Sheet.Columns[disk.Cols[JumperLog.Dept]].Index;
                    wb.Worksheets[disk.Sheet.Name].Cells[row, col].Value2 = "Typed, not saved";
                    var live = JumperLog.Load(lp, w);
                    bool same = live.Count == disk.Count && Enumerable.Range(0, disk.Count).All(i => i == at || Enumerable.Range(0, JumperLog.Fields.Length).All(f => live.Text(i, f) == disk.Text(i, f)));
                    Check(live.Live && live.Text(at, JumperLog.Dept) == "Typed, not saved" && same, "a workbook open in Excel is read as Excel holds it, unsaved typing included, and matches the file everywhere else");
                    var res = w.Write(lp, disk.Sheet.Name, "Serial Number", new[] { new CellEdit(key, "Name", live.Raw(at, JumperLog.Name), "Written into the open book") });
                    string inExcel = wb.Worksheets[disk.Sheet.Name].Cells[row, disk.Sheet.Columns[disk.Cols[JumperLog.Name]].Index].Value2;
                    Check(res.Written.Count == 1 && inExcel == "Written into the open book", "a write goes into the workbook open in Excel");
                    var right = JumperLog.Load(lp, w);   // within the live read's 3 s, the file not saved
                    Check(right.Live && right.Text(right.Find(key), JumperLog.Name) == "Written into the open book", "the next read right after a write shows it (the live read isn't kept from before)");
                    Check(ExcelWriter.IsOpenInExcel(lp) && !ExcelWriter.IsOpenInExcel(rp), "the page knows which workbook is open in Excel without asking Excel");
                }
                finally
                {
                    wb.Close(false);
                    app.Quit();
                    System.Runtime.InteropServices.Marshal.FinalReleaseComObject(wb);
                    System.Runtime.InteropServices.Marshal.FinalReleaseComObject(app);
                    wb = null; app = null;
                    GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
                    try { using var p = System.Diagnostics.Process.GetProcessById(testExcel); if (!p.WaitForExit(5000)) p.Kill(); } catch (ArgumentException) { }
                }
                log.Add($"INFO after the test's own Excel quit: {OursRunning()}");
                w.Stop();
                var until = DateTime.Now.AddSeconds(20);
                while (DateTime.Now < until && OursRunning() > 0) Thread.Sleep(500);
                Check(OursRunning() == 0, $"no Excel started by the test is left running afterwards ({OursRunning()})");
            }
        }
        catch (Exception ex) { Check(false, "crashed: " + ex); }
        finally { w.Stop(); }
        log.Add(failures == 0 ? "ALL PASSED" : $"{failures} FAILED");
        File.WriteAllLines(Path.Combine(dir, "excel.log"), log);
        return failures == 0 ? 0 : 1;
    }
}
