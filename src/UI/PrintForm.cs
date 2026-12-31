using CardStudio.Model;
using CardStudio.Render;

namespace CardStudio.UI;

/// <summary>
/// Print one card (the default) or a run of cards numbered in sequence. Shows the first (and last) card exactly as
/// it will print, checks the design, and after a run prints correctly moves the card number on, so the sequence
/// continues next time. The number is kept in the settings, outside the design, so undo never winds it back.
/// </summary>
public class PrintForm : GlassForm
{
    readonly Project project;
    readonly Settings settings;
    readonly TextBox number;
    readonly NumericUpDown quantity;
    readonly RadioButton frontOnly, bothSides, vivid, extra, standard;
    readonly Caption summary, numberHint, readinessTitle, readinessText;
    readonly GlassCard readiness;
    bool readinessIssues;
    readonly FlowLayoutPanel preview;
    readonly FlatButton printButton, preferences;
    readonly ComboBox printerBox;
    readonly NumericUpDown offsetX, offsetY;
    readonly Caption printerNote;
    const string AskEachTime = "Ask each time (Windows print dialog)";
    DataSource data;
    /// <summary>After a run in which cards here and there didn't print (card 3 and card 7 of 10): just those cards,
    /// as places after the card number and first row shown, to print again. Null: the run is the number and
    /// quantity (or rows) shown.</summary>
    int[] pick;
    FlatButton lessButton, moreButton;
    readonly NumBox fromRow, toRow;
    readonly Caption dataInfo;
    readonly FlatButton clearData;
    /// <summary>Read once when the window opens: asking Windows can be slow with network printers.</summary>
    readonly List<string> installedPrinters = CardPrinter.InstalledPrinters();
    readonly ToolTip tips = new();
    readonly System.Windows.Forms.Timer previewTimer = new() { Interval = 150 };
    readonly List<Image> previewImages = new();

