using System.Globalization;
using CardStudio.Model;
using CardStudio.Model.Excel;
using CardStudio.Render;

namespace CardStudio.UI;

/// <summary>
/// The Database page over the two shared workbooks (<see cref="Jumpers"/>): the Jumper log (every tag with its serial
/// number) and the Jumper requests. The workbooks are the master copy: the page reads them (through Excel while they
/// are open on this PC), and every change goes into them through Excel, checked against what was on screen. Changes
/// waiting for Excel show in amber. Print these cards prints chosen log rows; the ones that print correctly become
/// "Issued" with today's date, and a request whose tags are all issued becomes "Completed".
/// </summary>
public class DatabaseForm : GlassForm
{
    readonly Settings settings;
    readonly IBookWriter writer;
    readonly Action<IWin32Window, DataSource, Action<IReadOnlyList<int>>> print;
    public JumperLog Log { get; private set; }
    public JumperRequests Requests { get; private set; }
    string logProblem, requestProblem;

    readonly Segmented tabs;
    readonly SmoothGrid grid, requestGrid;
    readonly Caption summary, status;
    readonly TextBox search, name, employee, serial, from, to, requestSearch;
    readonly ChoiceBox dept, type, state;
    readonly Segmented requestShow;
    readonly FlatButton clear, printRows, addRows, makeTags, printTags, workbooksButton;
    readonly List<Control> logControls = new(), requestControls = new();
    readonly System.Windows.Forms.Timer filterTimer = new() { Interval = 200 }, refreshTimer = new() { Interval = 15000 }, retryTimer = new() { Interval = 60000 };
    /// <summary>Looks again shortly after a workbook file changes (OneDrive replaces it in several steps); the 15 s check stays for a missed one.</summary>
    readonly System.Windows.Forms.Timer changedTimer = new() { Interval = 1500 };
    readonly List<FileSystemWatcher> watchers = new();
    string watched;
    readonly ToolTip tips = new();
    List<int> shown = new();
    List<XRow> shownRequests = new();
    Dictionary<(string Key, string Column), string> overlay = new();
    bool filling, loading, flushing, flushAgain, reloadAgain;
    /// <summary>Reads are numbered as they start: a read that started before the one on screen is never shown.</summary>
    long readSeq, appliedSeq;
    const string All = "All";

    /// <summary>Tests: writes and reads happen at once on the calling thread.</summary>
    public static bool RunNowForTests;
    /// <summary>Opens the Workbooks dialog when no workbook is chosen yet (off in tests).</summary>
    public static bool AskForWorkbooks = true;

    public string LogPath => settings.ThisPc.LogBook ?? "";
    public string RequestPath => settings.ThisPc.RequestBook ?? "";

