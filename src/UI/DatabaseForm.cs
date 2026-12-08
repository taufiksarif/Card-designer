using System.Globalization;
using CardStudio.Model;
using CardStudio.Render;

namespace CardStudio.UI;

/// <summary>
/// The card database (<see cref="CardDatabase"/>): a table of every card with its serial, filters to find rows,
/// Import and Export to the Excel sheet, Add rows, and Print these cards for the chosen rows (marked issued once
/// they print correctly). No and Serial Number follow from the row's place, so they are never typed.
/// </summary>
public class DatabaseForm : GlassForm
{
    public readonly CardDatabase Db;
    readonly Action<IWin32Window, DataSource, Action<IReadOnlyList<int>>> print;
    readonly SmoothGrid grid;
    readonly Caption summary, status;
    readonly TextBox search, name, employee, serial, from, to;
    readonly ChoiceBox dept, type, state;
    readonly FlatButton clear, delete, printRows;
    readonly System.Windows.Forms.Timer filterTimer = new() { Interval = 200 };
    readonly ToolTip tips = new();
    List<int> shown = new();
    bool filling;
    const string All = "All";

    /// <param name="print">Opens the print dialog with rows to print; the callback gets the rows (0-based, in the
    /// rows given) that printed correctly, wherever they are in the run.</param>
    public DatabaseForm(Action<IWin32Window, DataSource, Action<IReadOnlyList<int>>> print, CardDatabase db = null)
    {
        this.print = print;
        Db = db ?? CardDatabase.Load();
        Text = "Database";
        Font = Theme.UiFont;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false; ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        // as wide as fits the screen (in 100 % pixels, before scaling): on a scaled display the filter bar takes two rows
        var area = Screen.PrimaryScreen.WorkingArea;
        ClientSize = new Size(Math.Min(1300, (int)((area.Width - 16) / Dpi.F)), Math.Min(680, (int)((area.Height - 48) / Dpi.F)));
        KeyPreview = true;

        Controls.Add(new Caption("CARD RECORDS", Theme.Eyebrow, Caption.Kind.Muted).At(24, 18));
        Controls.Add(new Caption("Database", Theme.Title).At(22, 32));
        summary = new Caption("", Theme.UiFont, Caption.Kind.Muted) { AutoSize = false, AutoEllipsis = true, Location = new Point(24, 68), Size = new Size(520, 20) };
        Controls.Add(summary);

        // the toolbar, right to left
        int x = ClientSize.Width - 24;
        FlatButton Tool(string text, int width, string tip, Action click, bool primary = false)
        {
            x -= width;
            var b = new FlatButton(text) { Primary = primary, Quiet = false, Location = new Point(x, 34), Size = new Size(width, 32) };
            b.Click += (s, e) => click();
            tips.SetToolTip(b, tip);
            Controls.Add(b);
            x -= 8;
            return b;
        }
        printRows = Tool("Print these cards →", 168, "Print a card for each chosen row; rows that print correctly are marked issued, dated today", PrintChosen, primary: true);
        x -= 10;
        delete = Tool("Delete last rows", 130, "Only the last rows can be deleted, so the serials stay in sequence. A card no longer used: set its Status to Void.", DeleteChosen);
        Tool("Add rows…", 100, "Add rows at the end: their serials continue the sequence", AddRows);
        x -= 10;
        Tool("Export…", 86, "Save the rows as an Excel sheet laid out as the original", Export);
        Tool("Import…", 86, "Replace the rows with an Excel sheet (No, Serial Number, Name, Employee ID, Dept, Type, Status, date). A backup is kept.", Import);

        // the filter bar
        int y = 100, fx = 24;
        T Field<T>(string label, T box, int width) where T : Control
        {
            if (fx + width > ClientSize.Width - 24) { fx = 24; y += 48; }
            Controls.Add(new Caption(label, Theme.Small, Caption.Kind.Muted).At(fx, y));
            box.Location = new Point(fx, y + 17); box.Width = width;
            Controls.Add(box);
            fx += width + 10;
            return box;
        }
        TextBox Box(string placeholder = "") => new() { BorderStyle = BorderStyle.FixedSingle, PlaceholderText = placeholder, MaxLength = 100 };
        ChoiceBox Pick() => new() { DropDownStyle = ComboBoxStyle.DropDownList };
        search = Field("Search all columns", Box("Type to search…"), 170);
        name = Field("Name contains", Box(), 140);
        employee = Field("Employee ID contains", Box(), 120);
        serial = Field("Serial contains", Box(), 90);
        dept = Field("Dept", Pick(), 124);
        type = Field("Type", Pick(), 124);
        state = Field("Status", Pick(), 104);
        from = Field("date from", Box(DateTime.Today.AddMonths(-1).ToShortDateString()), 90);
        to = Field("date to", Box(DateTime.Today.ToShortDateString()), 90);
        if (fx + 100 > ClientSize.Width - 24) { fx = 24; y += 48; }
        clear = new FlatButton("Clear filter") { Quiet = false, Location = new Point(fx, y + 15), Size = new Size(Math.Min(140, ClientSize.Width - 24 - fx), 28), Enabled = false };
        clear.Click += (s, e) => ClearFilter();
        Controls.Add(clear);
        foreach (var t in new[] { search, name, employee, serial, from, to }) t.TextChanged += (s, e) => { if (!filling) { filterTimer.Stop(); filterTimer.Start(); } };
        foreach (var c in new[] { dept, type, state }) c.SelectedIndexChanged += (s, e) => { if (!filling) ApplyFilter(); };
        filterTimer.Tick += (s, e) => { filterTimer.Stop(); ApplyFilter(); };
        DatePopup.Attach(from); DatePopup.Attach(to);   // a calendar opens on a click; typing a date works too
        tips.SetToolTip(from, "Click for a calendar, or type a date"); tips.SetToolTip(to, "Click for a calendar, or type a date");

        // the table
        int top = y + 56, foot = ClientSize.Height - 54;
        var card = new SurfaceCard { Location = new Point(18, top), Size = new Size(ClientSize.Width - 36, foot - top), Shadow = false, Radius = 12, Padding = new Padding(6, 6, 6, 10), Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right };
        grid = new SmoothGrid
        {
            Dock = DockStyle.Fill, VirtualMode = true, AllowUserToAddRows = false, AllowUserToDeleteRows = false, AllowUserToResizeRows = false,
            AllowUserToOrderColumns = false, RowHeadersVisible = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect, MultiSelect = true,
            EditMode = DataGridViewEditMode.EditOnKeystrokeOrF2, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing, ClipboardCopyMode = DataGridViewClipboardCopyMode.EnableWithoutHeaderText,
            Font = Theme.UiFont, StandardTab = false,
        };
        grid.ColumnHeadersDefaultCellStyle.WrapMode = DataGridViewTriState.False;
        var weights = new[] { 50, 100, 220, 110, 130, 170, 150, 90 };
        for (int c = 0; c < CardDatabase.Headers.Length; c++)
        {
            DataGridViewColumn col = c is 4 or 5 or 6
                ? new DataGridViewComboBoxColumn { DisplayStyle = DataGridViewComboBoxDisplayStyle.Nothing, FlatStyle = FlatStyle.Flat, AutoComplete = true }
                : new DataGridViewTextBoxColumn();
            col.HeaderText = CardDatabase.Headers[c];
            col.Name = CardDatabase.Headers[c];
            col.FillWeight = weights[c];
            col.SortMode = DataGridViewColumnSortMode.NotSortable;
            col.ReadOnly = !CardDatabase.Editable(c);
            col.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;   // centred, as in the sheet
            col.HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleCenter;
            grid.Columns.Add(col);
        }
        grid.CellValueNeeded += (s, e) =>
        {
            if (e.RowIndex < 0 || e.RowIndex >= shown.Count) return;
            var v = Db.Cell(shown[e.RowIndex], e.ColumnIndex);
            e.Value = v == "" && grid.Columns[e.ColumnIndex] is DataGridViewComboBoxColumn ? null : v;
        };
        grid.CellValuePushed += (s, e) =>
        {
            if (e.RowIndex < 0 || e.RowIndex >= shown.Count || !CardDatabase.Editable(e.ColumnIndex)) return;
            int at = shown[e.RowIndex];
            var before = Db.Cell(at, e.ColumnIndex);
            Db.SetCell(at, e.ColumnIndex, e.Value as string ?? Convert.ToString(e.Value, CultureInfo.CurrentCulture));
            if (Db.Cell(at, e.ColumnIndex) == before) return;
            Changed($"Row {at + 1} changed.");
        };
        grid.EditingControlShowing += (s, e) =>
        {
            // Dept, Type and Status: pick a value used before, or type a new one
            if (e.Control is ComboBox cb) { cb.DropDownStyle = ComboBoxStyle.DropDown; cb.AutoCompleteMode = AutoCompleteMode.SuggestAppend; cb.AutoCompleteSource = AutoCompleteSource.ListItems; }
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
        grid.DataError += (s, e) => e.ThrowException = false;
        grid.CellDoubleClick += (s, e) =>
        {
            if (e.RowIndex < 0 || e.ColumnIndex < 0 || !CardDatabase.Editable(e.ColumnIndex)) return;
            if (e.ColumnIndex == DateColumn) PickDate(e.RowIndex); else grid.BeginEdit(true);
        };
        grid.SelectionChanged += (s, e) => UpdateButtons();
        grid.KeyDown += (s, e) =>
        {
            if (e.KeyData == (Keys.Control | Keys.V) && !grid.IsCurrentCellInEditMode) { Paste(); e.Handled = true; }
            else if (e.KeyData == Keys.Delete && !grid.IsCurrentCellInEditMode) { ClearCells(); e.Handled = true; }
            else if (e.KeyData is Keys.F4 or (Keys.Alt | Keys.Down) && grid.CurrentCell?.ColumnIndex == DateColumn && !grid.IsCurrentCellInEditMode) { PickDate(grid.CurrentCell.RowIndex); e.Handled = true; }
        };
        card.Controls.Add(grid);
        Controls.Add(card);

        status = new Caption("No and Serial Number follow the row order. A card no longer used: set its Status to Void. Ctrl+V pastes cells copied from Excel; one value goes into every chosen row. Double-click a date for a calendar.",
            Theme.Small, Caption.Kind.Muted) { AutoSize = false, AutoEllipsis = true, Location = new Point(24, ClientSize.Height - 40), Size = new Size(1060, 20), Anchor = AnchorStyles.Bottom | AnchorStyles.Left };
        Controls.Add(status);
        var close = new FlatButton("Close") { Quiet = false, Size = new Size(96, 32), Location = new Point(ClientSize.Width - 120, ClientSize.Height - 46), Anchor = AnchorStyles.Bottom | AnchorStyles.Right };
        close.Click += (s, e) => Close();
        Controls.Add(close);

        Dpi.ScaleForm(this);
        grid.RowTemplate.Height = Dpi.S(26);
        grid.ColumnHeadersHeight = Dpi.S(32);
        Theme.Apply(this);
        Refill();
    }

    public override string HelpTopic => "database";

    /// <summary>The rows the table shows (tests).</summary>
    public int ShownCount => shown.Count;

    // ── Showing the rows ──

    /// <summary>Rebuilds the drop-downs from the values in use and shows the rows the filter lets through.</summary>
    void Refill()
    {
        filling = true;
        foreach (var (box, column) in new[] { (dept, 4), (type, 5), (state, 6) })
        {
            var chosen = box.SelectedIndex > 0 ? (string)box.SelectedItem : null;
            box.Items.Clear();
            box.Items.Add(All);
            foreach (var v in Db.Choices(column)) box.Items.Add(v);
            int again = chosen == null ? 0 : box.Items.Cast<string>().ToList().FindIndex(v => string.Equals(v, chosen, StringComparison.CurrentCultureIgnoreCase));
            box.SelectedIndex = Math.Max(0, again);
        }
        filling = false;
        RefreshChoices();
        ApplyFilter();
    }

    /// <summary>Every value used in Dept, Type and Status, so the table's drop-downs can show them.</summary>
    void RefreshChoices()
    {
        if (grid.IsCurrentCellInEditMode) return;
        foreach (var column in new[] { 4, 5, 6 })
        {
            var col = (DataGridViewComboBoxColumn)grid.Columns[column];
            var values = new SortedSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < Db.Rows.Count; i++) { var v = Db.Cell(i, column); if (v != "") values.Add(v); }
            foreach (var v in new[] { "Void" }.Where(v => column == 6 && !values.Any(x => string.Equals(x, v, StringComparison.OrdinalIgnoreCase)))) values.Add(v);
            col.Items.Clear();
            foreach (var v in values.OrderBy(v => v, StringComparer.CurrentCultureIgnoreCase)) col.Items.Add(v);
        }
    }

