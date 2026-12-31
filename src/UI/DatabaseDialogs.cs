using CardStudio.Model;
using CardStudio.Model.Excel;

namespace CardStudio.UI;

/// <summary>Chooses this computer's Jumper log and Jumper request workbooks (in its OneDrive folder).</summary>
public class WorkbooksForm : GlassForm
{
    readonly TextBox log, request;
    readonly Caption logNote, requestNote;
    public string LogPath => log.Text.Trim();
    public string RequestPath => request.Text.Trim();

    public WorkbooksForm(string logPath, string requestPath)
    {
        Text = "Workbooks";
        Font = Theme.UiFont;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false; ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(620, 330);
        Controls.Add(new Caption("DATABASE", Theme.Eyebrow, Caption.Kind.Muted).At(24, 18));
        Controls.Add(new Caption("Workbooks", Theme.Title).At(22, 32));
        Controls.Add(new Caption("The two shared workbooks, as this computer finds them in its OneDrive folder. They stay the master copy:\nthe Database page reads them and writes its changes into them through Excel.", Theme.Small, Caption.Kind.Muted).At(24, 72));

        (TextBox, Caption) Row(string label, string value, int y, string key)
        {
            Controls.Add(new Caption(label, Theme.SmallBold).At(24, y));
            var box = new TextBox { Location = new Point(24, y + 18), Width = 470, BorderStyle = BorderStyle.FixedSingle, Text = value };
            var browse = new FlatButton("Browse…") { Quiet = false, Location = new Point(504, y + 16), Size = new Size(92, 28) };
            var note = new Caption("", Theme.Small, Caption.Kind.Muted) { AutoSize = false, AutoEllipsis = true, Location = new Point(24, y + 44), Size = new Size(572, 18) };
            browse.Click += (s, e) =>
            {
                using var dlg = new OpenFileDialog { Filter = "Excel workbook|*.xlsx;*.xlsm", Title = label };
                if (File.Exists(box.Text)) { dlg.InitialDirectory = Path.GetDirectoryName(box.Text); dlg.FileName = Path.GetFileName(box.Text); }
                else if (CloudFiles.Folders().FirstOrDefault(Directory.Exists) is { } synced) dlg.InitialDirectory = synced;
                if (dlg.ShowDialog(this) == DialogResult.OK) box.Text = dlg.FileName;
            };
            box.TextChanged += (s, e) => Describe(box, note, key);
            Controls.AddRange(new Control[] { box, browse, note });
            return (box, note);
        }
        (log, logNote) = Row("Jumper log (every tag with its Serial Number)", logPath, 116, Jumpers.LogKey);
        (request, requestNote) = Row("Jumper request (the form responses, with an Id column)", requestPath, 190, Jumpers.RequestKey);

        var ok = new FlatButton("Use these") { Primary = true, Size = new Size(110, 32), Location = new Point(ClientSize.Width - 134, ClientSize.Height - 50) };
        var cancel = new FlatButton("Cancel") { Quiet = false, Size = new Size(86, 32), Location = new Point(ClientSize.Width - 228, ClientSize.Height - 50) };
        ok.Click += (s, e) => Accept();
        cancel.Click += (s, e) => Close();
        Controls.AddRange(new Control[] { ok, cancel });
        Dpi.ScaleForm(this);
        Theme.Apply(this);
        Describe(log, logNote, Jumpers.LogKey);
        Describe(request, requestNote, Jumpers.RequestKey);
    }

    public override string HelpTopic => "database";

    static string Check(string path, string key, out bool ok)
    {
        ok = false;
        if (path == "") return "Not chosen.";
        if (!File.Exists(path)) return "Not found on this computer.";
        try
        {
            var b = Xlsx.Read(path, key);
            if (b.Sheets.Count == 0) return $"No sheet with a “{key}” heading: is this the right workbook?";
            ok = true;
            return $"Sheet “{b.Sheets[0].Name}”: {b.Sheets[0].Rows.Count:N0} rows{(b.Sheets[0].Table != null ? $" (table {b.Sheets[0].Table})" : "")}.";
        }
        catch (Exception ex) { return "Can't be read: " + ex.Message; }
    }