    public PrintForm(Project project, Settings settings)
    {
        this.project = project; this.settings = settings;
        Text = "Print cards";
        Font = Theme.UiFont;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false; ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(860, Math.Min(680, Screen.PrimaryScreen.WorkingArea.Height - 48));
        KeyPreview = true;

        Controls.Add(new Caption("CHECK BEFORE PRINTING", Theme.Eyebrow, Caption.Kind.Muted).At(24, 18));
        Controls.Add(new Caption("Print cards", Theme.Title).At(22, 32));
        summary = new Caption("", Theme.UiFont, Caption.Kind.Muted).At(24, 66);
        Controls.Add(summary);

        int y = 98;
        Controls.Add(new Caption("Card number", Theme.SmallBold).At(24, y));
        number = new TextBox { Location = new Point(24, y + 18), Width = 190, MaxLength = 40, Font = new Font("Segoe UI", 10.5f * Dpi.Boost), BorderStyle = BorderStyle.FixedSingle, Text = settings.NextCardNumber };
        Controls.Add(number);
        numberHint = new Caption("", Theme.Small, Caption.Kind.Muted) { AutoSize = false, Size = new Size(200, 34), Location = new Point(24, y + 48) };
        Controls.Add(numberHint);

        Controls.Add(new Caption("Quantity", Theme.SmallBold).At(240, y));
        var less = new FlatButton("−") { Quiet = false, Location = new Point(240, y + 18), Size = new Size(28, 27) };
        quantity = new NumBox { Location = new Point(272, y + 19), Width = 62, Minimum = 1, Maximum = Numbering.MaxQuantity, Value = 1, Font = new Font("Segoe UI", 10f * Dpi.Boost), BorderStyle = BorderStyle.FixedSingle, TextAlign = HorizontalAlignment.Center };
        var more = new FlatButton("+") { Quiet = false, Location = new Point(338, y + 18), Size = new Size(28, 27) };
        less.Click += (s, e) => quantity.Value = Math.Max(quantity.Minimum, quantity.Value - 1);
        more.Click += (s, e) => quantity.Value = Math.Min(quantity.Maximum, quantity.Value + 1);
        Controls.AddRange(new Control[] { less, quantity, more });
        lessButton = less; moreButton = more;
        Controls.Add(new Caption($"Cards are numbered in sequence (up to {Numbering.MaxQuantity}).", Theme.Small, Caption.Kind.Muted) { AutoSize = false, Size = new Size(150, 34), Location = new Point(240, y + 48) });

        // Each group of choices sits in its own panel, so the two groups pick independently.
        var sides = new Panel { Location = new Point(420, y), Size = new Size(190, 80) };
        sides.Controls.Add(new Caption("Sides", Theme.SmallBold).At(0, 0));
        frontOnly = new RadioButton { Text = "Front only", Location = new Point(2, 20), AutoSize = true };
        bothSides = new RadioButton { Text = "Front and back", Location = new Point(2, 44), AutoSize = true };
        sides.Controls.AddRange(new Control[] { frontOnly, bothSides });
        Controls.Add(sides);
        var colour = new Panel { Location = new Point(624, y), Size = new Size(212, 80) };
        colour.Controls.Add(new Caption("Colour", Theme.SmallBold).At(0, 0));
        vivid = new RadioButton { Text = "Vivid", Location = new Point(2, 20), AutoSize = true };
        extra = new RadioButton { Text = "Extra vivid", Location = new Point(90, 20), AutoSize = true };
        standard = new RadioButton { Text = "As designed", Location = new Point(2, 44), AutoSize = true };
        colour.Controls.AddRange(new Control[] { vivid, extra, standard });
        Controls.Add(colour);

        tips.SetToolTip(vivid, "Card printers print paler than a screen shows. Vivid strengthens colours and slightly deepens mid-tones.");
        tips.SetToolTip(extra, "More of both, for printers or ribbons that still print pale.");
        tips.SetToolTip(standard, "Prints the colours unchanged, with the printer driver's own colour setting.");
        (settings.PrintBothSides ? bothSides : frontOnly).Checked = true;
        (settings.PrintColor == "extra" ? extra : settings.PrintColor == "standard" ? standard : vivid).Checked = true;

        y += 88;
        // The card printer of this computer, as TeamWork's label printer: chosen once, then cards print straight to it.
        var pc = settings.ThisPc;
        Controls.Add(new Caption("Printer on this computer", Theme.SmallBold).At(24, y));
        printerBox = new ChoiceBox { DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat, Location = new Point(24, y + 18), Width = 330 };
        printerBox.Items.Add(AskEachTime);
        foreach (var name in installedPrinters) printerBox.Items.Add(name);
        if (pc.Printer != "" && !printerBox.Items.Contains(pc.Printer)) printerBox.Items.Add(pc.Printer);   // chosen before, not installed now
        printerBox.SelectedIndex = pc.Printer == "" ? 0 : printerBox.Items.IndexOf(pc.Printer);
        Controls.Add(printerBox);
        preferences = new FlatButton("Preferences…") { Quiet = false, Location = new Point(362, y + 16), Size = new Size(112, 28) };
        tips.SetToolTip(preferences, "The printer driver's own settings: ribbon, colour, the edge a two-sided card turns on. Kept for this computer. Two-sided printing itself follows Front only / Front and back.");
        preferences.Click += (s, e) => EditPreferences();
        Controls.Add(preferences);
        Controls.Add(new Caption("Position (mm)", Theme.SmallBold).At(500, y));
        offsetX = new NumBox { Location = new Point(500, y + 19), Width = 62, Minimum = -10, Maximum = 10, Increment = 0.5m, DecimalPlaces = 1, Value = (decimal)pc.OffsetX, BorderStyle = BorderStyle.FixedSingle };
        offsetY = new NumBox { Location = new Point(616, y + 19), Width = 62, Minimum = -10, Maximum = 10, Increment = 0.5m, DecimalPlaces = 1, Value = (decimal)pc.OffsetY, BorderStyle = BorderStyle.FixedSingle };
        Controls.Add(offsetX); Controls.Add(offsetY);
        Controls.Add(new Caption("right", Theme.Small, Caption.Kind.Muted).At(566, y + 22));
        Controls.Add(new Caption("down", Theme.Small, Caption.Kind.Muted).At(682, y + 22));
        offsetX.ValueChanged += (s, e) => { settings.ThisPc.OffsetX = (double)offsetX.Value; settings.Save(); };
        offsetY.ValueChanged += (s, e) => { settings.ThisPc.OffsetY = (double)offsetY.Value; settings.Save(); };
        printerNote = new Caption("", Theme.Small, Caption.Kind.Muted) { AutoSize = false, Location = new Point(24, y + 50), Size = new Size(812, 30) };
        Controls.Add(printerNote);
        printerBox.SelectedIndexChanged += (s, e) =>
        {
            var chosen = printerBox.SelectedIndex <= 0 ? "" : (string)printerBox.SelectedItem;
            var mine = settings.ThisPc;
            if (chosen == mine.Printer) return;
            mine.Printer = chosen;
            mine.Preferences = null;   // settings belong to one printer's driver
            settings.Save();
            UpdateDialog();
        };

        y += 86;
        // Data merge: one card per spreadsheet row
        Controls.Add(new Caption("Data merge", Theme.SmallBold).At(24, y));
        var chooseData = new FlatButton("Spreadsheet…") { Quiet = false, Location = new Point(24, y + 18), Size = new Size(118, 28) };
        tips.SetToolTip(chooseData, "Print one card per row of an Excel or CSV file. Use {{Column name}} in text, QR and barcode items; a picture item whose text is {{Column}} shows the picture file named there.");
        chooseData.Click += (s, e) => ChooseData();
        Controls.Add(chooseData);
        dataInfo = new Caption("No spreadsheet: cards come from the design and the card number.", Theme.Small, Caption.Kind.Muted) { AutoSize = false, AutoEllipsis = true, Location = new Point(150, y + 24), Size = new Size(420, 18) };
        Controls.Add(dataInfo);
        Controls.Add(new Caption("Rows", Theme.Small, Caption.Kind.Muted).At(580, y + 24));
        fromRow = new NumBox { Location = new Point(616, y + 19), Width = 58, Minimum = 1, Maximum = 1, Value = 1, BorderStyle = BorderStyle.FixedSingle, Enabled = false };
        Controls.Add(new Caption("to", Theme.Small, Caption.Kind.Muted).At(680, y + 24));
        toRow = new NumBox { Location = new Point(700, y + 19), Width = 58, Minimum = 1, Maximum = 1, Value = 1, BorderStyle = BorderStyle.FixedSingle, Enabled = false };
        Controls.AddRange(new Control[] { fromRow, toRow });
        clearData = new FlatButton("✕") { Quiet = false, Location = new Point(766, y + 18), Size = new Size(30, 28), Enabled = false };
        tips.SetToolTip(clearData, "Stop using the spreadsheet");
        clearData.Click += (s, e) => { SetData(null); };
        Controls.Add(clearData);
        fromRow.ValueChanged += (s, e) => { if (toRow.Value < fromRow.Value) toRow.Value = fromRow.Value; ClampRows(); UpdateDialog(); };
        toRow.ValueChanged += (s, e) => { if (fromRow.Value > toRow.Value) fromRow.Value = toRow.Value; ClampRows(); UpdateDialog(); };

        y += 54;
        readiness = new GlassCard { Location = new Point(20, y - 4), Size = new Size(820, 60), Shadow = false, Radius = 12, Padding = new Padding(0), TintOf = () => readinessIssues ? Color.FromArgb(230, Theme.Warn) : Color.FromArgb(200, Theme.AccentSoft) };
        readinessTitle = new Caption("", Theme.SmallBold).At(16, 12);
        readinessText = new Caption("", Theme.Small) { AutoSize = false, Location = new Point(16, 29), Size = new Size(790, 20), AutoEllipsis = true };
        readiness.Controls.AddRange(new Control[] { readinessTitle, readinessText });
        Controls.Add(readiness);

        y += 60;
        int footY = ClientSize.Height - 58;
        preview = new FlowLayoutPanel { Location = new Point(24, y), Size = new Size(812, footY - y - 8), AutoScroll = true, WrapContents = true, BackColor = Color.Transparent, Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right };
        Controls.Add(preview);

        var foot = new SidePanel { Location = new Point(0, footY), Size = new Size(ClientSize.Width, 58), Edges = AnchorStyles.Top, Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right };   // stays at the bottom when a scaled window is capped to the screen
        foot.Controls.Add(new Caption("Print alignment test checks the card size, the position and how the back lines up with the front.", Theme.Small, Caption.Kind.Muted) { AutoSize = false, Location = new Point(24, 12), Size = new Size(330, 34) });
        var history = new FlatButton("History…") { Location = new Point(362, 14), Size = new Size(96, 32), Quiet = false };
        tips.SetToolTip(history, "Every print run: which card numbers, when, on which printer. Choose a run to print it again.");
        history.Click += (s, e) => ShowHistory();
        foot.Controls.Add(history);
        var calibration = new FlatButton("Print alignment test") { Location = new Point(466, 14), Size = new Size(150, 32), Quiet = false };
        calibration.Click += (s, e) => PrintCalibration();
        foot.Controls.Add(calibration);
        printButton = new FlatButton("Print 1 card →") { Primary = true, Location = new Point(628, 14), Size = new Size(208, 32) };
        printButton.Click += (s, e) => PrintCards();
        foot.Controls.Add(printButton);
        Controls.Add(foot);

        number.TextChanged += (s, e) => UpdateDialog();
        quantity.ValueChanged += (s, e) => UpdateDialog();
        foreach (var r in new[] { frontOnly, bothSides, vivid, extra, standard }) r.CheckedChanged += (s, e) => { if (((RadioButton)s).Checked) UpdateDialog(); };
        number.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter && printButton.Enabled) { e.SuppressKeyPress = true; PrintCards(); } };
        previewTimer.Tick += (s, e) => { previewTimer.Stop(); DrawPreviews(); };
        Dpi.ScaleForm(this);   // laid out in 100 % pixels, scaled once for the screen
        Theme.Apply(this);
        UpdateDialog();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape) { Close(); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        if (printButton.Enabled) printButton.Focus(); else number.Focus();
    }

    /// <param name="Data">With a spreadsheet: card i shows row FirstRow + i (0-based).</param>
    /// <param name="Pick">Only these cards: card i is the one Pick[i] places after Start (and FirstRow).</param>
    public record Options(string Start, int Quantity, int[] Sides, CardRenderer.ColorMode Color, DataSource Data = null, int FirstRow = 0, int[] Pick = null)
    {
        /// <summary>Card i's place after the first card number and row.</summary>
        public int Place(int card) => Pick != null && card >= 0 && card < Pick.Length ? Pick[card] : card;
        public int RowOf(int card) => FirstRow + Place(card);
        /// <summary>The cards take their numbers from the spreadsheet (the card database's serials), not the counter.</summary>
        public bool NumbersFromData => Data?.CardNumberColumn != null;
        /// <summary>Card i's number: its row's serial, the counter's number (<paramref name="counter"/>), or "".</summary>
        public string CardNo(int card, bool counter) =>
            NumbersFromData ? Data.Value(RowOf(card), Data.CardNumberColumn) ?? "" : counter ? Numbering.At(Start, Place(card)) : "";
        /// <summary>What the "which cards printed correctly?" question and the progress window call card i.</summary>
        public string Label(int card, bool counter)
        {
            if (NumbersFromData)
            {
                var name = Data.Value(RowOf(card), "Name");
                return CardNo(card, false) + (string.IsNullOrWhiteSpace(name) ? "" : " · " + name);
            }
            return counter ? Numbering.At(Start, Place(card)) : Data != null ? $"row {RowOf(card) + 1}" : "";
        }
    }
    Options Current() => new(number.Text.Trim(), pick?.Length ?? (data != null ? (int)(toRow.Value - fromRow.Value + 1) : (int)quantity.Value), frontOnly.Checked ? new[] { 0 } : new[] { 0, 1 },
        extra.Checked ? CardRenderer.ColorMode.Extra : standard.Checked ? CardRenderer.ColorMode.Standard : CardRenderer.ColorMode.Vivid,
        data, data != null ? (int)fromRow.Value - 1 : 0, pick);

    // ── Data merge ──

    void ChooseData()
    {
        using var dlg = new OpenFileDialog { Filter = "Spreadsheets|*.xlsx;*.xlsm;*.csv;*.txt|All files|*.*", Title = "Print one card per row" };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        try { SetData(DataSource.Open(dlg.FileName)); }
        catch (UserError ex) { Msg.Error(this, ex.Message); }
        catch (Exception ex) { Msg.Unexpected(this, ex, "Data merge", "That file can't be read: "); }
    }

    /// <summary>Uses a spreadsheet (one card per row in the chosen range), or none.</summary>
    public void SetData(DataSource source)
    {
        data = source;
        pick = null; resumeNote = null;
        quantity.Enabled = source == null;
        fromRow.Enabled = toRow.Enabled = clearData.Enabled = source != null;
        if (source != null)
        {
            fromRow.Maximum = toRow.Maximum = source.Rows.Count;
            fromRow.Value = 1;
            toRow.Value = Math.Min(source.Rows.Count, Numbering.MaxQuantity);
            dataInfo.Text = $"{Path.GetFileName(source.Path)} · {source.Rows.Count} row{(source.Rows.Count == 1 ? "" : "s")} · columns: {string.Join(", ", source.Headers)}";
            dataInfo.ForeColor = Theme.Text;
        }
        else
        {
            dataInfo.Text = "No spreadsheet: cards come from the design and the card number.";
            dataInfo.ForeColor = Theme.Muted;
        }
        tips.SetToolTip(dataInfo, dataInfo.Text);
        UpdateDialog();
    }

    /// <summary>At most 500 cards per run.</summary>
    void ClampRows()
    {
        if (toRow.Value - fromRow.Value + 1 > Numbering.MaxQuantity) toRow.Value = fromRow.Value + Numbering.MaxQuantity - 1;
    }

    public record Issues(List<string> Blocking, List<string> Warnings, bool Numbered);

    /// <summary>Checks the design before printing: blank sides, content outside the card edge, placeholders that
    /// won't be filled in and barcodes that can't be encoded. Blocking problems stop printing.</summary>
    public static Issues Check(Project project, Options o)
    {
        var blocking = new List<string>(); var warnings = new List<string>();
        // numbered: the design uses the print dialog's counter (not when each row brings its own serial)
        bool numbered = Numbering.UsesCardNumber(project, o.Sides) && !o.NumbersFromData;
        if (numbered && Numbering.Parse(o.Start) == null) blocking.Add("Enter a card number that ends in digits, e.g. JTG001");
        string firstNo = blocking.Count == 0 ? o.CardNo(0, numbered) : "";
        foreach (var side in o.Sides)
        {
            string label = side == 0 ? "Front" : "Back";
            var elements = project.Elements[side];
            if (elements.Count == 0 && project.BackgroundImage(side) == null) warnings.Add($"{label} side is blank");
            foreach (var el in elements)
            {
                double a = el.Angle * Math.PI / 180, bw = Math.Abs(el.W * Math.Cos(a)) + Math.Abs(el.H * Math.Sin(a)), bh = Math.Abs(el.W * Math.Sin(a)) + Math.Abs(el.H * Math.Cos(a));
                double left = el.X + (el.W - bw) / 2, top = el.Y + (el.H - bh) / 2;
                if (left < -0.5 || top < -0.5 || left + bw > Card.W + 0.5 || top + bh > Card.H + 0.5) warnings.Add($"{label} has content outside the card edge");
                if (el.Type == "image" && !Images.CanDecode(el.Src)) blocking.Add($"{label} has a picture that can't be read");
                if (blocking.Count > 0) continue;
                Func<string, string> column = o.Data == null ? null : c => o.Data.Value(o.RowOf(0), c);
                var value = Numbering.ElementValue(el, firstNo, column);
                if (el.Type is "text" or "number" or "qr" or "barcode" && Numbering.UnfilledToken(value) is { } token) warnings.Add($"{label} has a field that won't be filled in: {token}");
                if (el.Type == "barcode" && !CardRenderer.CanEncodeBarcode(el.Symbology, value)) warnings.Add($"{label} has a {Barcodes.Name(el.Symbology)} barcode that can't hold \"{value}\"");
                if (el.Type == "qr" && Qr.Modules(value) == null) warnings.Add($"{label} has a QR code with too much content");
            }
            if (project.BackgroundImage(side) is { } bg && !Images.CanDecode(bg)) blocking.Add($"{label} background picture can't be read");
            if (o.Data != null)
                foreach (var el in elements.Where(e => o.Data.PictureColumn(e) != null))
                {
                    // every row's picture file must be there (only checked, not loaded)
                    var column = o.Data.PictureColumn(el);
                    var missing = Enumerable.Range(0, o.Quantity).Select(i => o.Data.Value(o.RowOf(i), column)).Where(n => !string.IsNullOrWhiteSpace(n))
                        .Count(n => !File.Exists(Path.IsPathRooted(n) ? n : Path.Combine(Path.GetDirectoryName(o.Data.Path) ?? "", n)));
                    if (missing > 0) warnings.Add($"{label}: {missing} picture file{(missing == 1 ? "" : "s")} from column {column} not found (the design's picture is used)");
                }
        }
        return new Issues(blocking.Distinct().ToList(), warnings.Distinct().ToList(), numbered);
    }

    void UpdateDialog()
    {
        var o = Current();
        if (o.Data != null && quantity.Value != o.Quantity) { quantity.Maximum = Math.Max(quantity.Maximum, o.Quantity); quantity.Value = o.Quantity; return; }   // shows the rows to print (its change calls back here)
        var (blocking, warnings, numbered) = Check(project, o);
        bool showsNumber = numbered || (o.NumbersFromData && Numbering.UsesCardNumber(project, o.Sides));
        string first = showsNumber && blocking.Count == 0 ? o.CardNo(0, numbered) : "", last = showsNumber && blocking.Count == 0 ? o.CardNo(o.Quantity - 1, numbered) : "";
        summary.Text = $"{o.Quantity} card{(o.Quantity == 1 ? "" : "s")} · {(o.Sides.Length == 1 ? "front only" : "front and back")}" +
                       (first != "" ? $" · {first}{(o.Quantity > 1 ? $" → {last}" : "")}" : "");
        if (o.Pick != null) summary.Text = $"{o.Quantity} cards to print again · {(o.Sides.Length == 1 ? "front only" : "front and back")} · " + string.Join(", ", Enumerable.Range(0, Math.Min(o.Quantity, 6)).Select(i => o.CardNo(i, numbered) is { Length: > 0 } n ? n : $"card {o.Place(i) + 1}")) + (o.Quantity > 6 ? " …" : "");
        else if (o.Data != null) summary.Text += $" · rows {o.FirstRow + 1}–{o.FirstRow + o.Quantity} of {Path.GetFileName(o.Data.Path)}";
        readinessTitle.Text = $"{project.Width:0.##} × {project.Height:0.##} mm card";
        readinessText.Text = blocking.Count > 0 ? string.Join(" · ", blocking) : warnings.Count > 0 ? "Review: " + string.Join(" · ", warnings) : "Ready to print.";
        if (resumeNote != null && blocking.Count == 0) { readinessTitle.Text = "Continue the run"; readinessText.Text = resumeNote; }
        tips.SetToolTip(readinessText, readinessText.Text);
        bool issues = blocking.Count + warnings.Count > 0;
        readinessIssues = issues; readiness.Invalidate();
        readinessTitle.ForeColor = readinessText.ForeColor = issues ? Theme.WarnText : Theme.Accent;
        number.BackColor = numbered && Numbering.Parse(o.Start) == null ? (Theme.Dark ? Color.FromArgb(0x4a, 0x1f, 0x1f) : Color.FromArgb(0xff, 0xe1, 0xde)) : Theme.Input;
        number.Enabled = !o.NumbersFromData && pick == null;
        quantity.Enabled = lessButton.Enabled = moreButton.Enabled = data == null && pick == null;
        fromRow.Enabled = toRow.Enabled = data != null && pick == null;
        numberHint.Text = o.NumbersFromData ? "Each card shows its row's Serial Number from the database."
            : !numbered ? "This design has no card number, so the number is not used."
            : pick != null ? "Only the cards to print again; the next number stays."
            : Numbering.Parse(o.Start) != null ? $"Next after this print: {Numbering.At(o.Start, o.Quantity)}" : "Use letters followed by digits, e.g. JTG001";
        numberHint.ForeColor = numbered && Numbering.Parse(o.Start) == null ? Theme.Danger : Theme.Muted;
        printButton.Enabled = blocking.Count == 0;
        printButton.Text = o.Quantity == 1 ? $"Print 1 card{(first != "" ? $" ({first})" : "")} →" : $"Print {o.Quantity} cards →";
        var pc = settings.ThisPc;
        bool direct = pc.Printer != "", installed = direct && installedPrinters.Contains(pc.Printer);
        bool fits = !installed || PreferencesFit(pc);
        preferences.Enabled = installed;
        printerNote.ForeColor = direct && (!installed || !fits) ? Theme.Danger : Theme.Muted;
        string sidesNote = o.Sides.Length == 2 ? " Two-sided printing is turned on for this run." : " Two-sided printing is turned off for this run (front only).";
        printerNote.Text = !direct
            ? "The Windows print dialog opens each time: choose the card printer there." + sidesNote + " Choose a printer above to print straight to it."
            : !installed ? $"\"{pc.Printer}\" is not installed on this computer. Choose the card printer again."
            : !fits ? "The saved Preferences no longer fit this printer's driver (it was updated or reinstalled). Choose Preferences…, check the settings and choose OK to save them again."
            : $"Cards go straight to this printer, without the Windows print dialog. Preferences: {CardPrinter.Describe(TargetFor(settings, project).Preferences)}." +
              sidesNote + " Position moves the card if it prints off-centre (minus: left / up).";
        if (direct) summary.Text += $" · {pc.Printer}";
        settings.PrintBothSides = o.Sides.Length == 2;
        settings.PrintColor = o.Color switch { CardRenderer.ColorMode.Extra => "extra", CardRenderer.ColorMode.Standard => "standard", _ => "vivid" };
        previewTimer.Stop();
        previewTimer.Start();
    }

    /// <summary>The first card (and the last of a run), drawn exactly as they will print. The pictures are drawn on a
    /// background thread, so typing in the dialog never waits for them; the old ones stay until the new ones are ready,
    /// and a newer change drops an older drawing.</summary>
    int previewVersion;
    Task previewTask = Task.CompletedTask;
    CancellationTokenSource previewCancel;

    record PreviewJob(int Index, string Number, int Side);
    record PreviewResult(PreviewJob Job, Bitmap Picture, string Error);

    void DrawPreviews()
    {
        var o = Current();
        var (blocking, _, numbered) = Check(project, o);
        int version = ++previewVersion;
        previewCancel?.Cancel();
        if (blocking.Count > 0) { ShowPreviews(version, o, Array.Empty<PreviewResult>()); return; }
        var cancel = previewCancel = new CancellationTokenSource();
        var snapshot = project.Clone();   // pictures are shared strings: cheap
        var positions = o.Quantity > 1 ? new[] { 0, o.Quantity - 1 } : new[] { 0 };
        var jobs = positions.SelectMany(i => o.Sides.Select(side => new PreviewJob(i, o.CardNo(i, numbered), side))).ToList();
        var before = previewTask;
        previewTask = Task.Run(() =>
        {
            try { before.Wait(); } catch { }   // one drawing at a time
            var results = new List<PreviewResult>();
            foreach (var job in jobs)
            {
                if (cancel.IsCancellationRequested) break;
                try { results.Add(new PreviewResult(job, CardRenderer.RenderSide(snapshot, job.Side, 150, job.Number, o.Color, o.Data, o.RowOf(job.Index)), null)); }
                catch (Exception ex) { ErrorLog.Write(ex, "Print preview"); results.Add(new PreviewResult(job, null, ex.Message)); }
            }
            void Drop() { foreach (var r in results) r.Picture?.Dispose(); }
            if (cancel.IsCancellationRequested || IsDisposed) { Drop(); return; }
            try { BeginInvoke(() => { if (version == previewVersion && !IsDisposed) ShowPreviews(version, o, results); else Drop(); }); }
            catch { Drop(); }
        });
    }

    /// <summary>Waits for a preview still being drawn (before printing, which uses the same pictures).</summary>
    void StopPreview()
    {
        previewCancel?.Cancel();
        try { previewTask.Wait(); } catch { }
    }

    void ShowPreviews(int version, Options o, IReadOnlyList<PreviewResult> results)
    {
        preview.SuspendLayout();
        foreach (Control c in preview.Controls.Cast<Control>().ToList()) c.Dispose();
        preview.Controls.Clear();
        foreach (var img in previewImages) img.Dispose();
        previewImages.Clear();
        int cellW = Dpi.S(o.Sides.Length == 1 && o.Quantity == 1 ? 520 : 380);   // drawn after the window was scaled: screen pixels
        foreach (var card in results.GroupBy(r => r.Job.Index))
        {
            string no = card.First().Job.Number;
            var panel = new Panel { Width = preview.ClientSize.Width - Math.Max(Dpi.S(24), SystemInformation.VerticalScrollBarWidth + Dpi.S(4)), Height = 10, Margin = new Padding(0, 0, 0, Dpi.S(10)), BackColor = Color.Transparent };
            string rowLabel = o.Data != null ? $" · row {o.RowOf(card.Key) + 1}" : "";
            panel.Controls.Add(new Caption($"Card {card.Key + 1} of {o.Quantity}{(no != "" ? $" · {no}" : "")}{rowLabel}", Theme.SmallBold).At(0, 0));
            int x = 0, h = 0;
            foreach (var r in card)
            {
                if (r.Picture == null)
                {
                    panel.Controls.Add(new Caption("Could not draw the preview: " + r.Error, Theme.Small, Caption.Kind.Danger).At(x, Dpi.S(22)));
                    h = Math.Max(h, Dpi.S(20));
                    continue;
                }
                previewImages.Add(r.Picture);
                int w = cellW, ph = (int)Math.Round(w * project.Height / project.Width);
                int maxH = Math.Min(Dpi.S(300), preview.ClientSize.Height - Dpi.S(60));
                if (ph > maxH) { ph = maxH; w = (int)Math.Round(ph * project.Width / project.Height); }
                panel.Controls.Add(new PictureBox { Image = r.Picture, SizeMode = PictureBoxSizeMode.Zoom, Location = new Point(x, Dpi.S(20)), Size = new Size(w, ph), BorderStyle = BorderStyle.FixedSingle });
                panel.Controls.Add(new Caption(r.Job.Side == 0 ? "front" : "back", Theme.Small, Caption.Kind.Muted).At(x, Dpi.S(22) + ph));
                x += w + Dpi.S(16); h = Math.Max(h, ph);
            }
            panel.Height = Dpi.S(20) + h + Dpi.S(22);
            preview.Controls.Add(panel);
        }
        preview.ResumeLayout();
        Theme.Apply(preview);
        PreviewsShown++;
    }

    /// <summary>How many times the preview was shown (tests).</summary>
    public int PreviewsShown;

    bool printing;

    /// <summary>Tests: print to this file (with Microsoft Print to PDF) instead of asking where to save it.</summary>
    public static string PrintToFileForTests;

    /// <summary>Where cards go: this computer's printer (straight there) or the Windows print dialog.</summary>
    public static CardPrinter.Target TargetFor(Settings settings, Project project)
    {
        var pc = settings.ThisPc;
        byte[] prefs = null;
        try { if (!string.IsNullOrEmpty(pc.Preferences)) prefs = Convert.FromBase64String(pc.Preferences); } catch { }
        return new CardPrinter.Target
        {
            Printer = pc.Printer, OffsetX = pc.OffsetX, OffsetY = pc.OffsetY, Preferences = prefs,
            CardWidthMm = project.Width, CardHeightMm = project.Height, ToFile = PrintToFileForTests,
        };
    }

    /// <summary>Whether this computer's saved driver settings fit the installed driver, worked out once per printer and
    /// settings (it asks the driver).</summary>
    (string printer, string prefs, bool fit) fitCache;
    bool PreferencesFit(Settings.PcPrinter pc)
    {
        if (fitCache.printer == pc.Printer && ReferenceEquals(fitCache.prefs, pc.Preferences)) return fitCache.fit;
        bool fit;
        try { fit = CardPrinter.PreferencesFit(pc.Printer, TargetFor(settings, project).Preferences); }
        catch { fit = true; }   // the driver can't be asked now: printing will say so
        fitCache = (pc.Printer, pc.Preferences, fit);
        return fit;
    }

    void EditPreferences()
    {
        var pc = settings.ThisPc;
        if (pc.Printer == "") { Msg.Info(this, "Choose the card printer first. With \"Ask each time\", the printer's Preferences are in the Windows print dialog."); return; }
        try
        {
            var current = TargetFor(settings, project).Preferences;
            var edited = CardPrinter.EditPreferences(this, pc.Printer, current);
            if (edited == null) return;
            pc.Preferences = Convert.ToBase64String(edited);
            settings.Save();
            UpdateDialog();
        }
        catch (Exception ex) { Msg.Unexpected(this, ex, "Printer preferences", ""); }
    }

    /// <summary>Runs a print job and reports problems; null when it failed.</summary>
    CardPrinter.Result? Run(Func<CardPrinter.Result> job)
    {
        printing = true;
        printButton.Enabled = false;
        UseWaitCursor = true;
        try { return job(); }
        catch (UserError ex) { Msg.Error(this, ex.Message); return null; }
        catch (Exception ex) { Msg.Unexpected(this, ex, "Printing", "Printing failed: "); return null; }
        finally
        {
            UseWaitCursor = false;
            printing = false;
            printButton.Enabled = true;
        }
    }

    /// <summary>Prints a run of cards: one page per side, in order, numbered from <c>o.Start</c>.</summary>
    public static CardPrinter.Result PrintRun(IWin32Window owner, Project project, Options o, CardPrinter.Target target, out string[] numbers, CardPrinter.RunControl run = null)
    {
        bool numbered = Numbering.UsesCardNumber(project, o.Sides) && !o.NumbersFromData;
        var nums = Enumerable.Range(0, o.Quantity).Select(i => o.CardNo(i, numbered)).ToArray();
        numbers = nums;
        // Sides without a card number are the same on every card: draw them once (at the printer's resolution).
        // (and nothing from a spreadsheet)
        var same = o.Sides.ToDictionary(s => s, s => !Numbering.UsesCardNumber(project, new[] { s }) && (o.Data == null || !o.Data.UsedOn(project, s)));
        var reused = new Dictionary<(int side, int dpi), Bitmap>();
        int pagesPerCard = o.Sides.Length, count = o.Quantity * pagesPerCard;
        Bitmap Page(int i, int dpi)
        {
            int card = i / pagesPerCard, side = o.Sides[i % pagesPerCard];
            if (same[side])
            {
                if (!reused.TryGetValue((side, dpi), out var master)) reused[(side, dpi)] = master = CardRenderer.RenderSide(project, side, dpi, "", o.Color);
                return new Bitmap(master);   // the printer disposes each page
            }
            return CardRenderer.RenderSide(project, side, dpi, nums[card], o.Color, o.Data, o.RowOf(card));
        }
        string range = numbered || o.NumbersFromData ? (o.Quantity == 1 ? nums[0] : $"{nums[0]} → {nums[^1]}") : "";
        run ??= new CardPrinter.RunControl();
        run.PagesPerCard = pagesPerCard;
        run.Label ??= i => i >= 0 && i < o.Quantity ? o.Label(i, numbered) : "";
        try { return CardPrinter.Print(owner, count, Page, $"Card Studio{(range != "" ? " " + range : "")}", o.Color != CardRenderer.ColorMode.Standard, target, run); }
        finally { foreach (var b in reused.Values) b.Dispose(); }
    }

    public override string HelpTopic => resumeNote != null ? "resume" : "print";

    /// <summary>After a run from a spreadsheet: the spreadsheet and the rows (0-based, wherever they are in the run)
    /// that printed correctly (the card database marks them issued).</summary>
    public event Action<DataSource, IReadOnlyList<int>> RowsPrinted;

    /// <summary>Shown in the readiness box after a run that didn't fully print: the rest is ready to print.</summary>
    string resumeNote;

    /// <summary>After a run: the cards left to print again that only this dialog still holds (the card number has
    /// moved on past them, or they are spreadsheet rows), named; closing asks first. Null: nothing would be lost.</summary>
    string leftOnClose;

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (leftOnClose != null && DialogResult != DialogResult.OK && e.CloseReason == CloseReason.UserClosing
            && !Msg.Confirm(this, $"{leftOnClose} still to be printed again, and only this window holds them: the card number has already moved on past them.\n\nClose anyway? They will not be printed.", "Cards left to print"))
            e.Cancel = true;
        base.OnFormClosing(e);
    }

    void PrintCards()
    {
        if (printing) return;
        var o = Current();
        var (blocking, _, numbered) = Check(project, o);
        if (blocking.Count > 0) { Msg.Error(this, blocking[0]); return; }
        string[] numbers = null;
        StopPreview();   // the preview and the printer use the same pictures: never both at once
        var labels = Enumerable.Range(0, o.Quantity).Select(i => o.Label(i, numbered)).ToArray();
        var control = new CardPrinter.RunControl { Label = i => i >= 0 && i < labels.Length ? labels[i] : "" };
        // saved before the first card goes out: if the program goes down while printing (a printer driver can take it
        // with it), the next start still knows which cards may have printed (MainForm.RecoverPrintingRun)
        bool counted = numbered || o.NumbersFromData;
        settings.PrintingRun = new PrintHistory.Entry
        {
            Time = DateTime.Now, Design = project.Name, Start = o.NumbersFromData ? "" : o.Pick != null && numbered ? Numbering.RawAt(o.Start, o.Place(0)) : o.Start,
            First = counted ? o.CardNo(0, numbered) : "", Last = counted ? o.CardNo(o.Quantity - 1, numbered) : "",
            Quantity = o.Quantity, Sides = o.Sides.Length == 1 ? "front only" : "front and back",
            Printer = settings.ThisPc.Printer == "" ? "chosen in the Windows dialog" : settings.ThisPc.Printer, Computer = Environment.MachineName,
            DataFile = o.Data != null ? Path.GetFileName(o.Data.Path) : "", FirstRow = o.Data != null ? o.RowOf(0) + 1 : 0,
            Places = o.Pick != null && o.Quantity > 1 ? Enumerable.Range(0, o.Quantity).Select(i => o.Place(i) - o.Place(0)).ToArray() : null,
            Result = "unknown: Card Studio closed while printing",
        };
        settings.PrintingRunNext = numbered ? Numbering.RawAt(o.Start, o.Place(o.Quantity - 1) + 1) : "";
        settings.Save();
        var outcome = Run(() => PrintRun(this, project, o, TargetFor(settings, project), out numbers, control));
        settings.PrintingRun = null; settings.PrintingRunNext = "";   // saved with the answer below, or now
        // a run that failed part-way (printer error, driver crash) still sent some cards: ask about those as for a stop
        bool failed = outcome == null && control.CardsSent > 0;
        if (failed) outcome = CardPrinter.Result.Stopped;
        // cancelled, or failed before any card went out: what was left to print (and the question on closing) stays
        if (outcome is not (CardPrinter.Result.Printed or CardPrinter.Result.Stopped)) { settings.Save(); UpdateDialog(); return; }
        resumeNote = null; leftOnClose = null;
        bool stopped = outcome == CardPrinter.Result.Stopped;
        int sent = stopped ? control.CardsSent : o.Quantity;

        // which cards printed correctly (anywhere in the run): the number moves on past the last of them, rows from the
        // card database are marked issued, and the cards that didn't print stay here, ready to print again
        bool ask = numbered || o.Data != null || stopped;
        var good = ask ? PrintResultForm.Ask(this, o.Quantity, sent, stopped, i => labels[i], Footnote(o, numbered)) : Enumerable.Range(0, sent).ToList();
        var goodSet = good.ToHashSet();
        var again = Enumerable.Range(0, o.Quantity).Where(i => !goodSet.Contains(i)).ToList();   // not good, or never sent
        int left = again.Count;
        if (o.Data != null && good.Count > 0) RowsPrinted?.Invoke(o.Data, good.Select(o.RowOf).ToList());
        if (numbered && good.Count > 0)
            settings.NextCardNumber = Numbering.Furthest(settings.NextCardNumber, Numbering.RawAt(o.Start, o.Place(good.Max()) + 1));   // a reprint never moves it back
        string result = !ask ? "printed"
            : good.Count == o.Quantity ? "printed correctly"
            : good.Count == 0 ? "to be printed again"
            : $"{good.Count} of {o.Quantity} printed correctly, {left} to print" + (again.Count <= 6 ? $" ({string.Join(", ", again.Select(i => labels[i] != "" ? labels[i] : $"card {i + 1}"))})" : "");
        if (failed) result = "failed part-way: " + result;

        // the print history: which cards went to which printer, and when
        PrintHistory.Add(new PrintHistory.Entry
        {
            Time = DateTime.Now, Design = project.Name, Start = o.NumbersFromData ? "" : o.Pick != null && numbered ? Numbering.RawAt(o.Start, o.Place(0)) : o.Start,
            First = (numbered || o.NumbersFromData) && sent > 0 ? numbers[0] : "", Last = (numbered || o.NumbersFromData) && sent > 0 ? numbers[sent - 1] : "",
            Quantity = sent, Sides = o.Sides.Length == 1 ? "front only" : "front and back",
            Printer = settings.ThisPc.Printer == "" ? "chosen in the Windows dialog" : settings.ThisPc.Printer, Computer = Environment.MachineName,
            DataFile = o.Data != null ? Path.GetFileName(o.Data.Path) : "", FirstRow = o.Data != null ? o.RowOf(0) + 1 : 0, Result = result,
            // a run here and there: its first card and each card's place after it, so History… can print the same cards
            Places = o.Pick != null && sent > 1 ? Enumerable.Range(0, sent).Select(i => o.Place(i) - o.Place(0)).ToArray() : null,
        });
        settings.Save();
        if (left == 0) { pick = null; DialogResult = DialogResult.OK; Close(); return; }

        // continue the run: the dialog now holds exactly the cards that are left
        var places = again.Select(o.Place).ToArray();   // after the card number and first row shown now
        bool inOrder = places.Zip(places.Skip(1)).All(p => p.Second == p.First + 1);
        if (inOrder)
        {
            // one block (the usual case: the run stopped, or the end didn't print): the number and rows move to it
            pick = null;
            if (numbered) number.Text = Numbering.RawAt(o.Start, places[0]);
            if (o.Data != null)
            {
                toRow.Value = toRow.Maximum;
                fromRow.Value = Math.Min(fromRow.Maximum, o.FirstRow + places[0] + 1);
                toRow.Value = Math.Min(toRow.Maximum, o.FirstRow + places[^1] + 1);
            }
            else quantity.Value = left;
        }
        else
        {
            // here and there: just those cards
            if (o.Data == null) quantity.Value = Math.Clamp(left, quantity.Minimum, quantity.Maximum);
            pick = places;
        }
        string Name(int i) => labels[i] != "" ? labels[i] : $"card {i + 1}";
        string which = again.Count == 1 ? Name(again[0])
            : inOrder ? $"{Name(again[0])} → {Name(again[^1])}"
            : string.Join(", ", again.Take(4).Select(Name)) + (again.Count > 4 ? $" and {again.Count - 4} more" : "");
        // cards behind the new next number (or spreadsheet rows) are lost if the dialog closes now; the card database
        // keeps the rows that didn't print as not issued, and a stopped run's rest starts at the next number anyway
        bool behind = numbered && good.Count > 0 && again[0] < good.Max();
        if (behind || pick != null || (o.Data != null && !o.NumbersFromData))
            leftOnClose = again.Count == 1 ? Name(again[0]) + " is" : $"{again.Count} cards ({which}) are";
        resumeNote = good.Count == 0 ? $"Nothing was marked as printed: the same {o.Quantity} card{(o.Quantity == 1 ? "" : "s")} are ready to print again."
            : $"{good.Count} of {o.Quantity} cards printed. {left} to print again ({which}): load cards or change the ribbon, then print.";
        UpdateDialog();
    }

    /// <summary>Said under "did the cards print correctly?": what happens to the cards that printed and the rest.</summary>
    static string Footnote(Options o, bool numbered) =>
        o.NumbersFromData ? "Cards that printed correctly are marked issued in the database. The rest stay in the print dialog, ready to print again."
        : numbered ? "The card number moves on past the cards that printed correctly. The rest stay in the print dialog, ready to print again."
        : "The cards that didn't print stay in the print dialog, ready to print again.";

    void ShowHistory()
    {
        using var f = new HistoryForm();
        if (f.ShowDialog(this) != DialogResult.OK || f.Chosen is not { } run) return;
        pick = null; resumeNote = null;
        // a run of cards here and there (misprints printed again) comes back as just those cards
        var places = run.Places is { Length: > 1 } ps && ps.Length == run.Quantity && ps[0] == 0 ? ps : null;
        // put the run back in the dialog, to print it (or a part of it) again (number.Enabled may still be off from a pick)
        if (run.Start != "" && data?.CardNumberColumn == null) number.Text = run.Start;
        if (data == null) quantity.Value = Math.Clamp(run.Quantity, 1, Numbering.MaxQuantity);
        else if (data.CardNumberColumn != null)
        {
            // rows from the card database: the run's cards are found by their serials among the rows given here
            int RowOfSerial(string serial) => serial == "" ? -1 : Enumerable.Range(0, data.Rows.Count).FirstOrDefault(r => data.Value(r, data.CardNumberColumn) == serial, -1);
            int a = RowOfSerial(run.First), b = RowOfSerial(run.Last);
            if (a < 0 || b < a || places != null && b - a != places[^1])
            {
                Msg.Info(this, run.First == "" ? "That run can't be found among the rows chosen for this print."
                    : $"The cards of that run ({run.First}{(run.Last != run.First ? " → " + run.Last : "")}) are not all among the rows chosen for this print.\n\nTo print them again, choose those rows in the Database window, then Print these cards.");
                return;
            }
            toRow.Value = data.Rows.Count; fromRow.Value = a + 1; toRow.Value = b + 1;
        }
        else if (run.DataFile == Path.GetFileName(data.Path) && run.FirstRow > 0 && run.FirstRow <= data.Rows.Count)
        {
            if (places != null && run.FirstRow + places[^1] > data.Rows.Count) places = null;   // the spreadsheet is shorter now
            toRow.Value = data.Rows.Count; fromRow.Value = run.FirstRow;
            toRow.Value = Math.Min(data.Rows.Count, run.FirstRow + (places?[^1] ?? run.Quantity - 1));
        }
        else places = null;   // another spreadsheet: the rows are chosen afresh
        pick = places;
        (run.Sides == "front only" ? frontOnly : bothSides).Checked = true;
        UpdateDialog();
        number.Focus();
    }

    void PrintCalibration()
    {
        if (printing) return;
        var front = Color.FromArgb(0xc4, 0x3e, 0x35); var back = Color.FromArgb(0x18, 0x7d, 0x75);
        Run(() => CardPrinter.Print(this, 2, (i, dpi) => CardRenderer.Calibration(project, i == 0 ? "FRONT" : "BACK", i == 0 ? front : back, dpi),
            "Card Studio alignment test", false, TargetFor(settings, project)));
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { StopPreview(); previewTimer.Dispose(); tips.Dispose(); foreach (var img in previewImages) img.Dispose(); }
        base.Dispose(disposing);
    }
}