    CardDatabase.Filter CurrentFilter()
    {
        string Pick(ChoiceBox b) => b.SelectedIndex > 0 ? (string)b.SelectedItem : null;
        DateTime? Day(TextBox t)
        {
            var text = t.Text.Trim();
            if (text == "") { t.ForeColor = Theme.Text; return null; }
            var d = CardDatabase.DateOf(CardDatabase.ParseDate(text));
            t.ForeColor = d == null ? Theme.Danger : Theme.Text;
            return d;
        }
        return new CardDatabase.Filter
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
        shown = Db.Shown(f);
        grid.RowCount = 0;
        grid.RowCount = shown.Count;
        grid.ClearSelection();
        int at = shown.IndexOf(keep);
        if (at >= 0) { grid.CurrentCell = grid.Rows[at].Cells[Math.Max(0, grid.CurrentCell?.ColumnIndex ?? 0)]; grid.Rows[at].Selected = true; }
        clear.Enabled = !f.IsEmpty;
        var next = Db.SerialAt(Db.Rows.Count);
        summary.Text = Db.Rows.Count == 0 ? $"No rows yet. Import your sheet, or Add rows (the first serial is {Db.FirstSerial})."
            : f.IsEmpty ? $"{Db.Rows.Count:N0} row{(Db.Rows.Count == 1 ? "" : "s")} · {Db.FirstSerial} → {Db.SerialAt(Db.Rows.Count - 1)} · next serial {next}"
            : $"{Db.Rows.Count:N0} rows · {shown.Count:N0} shown · next serial {next}";
        UpdateButtons();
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

    /// <summary>Sets the filter fields (tests): Dept, Type and Status by value, the rest as typed.</summary>
    public void SetFilterForTests(string searchText = "", string deptValue = null, string statusValue = null, string fromDate = "", string toDate = "")
    {
        filling = true;
        search.Text = searchText; from.Text = fromDate; to.Text = toDate;
        dept.SelectedIndex = deptValue == null ? 0 : Math.Max(0, dept.Items.IndexOf(deptValue));
        state.SelectedIndex = statusValue == null ? 0 : Math.Max(0, state.Items.IndexOf(statusValue));
        filling = false;
        ApplyFilter();
    }

    /// <summary>The chosen rows' positions in the database, in order.</summary>
    List<int> Chosen() => grid.SelectedRows.Cast<DataGridViewRow>().Select(r => r.Index).Where(i => i >= 0 && i < shown.Count).Select(i => shown[i]).OrderBy(i => i).ToList();

    /// <summary>Chooses rows by their position in the database (tests).</summary>
    public void ChooseForTests(IEnumerable<int> positions)
    {
        grid.ClearSelection();
        foreach (var p in positions) { int at = shown.IndexOf(p); if (at >= 0) grid.Rows[at].Selected = true; }
    }

    void UpdateButtons()
    {
        var chosen = Chosen();
        printRows.Enabled = chosen.Count > 0;
        printRows.Text = chosen.Count > 1 ? $"Print {chosen.Count} cards →" : "Print this card →";
        if (chosen.Count == 0) printRows.Text = "Print these cards →";
        delete.Enabled = Db.Rows.Count > 0;
    }

    void Changed(string note)
    {
        try { Db.Save(); Say(note); }
        catch (Exception ex) { Say("The database could not be saved: " + ex.Message, true); }
    }

    void Say(string text, bool problem = false)
    {
        status.Text = text;
        status.ForeColor = problem ? Theme.Danger : Theme.Muted;
    }

    // ── Editing ──

    /// <summary>Pastes cells copied from Excel (tab between columns, a line per row) from the current cell on. No and
    /// Serial Number are skipped; rows past the end aren't added (Add rows first).</summary>
    void Paste()
    {
        if (grid.CurrentCell == null || !Clipboard.ContainsText()) return;
        var lines = Clipboard.GetText().Replace("\r\n", "\n").TrimEnd('\n').Split('\n');
        int row = grid.CurrentCell.RowIndex, col0 = grid.CurrentCell.ColumnIndex, changed = 0;
        var chosen = Chosen();
        if (lines.Length == 1 && !lines[0].Contains('\t') && chosen.Count > 1)
        {
            // one value with several rows chosen: it goes into that column of every chosen row
            if (!CardDatabase.Editable(col0)) { Say("Nothing was pasted: No and Serial Number can't be changed.", true); return; }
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
                if (col >= CardDatabase.Headers.Length) break;
                if (!CardDatabase.Editable(col)) continue;
                Db.SetCell(shown[row], col, cells[k]);
                changed++;
            }
            row++;
        }
        if (changed == 0) { Say("Nothing was pasted: No and Serial Number can't be changed.", true); return; }
        RefreshChoices();
        grid.Invalidate();
        Changed($"{changed} cell{(changed == 1 ? "" : "s")} pasted.");
    }

