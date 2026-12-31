using CardStudio.Render;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

namespace CardStudio.Model.Excel;

/// <summary>Excel is busy (someone typing in a cell, a dialog open) or the workbook is in use without co-authoring:
/// try again in a while.</summary>
public class LockedException : Exception { public LockedException(string message) : base(message) { } }

/// <summary>Excel took too long, but had already started the change: it may still be made. Check before trying
/// again (a waiting change stays waiting; added rows may appear).</summary>
public sealed class StillWorkingException : LockedException { public StillWorkingException(string message) : base(message) { } }

/// <summary>A cell to change: the row's key, the column's heading, the value the user saw and the value wanted.</summary>
public sealed record CellEdit(string Key, string Column, object Was, object Value);

public sealed class WriteResult
{
    public List<(CellEdit Edit, object Stored)> Written = new();
    public List<(CellEdit Edit, string Now)> Conflicts = new();
    public List<CellEdit> Missing = new(), Formulas = new(), Duplicates = new(), Altered = new();
    public string Note;
    public bool Clean => Conflicts.Count == 0 && Missing.Count == 0 && Formulas.Count == 0 && Duplicates.Count == 0 && Altered.Count == 0;
}

public sealed class AppendResult
{
    /// <summary>The keys of the rows added, with their row numbers.</summary>
    public List<(string Key, int Row)> Added = new();
    /// <summary>Keys already in the sheet: then nothing is added.</summary>
    public List<string> Taken = new();
    /// <summary>Cells Excel stored differently from what was asked (each is read back): "JTR54 Name".</summary>
    public List<string> Altered = new();
    public string Note;
}

/// <summary>The only way the app changes a workbook (tests swap in a fake that writes the file).</summary>
public interface IBookWriter
{
    /// <summary>The workbook as Excel on this PC holds it, when it is open there; null otherwise.</summary>
    XBook ReadLive(string path, XBook disk, string keyHeading);
    WriteResult Write(string path, string sheet, string keyHeading, IReadOnlyList<CellEdit> edits);
    /// <summary>Adds rows at the end of the sheet, first into empty rows prepared there (numbered, formulas ready, nothing else). When any key is already there nothing is added (<see cref="AppendResult.Taken"/>).
    /// <paramref name="numberHeading"/> gets each row's position under the header row (1, 2, 3 …).</summary>
    AppendResult Append(string path, string sheet, string keyHeading, IReadOnlyList<IReadOnlyDictionary<string, object>> rows, string numberHeading);
}

/// <summary>
/// Writes through Excel (COM), so OneDrive co-authoring merges our change with other people's: the workbook already
/// open in Excel on this PC, else our own hidden Excel (closed after a minute without work). One STA thread does all
/// the work; every written cell is read back.
/// </summary>
public sealed class ExcelWriter : IBookWriter
{
    public static readonly ExcelWriter Shared = new();