    /// <param name="print">Opens the print dialog with rows to print; the callback gets the rows (0-based, in the
    /// rows given) that printed correctly, wherever they are in the run.</param>
    public DatabaseForm(Action<IWin32Window, DataSource, Action<IReadOnlyList<int>>> print, Settings settings, IBookWriter writer = null)
    {
        this.print = print;
        this.settings = settings;
        this.writer = writer ?? Jumpers.Writer;
        Text = "Database";
        Font = Theme.UiFont;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false; ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        var area = Screen.PrimaryScreen.WorkingArea;
        ClientSize = new Size(Math.Min(1300, (int)((area.Width - 16) / Dpi.F)), Math.Min(680, (int)((area.Height - 48) / Dpi.F)));
        KeyPreview = true;

        Controls.Add(new Caption("CARD RECORDS", Theme.Eyebrow, Caption.Kind.Muted).At(24, 18));
        Controls.Add(new Caption("Database", Theme.Title).At(22, 32));
        tabs = new Segmented("Jumper log", "Requests") { Location = new Point(172, 36) };
        tabs.Select(0);
        tabs.Picked += i => ShowPage(i);
        tips.SetToolTip(tabs.Buttons[0], "Every tag with its serial number (the Jumper log workbook)");
        tips.SetToolTip(tabs.Buttons[1], "The jumper requests (the Jumper request workbook): make their tags and print them");
        Controls.Add(tabs);
        summary = new Caption("", Theme.UiFont, Caption.Kind.Muted) { AutoSize = false, AutoEllipsis = true, Location = new Point(24, 72), Size = new Size(640, 20) };
        Controls.Add(summary);

        // the toolbar, right to left
        int x = ClientSize.Width - 24;
        FlatButton Tool(string text, int width, string tip, Action click, List<Control> page, bool primary = false)
        {
            x -= width;
            var b = new FlatButton(text) { Primary = primary, Quiet = false, Location = new Point(x, 34), Size = new Size(width, 32) };
            b.Click += (s, e) => click();
            tips.SetToolTip(b, tip);
            Controls.Add(b);
            page?.Add(b);
            x -= 8;
            return b;
        }
        int right = x;
        printRows = Tool("Print these cards →", 168, "Print a card for each chosen row; the ones that print correctly become Issued, dated today", PrintChosen, logControls, primary: true);
        x -= 10;
        addRows = Tool("Add rows…", 100, "Add tags at the end of the Jumper log on the next serials (status tag created)", AddRows, logControls);
        x = right;
        makeTags = Tool("Make tags and print →", 186, "Add the chosen request's tags to the Jumper log on the next serials, then print them", MakeTagsChosen, requestControls, primary: true);
        x -= 10;
        printTags = Tool("Print its tags", 118, "Print the tags already made for the chosen request (its Serial Number)", PrintRequestTags, requestControls);
        int left = Math.Min(printTags.Left, addRows.Left) - 18;
        x = left;
        Tool("Check workbooks…", 140, "Find serials on two rows, No out of sequence, spellings and requests whose tags are all issued; fix what can be fixed", CheckWorkbooks, null);
        Tool("Open in Excel", 112, "Open the workbook shown here in Excel, to correct it by hand", OpenInExcel, null);
        workbooksButton = Tool("Workbooks…", 104, "Choose the Jumper log and Jumper request workbooks (in your OneDrive folder) on this computer", ChooseWorkbooks, null);

        // the log's filter bar
        int y = 100, fx = 24;
        T Field<T>(string label, T box, int width) where T : Control
        {
            if (fx + width > ClientSize.Width - 24) { fx = 24; y += 48; }
            var cap = new Caption(label, Theme.Small, Caption.Kind.Muted).At(fx, y);
            Controls.Add(cap); logControls.Add(cap);
            box.Location = new Point(fx, y + 17); box.Width = width;
            Controls.Add(box); logControls.Add(box);
            fx += width + 10;
            return box;
        }
        TextBox Box(string placeholder = "") => new() { BorderStyle = BorderStyle.FixedSingle, PlaceholderText = placeholder, MaxLength = 100 };
        ChoiceBox Pick() => new() { DropDownStyle = ComboBoxStyle.DropDownList };
        search = Field("Search all columns", Box("Type to search…"), 170);
        name = Field("Name contains", Box(), 140);
        employee = Field("8ID contains", Box(), 120);
        serial = Field("Serial contains", Box(), 90);
        dept = Field("Dept", Pick(), 124);
        type = Field("Type", Pick(), 124);
        state = Field("Status", Pick(), 104);
        from = Field("date from", Box(DateTime.Today.AddMonths(-1).ToShortDateString()), 90);
        to = Field("date to", Box(DateTime.Today.ToShortDateString()), 90);
        if (fx + 100 > ClientSize.Width - 24) { fx = 24; y += 48; }
        clear = new FlatButton("Clear filter") { Quiet = false, Location = new Point(fx, y + 15), Size = new Size(Math.Min(140, ClientSize.Width - 24 - fx), 28), Enabled = false };
        clear.Click += (s, e) => ClearFilter();
        Controls.Add(clear); logControls.Add(clear);
        foreach (var t in new[] { search, name, employee, serial, from, to }) t.TextChanged += (s, e) => { if (!filling) { filterTimer.Stop(); filterTimer.Start(); } };
        foreach (var c in new[] { dept, type, state }) c.SelectedIndexChanged += (s, e) => { if (!filling) ApplyFilter(); };
        filterTimer.Tick += (s, e) => { filterTimer.Stop(); if (tabs.Value == 0) ApplyFilter(); else ApplyRequestFilter(); };
        DatePopup.Attach(from); DatePopup.Attach(to);
        tips.SetToolTip(from, "Click for a calendar, or type a date"); tips.SetToolTip(to, "Click for a calendar, or type a date");

        // the requests' filter bar
        var rcap = new Caption("Search requests", Theme.Small, Caption.Kind.Muted).At(24, 100);
        requestSearch = Box("Name, 8-ID, department, serial…");
        requestSearch.Location = new Point(24, 117); requestSearch.Width = 260;
        requestSearch.TextChanged += (s, e) => { if (!filling) { filterTimer.Stop(); filterTimer.Start(); } };
        var scap = new Caption("Show", Theme.Small, Caption.Kind.Muted).At(300, 100);
        requestShow = new Segmented("Not completed", "All") { Location = new Point(298, 114) };
        requestShow.Select(0);
        requestShow.Picked += i => ApplyRequestFilter();
        Controls.AddRange(new Control[] { rcap, requestSearch, scap, requestShow });
        requestControls.AddRange(new Control[] { rcap, requestSearch, scap, requestShow });

        // the log's table
        int top = y + 56, foot = ClientSize.Height - 54;
        var card = new SurfaceCard { Location = new Point(18, top), Size = new Size(ClientSize.Width - 36, foot - top), Shadow = false, Radius = 12, Padding = new Padding(6, 6, 6, 10), Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right };
        grid = NewGrid();
        var weights = new[] { 50, 100, 220, 110, 130, 170, 150, 90 };
        for (int c = 0; c < JumperLog.Fields.Length; c++)
        {
            DataGridViewColumn col = c is JumperLog.Dept or JumperLog.Type or JumperLog.Status
                ? new DataGridViewComboBoxColumn { DisplayStyle = DataGridViewComboBoxDisplayStyle.Nothing, FlatStyle = FlatStyle.Flat, AutoComplete = true }
                : new DataGridViewTextBoxColumn();
            col.HeaderText = JumperLog.Fields[c];
            col.Name = JumperLog.Fields[c];
            col.FillWeight = weights[c];
            col.SortMode = DataGridViewColumnSortMode.NotSortable;
            col.ReadOnly = c < JumperLog.Name;
            col.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
            col.HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleCenter;
            grid.Columns.Add(col);
        }
        grid.MultiSelect = true;
        grid.CellValueNeeded += (s, e) =>
        {
            if (Log == null || e.RowIndex < 0 || e.RowIndex >= shown.Count) return;
            var v = ShownValue(shown[e.RowIndex], e.ColumnIndex, out _);
            e.Value = v == "" && grid.Columns[e.ColumnIndex] is DataGridViewComboBoxColumn ? null : v;
        };
        grid.CellFormatting += (s, e) =>
        {
            if (Log == null || e.RowIndex < 0 || e.RowIndex >= shown.Count) return;
            ShownValue(shown[e.RowIndex], e.ColumnIndex, out bool waiting);
            if (waiting) { e.CellStyle.BackColor = Theme.Warn; e.CellStyle.ForeColor = Theme.WarnText; }
        };
        grid.CellValuePushed += (s, e) =>
        {
            if (Log == null || e.RowIndex < 0 || e.RowIndex >= shown.Count || !Log.Editable(e.ColumnIndex)) return;
            var text = e.Value as string ?? Convert.ToString(e.Value, CultureInfo.CurrentCulture) ?? "";
            var own = ShownValue(shown[e.RowIndex], e.ColumnIndex, out _);
            if (e.ColumnIndex is JumperLog.Dept or JumperLog.Type or JumperLog.Status) text = Typing.KnownSpelling(Log.Offered(e.ColumnIndex).Concat(Log.Choices(e.ColumnIndex)), text, own);
            if (text.Trim() == own) return;
            Change(new List<int> { shown[e.RowIndex] }, e.ColumnIndex, text);
        };
        grid.CellBeginEdit += (s, e) => { if (Log == null || !Log.Editable(e.ColumnIndex)) e.Cancel = true; };
        grid.EditingControlShowing += (s, e) =>
        {
            if (e.Control is ComboBox cb) 
            {
                // Suggest, not SuggestAppend: the part Windows adds would be saved when the cell is left ("Serv" → "Service")
                cb.DropDownStyle = ComboBoxStyle.DropDown; cb.AutoCompleteMode = AutoCompleteMode.Suggest; cb.AutoCompleteSource = AutoCompleteSource.ListItems;
                cb.TextChanged -= CellTyped; cb.TextChanged += CellTyped;
            }
            e.Control.BackColor = Theme.Input; e.Control.ForeColor = Theme.Text;
        };
        grid.CellValidating += (s, e) =>
        {
            if (grid.Columns[e.ColumnIndex] is DataGridViewComboBoxColumn col && e.FormattedValue is string t && t.Trim() != "" && !col.Items.Contains(t.Trim()))
            {
                col.Items.Add(t.Trim());
                if (grid.EditingControl is ComboBox cb) cb.Text = t.Trim();
            }
        };
        grid.CellDoubleClick += (s, e) =>
        {
            if (Log == null || e.RowIndex < 0 || e.ColumnIndex < 0 || !Log.Editable(e.ColumnIndex)) return;
            if (e.ColumnIndex == JumperLog.Date) PickDate(e.RowIndex); else grid.BeginEdit(true);
        };
        grid.SelectionChanged += (s, e) => UpdateButtons();
        grid.KeyDown += (s, e) =>
        {
            if (e.KeyData == (Keys.Control | Keys.V) && !grid.IsCurrentCellInEditMode) { Paste(); e.Handled = true; }
            else if (e.KeyData == Keys.Delete && !grid.IsCurrentCellInEditMode) { ClearCells(); e.Handled = true; }
            else if (e.KeyData is Keys.F4 or (Keys.Alt | Keys.Down) && grid.CurrentCell?.ColumnIndex == JumperLog.Date && !grid.IsCurrentCellInEditMode) { PickDate(grid.CurrentCell.RowIndex); e.Handled = true; }
        };
        card.Controls.Add(grid);
        Controls.Add(card); logControls.Add(card);

        // the requests' table
        var rcard = new SurfaceCard { Location = new Point(18, 156), Size = new Size(ClientSize.Width - 36, foot - 156), Shadow = false, Radius = 12, Padding = new Padding(6, 6, 6, 10), Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right };
        requestGrid = NewGrid();
        requestGrid.MultiSelect = false;
        requestGrid.ReadOnly = true;
        foreach (var (h, w) in new[] { ("Id", 40), ("Date", 80), ("Requested for", 170), ("8-ID", 90), ("Department", 130), ("Request", 90), ("Jumpers", 170), ("Serial Number", 160), ("Status", 100) })
        {
            var col = new DataGridViewTextBoxColumn { HeaderText = h, Name = h, FillWeight = w, SortMode = DataGridViewColumnSortMode.NotSortable };
            col.DefaultCellStyle.Alignment = h is "Requested for" or "Jumpers" or "Serial Number" ? DataGridViewContentAlignment.MiddleLeft : DataGridViewContentAlignment.MiddleCenter;
            col.HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleCenter;
            requestGrid.Columns.Add(col);
        }
        requestGrid.CellValueNeeded += (s, e) =>
        {
            if (Requests == null || e.RowIndex < 0 || e.RowIndex >= shownRequests.Count) return;
            e.Value = RequestCell(shownRequests[e.RowIndex], e.ColumnIndex);
        };
        requestGrid.CellFormatting += (s, e) =>
        {
            if (Requests == null || e.RowIndex < 0 || e.RowIndex >= shownRequests.Count) return;
            if (RequestWaiting(shownRequests[e.RowIndex], e.ColumnIndex)) { e.CellStyle.BackColor = Theme.Warn; e.CellStyle.ForeColor = Theme.WarnText; }
        };
        requestGrid.SelectionChanged += (s, e) => UpdateButtons();
        requestGrid.CellDoubleClick += (s, e) => { if (e.RowIndex >= 0) MakeTagsChosen(); };
        rcard.Controls.Add(requestGrid);
        Controls.Add(rcard); requestControls.Add(rcard);

        status = new Caption("", Theme.Small, Caption.Kind.Muted) { AutoSize = false, AutoEllipsis = true, Location = new Point(24, ClientSize.Height - 40), Size = new Size(1060, 20), Anchor = AnchorStyles.Bottom | AnchorStyles.Left };
        Controls.Add(status);
        var close = new FlatButton("Close") { Quiet = false, Size = new Size(96, 32), Location = new Point(ClientSize.Width - 120, ClientSize.Height - 46), Anchor = AnchorStyles.Bottom | AnchorStyles.Right };
        close.Click += (s, e) => Close();
        Controls.Add(close);

        refreshTimer.Tick += (s, e) => CheckForChanges();
        changedTimer.Tick += (s, e) => { changedTimer.Stop(); CheckForChanges(); };
        retryTimer.Tick += (s, e) => { if (Pending.Load().Count > 0) FlushAsync(); };

        Dpi.ScaleForm(this);
        grid.RowTemplate.Height = requestGrid.RowTemplate.Height = Dpi.S(26);
        grid.ColumnHeadersHeight = requestGrid.ColumnHeadersHeight = Dpi.S(32);
        Theme.Apply(this);
        ShowPage(0);
        Reload(background: !RunNowForTests);
    }