    /// <summary>Puts one value into a column of these rows (Ctrl+V with several rows chosen). Public for tests.</summary>
    public void PasteInto(List<int> rows, int column, string value)
    {
        foreach (var i in rows) Db.SetCell(i, column, value);
        RefreshChoices();
        grid.Invalidate();
        Changed($"{CardDatabase.Headers[column]} pasted into {rows.Count} row{(rows.Count == 1 ? "" : "s")}.");
    }

    const int DateColumn = 7;

    /// <summary>A calendar under a row's date cell; the day chosen goes into every chosen row that includes it (or
    /// that row alone). Public for tests.</summary>
    public void PickDate(int shownRow)
    {
        if (shownRow < 0 || shownRow >= shown.Count) return;
        int at = shown[shownRow];
        var rows = Chosen();
        if (!rows.Contains(at)) rows = new List<int> { at };
        var cell = grid.GetCellDisplayRectangle(DateColumn, shownRow, false);
        DatePopup.Show(grid, CardDatabase.DateOf(Db.Rows[at].Date), day =>
        {
            foreach (var i in rows) Db.SetCell(i, DateColumn, day?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "");
            grid.Invalidate();
            Changed(rows.Count == 1 ? $"Row {at + 1}: date {(day == null ? "cleared" : "set to " + day.Value.ToShortDateString())}."
                : $"Date {(day == null ? "cleared" : "set to " + day.Value.ToShortDateString())} on {rows.Count} rows.");
        }, cell);
    }