    void Describe(TextBox box, Caption note, string key)
    {
        note.Text = Check(box.Text.Trim(), key, out bool ok);
        note.ForeColor = ok || box.Text.Trim() == "" ? Theme.Muted : Theme.Danger;
    }

    void Accept()
    {
        foreach (var (path, key, what) in new[] { (LogPath, Jumpers.LogKey, "Jumper log"), (RequestPath, Jumpers.RequestKey, "Jumper request") })
        {
            if (path == "") continue;
            var text = Check(path, key, out bool ok);
            if (!ok) { Msg.Error(this, $"The {what} workbook: {text}"); return; }
        }
        DialogResult = DialogResult.OK;
        Close();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape) { Close(); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }
}

/// <summary>Before making a request's tags: who and what, and the serials they will get.</summary>
public class MakeTagsForm : GlassForm
{
    readonly JumperLog log;
    readonly int count;
    readonly TextBox first;
    readonly Caption range;
    public string FirstSerial => first.Text.Trim().ToUpperInvariant();

    public MakeTagsForm(JumperLog log, JumperRequests req, XRow r, List<string> made)
    {
        this.log = log;
        var q = req.Quantities(r);
        count = q.Sum(x => x.Count);
        Text = "Make tags";
        Font = Theme.UiFont;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false; ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(480, made.Count > 0 ? 356 : 320);
        Controls.Add(new Caption("REQUEST " + r.Key, Theme.Eyebrow, Caption.Kind.Muted).At(24, 18));
        Controls.Add(new Caption("Make tags", Theme.Title).At(22, 32));
        int y = 80;
        void Line(string label, string value)
        {
            Controls.Add(new Caption(label, Theme.Small, Caption.Kind.Muted).At(24, y + 2));
            Controls.Add(new Caption(value == "" ? "—" : value, Theme.Bold) { AutoSize = false, AutoEllipsis = true, Location = new Point(130, y), Size = new Size(326, 20) });
            y += 26;
        }
        Line("For", req.Person(r));
        Line("8-ID", req.PersonId(r));
        Line("Department", req.Dept(r));
        Line("Jumpers", string.Join(", ", q.Select(x => $"{x.Count} × {x.Type}")) + $"  ({count} tag{(count == 1 ? "" : "s")})");
        if (made.Count > 0)
        {
            Controls.Add(new Caption($"This request already has tags {SerialList.Format(made)}. These are made as well.", Theme.Small, Caption.Kind.Danger) { AutoSize = false, Location = new Point(24, y + 4), Size = new Size(432, 32) });
            y += 36;
        }
        y += 8;
        Controls.Add(new Caption("First serial", Theme.SmallBold).At(24, y));
        first = new TextBox { Location = new Point(24, y + 18), Width = 100, BorderStyle = BorderStyle.FixedSingle, MaxLength = 12, Text = log.NextSerials(1).FirstOrDefault() ?? "" };
        Controls.Add(first);
        range = new Caption("", Theme.Small, Caption.Kind.Accent) { AutoSize = false, Location = new Point(136, y + 22), Size = new Size(320, 18) };
        Controls.Add(range);
        Controls.Add(new Caption("They go into the Jumper log as “tag created”, then the print dialog opens with them.", Theme.Small, Caption.Kind.Muted).At(24, y + 52));
        first.TextChanged += (s, e) => ShowRange();

        var ok = new FlatButton("Make tags and print →") { Primary = true, Size = new Size(186, 32), Location = new Point(ClientSize.Width - 210, ClientSize.Height - 50) };
        var cancel = new FlatButton("Cancel") { Quiet = false, Size = new Size(86, 32), Location = new Point(ClientSize.Width - 304, ClientSize.Height - 50) };
        ok.Click += (s, e) => Accept();
        cancel.Click += (s, e) => Close();
        Controls.AddRange(new Control[] { ok, cancel });
        Dpi.ScaleForm(this);
        Theme.Apply(this);
        ShowRange();
    }