    readonly BlockingCollection<Action> jobs = new();
    Thread thread;
    dynamic app;
    /// <summary>The process of our hidden Excel, to make sure it is gone after it was told to quit.</summary>
    int appProcess;
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out int pid);
    /// <summary>The workbooks our hidden Excel has open, by full path.</summary>
    readonly Dictionary<string, object> ours = new(StringComparer.OrdinalIgnoreCase);
    DateTime lastUse;
    System.Threading.Timer idle;
    readonly object startLock = new();

    void Start()
    {
        lock (startLock)
        {
            if (thread != null) return;
            thread = new Thread(() =>
            {
                foreach (var job in jobs.GetConsumingEnumerable())
                {
                    job();
                    GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
                }
            }) { IsBackground = true, Name = "Excel" };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            idle = new System.Threading.Timer(_ => { if (app != null && DateTime.Now - lastUse > TimeSpan.FromSeconds(60)) jobs.Add(CloseOurs); }, null, 15000, 15000);
            AppDomain.CurrentDomain.ProcessExit += (s, e) => Stop();
            Application.ApplicationExit += (s, e) => Stop();
        }
    }

    /// <summary>Closes our hidden Excel (the user's own Excel is left alone).</summary>
    public void Stop()
    {
        if (thread == null || jobs.IsAddingCompleted) return;
        try { Run(() => { CloseOurs(); return 0; }, TimeSpan.FromSeconds(10)); } catch { }
    }

    T Run<T>(Func<T> job, TimeSpan? wait = null)
    {
        Start();
        T result = default; Exception error = null;
        var done = new ManualResetEventSlim();
        int state = 0;   // 0 waiting, 1 started, 2 given up before it started
        jobs.Add(() =>
        {
            if (Interlocked.CompareExchange(ref state, 1, 0) != 0) { done.Dispose(); return; }
            try { result = job(); }
            catch (COMException ex) { CloseOurs(); error = new LockedException("Excel is busy (a cell being typed in, or a dialog open). " + ex.Message); }
            catch (InvalidCastException ex) { CloseOurs(); error = new LockedException("Excel is busy: " + ex.Message); }
            catch (Exception ex) { error = ex; }
            finally { lastUse = DateTime.Now; try { done.Set(); } catch (ObjectDisposedException) { } }
        });
        if (!done.Wait(wait ?? TimeSpan.FromMinutes(3)))
        {
            // not started yet: it never will be, so nothing was changed; started: Excel may still make the change
            if (Interlocked.CompareExchange(ref state, 2, 0) == 0) throw new LockedException("Excel did not answer in time.");
            throw new StillWorkingException("Excel is taking a long time and may still make this change.");
        }
        done.Dispose();
        if (error != null) ExceptionDispatchInfo.Capture(error).Throw();
        return result;
    }

    /// <summary>Tests: what closing our Excel did.</summary>
    public static Action<string> TraceForTests;

    void CloseOurs()
    {
        TraceForTests?.Invoke($"close: {ours.Count} ours, app {(app == null ? "none" : "running")}");
        foreach (var b in ours.Values)
        {
            try { ((dynamic)b).Close(false); } catch (Exception ex) { TraceForTests?.Invoke("close book: " + ex.Message); }
            try { Marshal.FinalReleaseComObject(b); } catch { }
        }
        ours.Clear();
        if (app != null)
        {
            // quit only an Excel that holds nothing else (a workbook someone opened in it stays open, shown)
            try
            {
                int left = (int)app.Workbooks.Count;
                TraceForTests?.Invoke($"workbooks left: {left}");
                if (left == 0) app.Quit();
                else { app.ScreenUpdating = true; app.Visible = true; appProcess = 0; }   // someone opened a workbook in it: it is theirs now
            }
            catch (Exception ex) { TraceForTests?.Invoke("quit: " + ex.Message); }
            try { Marshal.FinalReleaseComObject(app); } catch { }
            app = null;
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            // Excel sometimes stays running after Quit, hidden, with nothing open: end the one we started
            if (appProcess > 0)
            {
                try
                {
                    using var p = System.Diagnostics.Process.GetProcessById(appProcess);
                    if (!p.WaitForExit(5000) && p.ProcessName.Equals("EXCEL", StringComparison.OrdinalIgnoreCase))
                    {
                        TraceForTests?.Invoke("still running after Quit: ended");
                        p.Kill();
                    }
                }
                catch (ArgumentException) { }   // already gone
                catch (Exception ex) { TraceForTests?.Invoke("end: " + ex.Message); }
                appProcess = 0;
            }
        }
    }

    public static bool ExcelInstalled => Type.GetTypeFromProgID("Excel.Application") != null;

    // ── Finding the workbook ──

    [DllImport("ole32.dll")] static extern int GetRunningObjectTable(int reserved, out IRunningObjectTable rot);
    [DllImport("ole32.dll")] static extern int CreateBindCtx(int reserved, out IBindCtx ctx);

    /// <summary>The workbook open in some Excel on this PC: Excel registers each open workbook in the running object
    /// table under its full path. A OneDrive file shows its https address: then the same file name, and it must have
    /// <paramref name="sheets"/> too, so another workbook of that name is never taken for ours.</summary>
    static dynamic FindOpen(string path, IReadOnlyCollection<string> sheets)
    {
        var full = Path.GetFullPath(path);
        var name = Path.GetFileName(path);
        if (GetRunningObjectTable(0, out var rot) != 0) return null;
        CreateBindCtx(0, out var ctx);
        rot.EnumRunning(out var en);
        var m = new IMoniker[1];
        object exact = null, byName = null;
        try
        {
            while (exact == null && en.Next(1, m, IntPtr.Zero) == 0)
            {
                try
                {
                    string dn;
                    try { m[0].GetDisplayName(ctx, null, out dn); } catch { continue; }
                    bool same = string.Equals(dn, full, StringComparison.OrdinalIgnoreCase);
                    bool sameName = !same && byName == null && dn.StartsWith("http", StringComparison.OrdinalIgnoreCase)
                                    && Uri.UnescapeDataString(dn).Replace('\\', '/').EndsWith("/" + name, StringComparison.OrdinalIgnoreCase);
                    if (!same && !sameName) continue;
                    rot.GetObject(m[0], out var o);
                    if (!IsWorkbook(o)) { if (o != null && Marshal.IsComObject(o)) Marshal.ReleaseComObject(o); continue; }
                    if (same) exact = o;
                    else if (HasSheets(o, sheets)) byName = o;
                    else Marshal.ReleaseComObject(o);
                }
                finally { if (m[0] != null) { Marshal.ReleaseComObject(m[0]); m[0] = null; } }
            }
        }
        finally
        {
            Marshal.ReleaseComObject(en); Marshal.ReleaseComObject(ctx); Marshal.ReleaseComObject(rot);
        }
        if (exact != null && byName != null) Marshal.ReleaseComObject(byName);
        return exact ?? byName;
    }

    static bool IsWorkbook(object o)
    {
        try { dynamic d = o; string n = d.FullName; object s = d.Worksheets; return n != null && s != null; } catch { return false; }
    }

    static bool HasSheets(object o, IReadOnlyCollection<string> sheets)
    {
        var have = new List<string>();
        dynamic book = o;
        foreach (dynamic ws in book.Worksheets) have.Add((string)ws.Name);
        return HasSheets(have, sheets);
    }

    internal static bool HasSheets(IReadOnlyCollection<string> have, IReadOnlyCollection<string> want) => want.All(s => have.Any(h => Cells.Same(h, s)));

    (dynamic Book, bool Ours) Open(string path, string sheet)
    {
        var full = Path.GetFullPath(path);
        if (ours.TryGetValue(full, out var mine)) return (mine, true);
        var open = FindOpen(path, new[] { sheet });
        if (open != null)
        {
            if ((bool)open.ReadOnly) throw new LockedException($"{Path.GetFileName(path)} is open read-only in Excel. Click Enable Editing there (or close it), then try again.");
            return (open, false);
        }
        if (app == null)
        {
            var type = Type.GetTypeFromProgID("Excel.Application") ?? throw new UserError("Microsoft Excel is not installed on this computer, so the workbook can be read but not changed here.");
            app = Activator.CreateInstance(type);
            app.Visible = false; app.DisplayAlerts = false; app.ScreenUpdating = false;
            try { GetWindowThreadProcessId(new IntPtr((int)app.Hwnd), out appProcess); } catch { appProcess = 0; }
            try { app.AskToUpdateLinks = false; } catch { }
        }
        dynamic book = app.Workbooks.Open(full, 0, false);
        if ((bool)book.ReadOnly)
        {
            try { book.Close(false); } catch { }
            throw new LockedException($"{Path.GetFileName(path)} is in use by someone else (opened without co-authoring). Try again when they close it.");
        }
        ours[full] = book;
        return (book, true);
    }

    static dynamic SheetOf(object bookObject, string name)
    {
        dynamic book = bookObject;
        foreach (dynamic ws in book.Worksheets)
            if (Cells.Same((string)ws.Name, name)) return ws;
        return null;
    }

    // ── Where a sheet's rows are (the same rule as the reader) ──

    sealed class Layout
    {
        public int HeaderRow, LastRow;
        public dynamic Table;
        public Dictionary<string, int> Cols = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, List<int>> Rows = new();
        public int Col(string heading) => Cols.TryGetValue(Cells.Heading(heading), out var c) ? c : -1;
    }

    static object[,] Grid(object v)
    {
        if (v is object[,] a) return a;
        var one = (object[,])Array.CreateInstance(typeof(object), new[] { 1, 1 }, new[] { 1, 1 });
        one[1, 1] = v;
        return one;
    }

    static Layout Locate(object sheetObject, string key)
    {
        dynamic ws = sheetObject;
        var lay = new Layout();
        int firstCol = 1, keyCol = -1;
        object[,] heads = null;
        foreach (dynamic lo in ws.ListObjects)
        {
            dynamic hdr = lo.HeaderRowRange;
            object[,] h = Grid((object)hdr.Value2);
            for (int c = 1; c <= h.GetLength(1); c++)
                if (Cells.Same(Cells.Canon(h[1, c]), key))
                {
                    lay.Table = lo; lay.HeaderRow = (int)hdr.Row; firstCol = (int)hdr.Column; heads = h;
                    dynamic body = lo.DataBodyRange;
                    lay.LastRow = body == null ? lay.HeaderRow : (int)body.Row + (int)body.Rows.Count - 1;
                    break;
                }
            if (lay.Table != null) break;
        }
        if (lay.Table == null)
        {
            dynamic used = ws.UsedRange;
            int r0 = (int)used.Row, c0 = (int)used.Column;
            object[,] all = Grid((object)used.Value2);
            int rows = all.GetLength(0), cols = all.GetLength(1);
            bool Filled(int r) { for (int c = 1; c <= cols; c++) if (Cells.Canon(all[r, c]) != "") return true; return false; }
            var filled = Enumerable.Range(1, rows).Where(Filled).ToList();
            if (filled.Count == 0) { lay.HeaderRow = r0; lay.LastRow = r0; return lay; }
            int hr = filled.Take(20).FirstOrDefault(r => Enumerable.Range(1, cols).Any(c => Cells.Same(Cells.Canon(all[r, c]), key)), filled[0]);
            lay.HeaderRow = r0 + hr - 1;
            lay.LastRow = r0 + filled.Last() - 1;
            firstCol = c0;
            heads = (object[,])Array.CreateInstance(typeof(object), new[] { 1, cols }, new[] { 1, 1 });
            for (int c = 1; c <= cols; c++) heads[1, c] = all[hr, c];
        }
        for (int c = 1; c <= heads.GetLength(1); c++)
        {
            var h = Cells.Heading(Cells.Canon(heads[1, c]));
            if (h != "" && !lay.Cols.ContainsKey(h)) lay.Cols[h] = firstCol + c - 1;
            if (Cells.Same(h, key)) keyCol = firstCol + c - 1;
        }
        if (keyCol > 0 && lay.LastRow > lay.HeaderRow)
        {
            object[,] keys = Grid((object)ws.Range(ws.Cells[lay.HeaderRow + 1, keyCol], ws.Cells[lay.LastRow, keyCol]).Value2);
            for (int i = 1; i <= keys.GetLength(0); i++)
            {
                string k = Cells.KeyOf(keys[i, 1]);
                if (k == "") continue;
                if (!lay.Rows.TryGetValue(k, out var list)) lay.Rows[k] = list = new List<int>();
                list.Add(lay.HeaderRow + i);
            }
        }
        return lay;
    }

    // ── Values as Canon sees them ──

    static string ErrorText(int code) => code switch
    {
        -2146826281 => "#DIV/0!", -2146826246 => "#N/A", -2146826259 => "#NAME?", -2146826288 => "#NULL!",
        -2146826252 => "#NUM!", -2146826265 => "#REF!", -2146826273 => "#VALUE!", _ => "#ERROR",
    };

    static string CellCanon(object cellObject, int shift)
    {
        dynamic cell = cellObject;
        object v = cell.Value2;
        if (v is double d)
        {
            object nf = cell.NumberFormat;
            if (nf is string code && Cells.IsDateCode(code) && d > 0 && d < 2958466) return Cells.Canon(Xlsx.FromSerial(d, shift > 0));
            return Cells.Canon(d);
        }
        if (v is int err) return ErrorText(err);
        return Cells.Canon(v);
    }

    /// <summary>Stores a value typed: dates as dates, numbers as numbers, text as text (Excel must not turn "2-15" into
    /// a date). Returns what it stored.</summary>
    static object Put(object cellObject, object value, int shift)
    {
        dynamic cell = cellObject;
        if (value == null || value is string { Length: 0 } || (value is string s0 && s0.Trim() == "")) { cell.ClearContents(); return null; }
        if (value is DateTime d)
        {
            object nf = cell.NumberFormat;
            if (!(nf is string code && Cells.IsDateCode(code))) cell.NumberFormat = d.TimeOfDay == TimeSpan.Zero ? "dd mmm yyyy" : "dd mmm yyyy hh:mm";
            cell.Value2 = d.ToOADate() - shift;
            return d;
        }
        if (value is double or int or long or bool) { cell.Value2 = value; return value; }
        var s = Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture).Trim();
        if (Cells.PlainNumber(s) && (string)(cell.NumberFormat as string) != "@")
        {
            var n = double.Parse(s, System.Globalization.CultureInfo.InvariantCulture);
            cell.Value2 = n;
            return n;
        }
        if (cell.NumberFormat as string == "@") { cell.Value2 = s; return s; }
        if (s.Length > 0 && s[0] is '=' or '@' or '+' or '-') { cell.Value2 = "'" + s; return s; }
        cell.Value2 = s;
        if (CellCanon(cell, shift) != Cells.Canon(s)) cell.Value2 = "'" + s;
        return s;
    }

    static void Save(object bookObject, bool ours, bool wasSaved, Action<string> note)
    {
        dynamic book = bookObject;
        if (ours) { book.Save(); return; }
        bool auto = false;
        try { auto = (bool)book.AutoSaveOn; } catch { }
        if (auto) return;
        if (wasSaved) book.Save();
        else note($"Saved when you save {Path.GetFileName((string)book.FullName)} in Excel.");
    }

    // ── IBookWriter ──

    public WriteResult Write(string path, string sheet, string keyHeading, IReadOnlyList<CellEdit> edits) => Run(() =>
    {
        var res = new WriteResult();
        var (book, ours) = Open(path, sheet);
        bool wasSaved = ours || (bool)book.Saved;
        int shift = (bool)book.Date1904 ? 1462 : 0;
        dynamic ws = SheetOf(book, sheet);
        if (ws == null) { res.Missing.AddRange(edits); return res; }
        Layout lay = Locate(ws, keyHeading);
        bool changed = false;
        foreach (var e in edits)
        {
            int col = lay.Col(e.Column);
            if (col < 0 || !lay.Rows.TryGetValue(Cells.KeyOf(e.Key), out var rows)) { res.Missing.Add(e); continue; }
            if (rows.Count > 1) { res.Duplicates.Add(e); continue; }
            dynamic cell = ws.Cells[rows[0], col];
            if ((bool)cell.HasFormula) { res.Formulas.Add(e); continue; }
            string now = CellCanon(cell, shift), want = Cells.Canon(e.Value);
            if (now == want) { res.Written.Add((e, e.Value)); continue; }
            if (now != Cells.Canon(e.Was)) { res.Conflicts.Add((e, now)); continue; }
            var stored = Put(cell, e.Value, shift);
            changed = true;
            if (CellCanon(cell, shift) != Cells.Canon(stored)) res.Altered.Add(e);
            else res.Written.Add((e, stored));
        }
        if (changed) Save((object)book, ours, wasSaved, n => res.Note = n);
        Forget(path);
        return res;
    });

    public AppendResult Append(string path, string sheet, string keyHeading, IReadOnlyList<IReadOnlyDictionary<string, object>> rows, string numberHeading) => Run(() =>
    {
        var res = new AppendResult();
        var (book, ours) = Open(path, sheet);
        bool wasSaved = ours || (bool)book.Saved;
        int shift = (bool)book.Date1904 ? 1462 : 0;
        dynamic ws = SheetOf(book, sheet) ?? throw new UserError($"The sheet “{sheet}” is not in {Path.GetFileName(path)} any more.");
        Layout lay = Locate(ws, keyHeading);
        foreach (var r in rows)
            if (r.TryGetValue(keyHeading, out var k) && lay.Rows.ContainsKey(Cells.KeyOf(k))) res.Taken.Add(Cells.Canon(k));
        if (res.Taken.Count > 0) return res;
        int numberCol = numberHeading == null ? -1 : lay.Col(numberHeading);
        var prepared = Prepared(ws, lay, keyHeading, rows.SelectMany(r => r.Keys));
        foreach (var r in rows)
        {
            int at;
            if (prepared.Count > 0) at = prepared.Dequeue();
            else if (lay.Table != null) { dynamic lr = lay.Table.ListRows.Add(); at = (int)lr.Range.Row; }
            else at = lay.LastRow + 1;
            lay.LastRow = Math.Max(lay.LastRow, at);
            void Set(int col, string heading, object value)
            {
                dynamic cell = ws.Cells[at, col];
                if ((bool)cell.HasFormula) return;
                object stored = Put(cell, value, shift);
                if (CellCanon(cell, shift) != Cells.Canon(stored)) res.Altered.Add($"{Cells.Canon(r[keyHeading])} {heading}");
            }
            foreach (var (heading, value) in r)
                if (lay.Col(heading) is var col && col > 0) Set(col, heading, value);
            if (numberCol > 0) Set(numberCol, numberHeading, (double)(at - lay.HeaderRow));
            res.Added.Add((Cells.Canon(r[keyHeading]), at));
        }
        Save((object)book, ours, wasSaved, n => res.Note = n);
        Forget(path);
        return res;
    });

    /// <summary>The empty rows prepared under the last row that has a key: nothing in the key's column or in any column
    /// to be written (a number, a formula or a format may be there).</summary>
    static Queue<int> Prepared(object sheetObject, Layout lay, string keyHeading, IEnumerable<string> headings)
    {
        dynamic ws = sheetObject;
        var free = new Queue<int>();
        int from = lay.Rows.Count == 0 ? lay.HeaderRow + 1 : lay.Rows.Values.Max(r => r.Max()) + 1;
        if (from > lay.LastRow) return free;
        var cols = headings.Append(keyHeading).Select(lay.Col).Where(c => c > 0).Distinct().ToList();
        int minC = cols.Min(), maxC = cols.Max();
        object[,] body = Grid((object)ws.Range(ws.Cells[from, minC], ws.Cells[lay.LastRow, maxC]).Value2);
        for (int i = 1; i <= body.GetLength(0); i++)
            if (cols.All(c => Cells.Canon(body[i, c - minC + 1]) == "")) free.Enqueue(from + i - 1);
        return free;
    }

    readonly ConcurrentDictionary<string, XBook> liveCache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Forgets the live reads of a workbook just written, so the next read shows the change (Excel with AutoSave
    /// doesn't change the file on disk at once, so its stamp can't tell).</summary>
    void Forget(string path)
    {
        var full = Path.GetFullPath(path) + "|";
        foreach (var k in liveCache.Keys) if (k.StartsWith(full, StringComparison.OrdinalIgnoreCase)) liveCache.TryRemove(k, out _);
    }

    /// <summary>Whether some Excel on this PC has the workbook open (its name in the running object table): cheap, no
    /// Excel call, safe from any thread.</summary>
    public static bool IsOpenInExcel(string path)
    {
        if (string.IsNullOrEmpty(path)) return false;
        string full, name;
        try { full = Path.GetFullPath(path); name = Path.GetFileName(path); } catch { return false; }
        if (GetRunningObjectTable(0, out var rot) != 0) return false;
        IBindCtx ctx = null; IEnumMoniker en = null;
        try
        {
            CreateBindCtx(0, out ctx);
            rot.EnumRunning(out en);
            var m = new IMoniker[1];
            while (en.Next(1, m, IntPtr.Zero) == 0)
            {
                try
                {
                    string dn;
                    try { m[0].GetDisplayName(ctx, null, out dn); } catch { continue; }
                    if (string.Equals(dn, full, StringComparison.OrdinalIgnoreCase)) return true;
                    if (dn.StartsWith("http", StringComparison.OrdinalIgnoreCase) && Uri.UnescapeDataString(dn).Replace('\\', '/').EndsWith("/" + name, StringComparison.OrdinalIgnoreCase)) return true;
                }
                finally { if (m[0] != null) { Marshal.ReleaseComObject(m[0]); m[0] = null; } }
            }
            return false;
        }
        catch { return false; }
        finally
        {
            if (en != null) Marshal.ReleaseComObject(en);
            if (ctx != null) Marshal.ReleaseComObject(ctx);
            Marshal.ReleaseComObject(rot);
        }
    }

    public XBook ReadLive(string path, XBook disk, string keyHeading)
    {
        if (!IsOpenInExcel(path)) return null;
        var key = Path.GetFullPath(path) + "|" + keyHeading;
        if (liveCache.TryGetValue(key, out var hit) && DateTime.Now - hit.ReadAt < TimeSpan.FromSeconds(3) && hit.Stamp == disk.Stamp) return hit;
        var book = Run(() =>
        {
            dynamic wb = FindOpen(path, disk.Sheets.Select(s => s.Name).ToList());
            if (wb == null) return (XBook)null;
            int shift = (bool)wb.Date1904 ? 1462 : 0;
            var live = new XBook { Path = disk.Path, Live = true, Stamp = disk.Stamp, Size = disk.Size };
            foreach (var ds in disk.Sheets)
            {
                dynamic ws = SheetOf(wb, ds.Name);
                if (ws == null) continue;
                Layout lay = Locate(ws, keyHeading);
                var sheet = new XSheet { Name = ds.Name, HeaderRow = lay.HeaderRow, Table = ds.Table, KeyHeading = keyHeading };
                foreach (var c in ds.Columns)
                {
                    int at = lay.Col(c.Name);
                    if (at > 0) sheet.Columns.Add(new XColumn { Name = c.Name, Index = at, Formula = c.Formula, IsDate = c.IsDate, Choices = c.Choices });
                }
                if (sheet.Columns.Count == 0 || lay.LastRow <= lay.HeaderRow) { sheet.Finish(); live.Sheets.Add(sheet); continue; }
                int minC = sheet.Columns.Min(c => c.Index), maxC = sheet.Columns.Max(c => c.Index);
                object[,] body = Grid((object)ws.Range(ws.Cells[lay.HeaderRow + 1, minC], ws.Cells[lay.LastRow, maxC]).Value2);
                var diskByRow = ds.Rows.ToDictionary(r => r.Number);
                for (int i = 1; i <= body.GetLength(0); i++)
                {
                    int rn = lay.HeaderRow + i;
                    diskByRow.TryGetValue(rn, out var dr);
                    var values = new object[sheet.Columns.Count];
                    bool any = false;
                    for (int c = 0; c < sheet.Columns.Count; c++)
                    {
                        object v = body[i, sheet.Columns[c].Index - minC + 1];
                        if (v is int err) v = ErrorText(err);
                        if (v is double d)
                        {
                            int dc = ds.Col(sheet.Columns[c].Name);
                            object was = dr != null && dc >= 0 ? dr.Values[dc] : null;
                            bool isDate = was is DateTime wd ? Math.Abs(wd.ToOADate() - (d + shift)) < 1e-6 || IsDateCell(ws, rn, sheet.Columns[c].Index)
                                : was is double wn && wn == d ? false
                                : sheet.Columns[c].IsDate || IsDateCell(ws, rn, sheet.Columns[c].Index);
                            if (isDate && d > 0 && d < 2958466) v = Xlsx.FromSerial(d, shift > 0);
                        }
                        values[c] = v;
                        if (Cells.Canon(v) != "") any = true;
                    }
                    if (any) sheet.Rows.Add(new XRow { Number = rn, Values = values });
                }
                sheet.Finish();
                live.Sheets.Add(sheet);
            }
            return live;
        }, TimeSpan.FromSeconds(30));
        if (book != null) liveCache[key] = book;
        return book;
    }

    static bool IsDateCell(object sheetObject, int row, int col)
    {
        dynamic ws = sheetObject;
        object nf = ws.Cells[row, col].NumberFormat;
        return nf is string code && Cells.IsDateCode(code);
    }
}