    /// <summary>Delete clears the chosen cell (in an editable column) of the chosen rows.</summary>
    void ClearCells()
    {
        if (grid.CurrentCell == null || !CardDatabase.Editable(grid.CurrentCell.ColumnIndex)) return;
        int col = grid.CurrentCell.ColumnIndex;
        var rows = Chosen();
        foreach (var i in rows) Db.SetCell(i, col, "");
        grid.Invalidate();
        Changed($"{CardDatabase.Headers[col]} cleared on {rows.Count} row{(rows.Count == 1 ? "" : "s")}.");
    }

    void AddRows()
    {
        using var f = new AddRowsForm(Db);
        if (f.ShowDialog(this) != DialogResult.OK) return;
        if (Db.Rows.Count == 0) Db.FirstSerial = f.FirstSerial;
        int first = Db.Add(f.Count, f.Template);
        ClearFilter();
        Refill();
        grid.ClearSelection();
        for (int i = first; i < Db.Rows.Count; i++) grid.Rows[i].Selected = true;
        grid.CurrentCell = grid.Rows[first].Cells[2];
        grid.FirstDisplayedScrollingRowIndex = Math.Max(0, first - 2);
        Changed($"{f.Count} row{(f.Count == 1 ? "" : "s")} added: {Db.SerialAt(first)}{(f.Count > 1 ? " → " + Db.SerialAt(Db.Rows.Count - 1) : "")}{(f.Template.Name == "" ? ". Type the names in." : $" for {f.Template.Name}. They are chosen: Print {(f.Count == 1 ? "this card" : $"{f.Count} cards")} prints them.")}");
    }