    void CellTyped(object sender, EventArgs e)
    {
        if (!((Control)sender).Focused) return;
        // the grid only notices a value picked from the list: without this a typed one is dropped when the cell is left
        if (!grid.IsCurrentCellDirty) grid.NotifyCurrentCellDirty(true);
        DarkList.Look();
    }

    static SmoothGrid NewGrid()
    {
        var g = new SmoothGrid
        {
            Dock = DockStyle.Fill, VirtualMode = true, AllowUserToAddRows = false, AllowUserToDeleteRows = false, AllowUserToResizeRows = false,
            AllowUserToOrderColumns = false, RowHeadersVisible = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            EditMode = DataGridViewEditMode.EditOnKeystrokeOrF2, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing, ClipboardCopyMode = DataGridViewClipboardCopyMode.EnableWithoutHeaderText,
            Font = Theme.UiFont, StandardTab = false,
        };
        g.ColumnHeadersDefaultCellStyle.WrapMode = DataGridViewTriState.False;
        g.DataError += (s, e) => e.ThrowException = false;
        return g;
    }

    public override string HelpTopic => "database";

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        refreshTimer.Start(); retryTimer.Start();
        if (AskForWorkbooks && (LogPath == "" || RequestPath == "")) BeginInvoke(new Action(ChooseWorkbooks));
        else if (Pending.Load().Count > 0) FlushAsync();
        else if (Pending.LastReport is { } last && last.Result.Problems.Count > 0 && DateTime.Now - last.At < TimeSpan.FromHours(12))
            Say($"While this window was closed ({last.At:HH:mm}): {Pending.Describe(last.Result)}", true);
    }

    /// <summary>The rows the log table shows (tests).</summary>
    public int ShownCount => shown.Count;
    public int ShownRequestCount => shownRequests.Count;
    public int Page => tabs.Value;

    public void ShowPage(int page)
    {
        tabs.Select(page);
        SuspendLayout();
        foreach (var c in logControls) c.Visible = page == 0;
        foreach (var c in requestControls) c.Visible = page == 1;
        ResumeLayout();
        UpdateSummary();
        UpdateButtons();
    }

    // ── Reading the workbooks ──

    /// <summary>Reads both workbooks (in the background unless <paramref name="background"/> is false). A failed read
    /// keeps the last good list and says so under it.</summary>
    public void Reload(bool background = true)
    {
        // a read already running may have started before the change to show: read again once it is done
        if (loading && background) { reloadAgain = true; return; }
        long seq = ++readSeq;
        string logPath = LogPath, requestPath = RequestPath;
        (JumperLog, string, JumperRequests, string) Read()
        {
            JumperLog l = null; JumperRequests r = null; string lp = null, rp = null;
            if (logPath != "") try { l = JumperLog.Load(logPath, writer); } catch (Exception ex) { lp = Problem(ex, logPath); }
            if (requestPath != "") try { r = JumperRequests.Load(requestPath, writer); } catch (Exception ex) { rp = Problem(ex, requestPath); }
            return (l, lp, r, rp);
        }
        if (!background) { ApplyRead(seq, Read()); return; }
        loading = true;
        Say("Reading the workbooks…");
        Task.Run(Read).ContinueWith(t => Post(() =>
        {
            loading = false;
            if (t.Exception == null) ApplyRead(seq, t.Result);
            ReadAgainIfAsked();
        }));
    }

    void ApplyRead(long seq, (JumperLog, string, JumperRequests, string) read)
    {
        if (seq < appliedSeq) return;   // a newer read is on screen already
        appliedSeq = seq;
        Apply(read);
    }

    void WatchFiles()
    {
        if (RunNowForTests || watched == LogPath + "|" + RequestPath) return;
        watched = LogPath + "|" + RequestPath;
        StopWatching();
        foreach (var path in new[] { LogPath, RequestPath }.Where(p => p != "").Distinct(StringComparer.OrdinalIgnoreCase))
            try
            {
                var w = new FileSystemWatcher(Path.GetDirectoryName(Path.GetFullPath(path)), Path.GetFileName(path)) { NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size };
                void Changed() => Post(() => { changedTimer.Stop(); changedTimer.Start(); });
                w.Changed += (s, e) => Changed(); w.Created += (s, e) => Changed(); w.Renamed += (s, e) => Changed();
                watchers.Add(w);
                w.EnableRaisingEvents = true;
            }
            catch (Exception ex) when (ex is ArgumentException or IOException) { }   // the folder isn't there: the 15 s check goes on
    }

    void StopWatching()
    {
        foreach (var w in watchers) w.Dispose();
        watchers.Clear();
    }

    void ReadAgainIfAsked()
    {
        if (!reloadAgain || IsDisposed) return;
        reloadAgain = false;
        Reload();
    }

    /// <summary>Runs on the screen thread, unless the window is gone by then.</summary>
    void Post(Action a)
    {
        if (IsDisposed || !IsHandleCreated) return;
        try { BeginInvoke(new Action(() => { if (!IsDisposed) a(); })); }
        catch (InvalidOperationException) { }   // closed meanwhile (ObjectDisposedException is one too)
    }

    static string Problem(Exception ex, string path)
    {
        if (ex is not (IOException or UnauthorizedAccessException)) ErrorLog.Write(ex, "Reading a workbook");   // a file being synced or moved is no fault
        return ProblemText(ex, path);
    }

    static string ProblemText(Exception ex, string path) => ex switch
    {
        UserError u => u.Message,
        FileNotFoundException => $"{Path.GetFileName(path)} is not there (is OneDrive still syncing it?).",
        DirectoryNotFoundException => $"The folder of {Path.GetFileName(path)} is not there on this computer.",
        IOException => $"{Path.GetFileName(path)} can't be read just now: {ex.Message}",
        _ => $"{Path.GetFileName(path)} can't be read: {ex.Message}",
    };

    void Apply((JumperLog Log, string LogProblem, JumperRequests Requests, string RequestProblem) read)
    {
        // keep the selection by serial
        var chosenKeys = Log == null ? new HashSet<string>() : Chosen().Select(i => Log.Rows[i].Key).ToHashSet();
        string currentKey = Log != null && grid.CurrentCell != null && grid.CurrentCell.RowIndex < shown.Count ? Log.Rows[shown[grid.CurrentCell.RowIndex]].Key : null;
        string chosenRequest = ChosenRequest()?.Key;

        if (read.Log != null) Log = read.Log;
        else if (LogPath == "") Log = null;
        logProblem = read.LogProblem;
        if (read.Requests != null) Requests = read.Requests;
        else if (RequestPath == "") Requests = null;
        requestProblem = read.RequestProblem;
        RefreshOverlay();
        WatchFiles();

        if (Log != null)
            for (int f = 0; f < JumperLog.Fields.Length; f++) grid.Columns[f].HeaderText = Log.Heading(f);
        Refill();
        if (Log != null && chosenKeys.Count > 0)
        {
            int at = currentKey == null ? -1 : shown.FindIndex(i => Log.Rows[i].Key == currentKey);
            if (at >= 0) grid.CurrentCell = grid.Rows[at].Cells[Math.Max(0, grid.CurrentCell?.ColumnIndex ?? 0)];
            grid.ClearSelection();
            for (int r = 0; r < shown.Count; r++) if (chosenKeys.Contains(Log.Rows[shown[r]].Key)) grid.Rows[r].Selected = true;
        }
        ApplyRequestFilter(chosenRequest);
        var problems = new[] { logProblem, requestProblem }.Where(p => p != null).ToList();
        if (problems.Count > 0)
            Say((Log != null || Requests != null ? $"Showing the lists read at {((logProblem != null ? Log?.Book : Requests?.Book) ?? Log?.Book ?? Requests.Book).ReadAt:HH:mm:ss}. " : "") + string.Join(" ", problems), true);
        else if (!flushing && status.ForeColor != Theme.Danger) Say(Hint());
    }

    string Hint() => tabs.Value == 0
        ? "The workbook is the master copy: changes here go into it through Excel (amber until it has them). Ctrl+V pastes cells; Delete clears; double-click a date for a calendar."
        : "Choose a request, then Make tags and print: its tags go into the Jumper log on the next serials and the request becomes tag created.";

    /// <summary>Every 15 s: reads again when a workbook changed on disk, or (open in Excel here) when Excel's values did.</summary>
    void CheckForChanges()
    {
        if (loading || grid.IsCurrentCellInEditMode || OwnedForms.Any(f => f.Visible) || DatePopup.OpenForTests != null) return;
        bool Changed(XBook b, string path)
        {
            if (b == null || path == "") return path != "";
            var fi = new FileInfo(path);
            // open in Excel here: Excel's values are compared, as typing there isn't in the file yet
            return !fi.Exists || fi.LastWriteTimeUtc != b.Stamp || fi.Length != b.Size || b.Live || ExcelWriter.IsOpenInExcel(path);
        }
        if (Changed(Log?.Book, LogPath) || Changed(Requests?.Book, RequestPath))
        {
            var before = (Log?.Book.Fingerprint(), Requests?.Book.Fingerprint());
            string logPath = LogPath, requestPath = RequestPath;
            long seq = ++readSeq;
            loading = true;
            Task.Run(() =>
            {
                JumperLog l = null; JumperRequests r = null; string lp = null, rp = null;
                if (logPath != "") try { l = JumperLog.Load(logPath, writer); } catch (Exception ex) { lp = Problem(ex, logPath); }
                if (requestPath != "") try { r = JumperRequests.Load(requestPath, writer); } catch (Exception ex) { rp = Problem(ex, requestPath); }
                return (l, lp, r, rp);
            }).ContinueWith(t => Post(() =>
            {
                loading = false;
                if (t.Exception == null)
                {
                    var (l, lp, r, rp) = t.Result;
                    if ((l?.Book.Fingerprint(), r?.Book.Fingerprint()) != before || lp != logProblem || rp != requestProblem) ApplyRead(seq, t.Result);
                }
                ReadAgainIfAsked();
            }));
        }
    }

    void RefreshOverlay()
    {
        overlay = new();
        foreach (var p in Pending.Load())
            if (string.Equals(p.Path, LogPath, StringComparison.OrdinalIgnoreCase) || string.Equals(p.Path, RequestPath, StringComparison.OrdinalIgnoreCase))
                overlay[(Cells.KeyOf(p.Key) + "|" + p.Path.ToLowerInvariant(), Cells.Heading(p.Column).ToLowerInvariant())] = p.IsDate && p.Typed is DateTime d ? d.ToShortDateString() : p.Value;
    }

    string ShownValue(int i, int field, out bool waiting)
    {
        waiting = false;
        if (Log == null || i >= Log.Count) return "";
        if (overlay.Count > 0 && overlay.TryGetValue((Log.Rows[i].Key + "|" + LogPath.ToLowerInvariant(), Cells.Heading(Log.Heading(field)).ToLowerInvariant()), out var v)) { waiting = true; return v; }
        return Log.Cell(i, field);
    }

    // ── The log table ──

    void Refill()
    {
        filling = true;
        foreach (var (box, field) in new[] { (dept, JumperLog.Dept), (type, JumperLog.Type), (state, JumperLog.Status) })
        {
            var chosen = box.SelectedIndex > 0 ? (string)box.SelectedItem : null;
            box.Items.Clear();
            box.Items.Add(All);
            if (Log != null) foreach (var v in Log.Choices(field)) box.Items.Add(v);
            int again = chosen == null ? 0 : box.Items.Cast<string>().ToList().FindIndex(v => string.Equals(v, chosen, StringComparison.CurrentCultureIgnoreCase));
            box.SelectedIndex = Math.Max(0, again);
        }
        filling = false;
        RefreshChoices();
        ApplyFilter();
    }

    void RefreshChoices()
    {
        if (grid.IsCurrentCellInEditMode || Log == null) return;
        foreach (var field in new[] { JumperLog.Dept, JumperLog.Type, JumperLog.Status })
        {
            var col = (DataGridViewComboBoxColumn)grid.Columns[field];
            // the column's own list in Excel first, in its order; then the other values in use (a cell can only show a listed one)
            var offered = Log.Sheet.Columns.ElementAtOrDefault(Log.Cols[field])?.Choices ?? new List<string>();
            var values = new SortedSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < Log.Count; i++) { var v = ShownValue(i, field, out _); if (v != "") values.Add(v); }
            values.ExceptWith(offered);
            col.Items.Clear();
            foreach (var v in offered.Concat(values.OrderBy(v => v, StringComparer.CurrentCultureIgnoreCase))) col.Items.Add(v);
        }
    }

    JumperLog.Filter CurrentFilter()
    {
        string Pick(ChoiceBox b) => b.SelectedIndex > 0 ? (string)b.SelectedItem : null;
        DateTime? Day(TextBox t)
        {
            var text = t.Text.Trim();
            if (text == "") { t.ForeColor = Theme.Text; return null; }
            var d = DateTime.TryParse(text, CultureInfo.CurrentCulture, DateTimeStyles.AllowWhiteSpaces, out var x) ? x.Date : (DateTime?)null;
            t.ForeColor = d == null ? Theme.Danger : Theme.Text;
            return d;
        }
        return new JumperLog.Filter
        {
            Search = search.Text, Name = name.Text, EmployeeId = employee.Text, Serial = serial.Text,
            Dept = Pick(dept), Type = Pick(type), Status = Pick(state), From = Day(from), To = Day(to),
        };
    }

    public void ApplyFilter()
    {
        if (grid.IsCurrentCellInEditMode) grid.EndEdit();
        var f = CurrentFilter();
        int keep = grid.CurrentCell != null && grid.CurrentCell.RowIndex < shown.Count ? shown[grid.CurrentCell.RowIndex] : -1;
        shown = Log?.Shown(f) ?? new List<int>();
        grid.RowCount = 0;
        grid.RowCount = shown.Count;
        grid.ClearSelection();
        int at = shown.IndexOf(keep);
        if (at >= 0) { grid.CurrentCell = grid.Rows[at].Cells[Math.Max(0, grid.CurrentCell?.ColumnIndex ?? 0)]; grid.Rows[at].Selected = true; }
        clear.Enabled = !f.IsEmpty;
        UpdateSummary();
        UpdateButtons();
    }

    void UpdateSummary()
    {
        if (tabs.Value == 0)
        {
            if (LogPath == "") { summary.Text = "Choose the Jumper log workbook: Workbooks…"; return; }
            if (Log == null) { summary.Text = logProblem ?? "Reading the Jumper log…"; return; }
            var f = CurrentFilter();
            var next = Log.NextSerials(1).FirstOrDefault() ?? "";
            var where = $"{Path.GetFileName(LogPath)}{(Log.Live ? " (as open in Excel)" : "")}";
            var dups = Log.Sheet.Duplicates.Count > 0 ? $" · on two rows: {string.Join(", ", Log.Sheet.Duplicates.Take(3))}" : "";
            summary.Text = (f.IsEmpty ? $"{Log.Count:N0} tags in {where} · next serial {next}{dups}" : $"{Log.Count:N0} tags · {shown.Count:N0} shown · next serial {next}{dups}")
                           + (Log.SheetNote != null ? " · " + Log.SheetNote : "");
        }
        else
        {
            if (RequestPath == "") { summary.Text = "Choose the Jumper request workbook: Workbooks…"; return; }
            if (Requests == null) { summary.Text = requestProblem ?? "Reading the requests…"; return; }
            int open = Requests.Rows.Count(r => !Requests.IsDone(r));
            summary.Text = $"{Requests.Rows.Count:N0} requests in {Path.GetFileName(RequestPath)}{(Requests.Live ? " (as open in Excel)" : "")} · {open:N0} not completed"
                           + (Requests.SheetNote != null ? " · " + Requests.SheetNote : "");
        }
    }

    public void ClearFilter()
    {
        filling = true;
        foreach (var t in new[] { search, name, employee, serial, from, to }) t.Text = "";
        foreach (var c in new[] { dept, type, state }) c.SelectedIndex = 0;
        filling = false;
        filterTimer.Stop();
        ApplyFilter();
    }

    /// <summary>Sets the filter fields (tests).</summary>
    public void SetFilterForTests(string searchText = "", string deptValue = null, string statusValue = null, string fromDate = "", string toDate = "")
    {
        filling = true;
        search.Text = searchText; from.Text = fromDate; to.Text = toDate;
        dept.SelectedIndex = deptValue == null ? 0 : Math.Max(0, dept.Items.IndexOf(deptValue));
        state.SelectedIndex = statusValue == null ? 0 : Math.Max(0, state.Items.IndexOf(statusValue));
        filling = false;
        ApplyFilter();
    }

    /// <summary>The chosen log rows (their place in the log), in order.</summary>
    List<int> Chosen() => grid.SelectedRows.Cast<DataGridViewRow>().Select(r => r.Index).Where(i => i >= 0 && i < shown.Count).Select(i => shown[i]).OrderBy(i => i).ToList();

    public void ChooseForTests(IEnumerable<int> positions)
    {
        grid.ClearSelection();
        foreach (var p in positions) { int at = shown.IndexOf(p); if (at >= 0) grid.Rows[at].Selected = true; }
    }

    void UpdateButtons()
    {
        var chosen = Chosen();
        printRows.Enabled = chosen.Count > 0;
        printRows.Text = chosen.Count > 1 ? $"Print {chosen.Count} cards →" : chosen.Count == 1 ? "Print this card →" : "Print these cards →";
        addRows.Enabled = Log != null;
        var r = ChosenRequest();
        makeTags.Enabled = r != null && Log != null;
        printTags.Enabled = r != null && Log != null && SerialList.Parse(Requests.SerialText(r)).Any(s => Log.Find(s) >= 0);
        workbooksButton.Primary = LogPath == "" || RequestPath == "";
        workbooksButton.Invalidate();
    }

    void Say(string text, bool problem = false)
    {
        status.Text = text;
        status.ForeColor = problem ? Theme.Danger : Theme.Muted;
    }

    // ── Changing cells: queued, shown in amber, written through Excel ──

    /// <summary>Puts a value into a column of these log rows. Public for tests.</summary>
    public void Change(List<int> rows, int field, string text)
    {
        if (Log == null || !Log.Editable(field) || rows.Count == 0) return;
        text = (text ?? "").Trim();
        object value = text;
        if (field == JumperLog.Date && text != "")
            value = DateTime.TryParse(text, CultureInfo.CurrentCulture, DateTimeStyles.AllowWhiteSpaces, out var d) ? d.Date : text;
        var items = new List<Pending.Item>();
        foreach (var i in rows)
        {
            if (i < 0 || i >= Log.Count || Log.Rows[i].Key == "") continue;
            items.Add(Pending.Make(Log.Path, Log.Sheet, Log.Heading(JumperLog.Serial), Log.SerialAt(i), Log.Heading(field), Log.Raw(i, field), value));
        }
        if (items.Count == 0) return;
        Pending.Add(items);
        RefreshOverlay();
        RefreshChoices();
        grid.Invalidate();
        Say($"{Log.Heading(field)} {(text == "" ? "cleared" : "changed")} on {items.Count} row{(items.Count == 1 ? "" : "s")}: writing to {Path.GetFileName(Log.Path)}…");
        FlushAsync();
    }

    /// <summary>Writes the waiting changes through Excel in the background, then reads the workbooks again.</summary>
    public void FlushAsync()
    {
        if (flushing) { flushAgain = true; return; }
        flushing = true;
        void Done(Pending.Result r)
        {
            flushing = false;
            RefreshOverlay();
            if (r != null)
            {
                var text = Pending.Describe(r);
                if (r.Problems.Count > 0) Say(text, true);
                else if (r.Written > 0) Say($"{r.Written} change{(r.Written == 1 ? "" : "s")} written to the workbook{(r.Note != null ? ". " + r.Note : ".")}");
            }
            Reload(background: !RunNowForTests);
            if (flushAgain) { flushAgain = false; FlushAsync(); }
        }
        if (RunNowForTests) { Done(Pending.Flush(writer)); return; }
        Task.Run(() => Pending.Flush(writer)).ContinueWith(t =>
            Post(() => Done(t.Exception == null ? t.Result : new Pending.Result { Problems = { t.Exception.InnerException?.Message ?? "The workbook could not be written." } })));
    }

    void Paste()
    {
        if (Log == null || grid.CurrentCell == null || !Clipboard.ContainsText()) return;
        var lines = Clipboard.GetText().Replace("\r\n", "\n").TrimEnd('\n').Split('\n');
        int row = grid.CurrentCell.RowIndex, col0 = grid.CurrentCell.ColumnIndex, changed = 0;
        var chosen = Chosen();
        if (lines.Length == 1 && !lines[0].Contains('\t') && chosen.Count > 1)
        {
            if (!Log.Editable(col0)) { Say("Nothing was pasted: No and Serial Number are changed in Excel.", true); return; }
            PasteInto(chosen, col0, lines[0]);
            return;
        }
        foreach (var line in lines)
        {
            if (row >= shown.Count) break;
            var cells = line.Split('\t');
            for (int k = 0; k < cells.Length; k++)
            {
                int col = col0 + k;
                if (col >= JumperLog.Fields.Length) break;
                if (!Log.Editable(col) || cells[k].Trim() == ShownValue(shown[row], col, out _)) continue;
                Change(new List<int> { shown[row] }, col, cells[k]);
                changed++;
            }
            row++;
        }
        if (changed == 0) Say("Nothing was pasted (No and Serial Number are changed in Excel).", true);
    }

    public void PasteInto(List<int> rows, int field, string value) => Change(rows, field, value);

    public void PickDate(int shownRow)
    {
        if (Log == null || shownRow < 0 || shownRow >= shown.Count) return;
        int at = shown[shownRow];
        var rows = Chosen();
        if (!rows.Contains(at)) rows = new List<int> { at };
        var cell = grid.GetCellDisplayRectangle(JumperLog.Date, shownRow, false);
        DatePopup.Show(grid, JumperLog.DateOf(Log.Raw(at, JumperLog.Date)), day => Change(rows, JumperLog.Date, day?.ToShortDateString() ?? ""), cell);
    }

    void ClearCells()
    {
        if (Log == null || grid.CurrentCell == null || !Log.Editable(grid.CurrentCell.ColumnIndex)) return;
        Change(Chosen(), grid.CurrentCell.ColumnIndex, "");
    }

    // ── Adding tags ──

    void AddRows()
    {
        if (Log == null) return;
        using var f = new AddRowsForm(Log);
        if (f.ShowDialog(this) != DialogResult.OK) return;
        var rows = Enumerable.Repeat(new JumperWork.NewRow(f.PersonName, f.PersonId, f.Dept, f.Type), f.Count).ToList();
        Run($"Adding {rows.Count} tag{(rows.Count == 1 ? "" : "s")} to {Path.GetFileName(LogPath)}…", () =>
        {
            var serials = JumperWork.AddRows(LogPath, rows, f.FirstSerial, writer, out var note);
            return (serials, note);
        }, result =>
        {
            Reload(background: false);
            ChooseSerials(result.serials);
            Say($"{result.serials.Count} tag{(result.serials.Count == 1 ? "" : "s")} added: {SerialList.Format(result.serials)}. They are chosen: Print prints them.{(result.note != null ? " " + result.note : "")}");
        });
    }

    /// <summary>Runs work that writes a workbook away from the screen (buttons off meanwhile), then <paramref name="done"/>.</summary>
    void Run<T>(string doing, Func<T> work, Action<T> done)
    {
        Say(doing);
        UseWaitCursor = true;
        foreach (var b in new[] { printRows, addRows, makeTags, printTags }) b.Enabled = false;
        void Finish(T result, Exception error)
        {
            UseWaitCursor = false;
            UpdateButtons();
            if (error == null) { done(result); return; }
            bool logged = ErrorLog.Write(error, "Changing a workbook");
            var message = error switch
            {
                UserError u => u.Message,
                StillWorkingException w => w.Message + " Don't try again yet: wait a minute, then look in the Jumper log for the new rows (choose Workbooks… or reopen the Database window to read it again).",
                LockedException l => l.Message + " Nothing was changed; try again in a moment.",
                _ => "The workbook could not be changed: " + error.Message + (logged ? " The details are in the error log (Help → About Card Studio)." : ""),
            };
            Say(message, true);
            Msg.Error(this, message);
        }
        if (RunNowForTests)
        {
            T r = default; Exception err = null;
            try { r = work(); } catch (Exception ex) { err = ex; }
            Finish(r, err);
            return;
        }
        Task.Run(work).ContinueWith(t => Post(() => Finish(t.Exception == null ? t.Result : default, t.Exception?.InnerException)));
    }

    void ChooseSerials(List<string> serials)
    {
        if (Log == null) return;
        ClearFilter();
        var keys = serials.Select(Cells.KeyOf).ToHashSet();
        int first = shown.FindIndex(i => keys.Contains(Log.Rows[i].Key));
        if (first >= 0) { grid.CurrentCell = grid.Rows[first].Cells[JumperLog.Name]; grid.FirstDisplayedScrollingRowIndex = Math.Max(0, first - 2); }
        grid.ClearSelection();
        for (int r = 0; r < shown.Count; r++)
            if (keys.Contains(Log.Rows[shown[r]].Key)) grid.Rows[r].Selected = true;
        UpdateButtons();
    }

    // ── Requests ──

    static readonly string[] RequestColumns = { "Id", "Date", "Requested for", "8-ID", "Department", "Request", "Jumpers", "Serial Number", "Status" };

    string RequestCell(XRow r, int column) => column switch
    {
        0 => r.Key,
        1 => Cells.Display(Requests.When(r) is DateTime d ? d.Date : Requests.When(r)),
        2 => Requests.Person(r),
        3 => Requests.PersonId(r),
        4 => Requests.Dept(r),
        5 => Requests.Text(r, "Jumper Service Request"),
        6 => string.Join(" · ", Requests.Quantities(r).Select(q => $"{q.Type.Replace(" Type", "")} {q.Count}")),
        7 => RequestOverlay(r, JumperRequests.SerialHeading) ?? Requests.SerialText(r),
        8 => RequestOverlay(r, JumperRequests.StatusHeading) ?? Requests.Status(r),
        _ => "",
    };

    string RequestOverlay(XRow r, string heading) =>
        overlay.TryGetValue((r.Key + "|" + RequestPath.ToLowerInvariant(), Cells.Heading(Requests.HeadingOf(heading) ?? heading).ToLowerInvariant()), out var v) ? v : null;

    bool RequestWaiting(XRow r, int column) => column switch
    {
        7 => RequestOverlay(r, JumperRequests.SerialHeading) != null,
        8 => RequestOverlay(r, JumperRequests.StatusHeading) != null,
        _ => false,
    };

    XRow ChosenRequest()
    {
        if (Requests == null) return null;
        var sel = requestGrid.SelectedRows.Cast<DataGridViewRow>().Select(r => r.Index).Where(i => i >= 0 && i < shownRequests.Count).ToList();
        return sel.Count == 1 ? shownRequests[sel[0]] : null;
    }

    /// <summary>The requests the search and "Not completed / All" let through: not completed first, newest first.</summary>
    public void ApplyRequestFilter(string keepKey = null)
    {
        keepKey ??= ChosenRequest()?.Key;
        var q = requestSearch.Text.Trim();
        bool openOnly = requestShow.Value == 0;
        shownRequests = Requests == null ? new List<XRow>() : Requests.Rows
            .Where(r => !openOnly || !Requests.IsDone(r))
            .Where(r => q == "" || Enumerable.Range(0, RequestColumns.Length).Any(c => RequestCell(r, c).Contains(q, StringComparison.CurrentCultureIgnoreCase)))
            .OrderBy(r => Requests.IsDone(r))
            .ThenByDescending(r => Requests.When(r) is DateTime d ? d : DateTime.MinValue)
            .ThenByDescending(r => r.Number).ToList();
        requestGrid.RowCount = 0;
        requestGrid.RowCount = shownRequests.Count;
        requestGrid.ClearSelection();
        int at = keepKey == null ? -1 : shownRequests.FindIndex(r => r.Key == keepKey);
        if (at >= 0) { requestGrid.CurrentCell = requestGrid.Rows[at].Cells[0]; requestGrid.Rows[at].Selected = true; }
        UpdateSummary();
        UpdateButtons();
    }

    public void ChooseRequestForTests(string id)
    {
        var r = Requests?.Find(id);
        if (r != null && Requests.IsDone(r)) requestShow.Select(1);   // a finished request shows only under All
        ApplyRequestFilter(Cells.KeyOf(id));
    }

    void MakeTagsChosen()
    {
        var r = ChosenRequest();
        if (r == null || Log == null) return;
        var rows = JumperWork.RowsFor(Requests, r);
        if (rows.Count == 0) { Msg.Info(this, $"Request {r.Key} asks for no jumpers: every quantity is 0."); return; }
        var made = SerialList.Parse(Requests.SerialText(r)).Where(s => Log.Find(s) >= 0).ToList();
        using var f = new MakeTagsForm(Log, Requests, r, made);
        if (f.ShowDialog(this) != DialogResult.OK) return;
        MakeTags(r.Key, f.FirstSerial);
    }

    /// <summary>Makes a request's tags in the log, marks the request, then opens the print dialog with them. Public for tests.</summary>
    public void MakeTags(string requestId, string firstSerial)
    {
        Run($"Adding the tags of request {requestId} to {Path.GetFileName(LogPath)}…", () =>
        {
            var serials = JumperWork.MakeTags(LogPath, RequestPath, requestId, firstSerial, writer, out var note);
            return (serials, note);
        }, result =>
        {
            Reload(background: false);
            Say($"Request {requestId}: tags {SerialList.Format(result.serials)} added to the log.{(string.IsNullOrEmpty(result.note) ? "" : " " + result.note)}", result.note?.Contains("not written") == true || result.note?.Contains("changed it") == true);
            var positions = result.serials.Select(s => Log.Find(s)).Where(i => i >= 0).ToList();
            if (positions.Count < result.serials.Count)
            {
                // the log just read doesn't show them yet (being synced or saved): say so instead of printing nothing
                var missing = result.serials.Where(s => Log.Find(s) < 0).ToList();
                var text = $"Request {requestId}: tags {SerialList.Format(result.serials)} were added to the Jumper log, but {SerialList.Format(missing)} {(missing.Count == 1 ? "isn't" : "aren't")} in the list read just now, so {(positions.Count == 0 ? "nothing was" : "not every tag was")} printed. In a moment, choose {(missing.Count == 1 ? "it" : "them")} in the Jumper log and Print (or the request and Print its tags).";
                Say(text, true);
                Msg.Info(this, text);
                if (positions.Count == 0) { ShowPage(0); return; }
            }
            ShowPage(0);
            ChooseSerials(result.serials);
            PrintRows(positions);
        });
    }

    void PrintRequestTags()
    {
        var r = ChosenRequest();
        if (r == null || Log == null) return;
        var positions = SerialList.Parse(Requests.SerialText(r)).Select(s => Log.Find(s)).Where(i => i >= 0).ToList();
        if (positions.Count == 0) return;
        ShowPage(0);
        ChooseSerials(positions.Select(Log.SerialAt).ToList());
        PrintChosen();
    }

    // ── Printing ──

    void PrintChosen()
    {
        if (grid.IsCurrentCellInEditMode) grid.EndEdit();
        var chosen = Chosen();
        if (chosen.Count == 0 || Log == null) return;
        if (chosen.Count > Numbering.MaxQuantity) { Msg.Info(this, $"Choose at most {Numbering.MaxQuantity} rows to print at once."); return; }
        var noSerial = chosen.Where(i => Log.Rows[i].Key == "" || Log.Sheet.Duplicates.Contains(Log.Rows[i].Key)).ToList();
        if (noSerial.Count > 0) { Msg.Info(this, $"{noSerial.Count} of the chosen rows {(noSerial.Count == 1 ? "has" : "have")} no serial, or a serial that is on two rows ({string.Join(", ", noSerial.Take(5).Select(i => Log.SerialAt(i) is { Length: > 0 } s ? s : "row " + Log.Rows[i].Number))}). Correct {(noSerial.Count == 1 ? "it" : "them")} in Excel first."); return; }
        var notNew = chosen.Where(i => Log.Text(i, JumperLog.Status) is var s && s != "" && !string.Equals(s, Jumpers.TagCreated, StringComparison.OrdinalIgnoreCase) && !string.Equals(s, "created", StringComparison.OrdinalIgnoreCase)).ToList();
        if (notNew.Count > 0 && !Msg.Confirm(this, $"{(notNew.Count == 1 ? "One of the chosen tags is" : $"{notNew.Count} of the chosen tags are")} already {string.Join(" / ", notNew.Select(i => Log.Text(i, JumperLog.Status)).Distinct(StringComparer.OrdinalIgnoreCase).Take(3))}: {string.Join(", ", notNew.Take(5).Select(Log.SerialAt))}{(notNew.Count > 5 ? " …" : "")}.\n\nPrint {(notNew.Count == 1 ? "it" : "them")} again? Cards that print become {Log.Spelling(JumperLog.Status, Jumpers.Issued)}, dated today.", "Print again")) return;
        PrintRows(chosen);
    }

    /// <summary>Opens the print dialog with these log rows. The ones that print correctly become Issued (dated today) at
    /// once in the waiting changes (so a crash can't lose them), then go into the workbook through Excel.</summary>
    public void PrintRows(List<int> positions)
    {
        var log = Log; var req = Requests;
        int marked = 0;
        print(this, log.ToDataSource(positions), rows =>
        {
            var done = rows.Where(r => r >= 0 && r < positions.Count).Select(r => positions[r]).ToList();
            if (done.Count == 0) return;
            try { Pending.Add(JumperWork.PrintedChanges(log, req, done, DateTime.Today)); }
            catch (Exception ex) { ErrorLog.Write(ex, "Marking tags issued"); Msg.Error(this, $"The cards printed, but could not be noted as issued: {ex.Message}\n\nMark them {Jumpers.Issued} in Excel: {string.Join(", ", done.Take(8).Select(log.SerialAt))}{(done.Count > 8 ? $" and {done.Count - 8} more" : "")}."); return; }
            marked += done.Count;
            RefreshOverlay();
            grid.Invalidate(); requestGrid.Invalidate();
            FlushAsync();
        });
        if (marked > 0 && !flushing) Say($"{marked} card{(marked == 1 ? "" : "s")} printed and marked {log.Spelling(JumperLog.Status, Jumpers.Issued)}, dated today.");
    }

    // ── Workbooks, Excel and the check ──

    void ChooseWorkbooks()
    {
        using var f = new WorkbooksForm(LogPath, RequestPath);
        if (f.ShowDialog(this) != DialogResult.OK) return;
        settings.ThisPc.LogBook = f.LogPath;
        settings.ThisPc.RequestBook = f.RequestPath;
        settings.Save();
        Log = null; Requests = null;
        Reload(background: !RunNowForTests);
        UpdateButtons();
    }

    /// <summary>Chooses the workbooks (tests).</summary>
    public void SetWorkbooksForTests(string logPath, string requestPath)
    {
        settings.ThisPc.LogBook = logPath; settings.ThisPc.RequestBook = requestPath;
        Log = null; Requests = null;
        Reload(background: false);
    }

    void OpenInExcel()
    {
        var path = tabs.Value == 0 ? LogPath : RequestPath;
        if (path == "" || !File.Exists(path)) { ChooseWorkbooks(); return; }
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true }); }
        catch (Exception ex) { Msg.Error(this, $"{Path.GetFileName(path)} could not be opened: {ex.Message}"); }
    }

    void CheckWorkbooks()
    {
        if (Log == null) { Msg.Info(this, "Choose the Jumper log workbook first (Workbooks…)."); return; }
        using var f = new CheckWorkbooksForm(JumperWork.Check(Log, Requests));
        if (f.ShowDialog(this) != DialogResult.OK || f.Fixes.Count == 0) return;
        Pending.Add(f.Fixes);
        RefreshOverlay();
        grid.Invalidate(); requestGrid.Invalidate();
        Say($"Writing {f.Fixes.Count} fix{(f.Fixes.Count == 1 ? "" : "es")}…");
        FlushAsync();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape && !grid.IsCurrentCellInEditMode) { Close(); return true; }
        if (keyData == (Keys.Control | Keys.F)) { var box = tabs.Value == 0 ? search : requestSearch; box.Focus(); box.SelectAll(); return true; }
        if (keyData == (Keys.Control | Keys.Tab)) { ShowPage(1 - tabs.Value); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (grid.IsCurrentCellInEditMode) grid.EndEdit();
        refreshTimer.Stop(); retryTimer.Stop(); changedTimer.Stop(); StopWatching();
        base.OnFormClosing(e);
    }
}

/// <summary>
/// A table that draws each change into a buffer and shows it in one go. A plain DataGridView paints its background
/// and then each row straight onto the screen, so scrolling flickers.
/// </summary>
public class SmoothGrid : DataGridView
{
    public SmoothGrid()
    {
        DoubleBuffered = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
    }

    public bool Buffered => DoubleBuffered && GetStyle(ControlStyles.OptimizedDoubleBuffer);
}