    public override string HelpTopic => "database";

    void ShowRange()
    {
        bool valid = Serials.Valid(FirstSerial);
        range.Text = !valid ? "A serial is letters then digits, e.g. JTR54" : SerialList.Format(log.NextSerials(count, FirstSerial));
        range.ForeColor = valid ? Theme.Accent : Theme.Danger;
    }

    void Accept()
    {
        if (!Serials.Valid(FirstSerial)) { Msg.Error(this, "Type the first serial as letters then digits, e.g. JTR54."); first.Focus(); return; }
        DialogResult = DialogResult.OK;
        Close();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape) { Close(); return true; }
        if (keyData == Keys.Enter) { Accept(); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }
}

/// <summary>Adds tags to the end of the Jumper log without a request: how many, for whom, and the first serial.</summary>
public class AddRowsForm : GlassForm
{
    readonly JumperLog log;
    readonly NumBox count;
    readonly TextBox first, person, employee;
    readonly ChoiceBox dept, type;
    readonly Caption range;
    public int Count => (int)count.Value;
    public string FirstSerial => first.Text.Trim().ToUpperInvariant();
    public string PersonName => person.Text.Trim();
    public string PersonId => employee.Text.Trim();
    public string Dept => dept.Text.Trim();
    public string Type => type.Text.Trim();

    public AddRowsForm(JumperLog log)
    {
        this.log = log;
        Text = "Add rows";
        Font = Theme.UiFont;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false; ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(460, 330);

        Controls.Add(new Caption("JUMPER LOG", Theme.Eyebrow, Caption.Kind.Muted).At(24, 18));
        Controls.Add(new Caption("Add rows", Theme.Title).At(22, 32));
        int y = 82;
        Controls.Add(new Caption("How many", Theme.SmallBold).At(24, y));
        count = new NumBox { Location = new Point(24, y + 18), Width = 90, Minimum = 1, Maximum = 500, Value = 1, BorderStyle = BorderStyle.FixedSingle };
        Controls.Add(count);
        Controls.Add(new Caption("First serial", Theme.SmallBold).At(130, y));
        first = new TextBox { Location = new Point(130, y + 18), Width = 100, BorderStyle = BorderStyle.FixedSingle, MaxLength = 12, Text = log.NextSerials(1).FirstOrDefault() ?? "" };
        Controls.Add(first);
        range = new Caption("", Theme.Small, Caption.Kind.Accent) { AutoSize = false, Location = new Point(244, y + 22), Size = new Size(200, 18) };
        Controls.Add(range);

        y += 58;
        Controls.Add(new Caption("Name", Theme.Small, Caption.Kind.Muted).At(24, y));
        person = new TextBox { Location = new Point(24, y + 17), Width = 260, BorderStyle = BorderStyle.FixedSingle, MaxLength = 100, PlaceholderText = "Empty: type the names in after" };
        Controls.Add(person);
        Controls.Add(new Caption(log.Heading(JumperLog.Id8), Theme.Small, Caption.Kind.Muted).At(294, y));
        employee = new TextBox { Location = new Point(294, y + 17), Width = 142, BorderStyle = BorderStyle.FixedSingle, MaxLength = 40 };
        Controls.Add(employee);
        // an 8ID is never completed by itself: "1234" may be a new one, and it fills in the person
        Typing.Suggest(employee, Enumerable.Range(0, log.Count).Select(i => log.Text(i, JumperLog.Id8)), append: false);
        Typing.Suggest(person, Enumerable.Range(0, log.Count).Select(i => log.Text(i, JumperLog.Name)));
        employee.Leave += (s, e) => FillFromEarlier();
        y += 54;
        ChoiceBox Pick(string label, int x, int width, int field)
        {
            Controls.Add(new Caption(label, Theme.Small, Caption.Kind.Muted).At(x, y));
            var b = new ChoiceBox { DropDownStyle = ComboBoxStyle.DropDown, Location = new Point(x, y + 17), Width = width };
            Typing.Suggest(b, log.Offered(field));
            Controls.Add(b);
            return b;
        }
        dept = Pick(log.Heading(JumperLog.Dept), 24, 200, JumperLog.Dept);
        type = Pick(log.Heading(JumperLog.Type), 236, 200, JumperLog.Type);
        Controls.Add(new Caption("They go at the end of the Jumper log as “tag created”,\nnumbered on from its last row.", Theme.Small, Caption.Kind.Muted).At(24, y + 52));

        var ok = new FlatButton("Add rows") { Primary = true, Size = new Size(110, 32), Location = new Point(ClientSize.Width - 134, ClientSize.Height - 50) };
        var cancel = new FlatButton("Cancel") { Quiet = false, Size = new Size(86, 32), Location = new Point(ClientSize.Width - 228, ClientSize.Height - 50) };
        ok.Click += (s, e) => Accept();
        cancel.Click += (s, e) => Close();
        Controls.AddRange(new Control[] { ok, cancel });
        count.ValueChanged += (s, e) => ShowRange();
        first.TextChanged += (s, e) => ShowRange();
        Dpi.ScaleForm(this);
        Theme.Apply(this);
        ShowRange();
    }