    void DeleteChosen()
    {
        var chosen = Chosen();
        if (chosen.Count == 0 || !Db.AreLast(chosen))
        {
            Msg.Info(this, "Only the last rows can be deleted, so the serial numbers stay in sequence.\n\nChoose the last row (and the rows just above it) to delete them. A card no longer used keeps its row: set its Status to Void.");
            return;
        }
        string what = chosen.Count == 1 ? $"row {chosen[0] + 1} ({Db.SerialAt(chosen[0])})" : $"the last {chosen.Count} rows ({Db.SerialAt(chosen[0])} → {Db.SerialAt(chosen[^1])})";
        if (!Msg.Confirm(this, $"Delete {what}?\n\nA backup of the database is kept first.", "Delete rows")) return;
        try { CardDatabase.Backup("delete"); } catch { }
        Db.DeleteLast(chosen.Count);
        Refill();
        Changed($"Deleted {what}. The next serial is {Db.SerialAt(Db.Rows.Count)}.");
    }

    // ── Import and export ──

    void Import()
    {
        using var dlg = new OpenFileDialog { Filter = "Excel workbook|*.xlsx;*.xlsm|All files|*.*", Title = "Import the card database" };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        ImportFile(dlg.FileName);
    }

    /// <summary>Reads a sheet, says what will change, and replaces the rows (a backup is kept). Public for tests.</summary>
    public bool ImportFile(string path)
    {
        CardDatabase.Import im;
        try { im = CardDatabase.ReadImport(path); }
        catch (UserError ex) { Msg.Error(this, ex.Message); return false; }
        catch (IOException) { Msg.Error(this, $"{Path.GetFileName(path)} can't be read. If it is open in Excel, close it there and try again."); return false; }
        catch (Exception ex) { Msg.Error(this, "That file can't be read: " + ex.Message); return false; }

        var text = $"{im.Rows.Count:N0} rows from the sheet “{im.SheetName}”, serials from {im.FirstSerial}.";
        if (im.Normalised.Count > 0)
            text += $"\n\nThe same value written in other letter case is made one: {string.Join(", ", im.Normalised.Take(6))}{(im.Normalised.Count > 6 ? $" and {im.Normalised.Count - 6} more" : "")}.";
        if (Db.Rows.Count > 0) text += $"\n\nThey replace the {Db.Rows.Count:N0} rows here now (a backup is kept).";
        bool keep = false;
        if (im.Gaps.Count > 0)
        {
            var gaps = string.Join(", ", im.Gaps.Take(5)) + (im.Gaps.Count > 5 ? $" and {im.Gaps.Count - 5} more" : "");
            if (im.CanKeepSerials)
            {
                var answer = Msg.YesNoCancel(this, text + $"\n\nThe serial numbers are not in one unbroken sequence: {gaps}.\n\n"
                    + $"Yes: every card keeps its serial; {im.Filler:N0} empty row{(im.Filler == 1 ? "" : "s")} fill the missing serials.\n"
                    + $"No: renumber the rows in order from {im.FirstSerial}.", "Import");
                if (answer == DialogResult.Cancel) return false;
                keep = answer == DialogResult.Yes;
            }
            else if (!Msg.Confirm(this, text + $"\n\nThe serial numbers are not in one rising sequence: {gaps}.\n\nThe rows will be renumbered in order from {im.FirstSerial}.", "Import")) return false;
        }
        else if (!Msg.Confirm(this, text, "Import")) return false;

        try { CardDatabase.Backup("import"); } catch { }
        Db.Replace(im, keep);
        ClearFilter();
        Refill();
        Changed($"Imported {im.Rows.Count:N0} rows from {Path.GetFileName(path)}{(keep && im.Filler > 0 ? $", with {im.Filler:N0} empty rows for missing serials" : "")}.");
        return true;
    }

    void Export()
    {
        if (Db.Rows.Count == 0) { Msg.Info(this, "There are no rows to export yet."); return; }
        var rows = Enumerable.Range(0, Db.Rows.Count).ToList();
        if (shown.Count < Db.Rows.Count)
        {
            var answer = Msg.YesNoCancel(this, $"The filter shows {shown.Count:N0} of the {Db.Rows.Count:N0} rows.\n\nYes: export only the {shown.Count:N0} rows shown.\nNo: export all {Db.Rows.Count:N0} rows.", "Export");
            if (answer == DialogResult.Cancel) return;
            if (answer == DialogResult.Yes) rows = shown.ToList();
        }
        using var dlg = new SaveFileDialog { Filter = "Excel workbook|*.xlsx", FileName = "Card database.xlsx", Title = "Export the card database", OverwritePrompt = true };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        try { Db.Export(dlg.FileName, rows); Say($"Exported {rows.Count:N0} rows to {dlg.FileName}."); }
        catch (IOException) { Msg.Error(this, $"{Path.GetFileName(dlg.FileName)} can't be written. If it is open in Excel, close it there and try again."); }
        catch (Exception ex) { Msg.Error(this, "The sheet could not be saved: " + ex.Message); }
    }

    // ── Printing ──

    void PrintChosen()
    {
        if (grid.IsCurrentCellInEditMode) grid.EndEdit();
        var chosen = Chosen();
        if (chosen.Count == 0) return;
        if (chosen.Count > Numbering.MaxQuantity)
        {
            Msg.Info(this, $"Choose at most {Numbering.MaxQuantity} rows to print at once.");
            return;
        }
        var voided = chosen.Where(i => string.Equals(Db.Rows[i].Status, "Void", StringComparison.OrdinalIgnoreCase)).ToList();
        if (voided.Count > 0 && !Msg.Confirm(this, $"{(voided.Count == 1 ? "One of the chosen rows is" : $"{voided.Count} of the chosen rows are")} Void: {string.Join(", ", voided.Take(5).Select(Db.SerialAt))}{(voided.Count > 5 ? " …" : "")}.\n\nPrint {(voided.Count == 1 ? "it" : "them")} anyway? Cards that print are marked {Db.Spelling(6, "issued")}.", "Print Void rows")) return;
        PrintRows(chosen);
    }