    public override string HelpTopic => "database";

    /// <summary>Fills the fields as if typed (tests).</summary>
    public void FillForTests(int howMany, string name, string id, string typeText)
    {
        count.Value = howMany; person.Text = name; employee.Text = id; type.Text = typeText;
        FillFromEarlier();
    }

    /// <summary>An 8ID already in the log: the name and Dept of that person's newest row.</summary>
    void FillFromEarlier()
    {
        var id = employee.Text.Trim();
        if (id == "") return;
        for (int i = log.Count - 1; i >= 0; i--)
            if (string.Equals(log.Text(i, JumperLog.Id8), id, StringComparison.OrdinalIgnoreCase))
            {
                if (person.Text.Trim() == "") person.Text = log.Text(i, JumperLog.Name);
                if (dept.Text.Trim() == "") dept.Text = log.Text(i, JumperLog.Dept);
                return;
            }
    }

    void ShowRange()
    {
        bool valid = Serials.Valid(FirstSerial);
        range.Text = !valid ? "A serial is letters then digits, e.g. JTR54" : SerialList.Format(log.NextSerials(Count, FirstSerial));
        range.ForeColor = valid ? Theme.Accent : Theme.Danger;
    }

    void Accept()
    {
        if (!Serials.Valid(FirstSerial)) { Msg.Error(this, "Type the first serial as letters then digits, e.g. JTR54."); first.Focus(); return; }
        // Enter adds them without leaving the box: what leaving would have done comes first
        ActiveControl = null;
        dept.Text = Typing.KnownSpelling(log.Offered(JumperLog.Dept), dept.Text);
        type.Text = Typing.KnownSpelling(log.Offered(JumperLog.Type), type.Text);
        FillFromEarlier();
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

/// <summary>What Check workbooks found: problems for a person, and fixes to choose (written through Excel, each
/// only if the cell still holds what was shown).</summary>
public class CheckWorkbooksForm : GlassForm
{
    readonly List<JumperWork.Issue> issues;
    readonly SmoothGrid grid;
    readonly bool[] pick;
    public List<Pending.Item> Fixes { get; } = new();

    public CheckWorkbooksForm(List<JumperWork.Issue> issues)
    {
        this.issues = issues;
        pick = issues.Select(i => i.Fix != null).ToArray();
        Text = "Check workbooks";
        Font = Theme.UiFont;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false; ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(900, 560);
        Controls.Add(new Caption("DATABASE", Theme.Eyebrow, Caption.Kind.Muted).At(24, 18));
        Controls.Add(new Caption("Check workbooks", Theme.Title).At(22, 32));
        int fixable = issues.Count(i => i.Fix != null);
        Controls.Add(new Caption(issues.Count == 0 ? "Nothing to correct: the Jumper log and the requests agree."
            : fixable == issues.Count ? $"{issues.Count:N0} found, all of which can be fixed here (ticked)."
            : fixable == 0 ? $"{issues.Count:N0} found, for a person to correct in Excel."
            : $"{issues.Count:N0} found. {fixable:N0} can be fixed here (ticked); the rest are for a person to correct in Excel.", Theme.UiFont, Caption.Kind.Muted).At(24, 72));

        var card = new SurfaceCard { Location = new Point(18, 100), Size = new Size(ClientSize.Width - 36, ClientSize.Height - 160), Shadow = false, Radius = 12, Padding = new Padding(6, 6, 6, 10) };
        grid = new SmoothGrid
        {
            Dock = DockStyle.Fill, VirtualMode = true, AllowUserToAddRows = false, AllowUserToDeleteRows = false, AllowUserToResizeRows = false, RowHeadersVisible = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, Font = Theme.UiFont,
            ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing,
        };
        grid.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = "Fix", FillWeight = 30 });
        foreach (var (h, w) in new[] { ("Check", 150), ("Where", 110), ("Details", 420) })
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = h, FillWeight = w, ReadOnly = true, SortMode = DataGridViewColumnSortMode.NotSortable });
        grid.CellValueNeeded += (s, e) =>
        {
            if (e.RowIndex < 0 || e.RowIndex >= issues.Count) return;
            var i = issues[e.RowIndex];
            e.Value = e.ColumnIndex switch { 0 => i.Fix != null && pick[e.RowIndex], 1 => i.Kind, 2 => i.Where, _ => i.Detail };
        };
        grid.CellValuePushed += (s, e) => { if (e.ColumnIndex == 0 && issues[e.RowIndex].Fix != null) pick[e.RowIndex] = e.Value is true; };
        grid.CellBeginEdit += (s, e) => { if (e.ColumnIndex != 0 || issues[e.RowIndex].Fix == null) e.Cancel = true; };
        grid.CurrentCellDirtyStateChanged += (s, e) => { if (grid.IsCurrentCellDirty) grid.CommitEdit(DataGridViewDataErrorContexts.Commit); };
        grid.DataError += (s, e) => e.ThrowException = false;
        grid.RowCount = issues.Count;
        card.Controls.Add(grid);
        Controls.Add(card);

        var fix = new FlatButton("Fix the ticked ones") { Primary = true, Size = new Size(160, 32), Location = new Point(ClientSize.Width - 184, ClientSize.Height - 50), Enabled = fixable > 0 };
        var close = new FlatButton("Close") { Quiet = false, Size = new Size(86, 32), Location = new Point(ClientSize.Width - 278, ClientSize.Height - 50) };
        fix.Click += (s, e) => Accept();
        close.Click += (s, e) => Close();
        Controls.AddRange(new Control[] { fix, close });
        Dpi.ScaleForm(this);
        grid.RowTemplate.Height = Dpi.S(26);
        grid.ColumnHeadersHeight = Dpi.S(32);
        Theme.Apply(this);
    }

    public override string HelpTopic => "database";

    public void Accept()
    {
        Fixes.Clear();
        for (int i = 0; i < issues.Count; i++) if (pick[i] && issues[i].Fix != null) Fixes.Add(issues[i].Fix);
        if (Fixes.Count == 0) return;
        if (!Msg.Confirm(this, $"Write {Fixes.Count} fix{(Fixes.Count == 1 ? "" : "es")} into the workbooks? A cell someone changed meanwhile is left as it is.", "Check workbooks")) { Fixes.Clear(); return; }
        DialogResult = DialogResult.OK;
        Close();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape) { Close(); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }
}