    /// <summary>Opens the print dialog with these rows; the ones printed correctly are marked issued, dated today.</summary>
    public void PrintRows(List<int> positions)
    {
        int marked = 0;
        print(this, Db.ToDataSource(positions), rows =>
        {
            var done = rows.Where(r => r >= 0 && r < positions.Count).Select(r => positions[r]).ToList();
            Db.MarkIssued(done, DateTime.Today);
            marked += done.Count;
            // saved at once, while the print dialog is still open: a crash (a printer driver can take the program
            // down) or a run continued later must not lose which cards were printed
            try { Db.Save(); }
            catch (Exception ex) { Msg.Error(this, $"The cards printed, but the database could not be saved: {ex.Message}\n\nMark them {Db.Spelling(6, "issued")} by hand: {string.Join(", ", done.Take(8).Select(Db.SerialAt))}{(done.Count > 8 ? $" and {done.Count - 8} more" : "")}."); }
        });
        if (marked == 0) return;
        Refill();
        Changed($"{marked} card{(marked == 1 ? "" : "s")} printed and marked {Db.Spelling(6, "issued")}, dated today.");
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape && !grid.IsCurrentCellInEditMode) { Close(); return true; }
        if (keyData == (Keys.Control | Keys.F)) { search.Focus(); search.SelectAll(); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (grid.IsCurrentCellInEditMode) grid.EndEdit();
        base.OnFormClosing(e);
    }
}

/// <summary>
/// A table that draws each change into a buffer and shows it in one go. A plain DataGridView paints its background
/// and then each row straight onto the screen, so scrolling (the wheel, the arrow keys, dragging the scroll bar)
/// flickers; the window's own off-screen drawing (<see cref="GlassForm"/>) is only on briefly after a click or key.
/// </summary>
public class SmoothGrid : DataGridView
{
    public SmoothGrid()
    {
        DoubleBuffered = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
    }

    /// <summary>Draws off screen (tests).</summary>
    public bool Buffered => DoubleBuffered && GetStyle(ControlStyles.OptimizedDoubleBuffer);
}

/// <summary>Adds rows at the end of the database: how many, and the values they share (names are typed in after).</summary>
public class AddRowsForm : GlassForm
{
    readonly CardDatabase db;
    readonly NumBox count;
    readonly TextBox first, date, person, employee;
    readonly ChoiceBox dept, type, state;
    readonly Caption range;
    public int Count => (int)count.Value;
    public string FirstSerial => first.Text.Trim().ToUpperInvariant();
    public CardDatabase.Row Template => new()
    {
        Name = person.Text.Trim(), EmployeeId = employee.Text.Trim(), Dept = dept.Text.Trim(), Type = type.Text.Trim(), Status = state.Text.Trim(), Date = CardDatabase.ParseDate(date.Text),
    };

    public AddRowsForm(CardDatabase db)
    {
        this.db = db;
        Text = "Add rows";
        Font = Theme.UiFont;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false; ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(460, 384);

        Controls.Add(new Caption("DATABASE", Theme.Eyebrow, Caption.Kind.Muted).At(24, 18));
        Controls.Add(new Caption("Add rows", Theme.Title).At(22, 32));
        int y = 82;
        Controls.Add(new Caption("How many", Theme.SmallBold).At(24, y));
        count = new NumBox { Location = new Point(24, y + 18), Width = 90, Minimum = 1, Maximum = 1000, Value = 1, BorderStyle = BorderStyle.FixedSingle };
        Controls.Add(count);
        Controls.Add(new Caption("First serial", Theme.SmallBold).At(130, y));
        first = new TextBox { Location = new Point(130, y + 18), Width = 100, BorderStyle = BorderStyle.FixedSingle, MaxLength = 12, Text = db.Rows.Count == 0 ? db.FirstSerial : db.SerialAt(db.Rows.Count), Enabled = db.Rows.Count == 0 };
        Controls.Add(first);
        range = new Caption("", Theme.Small, Caption.Kind.Accent) { AutoSize = false, Location = new Point(244, y + 22), Size = new Size(200, 18) };
        Controls.Add(range);

        y += 58;
        Controls.Add(new Caption("Shared by the new rows (pick or type)", Theme.SmallBold).At(24, y));
        y += 20;
        // one person's cards (e.g. 10 Pin cards for one employee): their name and ID on every new row
        Controls.Add(new Caption("Name", Theme.Small, Caption.Kind.Muted).At(24, y));
        person = new TextBox { Location = new Point(24, y + 17), Width = 260, BorderStyle = BorderStyle.FixedSingle, MaxLength = 100, PlaceholderText = "Empty: type the names in after" };
        Controls.Add(person);
        Controls.Add(new Caption("Employee ID", Theme.Small, Caption.Kind.Muted).At(294, y));
        employee = new TextBox { Location = new Point(294, y + 17), Width = 142, BorderStyle = BorderStyle.FixedSingle, MaxLength = 40 };
        Controls.Add(employee);
        Suggest(employee, db.Rows.Select(r => r.EmployeeId));
        Suggest(person, db.Rows.Select(r => r.Name));
        // an employee already in the database: their name (and Dept) come with the ID
        employee.Leave += (s, e) => FillFromEarlier();
        y += 54;
        ChoiceBox Pick(string label, int x, int width, int column, string initial)
        {
            Controls.Add(new Caption(label, Theme.Small, Caption.Kind.Muted).At(x, y));
            var b = new ChoiceBox { DropDownStyle = ComboBoxStyle.DropDown, Location = new Point(x, y + 17), Width = width };
            foreach (var v in db.Choices(column)) b.Items.Add(v);
            b.Text = initial;
            Controls.Add(b);
            return b;
        }
        dept = Pick("Dept", 24, 130, 4, "");
        type = Pick("Type", 164, 140, 5, "");
        state = Pick("Status", 314, 122, 6, db.Spelling(6, "created"));
        y += 54;
        Controls.Add(new Caption("date", Theme.Small, Caption.Kind.Muted).At(24, y));
        date = new TextBox { Location = new Point(24, y + 17), Width = 130, BorderStyle = BorderStyle.FixedSingle, Text = DateTime.Today.ToShortDateString() };
        DatePopup.Attach(date);
        Controls.Add(date);
        Controls.Add(new Caption("No and Serial Number follow on from the last row.", Theme.Small, Caption.Kind.Muted).At(164, y + 21));

        var ok = new FlatButton("Add rows") { Primary = true, Size = new Size(110, 32), Location = new Point(ClientSize.Width - 134, ClientSize.Height - 50) };
        var cancel = new FlatButton("Cancel") { Quiet = false, Size = new Size(86, 32), Location = new Point(ClientSize.Width - 228, ClientSize.Height - 50) };
        ok.Click += (s, e) => Accept();
        cancel.Click += (s, e) => Close();
        Controls.AddRange(new Control[] { ok, cancel });
        count.ValueChanged += (s, e) => ShowRange();
        first.TextChanged += (s, e) => ShowRange();
        AcceptButton = null;
        Dpi.ScaleForm(this);
        Theme.Apply(this);
        ShowRange();
    }

    public override string HelpTopic => "database";

    static void Suggest(TextBox box, IEnumerable<string> values)
    {
        var known = new AutoCompleteStringCollection();
        known.AddRange(values.Where(v => v != "").Distinct(StringComparer.OrdinalIgnoreCase).ToArray());
        box.AutoCompleteCustomSource = known;
        box.AutoCompleteMode = AutoCompleteMode.SuggestAppend;
        box.AutoCompleteSource = AutoCompleteSource.CustomSource;
    }

    /// <summary>Fills the fields as if typed (tests).</summary>
    public void FillForTests(int howMany, string name, string id, string typeText)
    {
        count.Value = howMany; person.Text = name; employee.Text = id; type.Text = typeText;
        FillFromEarlier();
    }

    /// <summary>When the Employee ID is already in the database and Name (or Dept) is empty, takes them from that
    /// employee's newest row.</summary>
    void FillFromEarlier()
    {
        var id = employee.Text.Trim();
        if (id == "") return;
        var earlier = db.Rows.LastOrDefault(r => string.Equals(r.EmployeeId, id, StringComparison.OrdinalIgnoreCase));
        if (earlier == null) return;
        if (person.Text.Trim() == "") person.Text = earlier.Name;
        if (dept.Text.Trim() == "") dept.Text = earlier.Dept;
    }

    void ShowRange()
    {
        bool valid = Serials.Valid(FirstSerial);
        var start = db.Rows.Count == 0 ? FirstSerial : db.SerialAt(db.Rows.Count);
        range.Text = !valid ? "A serial is letters then digits, e.g. JTA01" : Count == 1 ? start : $"{start} → {Serials.At(start, Count - 1)}";
        range.ForeColor = valid ? Theme.Accent : Theme.Danger;
    }

    void Accept()
    {
        if (!Serials.Valid(FirstSerial)) { Msg.Error(this, "Type the first serial as letters then digits, e.g. JTA01."); first.Focus(); return; }
        if (date.Text.Trim() != "" && CardDatabase.DateOf(CardDatabase.ParseDate(date.Text)) == null) { Msg.Error(this, "The date can't be read. Type it as " + DateTime.Today.ToShortDateString() + ", or leave it empty."); date.Focus(); return; }
        DialogResult = DialogResult.OK;
        Close();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape) { Close(); return true; }
        if (keyData == Keys.Enter && ActiveControl is not ComboBox { DroppedDown: true }) { Accept(); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }
}
