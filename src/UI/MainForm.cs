using System.Globalization;
using CardStudio.Model;
using CardStudio.Render;

namespace CardStudio.UI;

/// <summary>Undo history: whole-design snapshots. Elements share their strings, so images are never copied.</summary>
sealed class History
{
    readonly List<Project> undo = new(), redo = new();
    Project snapshot;
    DateTime last;
    string lastKey;

    public bool CanUndo => undo.Count > 0;
    public bool CanRedo => redo.Count > 0;
    public void Reset(Project p) { undo.Clear(); redo.Clear(); snapshot = p.Clone(); lastKey = null; }

    /// <summary>Records a change that was just made. Changes with the same key within a second (typing, nudging)
    /// become one step.</summary>
    public void Commit(Project current, string key)
    {
        var now = DateTime.UtcNow;
        bool merge = key != null && key == lastKey && (now - last).TotalMilliseconds < 1000;
        if (!merge) { undo.Add(snapshot); if (undo.Count > 200) undo.RemoveAt(0); }
        snapshot = current.Clone();
        redo.Clear();
        last = now; lastKey = key;
    }

    public Project Undo(Project current) => Step(undo, redo, current);
    public Project Redo(Project current) => Step(redo, undo, current);
    Project Step(List<Project> from, List<Project> to, Project current)
    {
        if (from.Count == 0) return null;
        to.Add(current.Clone());
        snapshot = from[^1];
        from.RemoveAt(from.Count - 1);
        lastKey = null;
        return snapshot.Clone();
    }

    public IEnumerable<string> ImagesInUse() =>
        undo.Concat(redo).Append(snapshot).Where(p => p != null).SelectMany(ProjectImages);
    public static IEnumerable<string> ProjectImages(Project p) =>
        p.Elements.SelectMany(l => l).Select(e => e.Src).Concat(new[] { p.BackgroundImage(0), p.BackgroundImage(1) });
}

public class MainForm : GlassForm
{
    Project project = new();
    readonly Settings settings;
    readonly History history = new();
    int side;
    bool syncing;
    readonly System.Windows.Forms.Timer saveTimer = new() { Interval = 400 };
    /// <summary>Writes changes waiting for the Jumper workbooks (Excel was busy) every minute, with the Database window
    /// closed too.</summary>
    readonly System.Windows.Forms.Timer pendingTimer = new() { Interval = 60000 };

    // top bar
    TextBox projectName;
    Caption saveState;
    FlatButton undoButton, redoButton, themeButton, fillInButton, helpButton;
    readonly List<Control> designOnly = new();   // put away in fill-in mode
    // left
    ComboBox presetBox, fitBox;
    NumericUpDown cardWidth, cardHeight;
    Caption presetNote, layerCount;
    Segmented orientation;
    ColorWell backgroundColor;
    FlatButton removeBackground;
    ListBox layers;
    Caption storageNote;
    // centre
    Segmented faces;
    CardCanvas canvas;
    GlassSlider zoomBar;
    Caption zoomLabel, dimensionLabel;
    // right
    GlassScroll propsScroll;
    Panel propsContent;
    FlatButton lockButton, deleteButton, duplicateButton;
    Caption propsTitle;

    public MainForm(Settings settings)
    {
        this.settings = settings;
        Text = "Card Studio";
        Font = Theme.UiFont;
        try { Icon = new Icon(System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("CardStudio.ico")); } catch { }
        StartPosition = FormStartPosition.CenterScreen;
        var area = Screen.PrimaryScreen.WorkingArea;
        Size = new Size(Math.Min(1440, area.Width), Math.Min(900, area.Height));
        MinimumSize = new Size(Math.Min(Dpi.S(1000), area.Width), Math.Min(Dpi.S(640), area.Height));
        if (area.Width <= 1440 || area.Height <= 900) WindowState = FormWindowState.Maximized;
        KeyPreview = true;
        BuildLayout();
        // laid out in 100 % pixels: now scaled once for the screen (fonts are in points and already scale)
        foreach (Control c in Controls) Dpi.Scale(c);
        saveTimer.Tick += (s, e) => SaveInBackground();
        // the library: fonts for every design, brand colours for every colour picker
        Library.LoadFonts();
        ColorWell.Brand = settings.BrandColors.ToList();
        ColorWell.BrandChanged += () => { settings.BrandColors = ColorWell.Brand.ToList(); settings.Save(); };
        Action onTheme = () => { canvas.Invalidate(); RebuildProperties(true); };
        Theme.Changed += onTheme;
        FormClosed += (s, e) => { Theme.Changed -= onTheme; tips.Dispose(); lockTip.Dispose(); };
        Theme.Apply(this);
    }

    // ── Start-up ──

    public void LoadStartDesign()
    {
        var p = Storage.LoadCurrent(out var recovery, out int skipped);
        Pictures.Clean();   // picture files the saved design no longer uses
        project = p ?? new Project();
        history.Reset(project);
        side = 0;
        canvas.Project = project;
        RefreshAll();
        zoomBar.Value = Math.Clamp(settings.Zoom / 5 * 5, zoomBar.Minimum, zoomBar.Maximum);
        SetZoom(zoomBar.Value);
        if (recovery != null)
            ShowStorageNote($"The last design could not be opened, so a blank card was started. It was kept as {Path.GetFileName(recovery)} in the data folder.");
        else if (skipped > 0)
            ShowStorageNote($"{skipped} item{(skipped == 1 ? "" : "s")} of the last design could not be read and {(skipped == 1 ? "was" : "were")} left out.");
    }

    // ── Layout: TeamWork's glass look — cards of frosted glass on a softly blurred colour backdrop ──

    void BuildLayout()
    {
        SuspendLayout();
        var backdrop = new BackdropPanel { Dock = DockStyle.Fill, Padding = new Padding(10, 8, 10, 6) };
        var top = BuildTopBar();
        var left = BuildLeftPanel();
        var right = BuildRightPanel();
        var centre = BuildCentre();
        backdrop.Controls.Add(centre);
        backdrop.Controls.Add(right);
        backdrop.Controls.Add(left);
        backdrop.Controls.Add(top);
        Controls.Add(backdrop);
        ResumeLayout();
    }

    static Caption Eyebrow(string text) => new(text, Theme.Eyebrow, Caption.Kind.Muted);

    Control BuildTopBar()
    {
        var bar = new GlassCard { Dock = DockStyle.Top, Height = 66, Strong = true, Radius = 18, Padding = new Padding(0) };
        var brand = new BrandMark { Location = new Point(16, 11) };
        bar.Controls.Add(brand);
        projectName = new TextBox { Location = new Point(226, 18), Width = 140, Font = new Font("Segoe UI Semibold", 11f * Dpi.Boost), BorderStyle = BorderStyle.FixedSingle, MaxLength = 120 };
        projectName.TextChanged += (s, e) =>
        {
            if (syncing) return;
            Edit("name", () => project.Name = string.IsNullOrWhiteSpace(projectName.Text) ? "Untitled card" : projectName.Text.Trim(), keepName: true);
        };
        bar.Controls.Add(projectName);
        saveState = new Caption("Saved", Theme.Small, Caption.Kind.Muted) { Location = new Point(374, 24) };
        bar.Controls.Add(saveState);

        var actions = new FlowLayoutPanel { Dock = DockStyle.Right, FlowDirection = FlowDirection.RightToLeft, WrapContents = false, AutoSize = true, Padding = new Padding(0, 14, 14, 0), BackColor = Color.Transparent };
        FlatButton Btn(string text, string tip, EventHandler click, bool primary = false, string icon = null, bool quiet = false)
        {
            var b = new FlatButton(text, icon) { Primary = primary, Quiet = quiet, Margin = new Padding(5, 0, 0, 0), Height = 34 };
            if (icon != null) b.IconFont = text == "" ? UndoFont : SmallIcon;
            b.FitWidth(icon != null && text != "" ? 30 : 28);
            if (text == "") b.Width = 36;
            b.Click += click;
            tips.SetToolTip(b, tip);
            actions.Controls.Add(b);
            return b;
        }
        Btn("Print cards", "Print one card or a numbered run (Ctrl+P)", (s, e) => OpenPrint(), primary: true, icon: "▣");
        Btn("Database", "The Jumper log and requests (the shared Excel workbooks): make tags for a request, filter, and print cards for chosen rows", (s, e) => OpenDatabase());
        Btn("Templates", "Load a built-in template, or save this design as one", (s, e) => OpenTemplates());
        Btn("Save project", "Save the design to a file (Ctrl+S)", (s, e) => SaveProjectAs());
        Btn("Open", "Open a project file (Ctrl+O)", (s, e) => OpenProject());
        Btn("New", "Start a new card design", (s, e) => NewProject());
        actions.Controls.Add(new Panel { Width = 8, Height = 10, BackColor = Color.Transparent });
        helpButton = Btn("? Help", "The user manual (F1) and About Card Studio", (s, e) => ShowHelpMenu(), quiet: true);
        fillInButton = Btn("✎ Fill-in", "Fill-in mode: staff fill in the marked fields; the rest of the design is locked", (s, e) => SetFillIn(!project.FillIn), quiet: false);
        fillInButton.Toggle = true;
        themeButton = Btn("", "Theme: light, dark, or the Sunrise and Sunset gradients", (s, e) => ShowThemeMenu(), icon: "◐", quiet: true);
        redoButton = Btn("", "Redo (Ctrl+Y)", (s, e) => Redo(), icon: "↷", quiet: true);
        undoButton = Btn("", "Undo (Ctrl+Z)", (s, e) => Undo(), icon: "↶", quiet: true);
        bar.Controls.Add(actions);
        return bar;
    }

    Control BuildLeftPanel()
    {
        var panel = new GlassCard { Dock = DockStyle.Left, Width = 250, Strong = true, Radius = 18, Padding = new Padding(0) };
        designOnly.Add(panel);
        int x = 20, w = 204, y = 18;
        panel.Controls.Add(Eyebrow("YOUR PROJECT").At(x, y));
        panel.Controls.Add(new Caption("Card setup", Theme.Heading).At(x - 1, y + 13));
        y += 52;
        panel.Controls.Add(new Caption("Card size", Theme.Bold).At(x, y)); y += 22;
        presetBox = new ChoiceBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(x, y), Width = w };
        presetBox.Items.Add("Custom size");
        foreach (var p in Card.Presets) presetBox.Items.Add($"{p.Name} · {p.W:0.#} × {p.H:0.#} mm");
        presetBox.SelectedIndexChanged += (s, e) =>
        {
            if (syncing || presetBox.SelectedIndex <= 0) return;
            var p = Card.Presets[presetBox.SelectedIndex - 1];
            bool landscape = project.Width >= project.Height;
            ResizeCard(landscape ? p.W : p.H, landscape ? p.H : p.W);
        };
        panel.Controls.Add(presetBox); y += 32;
        panel.Controls.Add(new Caption("Width (mm)", Theme.Small, Caption.Kind.Muted).At(x, y));
        panel.Controls.Add(new Caption("Height (mm)", Theme.Small, Caption.Kind.Muted).At(x + 106, y)); y += 16;
        cardWidth = MmBox(x, y, 98); cardHeight = MmBox(x + 106, y, 98);
        cardWidth.ValueChanged += (s, e) => { if (!syncing) ResizeCard((double)cardWidth.Value, project.Height); };
        cardHeight.ValueChanged += (s, e) => { if (!syncing) ResizeCard(project.Width, (double)cardHeight.Value); };
        panel.Controls.Add(cardWidth); panel.Controls.Add(cardHeight); y += 30;
        presetNote = new Caption("✓ CR80 · Standard ID card", Theme.Small, Caption.Kind.Accent).At(x, y); panel.Controls.Add(presetNote); y += 22;
        orientation = new Segmented("Landscape", "Portrait") { Location = new Point(x - 1, y) };
        foreach (var b in orientation.Buttons) b.Width = 100;
        orientation.Picked += i =>
        {
            bool landscape = project.Width >= project.Height;
            if ((i == 0) != landscape) ResizeCard(project.Height, project.Width, keepSize: true);
        };
        panel.Controls.Add(orientation); y += 46;

        panel.Controls.Add(new Caption("Background", Theme.Bold).At(x, y)); y += 22;
        backgroundColor = new ColorWell { Location = new Point(x - 1, y), Size = new Size(48, 32) };
        tips.SetToolTip(backgroundColor, "Background colour");
        backgroundColor.ColorPicked += c => Edit("background", () => project.Background[side] = Colors.Hex(c), rebuild: true);
        panel.Controls.Add(backgroundColor);
        var image = new FlatButton("Image…") { Quiet = false, Location = new Point(x + 52, y), Size = new Size(74, 32) };
        image.Click += (s, e) => ChooseBackgroundImage();
        panel.Controls.Add(image);
        removeBackground = new FlatButton("Remove") { Quiet = false, Location = new Point(x + 130, y), Size = new Size(74, 32) };
        removeBackground.Click += (s, e) => Edit("background", () => project.Background[side] = Colors.Hex(backgroundColor.Value), rebuild: true);
        panel.Controls.Add(removeBackground); y += 38;
        fitBox = new ChoiceBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(x, y), Width = w };
        fitBox.Items.AddRange(new object[] { "Fill card · crop edges", "Fit image · show all" });
        fitBox.SelectedIndexChanged += (s, e) => { if (!syncing) Edit("fit", () => project.BackgroundFit[side] = fitBox.SelectedIndex == 1 ? "contain" : "cover"); };
        panel.Controls.Add(fitBox); y += 38;

        var layerHead = new Panel { Location = new Point(x, y), Size = new Size(w, 30), BackColor = Color.Transparent };
        layerHead.Controls.Add(new Caption("Layers", Theme.Bold).At(0, 6));
        layerCount = new Caption("0", Theme.Small, Caption.Kind.Muted).At(50, 8);
        layerHead.Controls.Add(layerCount);
        var down = new FlatButton("", "▼") { Size = new Size(30, 28), Location = new Point(w - 30, 0), IconFont = new Font("Segoe UI Symbol", 8f * Dpi.Boost), Quiet = false };
        var up = new FlatButton("", "▲") { Size = new Size(30, 28), Location = new Point(w - 64, 0), IconFont = new Font("Segoe UI Symbol", 8f * Dpi.Boost), Quiet = false };
        tips.SetToolTip(up, "Bring forward"); tips.SetToolTip(down, "Send backward");
        up.Click += (s, e) => MoveLayer(+1); down.Click += (s, e) => MoveLayer(-1);
        layerHead.Controls.Add(up); layerHead.Controls.Add(down);
        panel.Controls.Add(layerHead); y += 34;

        // the list sits on a solid rounded card, as TeamWork's lists do
        var layerCard = new SurfaceCard { Location = new Point(x - 10, y), Size = new Size(w + 20, 200), Shadow = false, Radius = 12, Padding = new Padding(7, 6, 8, 12) };
        layers = new LayerList { Dock = DockStyle.Fill };
        layers.SelectedIndexChanged += (s, e) =>
        {
            if (syncing || layers.SelectedItem is not Element el) return;
            canvas.Selected = el;
        };
        ((LayerList)layers).LockClicked += el => Edit("lock", () => el.Locked = !el.Locked, rebuild: true);
        ((LayerList)layers).AddClicked += el => canvas.ToggleSelected(el);
        ((LayerList)layers).IsMarked = el => canvas.Selection.Contains(el);
        layerCard.Controls.Add(layers);
        panel.Controls.Add(layerCard);
        panel.Resize += (s, e) => layerCard.Height = Math.Max(70, panel.ClientSize.Height - layerCard.Top - Dpi.S(40) - (storageNote.Visible ? storageNote.Height + Dpi.S(4) : 0));

        storageNote = new Caption("", Theme.Small, Caption.Kind.Danger) { AutoSize = false, Size = new Size(w, 0), Visible = false };
        panel.Controls.Add(storageNote);
        var footer = new Caption("●  Autosaved", Theme.Small, Caption.Kind.Muted);
        panel.Controls.Add(footer);
        var versions = new FlatButton("Versions…") { Quiet = false, Size = new Size(96, 26) };
        tips.SetToolTip(versions, "Earlier versions of the design: go back to one, or keep this one under a name");
        versions.Click += (s, e) => OpenVersions();
        panel.Controls.Add(versions);
        panel.Resize += (s, e) =>
        {
            footer.Location = new Point(Dpi.S(x), panel.ClientSize.Height - Dpi.S(32));
            versions.Location = new Point(Dpi.S(x + w) - versions.Width, panel.ClientSize.Height - Dpi.S(37));
            storageNote.Location = new Point(Dpi.S(x), panel.ClientSize.Height - Dpi.S(32) - storageNote.Height - Dpi.S(4));
        };
        return panel;
    }

    static NumericUpDown MmBox(int x, int y, int w) => new NumBox()
    {
        Location = new Point(x, y), Width = w, DecimalPlaces = 1, Increment = 0.1m, Minimum = (decimal)Card.MinMm, Maximum = (decimal)Card.MaxMm, BorderStyle = BorderStyle.FixedSingle,
    };

    Control BuildRightPanel()
    {
        var panel = new GlassCard { Dock = DockStyle.Right, Width = 300, Strong = true, Radius = 18, Padding = new Padding(0) };
        panel.Controls.Add(Eyebrow("CUSTOMIZE").At(20, 18));
        propsTitle = new Caption("Properties", Theme.Heading).At(19, 31);
        panel.Controls.Add(propsTitle);
        deleteButton = new FlatButton("", "⌫") { Size = new Size(34, 32), Location = new Point(250, 24), Danger = true, Quiet = false, IconFont = new Font("Segoe UI Symbol", 11f * Dpi.Boost) };
        lockButton = new FlatButton("", "🔓") { Size = new Size(34, 32), Location = new Point(212, 24), Quiet = false, IconFont = new Font("Segoe UI Emoji", 10f * Dpi.Boost) };
        duplicateButton = new FlatButton("", "⧉") { Size = new Size(34, 32), Location = new Point(174, 24), Quiet = false, IconFont = new Font("Segoe UI Symbol", 11f * Dpi.Boost) };
        tips.SetToolTip(deleteButton, "Delete (Delete key)");
        tips.SetToolTip(duplicateButton, "Duplicate (Ctrl+D)");
        deleteButton.Click += (s, e) => DeleteSelected();
        lockButton.Click += (s, e) => ToggleLockSelected();
        duplicateButton.Click += (s, e) => DuplicateSelected();
        panel.Controls.AddRange(new Control[] { deleteButton, lockButton, duplicateButton });

        var shortcut = new PrintShortcut { Size = new Size(300, 70) };
        shortcut.Click += (s, e) => OpenPrint();
        propsContent = new Panel { BackColor = Color.Transparent, Height = 10 };
        propsScroll = new GlassScroll(propsContent) { Location = new Point(4, 70), Size = new Size(288, 300) };
        propsScroll.Scrolled += () => { tips.Active = false; tips.Active = true; };
        panel.Controls.Add(propsScroll);
        panel.Controls.Add(shortcut);
        panel.Resize += (s, e) =>
        {
            shortcut.Location = new Point(0, panel.ClientSize.Height - shortcut.Height - Dpi.S(8));
            propsScroll.Height = Math.Max(Dpi.S(50), shortcut.Top - propsScroll.Top - Dpi.S(2));
        };
        return panel;
    }

    Control BuildCentre()
    {
        var centre = new SidePanel { Dock = DockStyle.Fill };
        var toolbar = new GlassCard { Dock = DockStyle.Top, Height = 80, Strong = true, Radius = 18, Padding = new Padding(0) };
        toolbar.Controls.Add(Eyebrow("SIDE").At(18, 10));
        faces = new Segmented("Front", "Back") { Location = new Point(14, 28) };
        foreach (var b in faces.Buttons) b.Width = 66;
        faces.Select(0);
        faces.Picked += i => SwitchSide(i);
        toolbar.Controls.Add(faces);

        toolbar.Controls.Add(Eyebrow("ADD").At(176, 10));
        int ax = 168;
        FlatButton Add(string text, string icon, string tip, Action click)
        {
            var b = new FlatButton(text, icon) { Location = new Point(ax, 24), Size = new Size(62, 48), Quiet = true };
            tips.SetToolTip(b, tip);
            b.Click += (s, e) => click();
            toolbar.Controls.Add(b);
            designOnly.Add(b);
            ax += 63;
            return b;
        }
        Add("Text", "T", "Add text", () => AddElement("text"));
        Add("Image", "▧", "Add a picture", () => AddImage());
        Add("QR", "▦", "Add a QR code", () => AddElement("qr"));
        Add("No.", "#", "Add the card number", () => AddElement("number"));
        Add("Barcode", "▥", "Add a barcode: Code 128, Code 39, EAN-13, Data Matrix or PDF417", () => AddElement("barcode"));
        var shape = Add("Shape ▾", "◩", "Add a shape", () => { });
        Add("Library", "▤", "Insert a logo or picture from the library; manage fonts and brand colours", () => OpenLibrary());
        var shapes = new ContextMenuStrip { ShowImageMargin = false, Font = Theme.UiFont };
        foreach (var (kind, glyph) in new[] { ("rect", "□"), ("roundRect", "▢"), ("ellipse", "○"), ("triangle", "△"), ("diamond", "◇"), ("pentagon", "⬠"), ("hexagon", "⬡"), ("star", "☆") })
            shapes.Items.Add($"{glyph}   {Card.ShapeName(kind)}", null, (s, e) => AddElement("shape", kind));
        shape.Click += (s, e) => { StyleMenu(shapes); shapes.Show(shape, new Point(0, shape.Height)); };

        // Zoom sits in the status bar, so the toolbar keeps room for every Add button on narrow or scaled screens
        // (a 1920 × 1080 laptop at 150 % is only 1280 pixels wide at 100 %).
        var status = new GlassCard { Dock = DockStyle.Bottom, Height = 44, Strong = true, Radius = 14, Padding = new Padding(0), Shadow = false };
        dimensionLabel = new Caption("85.6 × 54 mm", Theme.SmallBold, Caption.Kind.Muted).At(16, 13);
        status.Controls.Add(dimensionLabel);
        var hint = new Caption("Click to select · drag to move (Shift: straight) · arrows nudge · Ctrl+D duplicate · Delete removes", Theme.Small, Caption.Kind.Muted);
        status.Controls.Add(hint);
        var zoom = new Panel { Size = new Size(390, 36), BackColor = Color.Transparent };
        var safe = new FlatButton("Safe area") { Location = new Point(0, 4), Size = new Size(78, 28), Toggle = true, Quiet = false, Checked = settings.ShowSafeArea };
        tips.SetToolTip(safe, "Show the 3 mm safe area: keep important text inside it");
        safe.Click += (s, e) => { safe.Checked = !safe.Checked; safe.Invalidate(); canvas.ShowSafeArea = settings.ShowSafeArea = safe.Checked; canvas.Invalidate(); settings.Save(); };
        var grid = new FlatButton("Grid") { Location = new Point(82, 4), Size = new Size(50, 28), Toggle = true, Quiet = false, Checked = settings.ShowGrid };
        tips.SetToolTip(grid, "A millimetre grid on the card (5 mm, or 1 mm when zoomed in); items snap to it");
        grid.Click += (s, e) => { grid.Checked = !grid.Checked; grid.Invalidate(); canvas.ShowGrid = settings.ShowGrid = grid.Checked; canvas.Invalidate(); settings.Save(); };
        var fit = new FlatButton("Fit") { Location = new Point(136, 4), Size = new Size(40, 28), Quiet = false };
        tips.SetToolTip(fit, "Fit the card in the window (Ctrl + wheel zooms)");
        fit.Click += (s, e) => SetZoom((int)Math.Round(canvas.FitZoom() * 100));
        var zOut = new FlatButton("−") { Location = new Point(180, 4), Size = new Size(28, 28), Quiet = false };
        zoomBar = new GlassSlider { Location = new Point(210, 6), Size = new Size(110, 24), Minimum = 25, Maximum = 400, Value = 100, Step = 5 };
        var zIn = new FlatButton("+") { Location = new Point(322, 4), Size = new Size(28, 28), Quiet = false };
        zoomLabel = new Caption("100%", Theme.SmallBold).At(354, 10);
        tips.SetToolTip(zoomBar, "Zoom (the card's size on screen only)");
        zOut.Click += (s, e) => SetZoom(zoomBar.Value - (zoomBar.Value > 150 ? 25 : 10));
        zIn.Click += (s, e) => SetZoom(zoomBar.Value + (zoomBar.Value >= 150 ? 25 : 10));
        zoomBar.ValueChanged += (s, e) => SetZoom(zoomBar.Value);
        zoom.Controls.AddRange(new Control[] { safe, grid, fit, zOut, zoomBar, zIn, zoomLabel });
        status.Controls.Add(zoom);
        status.Resize += (s, e) =>
        {
            zoom.Location = new Point(status.Width - zoom.Width - Dpi.S(12), 0);
            hint.Location = new Point(Math.Max(dimensionLabel.Right + Dpi.S(24), (status.Width - hint.Width) / 2), Dpi.S(13));
            hint.Visible = hint.Right < zoom.Left - Dpi.S(8);
        };

        canvas = new CardCanvas { Dock = DockStyle.Fill, ShowSafeArea = settings.ShowSafeArea, ShowGrid = settings.ShowGrid };
        canvas.PictureRequested += async el => await ChooseFieldPhoto(el);
        canvas.PointerMoved += mm => SetText(dimensionLabel, mm is { } p ? $"{p.X:0.0}, {p.Y:0.0} mm  ·  {(side == 0 ? "FRONT" : "BACK")}" : $"{project.Width:0.##} × {project.Height:0.##} mm  ·  {(side == 0 ? "FRONT" : "BACK")}");
        canvas.SelectionChanged += () => RebuildProperties();
        canvas.Edited += key => Edit(key == "nudge" ? "nudge:" + string.Join(",", canvas.Selection.Select(e => e.Id)) : key.StartsWith("crop:") ? key : null, () => { }, arrangeOnly: true);
        canvas.Moving += () => SyncArrange();
        canvas.AddTextRequested += () => AddElement("text");
        canvas.DeleteRequested += DeleteSelected;
        canvas.ContextRequested += ShowCanvasMenu;
        canvas.ZoomChanged += z => SetZoom((int)Math.Round(z * 100));
        canvas.TextTyped += (el, text) =>
        {
            Edit("text:" + el.Id, () =>
            {
                el.Text = text;
                if (el.Type == "text") el.Name = text.Length > 24 ? text[..24] : text;
            });
            if (textField != null && canvas.Selected == el)
            {
                syncing = true;
                textField.Text = text.Replace("\n", "\r\n");
                syncing = false;
            }
        };


        centre.Controls.Add(canvas);
        centre.Controls.Add(status);
        centre.Controls.Add(toolbar);
        return centre;
    }

    /// <summary>A pop-up menu in the theme's colours.</summary>
    static void StyleMenu(ContextMenuStrip menu)
    {
        menu.Renderer = new ToolStripProfessionalRenderer(new MenuColors());
        menu.BackColor = Theme.Surface; menu.ForeColor = Theme.Text;
        foreach (ToolStripItem i in menu.Items) { i.ForeColor = Theme.Text; i.BackColor = Theme.Surface; }
    }
    sealed class MenuColors : ProfessionalColorTable
    {
        public override Color MenuItemSelected => Theme.AccentSoft;
        public override Color MenuItemBorder => Theme.AccentSoft;
        public override Color MenuBorder => Theme.Line;
        public override Color ToolStripDropDownBackground => Theme.Surface;
        public override Color ImageMarginGradientBegin => Theme.Surface;
        public override Color ImageMarginGradientMiddle => Theme.Surface;
        public override Color ImageMarginGradientEnd => Theme.Surface;
        public override Color CheckBackground => Theme.AccentSoft;
        public override Color CheckSelectedBackground => Theme.AccentSoft;
        public override Color CheckPressedBackground => Theme.AccentSoft;
    }

    /// <summary>The themes, as in TeamWork: Same as Windows, Light, Dark, Sunrise and Sunset.</summary>
    void ShowThemeMenu()
    {
        var menu = new ContextMenuStrip { Font = Theme.UiFont, ShowCheckMargin = true, ShowImageMargin = false };
        foreach (var mode in new[] { Theme.Mode.System, Theme.Mode.Light, Theme.Mode.Dark, Theme.Mode.Sunrise, Theme.Mode.Sunset })
        {
            var item = new ToolStripMenuItem(Theme.ModeName(mode)) { Checked = Theme.Preference == mode };
            item.Click += (s, e) => SetTheme(mode);
            menu.Items.Add(item);
        }
        StyleMenu(menu);
        menu.Closed += (s, e) => BeginInvoke(() => menu.Dispose());
        menu.Show(themeButton, new Point(0, themeButton.Height));
    }

    void ShowHelpMenu()
    {
        var menu = new ContextMenuStrip { Font = Theme.UiFont, ShowImageMargin = false };
        var manual = new ToolStripMenuItem("User manual") { ShortcutKeyDisplayString = "F1" };
        manual.Click += (s, e) => Manual.Open(this, HelpTopic);
        var about = new ToolStripMenuItem("About Card Studio");
        about.Click += (s, e) => AboutForm.ShowAbout(this);
        menu.Items.AddRange(new ToolStripItem[] { manual, about });
        StyleMenu(menu);
        menu.Closed += (s, e) => BeginInvoke(() => menu.Dispose());
        menu.Show(helpButton, new Point(0, helpButton.Height));
    }

    /// <summary>F1: the manual at the topic for what you are doing (fill-in mode, or the selected item).</summary>
    public override string HelpTopic => project?.FillIn == true ? "fillin" : canvas?.Selected?.Type switch
    {
        "text" => "text", "image" => "pictures", "qr" or "barcode" => "codes", "number" => "numbers", _ => "design",
    };

    void SetTheme(Theme.Mode mode)
    {
        Theme.SetPreference(mode);
        settings.Theme = mode.ToString();
        settings.Save();
    }

    // ── Changes ──

    /// <summary>Applies a change to the design, then redraws, records an undo step and autosaves.</summary>
    void Edit(string key, Action change, bool rebuild = false, bool arrangeOnly = false, bool keepName = false)
    {
        change();
        history.Commit(project, key);
        canvas.DesignChanged();
        if (rebuild) RefreshAll();
        else
        {
            SyncLayers();
            if (arrangeOnly) SyncArrange();
        }
        if (!keepName) SyncName();
        SyncHistoryButtons();
        ScheduleSave();
    }

    /// <summary>Changes a barcode's type and gives it that type's usual shape (square for Data Matrix, wide for the
    /// others), keeping its centre, so the code isn't squeezed.</summary>
    static void SetSymbology(Element el, string type)
    {
        bool wasSquare = Barcodes.Normal(el.Symbology) == "datamatrix";
        el.Symbology = type;
        double cx = el.X + el.W / 2, cy = el.Y + el.H / 2;
        if (type == "datamatrix" && !wasSquare) { el.W = el.H = Math.Clamp(Math.Max(el.H, 90), 40, 200); }
        else if (type == "pdf417" ) { el.W = Math.Max(el.W, 200); el.H = Math.Clamp(el.W * 0.35, 50, 140); }
        else if (type != "datamatrix" && wasSquare) { el.W = 190; el.H = 56; }
        el.X = Math.Clamp(cx - el.W / 2, 0, Math.Max(0, Card.W - el.W));
        el.Y = Math.Clamp(cy - el.H / 2, 0, Math.Max(0, Card.H - el.H));
    }

    void ScheduleSave()
    {
        SetText(saveState, "Saving…");
        saveTimer.Stop();
        saveTimer.Start();
    }

    // Autosave runs on a background thread: a design with large photos is megabytes of text, and writing it on the
    // UI thread froze the window at every pause. The design is copied first (cheap: pictures are shared strings), so
    // the copy can be written while editing goes on. Saves run one after another, in order.
    Task saveChain = Task.CompletedTask;
    int saveVersion;

    void SaveInBackground()
    {
        saveTimer.Stop();
        var snapshot = project.Clone();
        int version = ++saveVersion;
        saveChain = saveChain.ContinueWith(_ =>
        {
            Exception error = null;
            try { Storage.SaveCurrent(snapshot); Versions.KeepWhileEditing(snapshot); }
            catch (Exception ex) { error = ex; }
            try { if (!IsDisposed && IsHandleCreated) BeginInvoke(() => SaveFinished(version, error)); } catch { }
        }, TaskScheduler.Default);
    }

    void SaveFinished(int version, Exception error)
    {
        if (error != null) { ErrorLog.Write(error, "Autosave"); ShowSaveState(false, error.Message); return; }
        if (version == saveVersion && !saveTimer.Enabled) ShowSaveState(true, null);   // a newer change isn't saved yet
    }

    void ShowSaveState(bool ok, string error)
    {
        SetText(saveState, ok ? "Saved" : "Not saved");
        saveState.Role = ok ? Caption.Kind.Muted : Caption.Kind.Danger;
        saveState.ForeColor = ok ? Theme.Muted : Theme.Danger;
        if (!ok) ShowStorageNote("The design could not be saved: " + error);
    }

    /// <summary>Saves now and waits (before printing and when closing). False when it couldn't be saved.</summary>
    bool SaveNow()
    {
        saveTimer.Stop();
        try { saveChain.Wait(); } catch { }
        ++saveVersion;
        try { Storage.SaveCurrent(project); ShowSaveState(true, null); return true; }
        catch (Exception ex) { ErrorLog.Write(ex, "Autosave"); ShowSaveState(false, ex.Message); return false; }
    }

    void ShowStorageNote(string text)
    {
        storageNote.Text = text;
        storageNote.Height = string.IsNullOrEmpty(text) ? 0 : TextRenderer.MeasureText(text, storageNote.Font, new Size(storageNote.Width, 0), TextFormatFlags.WordBreak).Height + 4;
        storageNote.Visible = !string.IsNullOrEmpty(text);
        storageNote.Parent?.PerformLayout();
        var p = storageNote.Parent;
        if (p != null) storageNote.Location = new Point(Dpi.S(20), p.ClientSize.Height - Dpi.S(32) - storageNote.Height - Dpi.S(4));
    }

    void ReplaceProject(Project p, string key)
    {
        project = p;
        canvas.Project = project;
        canvas.Selected = null;
        side = 0;
        history.Commit(project, key);
        RefreshAll();
        SyncHistoryButtons();
        ScheduleSave();
        Images.Prune(History.ProjectImages(project).Concat(history.ImagesInUse()));
    }

    void Undo() => ApplyHistory(history.Undo(project));
    void Redo() => ApplyHistory(history.Redo(project));
    void ApplyHistory(Project p)
    {
        if (p == null) return;
        var id = canvas.Selected?.Id;
        project = p;
        canvas.Project = project;
        canvas.Selected = project.Elements[side].FirstOrDefault(e => e.Id == id);
        RefreshAll();
        SyncHistoryButtons();
        ScheduleSave();
    }

    void SyncHistoryButtons() { undoButton.Enabled = history.CanUndo; redoButton.Enabled = history.CanRedo; }

    void RefreshAll()
    {
        canvas.Side = side;
        SyncFillInButton();
        faces.Select(side);
        SyncName();
        SyncCardSetup();
        SyncLayers();
        RebuildProperties();
        canvas.DesignChanged();
    }

    void SyncName()
    {
        if (projectName.Focused) return;
        syncing = true;
        projectName.Text = project.Name;
        syncing = false;
    }

    void SyncCardSetup()
    {
        syncing = true;
        cardWidth.Value = (decimal)Math.Round(project.Width, 1);
        cardHeight.Value = (decimal)Math.Round(project.Height, 1);
        int match = 0;
        for (int i = 0; i < Card.Presets.Length; i++)
        {
            var p = Card.Presets[i];
            if (Math.Abs(project.Width - p.W) < .11 && Math.Abs(project.Height - p.H) < .11 || Math.Abs(project.Width - p.H) < .11 && Math.Abs(project.Height - p.W) < .11) { match = i + 1; break; }
        }
        presetBox.SelectedIndex = match;
        presetNote.Text = match == 0 ? "Custom dimensions" : match == 1 ? "✓ CR80 · Standard ID card" : $"✓ {Card.Presets[match - 1].Name} card";
        orientation.Select(project.Width >= project.Height ? 0 : 1);
        bool hasImage = project.BackgroundImage(side) != null;
        backgroundColor.Value = hasImage ? Color.White : Colors.Parse(project.Background[side], Color.White);
        removeBackground.Enabled = hasImage;
        fitBox.Enabled = hasImage;
        fitBox.SelectedIndex = project.BackgroundFit[side] == "contain" ? 1 : 0;
        dimensionLabel.Text = $"{project.Width:0.##} × {project.Height:0.##} mm  ·  {(side == 0 ? "FRONT" : "BACK")}";
        syncing = false;
    }

    readonly ToolTip lockTip = new(), tips = new();

    /// <summary>Brings the layer list in line with the design. The rows are only rebuilt when items were added,
    /// removed or reordered; otherwise they are just redrawn (names, locks), so the list never blinks.</summary>
    void SyncLayers()
    {
        syncing = true;
        var list = project.Elements[side].AsEnumerable().Reverse().ToList();
        bool same = layers.Items.Count == list.Count && list.Select((el, i) => ReferenceEquals(layers.Items[i], el)).All(x => x);
        if (!same)
        {
            layers.BeginUpdate();
            layers.Items.Clear();
            foreach (var el in list) layers.Items.Add(el);
            layers.EndUpdate();
        }
        if (!ReferenceEquals(layers.SelectedItem, canvas.Selected)) layers.SelectedItem = canvas.Selected;
        if (same) layers.Invalidate();
        SetText(layerCount, $"{list.Count} item{(list.Count == 1 ? "" : "s")}");
        var sel = canvas.Selected;
        lockButton.Visible = deleteButton.Visible = duplicateButton.Visible = sel != null;
        if (sel != null)
        {
            var icon = sel.Locked ? "🔒" : "🔓";
            if (lockButton.Icon != icon) { lockButton.Icon = icon; lockButton.Invalidate(); lockTip.SetToolTip(lockButton, sel.Locked ? "Unlock" : "Lock (keeps it from moving)"); }
            deleteButton.Enabled = !sel.Locked;
        }
        syncing = false;
    }

    /// <summary>Changes a label only when its text changes (a see-through label repaints the glass behind it).</summary>
    static void SetText(Control c, string text) { if (c.Text != text) c.Text = text; }

    void SwitchSide(int s)
    {
        side = s;
        canvas.Selected = null;
        RefreshAll();
    }

    void SetZoom(int value)
    {
        value = Math.Clamp((int)Math.Round(value / 5.0) * 5, 25, 400);
        if (zoomBar.Value != value) { zoomBar.Value = value; return; }
        canvas.Zoom = value / 100f;
        zoomLabel.Text = value + "%";
        settings.Zoom = value;
    }

    /// <summary>Changes the card size without stretching the design: each element keeps its proportions and
    /// relative position. keepSize keeps physical sizes (orientation flip); otherwise the design scales to fit the
    /// new card. Anything larger than the new card is shrunk to fit.</summary>
    void ResizeCard(double newW, double newH, bool keepSize = false)
    {
        double oldW = project.Width, oldH = project.Height;
        newW = Math.Round(Card.ClampMm(newW, oldW), 2); newH = Math.Round(Card.ClampMm(newH, oldH), 2);
        if (newW == oldW && newH == oldH) { SyncCardSetup(); return; }
        Edit("cardsize", () =>
        {
            double s = keepSize ? 1 : Math.Min(newW / oldW, newH / oldH);
            var oldC = Card.CanvasSize(oldW, oldH); var newC = Card.CanvasSize(newW, newH);
            double pxRatio = (newC.Width / newW) / (oldC.Width / oldW);
            foreach (var list in project.Elements)
                foreach (var el in list)
                {
                    double wMm = el.W / Card.W * oldW * s, hMm = el.H / Card.H * oldH * s;
                    double fit = Math.Min(1, Math.Min(newW / wMm, newH / hMm)), cx = (el.X + el.W / 2) / Card.W, cy = (el.Y + el.H / 2) / Card.H, k = s * fit * pxRatio;
                    wMm *= fit; hMm *= fit;
                    el.W = wMm / newW * Card.W; el.H = hMm / newH * Card.H;
                    el.X = Math.Max(0, Math.Min(Card.W - el.W, cx * Card.W - el.W / 2));
                    el.Y = Math.Max(0, Math.Min(Card.H - el.H, cy * Card.H - el.H / 2));
                    el.Size = Math.Max(6, Math.Min(120, Math.Round(el.Size * k, 1)));
                    if (el.Radius > 0) el.Radius = Math.Max(0, Math.Min(100, Math.Round(el.Radius * k, 1)));
                }
            project.Width = newW; project.Height = newH;
        }, rebuild: true);
    }

    // ── Elements ──

    /// <summary>Canvas pixels to card units (one unit is a different length across and down unless the card is CR80-shaped).</summary>
    (double w, double h) PxToUnits(double wpx, double hpx)
    {
        var c = Card.CanvasSize(project);
        return (wpx * Card.W / c.Width, hpx * Card.H / c.Height);
    }

    void AddElement(string type, string shapeKind = "rect")
    {
        var el = type switch
        {
            "text" => new Element { Type = "text", Text = "Your text", Name = "Text", W = 180, H = 42, Size = 24 },
            "qr" => new Element { Type = "qr", Text = "https://example.com", Name = "QR code", W = 76, H = 76 },
            "number" => new Element { Type = "number", Text = "{{CardNo}}", Name = "Card no.", W = 130, H = 40, Size = 22, Bold = true, Weight = 700 },
            "barcode" => new Element { Type = "barcode", Text = "{{CardNo}}", Name = "Barcode", W = 190, H = 56 },
            _ => new Element { Type = "shape", Name = Card.ShapeName(shapeKind), W = 120, H = 70, ShapeKind = shapeKind, Radius = shapeKind == "roundRect" ? 12 : 0 },
        };
        (el.W, el.H) = PxToUnits(el.W, el.H);
        el.X = (Card.W - el.W) / 2; el.Y = (Card.H - el.H) / 2;
        Edit(null, () => project.Elements[side].Add(el));
        canvas.Selected = el;
        canvas.Focus();
    }

    const string PictureFilter = "Pictures|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff|All files|*.*";

    string PickPicture(string title)
    {
        using var dlg = new OpenFileDialog { Filter = PictureFilter, Title = title };
        if (dlg.ShowDialog(this) != DialogResult.OK) return null;
        try { return Images.ImportFile(dlg.FileName); }
        catch { Msg.Error(this, "That file is not a picture Card Studio can read. Use a PNG, JPEG, BMP, GIF or TIFF file."); return null; }
    }

    void OpenLibrary()
    {
        using var f = new LibraryForm(settings);
        if (f.ShowDialog(this) == DialogResult.OK && f.ChosenPicture != null) AddImage(f.ChosenPicture);
        RebuildProperties(true);   // fonts or brand colours may have changed
    }

    void AddImage(string path = null)
    {
        if (path == null)
            using (var dlg = new OpenFileDialog { Filter = PictureFilter, Title = "Add a picture" })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                path = dlg.FileName;
            }
        string url;
        try { url = Images.ImportFile(path); }
        catch { Msg.Error(this, "That file is not a picture Card Studio can read. Use a PNG, JPEG, BMP, GIF or TIFF file."); return; }
        var bmp = Images.ForScreen(url);
        double boxW = 130, boxH = 150;
        if (bmp != null) { double k = Math.Min(boxW / bmp.Width, boxH / bmp.Height); boxW = bmp.Width * k; boxH = bmp.Height * k; }
        var (w, h) = PxToUnits(boxW, boxH);
        var el = new Element { Type = "image", Name = Path.GetFileName(path), Src = url, W = w, H = h, X = (Card.W - w) / 2, Y = (Card.H - h) / 2 };
        Edit(null, () => project.Elements[side].Add(el));
        canvas.Selected = el;
        canvas.Focus();
    }

    void ReplaceImage(Element el)
    {
        var url = PickPicture("Replace picture");
        if (url != null) Edit(null, () => el.Src = url, rebuild: true);
    }

    void ChooseBackgroundImage()
    {
        var url = PickPicture($"Background picture · {(side == 0 ? "front" : "back")}");
        if (url != null) Edit("background", () => project.SetBackgroundImage(side, url), rebuild: true);
    }

    /// <summary>The selected items on this side, in stacking order (bottom first).</summary>
    List<Element> Chosen => project.Elements[side].Where(canvas.Selection.Contains).ToList();

    void DeleteSelected()
    {
        var items = Chosen;
        if (items.Count == 0) return;
        var free = items.Where(e => !e.Locked).ToList();
        if (free.Count == 0) { Msg.Info(this, items.Count == 1 ? "Unlock this item to delete it." : "These items are locked. Unlock them to delete them."); return; }
        canvas.SetSelection(items.Where(e => e.Locked));
        Edit(null, () => project.Elements[side].RemoveAll(free.Contains), rebuild: true);
        canvas.Focus();
    }

    void DuplicateSelected()
    {
        var items = Chosen;
        if (items.Count == 0) return;
        var copies = items.Select(el =>
        {
            var copy = el.Clone();
            copy.Id = Card.NewId();
            copy.Name = el.DisplayName + " copy";
            copy.X = Math.Min(Card.W - copy.W, el.X + 12);
            copy.Y = Math.Min(Card.H - copy.H, el.Y + 12);
            return copy;
        }).ToList();
        Edit(null, () => project.Elements[side].AddRange(copies));
        canvas.SetSelection(copies);
        canvas.Focus();
    }

    void ToggleLockSelected()
    {
        var items = Chosen;
        if (items.Count == 0) return;
        bool lockThem = items.Any(e => !e.Locked);   // lock them all, or unlock them all when all are locked
        Edit("lock", () => items.ForEach(e => e.Locked = lockThem), rebuild: true);
    }

    /// <summary>Moves the selected items one step up (+1) or down (−1) the stack, or to the top or bottom.</summary>
    void MoveLayer(int delta) => Restack(list =>
    {
        var items = list.Where(canvas.Selection.Contains).ToList();
        if (delta > 0)
            for (int i = list.Count - 2; i >= 0; i--) { if (items.Contains(list[i]) && !items.Contains(list[i + 1])) (list[i], list[i + 1]) = (list[i + 1], list[i]); }
        else
            for (int i = 1; i < list.Count; i++) { if (items.Contains(list[i]) && !items.Contains(list[i - 1])) (list[i], list[i - 1]) = (list[i - 1], list[i]); }
    });
    void BringSelectedToFront() => Restack(list => { var items = list.Where(canvas.Selection.Contains).ToList(); list.RemoveAll(items.Contains); list.AddRange(items); });
    void SendSelectedToBack() => Restack(list => { var items = list.Where(canvas.Selection.Contains).ToList(); list.RemoveAll(items.Contains); list.InsertRange(0, items); });
    void Restack(Action<List<Element>> change)
    {
        if (Chosen.Count == 0) return;
        var before = project.Elements[side].ToList();
        change(project.Elements[side]);
        if (before.SequenceEqual(project.Elements[side])) return;
        var after = project.Elements[side].ToList();
        project.Elements[side].Clear(); project.Elements[side].AddRange(before);
        Edit(null, () => { project.Elements[side].Clear(); project.Elements[side].AddRange(after); });
    }

    // ── Copy and paste ──
    // Items go on the Windows clipboard as a small Card Studio design (pictures included), so they paste on the other
    // side, into another design, or into another copy of Card Studio.
    const string ClipFormat = "CardStudio.Items";

    void CopySelected(bool cut = false)
    {
        var items = Chosen;
        if (items.Count == 0) return;
        var holder = new Project { Width = project.Width, Height = project.Height };
        holder.Elements[0].AddRange(items.Select(e => e.Clone()));
        var data = new DataObject();
        data.SetData(ClipFormat, ProjectFile.ToJson(holder, indented: false));
        data.SetText(string.Join(Environment.NewLine, items.Where(e => e.IsText).Select(e => e.Text)) is { Length: > 0 } t ? t : string.Join(", ", items.Select(e => e.DisplayName)));
        try { Clipboard.SetDataObject(data, true); } catch { Msg.Error(this, "The clipboard is in use by another program. Try again."); return; }
        if (cut) DeleteSelected();
    }

    void Paste()
    {
        string json = null, text = null;
        try
        {
            var data = Clipboard.GetDataObject();
            json = data?.GetData(ClipFormat) as string;
            if (json == null && Clipboard.ContainsText()) text = Clipboard.GetText();
        }
        catch { return; }
        List<Element> items;
        if (json != null)
        {
            try { items = ProjectFile.Parse(json, out _).Elements[0]; }
            catch { return; }
        }
        else if (!string.IsNullOrWhiteSpace(text))
        {
            // plain text from another program becomes a text item
            var (w, h) = PxToUnits(180, 42);
            items = new List<Element> { new() { Type = "text", Text = text.Trim().Replace("\r\n", "\n"), Name = "Text", W = w, H = h, Size = 18, X = (Card.W - w) / 2, Y = (Card.H - h) / 2 } };
        }
        else return;
        var list = project.Elements[side];
        foreach (var el in items)
        {
            el.Id = Card.NewId();
            // pasted where the original still is: shift it, so it doesn't hide exactly behind it
            while (list.Any(o => Math.Abs(o.X - el.X) < 1 && Math.Abs(o.Y - el.Y) < 1))
            {
                el.X = Math.Min(Card.W - el.W, el.X + 12); el.Y = Math.Min(Card.H - el.H, el.Y + 12);
                if (el.X >= Card.W - el.W && el.Y >= Card.H - el.H) break;
            }
        }
        Edit(null, () => list.AddRange(items));
        canvas.SetSelection(items);
        canvas.Focus();
    }

    void SelectAll() { canvas.SetSelection(project.Elements[side]); canvas.Focus(); }

    // ── The card's right-click menu ──

    void ShowCanvasMenu(Point at)
    {
        var items = Chosen;
        var menu = new ContextMenuStrip { Font = Theme.UiFont, ShowImageMargin = false };
        ToolStripMenuItem Add(string text, string keys, Action click, bool enabled = true)
        {
            var item = new ToolStripMenuItem(text) { ShortcutKeyDisplayString = keys, Enabled = enabled };
            item.Click += (s, e) => click();
            menu.Items.Add(item);
            return item;
        }
        bool any = items.Count > 0, one = items.Count == 1;
        bool canPaste;
        try { canPaste = Clipboard.GetDataObject()?.GetDataPresent(ClipFormat) == true || Clipboard.ContainsText(); } catch { canPaste = false; }
        if (one && items[0].IsText) Add("Edit text on the card", "Enter", () => canvas.BeginInlineEdit(items[0]));
        if (one && items[0].Type == "image")
        {
            Add("Frame the picture", "double-click", () => canvas.BeginCrop(items[0]), !items[0].Locked);
            Add("Replace picture…", "", () => ReplaceImage(items[0]));
            Add("Add to library", "", () => AddToLibrary(items[0]));
        }
        if (menu.Items.Count > 0) menu.Items.Add(new ToolStripSeparator());
        Add("Cut", "Ctrl+X", () => CopySelected(cut: true), any && items.Any(e => !e.Locked));
        Add("Copy", "Ctrl+C", () => CopySelected(), any);
        Add("Paste", "Ctrl+V", Paste, canPaste);
        Add("Duplicate", "Ctrl+D", DuplicateSelected, any);
        Add("Delete", "Delete", DeleteSelected, any && items.Any(e => !e.Locked));
        menu.Items.Add(new ToolStripSeparator());
        Add(any && items.All(e => e.Locked) ? "Unlock" : "Lock", "", ToggleLockSelected, any);
        menu.Items.Add(new ToolStripSeparator());
        Add("Bring to front", "Ctrl+Shift+]", BringSelectedToFront, any);
        Add("Bring forward", "Ctrl+]", () => MoveLayer(+1), any);
        Add("Send backward", "Ctrl+[", () => MoveLayer(-1), any);
        Add("Send to back", "Ctrl+Shift+[", SendSelectedToBack, any);
        menu.Items.Add(new ToolStripSeparator());
        Add("Select all", "Ctrl+A", SelectAll, project.Elements[side].Count > 0);
        StyleMenu(menu);
        menu.Closed += (s, e) => BeginInvoke(() => menu.Dispose());
        menu.Show(canvas, at);
    }

    // ── Properties panel ──

    TextBox textField;
    static readonly Font UndoFont = new("Segoe UI Symbol", 13f), SmallIcon = new("Segoe UI Symbol", 10f);
    readonly Dictionary<string, NumericUpDown> arrange = new();

    void FocusTextField()
    {
        if (textField == null) return;
        textField.Focus();
        textField.SelectAll();
    }

    /// <summary>
    /// Rebuilds the properties panel for the selection — only when what it shows changes (another item, or the same
    /// item locked/unlocked or turned into another shape, or another theme). Every click used to rebuild it.
    /// The new fields replace the old ones in one step, and the panel is only invalidated, not painted on the spot:
    /// the window then paints it once, off screen (a click turns that on), so its see-through layers never show
    /// one by one. (Forcing an immediate repaint here bypassed the off-screen drawing and made the panel flicker.)
    /// </summary>
    bool rebuilding;
    /// <summary>How many times the properties panel was rebuilt (tests).</summary>
    public int Rebuilds;
    object builtFor = "nothing yet";   // the element (or "empty") the panel shows
    string builtKey;

    void RebuildProperties() => RebuildProperties(false);
    void RebuildProperties(bool force)
    {
        if (rebuilding) return;   // the selection was cleared while rebuilding: the rebuild under way covers it
        var (target, key) = PanelFor();
        if (!force && ReferenceEquals(builtFor, target) && key == builtKey) { SyncLayers(); SyncArrange(); return; }
        rebuilding = true;
        try
        {
            Rebuilds++;
            SmoothChange();
            RebuildPropertiesNow();
            (builtFor, builtKey) = PanelFor();
            (propsScroll.Parent ?? propsScroll).Invalidate(true);
        }
        finally { rebuilding = false; }
    }

    /// <summary>What the panel shows (an element, "many" or "empty") and the details that change its fields.</summary>
    (object target, string key) PanelFor()
    {
        var items = Chosen;
        if (items.Count > 1) return ("many", "many|" + string.Join(",", items.Select(e => e.Id + e.Locked)) + "|" + Theme.Preference);
        var el = items.Count == 1 ? items[0] : null;
        if (project.FillIn) return ("fill-in", "fill-in|" + string.Join(",", project.Elements.SelectMany(l => l).Where(e => e.Field).Select(e => e.Id)) + "|" + Theme.Preference);
        if (el == null) return ("empty", $"empty|{Theme.Preference}");
        return (el, $"{el.Type}|{el.Locked}|{el.ShapeKind}|{el.Frame}|{el.Fill2 != null}|{el.AutoFit}|{el.Grayscale}|{el.Field}|{el.Symbology}|{Theme.Preference}");
    }

    /// <summary>The Properties heading; a long one ("Rounded rectangle") is smaller, so it stays clear of the buttons beside it.</summary>
    void SetPropsTitle(string text)
    {
        propsTitle.Font = TextRenderer.MeasureText(text, Theme.Heading).Width > Dpi.S(154) ? Theme.Bold : Theme.Heading;
        propsTitle.Text = text;
    }

    void RebuildPropertiesNow()
    {
        var el = canvas.Selected;
        if (el != null && !project.Elements[side].Contains(el)) el = canvas.Selected = null;
        propsContent.SuspendLayout();
        foreach (Control c in propsContent.Controls.Cast<Control>().ToList()) c.Dispose();
        propsContent.Controls.Clear();
        arrange.Clear();
        textField = null;
        SyncLayers();
        var b = new PropsBuilder(propsContent);
        var many = Chosen;
        if (project.FillIn) BuildFillIn(b);
        else if (many.Count > 1) BuildForMany(b, many);
        else if (el == null)
        {
            SetPropsTitle("Properties");
            b.Empty("Select an item", "Choose an item on the card or add a new one from the toolbar to change it here.");
            b.Gap(16);
            b.Tip("Design tip", "Keep important text at least 3 mm from the card edge.");
        }
        else BuildFor(b, el);
        b.Finish();
        propsContent.ResumeLayout();
        Theme.Apply(propsContent);
        propsScroll.ScrollToTop();
    }

    void BuildFor(PropsBuilder b, Element el)
    {
        SetPropsTitle(el.Type switch { "text" => "Text", "number" => "Card number", "image" => "Picture", "qr" => "QR code", "barcode" => "Barcode", _ => Card.ShapeName(el.ShapeKind) });
        if (el.Locked) b.Note("🔒 Locked · it can't be moved, but its content can be changed.");

        if (el.IsText || el.Type is "qr" or "barcode")
        {
            b.Section("CONTENT");
            if (el.Type == "barcode")
            {
                var kind = new ChoiceBox { DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat, Width = 180 };
                kind.Items.AddRange(Barcodes.Types.Select(t => (object)t.Name).ToArray());
                kind.SelectedIndex = Array.FindIndex(Barcodes.Types, t => t.Id == Barcodes.Normal(el.Symbology));
                tips.SetToolTip(kind, "Code 128 and Code 39 for numbers and names, EAN-13 for product numbers, Data Matrix and PDF417 for more text");
                kind.SelectedIndexChanged += (s, e) => Edit(null, () => SetSymbology(el, Barcodes.Types[kind.SelectedIndex].Id), rebuild: true);
                b.Field("Type", kind);
            }
            bool multi = el.IsText;
            textField = new TextBox { Text = el.Text.Replace("\n", "\r\n"), Multiline = multi, ScrollBars = multi ? ScrollBars.Vertical : ScrollBars.None, Height = multi ? 66 : 24, AcceptsReturn = multi, BorderStyle = BorderStyle.FixedSingle, Width = 256 };
            textField.TextChanged += (s, e) => { if (!syncing) Edit("text:" + el.Id, () =>
            {
                el.Text = textField.Text.Replace("\r\n", "\n");
                if (el.Type == "text") el.Name = el.Text.Length > 24 ? el.Text[..24] : el.Text;
            }); };
            b.Field(el.Type == "qr" ? "QR content" : el.Type == "barcode" ? "Barcode content" : "Text", textField);
            b.Help(el.Type switch
            {
                "number" => "Shows the card number. Set the first number when you print.",
                "qr" => "Can include {{CardNo}}, the card number, and dates such as {{Year}}.",
                "barcode" => Barcodes.Hint(el.Symbology),
                _ => "Placeholders: {{CardNo}}, {{Year}}, {{YY}}, {{Month}}, {{Day}}, {{Today}}.",
            });
        }

        if (el.IsText)
        {
            b.Section("FONT");
            // the built-in fonts, then the user's own (from the library or kept in this design), then "Add font…"
            var choices = Card.FontChoices.ToList();
            foreach (var fam in Library.FontFamilies.Concat(project.Fonts.Select(pf => pf.Family)).Distinct(StringComparer.OrdinalIgnoreCase))
                choices.Add(fam + ", sans-serif");
            if (!choices.Contains(el.Font)) choices.Add(el.Font);
            var font = new ChoiceBox { DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat, Width = 180 };
            foreach (var f in choices) font.Items.Add(Card.FirstFontName(f));
            font.Items.Add("Add font…");
            font.SelectedIndex = Math.Max(0, choices.IndexOf(el.Font));
            font.SelectedIndexChanged += (s, e) =>
            {
                if (font.SelectedIndex == choices.Count) { AddFontFor(el); return; }
                var css = choices[font.SelectedIndex];
                Edit(null, () => { el.Font = css; KeepFontInDesign(Card.FirstFontName(css)); });
            };
            var size = new NumBox { Minimum = 6, Maximum = 120, DecimalPlaces = 1, Increment = 1, Width = 64, Value = (decimal)Math.Clamp(el.Size, 6, 120), BorderStyle = BorderStyle.FixedSingle };
            size.ValueChanged += (s, e) => Edit("size:" + el.Id, () => el.Size = (double)size.Value);
            b.Row(("Font", font, 180), ("Size (px)", size, 64));

            var styles = new Segmented("B", "I", "U", "S") { Multi = true };
            string[] keys = { "bold", "italic", "underline", "strike" };
            for (int i = 0; i < 4; i++)
            {
                styles.Buttons[i].Width = 34;
                styles.Buttons[i].Font = new Font("Segoe UI", 9.5f * Dpi.Boost, i switch { 0 => FontStyle.Bold, 1 => FontStyle.Italic, 2 => FontStyle.Underline, _ => FontStyle.Strikeout });
            }
            void SyncStyles() { styles.Buttons[0].Checked = el.IsBold; styles.Buttons[1].Checked = el.Italic; styles.Buttons[2].Checked = el.Underline; styles.Buttons[3].Checked = el.Strike; foreach (var sb in styles.Buttons) sb.Invalidate(); }
            SyncStyles();
            styles.Picked += i => Edit(null, () =>
            {
                switch (keys[i])
                {
                    case "bold": el.Bold = !el.IsBold; break;
                    case "italic": el.Italic = !el.Italic; break;
                    case "underline": el.Underline = !el.Underline; break;
                    default: el.Strike = !el.Strike; break;
                }
                SyncStyles();
            });
            var color = new ColorWell { Value = Colors.Parse(el.Color, Color.Black), Size = new Size(64, 30) };
            color.ColorPicked += c => Edit(null, () => el.Color = Colors.Hex(c));
            b.Row(("Style", styles, 150), ("Colour", color, 64));

            var align = new Segmented("Left", "Centre", "Right", "Justify");
            foreach (var ab in align.Buttons) ab.Width = 59;
            align.Select(Array.IndexOf(new[] { "left", "center", "right", "justify" }, el.Align));
            align.Picked += i => Edit(null, () => el.Align = new[] { "left", "center", "right", "justify" }[i]);
            b.Field("Alignment", align);
            var shrink = new FlatButton(el.AutoFit ? "✓ Shrink to fit" : "Shrink to fit") { Toggle = true, Checked = el.AutoFit, Quiet = false, Size = new Size(140, 30) };
            tips.SetToolTip(shrink, "Make the text smaller when it doesn't fit its box (long names from a spreadsheet). The size above is the largest it uses.");
            shrink.Click += (s, e) => Edit(null, () => el.AutoFit = !el.AutoFit, rebuild: true);
            b.Field("Long text", shrink);
            OutlineFields(b, el, "Outline");
        }

        if (el.Type == "image")
        {
            b.Section("PICTURE");
            var fit = new ChoiceBox { DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat, Width = 252 };
            fit.Items.AddRange(new object[] { "Fill frame · crop edges", "Show full picture" });
            fit.SelectedIndex = el.Fit == "contain" ? 1 : 0;
            fit.SelectedIndexChanged += (s, e) => Edit(null, () => el.Fit = fit.SelectedIndex == 1 ? "contain" : "cover");
            b.Field("Fit", fit);
            // data merge: this picture can come from a spreadsheet column ({{Photo}}), one per card
            var column = new TextBox { Text = el.Text, Width = 256, BorderStyle = BorderStyle.FixedSingle };
            column.TextChanged += (s, e) => { if (!syncing) Edit("text:" + el.Id, () => el.Text = column.Text.Trim()); };
            b.Field("Picture from spreadsheet column", column);
            b.Help("Optional. Type {{Photo}} to print, on each card, the picture file named in that spreadsheet column (Print cards → Data merge).");
            // the frame's shape: ID photos are often round or have rounded corners
            var frame = new Segmented("Rectangle", "Rounded", "Circle");
            foreach (var fb in frame.Buttons) fb.Width = 82;
            frame.Select(el.Frame == "circle" ? 2 : el.Frame == "rounded" ? 1 : 0);
            frame.Picked += i => Edit(null, () => { el.Frame = new[] { "rect", "rounded", "circle" }[i]; if (i == 1 && el.Radius <= 0) el.Radius = 12; }, rebuild: true);
            b.Field("Frame", frame);
            if (el.Frame == "rounded")
            {
                var radius = new NumBox { Minimum = 1, Maximum = 100, Width = 80, Value = (decimal)Math.Clamp(el.Radius <= 0 ? 12 : el.Radius, 1, 100), BorderStyle = BorderStyle.FixedSingle };
                radius.ValueChanged += (s, e) => Edit("radius:" + el.Id, () => el.Radius = (double)radius.Value);
                b.Field("Corner radius (px)", radius);
            }
            var zoom = new NumBox { Minimum = 100, Maximum = 800, Increment = 10, Width = 80, Value = (decimal)Math.Round(Math.Clamp(el.CropZoom, 1, 8) * 100), BorderStyle = BorderStyle.FixedSingle, Enabled = !el.Locked };
            zoom.ValueChanged += (s, e) => Edit("crop:" + el.Id, () => el.CropZoom = (double)zoom.Value / 100);
            var frameIt = new FlatButton("Position…") { Quiet = false, Size = new Size(84, 28), Enabled = !el.Locked };
            tips.SetToolTip(frameIt, "Drag the picture inside its frame (or double-click it on the card)");
            frameIt.Click += (s, e) => canvas.BeginCrop(el);
            var reset = new FlatButton("Reset") { Quiet = false, Size = new Size(64, 28), Enabled = !el.Locked };
            reset.Click += (s, e) => Edit(null, () => { el.CropZoom = 1; el.CropX = el.CropY = 0; }, rebuild: true);
            b.Row(("Zoom %", zoom, 80), ("Framing", frameIt, 84), ("", reset, 64));
            var replace = new FlatButton("Replace picture…") { Quiet = false, Size = new Size(252, 30) };
            replace.Click += (s, e) => ReplaceImage(el);
            b.Field(null, replace);
            if (!Images.CanDecode(el.Src)) b.Note("This picture's format can't be shown. Replace it with a PNG or JPEG.");
            OutlineFields(b, el, "Border");
            // photo tools
            b.Section("PHOTO");
            var bright = new NumBox { Minimum = -100, Maximum = 100, Increment = 5, Width = 80, Value = (decimal)Math.Clamp(el.Brightness, -100, 100), BorderStyle = BorderStyle.FixedSingle };
            bright.ValueChanged += (s, e) => Edit("bright:" + el.Id, () => el.Brightness = (double)bright.Value);
            var contrast = new NumBox { Minimum = -100, Maximum = 100, Increment = 5, Width = 80, Value = (decimal)Math.Clamp(el.Contrast, -100, 100), BorderStyle = BorderStyle.FixedSingle };
            contrast.ValueChanged += (s, e) => Edit("contrast:" + el.Id, () => el.Contrast = (double)contrast.Value);
            var gray = new FlatButton("B & W") { Toggle = true, Checked = el.Grayscale, Quiet = false, Size = new Size(80, 28) };
            tips.SetToolTip(gray, "Black and white");
            gray.Click += (s, e) => Edit(null, () => el.Grayscale = !el.Grayscale, rebuild: true);
            b.Row(("Brightness", bright, 80), ("Contrast", contrast, 80), ("", gray, 80));
            var face = new FlatButton("☺ Fit the face") { Quiet = false, Size = new Size(124, 30), Enabled = !el.Locked && FaceFit.Available };
            tips.SetToolTip(face, FaceFit.Available ? "Find the face and frame it like an ID photo" : "Face detection is not available on this computer");
            face.Click += async (s, e) => await FitFace(el, quiet: false);
            var toLibrary = new FlatButton("Add to library") { Quiet = false, Size = new Size(124, 30) };
            toLibrary.Click += (s, e) => AddToLibrary(el);
            b.Row(("", face, 124), ("", toLibrary, 124));
        }

        if (el.Type == "shape")
        {
            b.Section("SHAPE");
            var kind = new ChoiceBox { DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat, Width = 180 };
            foreach (var k in Card.ShapeKinds) kind.Items.Add(Card.ShapeName(k));
            kind.SelectedIndex = Math.Max(0, Array.IndexOf(Card.ShapeKinds, el.ShapeKind));
            kind.SelectedIndexChanged += (s, e) => Edit(null, () =>
            {
                if (el.Name == Card.ShapeName(el.ShapeKind)) el.Name = Card.ShapeName(Card.ShapeKinds[kind.SelectedIndex]);
                el.ShapeKind = Card.ShapeKinds[kind.SelectedIndex];
            }, rebuild: true);
            var fill = new ColorWell { Value = Colors.Parse(el.Fill, Color.FromArgb(0xdf, 0xf0, 0xe9)), Size = new Size(64, 30) };
            fill.ColorPicked += c => Edit(null, () => el.Fill = Colors.Hex(c));
            b.Row(("Shape", kind, 180), ("Fill", fill, 64));
            if (el.ShapeKind == "roundRect")
            {
                var radius = new NumBox { Minimum = 0, Maximum = 100, Width = 80, Value = (decimal)Math.Clamp(el.Radius <= 0 ? 12 : el.Radius, 0, 100), BorderStyle = BorderStyle.FixedSingle };
                radius.ValueChanged += (s, e) => Edit("radius:" + el.Id, () => el.Radius = (double)radius.Value);
                b.Field("Corner radius (px)", radius);
            }
            // a gradient: the fill colour runs into a second colour
            var gradient = new Segmented("Plain", "Gradient");
            foreach (var gb in gradient.Buttons) gb.Width = 80;
            gradient.Select(el.Fill2 == null ? 0 : 1);
            gradient.Picked += i => Edit(null, () => el.Fill2 = i == 0 ? null : el.Fill2 ?? "#2f6fe4", rebuild: true);
            b.Field("Fill style", gradient);
            if (el.Fill2 != null)
            {
                var fill2 = new ColorWell { Value = Colors.Parse(el.Fill2, Color.Blue), Size = new Size(64, 30) };
                fill2.ColorPicked += c => Edit(null, () => el.Fill2 = Colors.Hex(c));
                var angle = new NumBox { Minimum = -360, Maximum = 360, Increment = 15, Width = 80, Value = (decimal)Math.Clamp(el.GradientAngle, -360, 360), BorderStyle = BorderStyle.FixedSingle };
                angle.ValueChanged += (s, e) => Edit("gradient:" + el.Id, () => el.GradientAngle = (double)angle.Value);
                b.Row(("To colour", fill2, 64), ("Direction (°)", angle, 80));
            }
            OutlineFields(b, el, "Outline");
        }

        if (el.CanUseBlackRibbon)
        {
            // which ribbon panel prints the item: card printers have a sharp resin black (K) besides the colours
            b.Section("PRINTING");
            string[] ribbons = { null, Element.RibbonBlack, Element.RibbonColor };
            var ribbon = new Segmented("Automatic", "Black resin", "Colour");
            foreach (var rb in ribbon.Buttons) rb.Width = 84;
            ribbon.Select(Math.Max(0, Array.IndexOf(ribbons, el.Ribbon)));
            tips.SetToolTip(ribbon.Buttons[0], "Black and near-black print with the printer's black resin panel, other colours with the colour panels");
            tips.SetToolTip(ribbon.Buttons[1], "The dark parts print in solid black resin: sharp text, and barcodes that scan reliably");
            tips.SetToolTip(ribbon.Buttons[2], "Only the colour panels, even for black: a softer black that blends with the colours");
            ribbon.Picked += i => Edit(null, () => el.Ribbon = ribbons[i]);
            b.Field("Print with", ribbon);
            b.Help("Black resin needs a ribbon with a K panel (YMCKO) and the printer's \"black with K panel\" setting.");
        }

        b.Section("SIZE & POSITION (mm)");
        NumericUpDown Num(string key, decimal min, decimal max, int decimals = 1)
        {
            var n = new NumBox { Minimum = min, Maximum = max, DecimalPlaces = decimals, Increment = decimals == 0 ? 1 : 0.5m, Width = 80, BorderStyle = BorderStyle.FixedSingle, Enabled = !el.Locked };
            n.ValueChanged += (s, e) => { if (!syncing) Edit($"{key}:{el.Id}", () => SetArrange(el, key, (double)n.Value), arrangeOnly: true); };
            arrange[key] = n;
            return n;
        }
        b.Row(("Width", Num("w", 0.5m, 300), 80), ("Height", Num("h", 0.5m, 300), 80), ("Angle (°)", Num("angle", -360, 360, 0), 80));
        b.Row(("Left", Num("x", -300, 300), 80), ("Top", Num("y", -300, 300), 80), ("Opacity %", Num("opacity", 0, 100, 0), 80));
        SyncArrange();

        var alignCard = new FlowLayoutPanel { Width = 256, Height = 64, WrapContents = true, Margin = Padding.Empty, BackColor = Color.Transparent };
        foreach (var (label, key) in new[] { ("Left", "left"), ("Centre", "center"), ("Right", "right"), ("Top", "top"), ("Middle", "middle"), ("Bottom", "bottom") })
        {
            var ab = new FlatButton(label) { Quiet = false, Size = new Size(80, 28), Margin = new Padding(0, 0, 4, 4), Enabled = !el.Locked };
            ab.Click += (s, e) => Edit(null, () =>
            {
                if (key == "left") el.X = 0; if (key == "center") el.X = (Card.W - el.W) / 2; if (key == "right") el.X = Card.W - el.W;
                if (key == "top") el.Y = 0; if (key == "middle") el.Y = (Card.H - el.H) / 2; if (key == "bottom") el.Y = Card.H - el.H;
            }, arrangeOnly: true);
            alignCard.Controls.Add(ab);
        }
        b.Field("Align to card", alignCard);
        // fill-in mode: which items staff may fill in (the card number fills itself in when printing)
        if (el.Type != "number")
        {
            var field = new FlatButton(el.Field ? "✓ Fill-in field" : "Fill-in field") { Toggle = true, Checked = el.Field, Quiet = false, Size = new Size(140, 30) };
            tips.SetToolTip(field, "In fill-in mode, staff can change this item's " + (el.Type == "image" ? "picture" : "text") + " and nothing else on the card");
            field.Click += (s, e) => Edit(null, () => el.Field = !el.Field, rebuild: true);
            b.Field("Fill-in mode", field);
        }
        b.Gap(12);
    }

    /// <summary>Properties of several selected items: line them up with each other, spread them evenly, give them the
    /// same size, lock or unlock them.</summary>
    void BuildForMany(PropsBuilder b, List<Element> items)
    {
        SetPropsTitle($"{items.Count} items");
        var free = items.Where(e => !e.Locked).ToList();
        b.Help($"Shift- or Ctrl-click items (on the card or in Layers) to add or remove them. Drag on empty card space to select with a box.{(free.Count < items.Count ? " Locked items stay where they are." : "")}");
        FlowLayoutPanel Buttons(params (string text, string tip, Action click, bool enabled)[] list)
        {
            var row = new FlowLayoutPanel { Width = 256, WrapContents = true, Margin = Padding.Empty, BackColor = Color.Transparent };
            foreach (var (text, tip, click, enabled) in list)
            {
                var btn = new FlatButton(text) { Quiet = false, Size = new Size(80, 28), Margin = new Padding(0, 0, 4, 4), Enabled = enabled };
                tips.SetToolTip(btn, tip);
                btn.Click += (s, e) => click();
                row.Controls.Add(btn);
            }
            row.Height = (int)Math.Ceiling(list.Length / 3.0) * 32;
            return row;
        }
        double L() => items.Min(e => e.X);
        double T() => items.Min(e => e.Y);
        double R() => items.Max(e => e.X + e.W);
        double Bm() => items.Max(e => e.Y + e.H);
        void Move(Action<Element> how) => Edit(null, () => free.ForEach(how), arrangeOnly: true);
        bool canMove = free.Count > 0;

        b.Section("ALIGN TO EACH OTHER");
        b.Field(null, Buttons(
            ("Left", "Line up their left edges", () => { var x = L(); Move(e => e.X = x); }, canMove),
            ("Centre", "Line up their centres across", () => { var c = (L() + R()) / 2; Move(e => e.X = c - e.W / 2); }, canMove),
            ("Right", "Line up their right edges", () => { var x = R(); Move(e => e.X = x - e.W); }, canMove),
            ("Top", "Line up their top edges", () => { var y = T(); Move(e => e.Y = y); }, canMove),
            ("Middle", "Line up their centres down", () => { var c = (T() + Bm()) / 2; Move(e => e.Y = c - e.H / 2); }, canMove),
            ("Bottom", "Line up their bottom edges", () => { var y = Bm(); Move(e => e.Y = y - e.H); }, canMove)));

        b.Section("SPREAD EVENLY");
        b.Field(null, Buttons(
            ("Across", "Equal gaps from left to right (3 or more items)", () => Distribute(free, true), free.Count >= 3),
            ("Down", "Equal gaps from top to bottom (3 or more items)", () => Distribute(free, false), free.Count >= 3)));

        var main = canvas.Selected != null && items.Contains(canvas.Selected) ? canvas.Selected : items[^1];
        b.Section("SAME SIZE AS THE ITEM CLICKED LAST");
        b.Field(null, Buttons(
            ("Width", "Give them the width of the item clicked last", () => Move(e => e.W = main.W), canMove),
            ("Height", "Give them the height of the item clicked last", () => Move(e => e.H = main.H), canMove),
            ("Both", "Give them its width and height", () => Move(e => { e.W = main.W; e.H = main.H; }), canMove)));

        b.Section("ITEMS");
        b.Field(null, Buttons(
            ("Lock all", "Keep them from moving", () => Edit("lock", () => items.ForEach(e => e.Locked = true), rebuild: true), items.Any(e => !e.Locked)),
            ("Unlock all", "Let them move again", () => Edit("lock", () => items.ForEach(e => e.Locked = false), rebuild: true), items.Any(e => e.Locked)),
            ("Duplicate", "Copies of them all (Ctrl+D)", DuplicateSelected, true)));
        b.Gap(12);
    }

    void Distribute(List<Element> items, bool across)
    {
        var order = items.OrderBy(e => across ? e.X : e.Y).ToList();
        double first = across ? order[0].X : order[0].Y, last = across ? order[^1].X + order[^1].W : order[^1].Y + order[^1].H;
        double total = order.Sum(e => across ? e.W : e.H), gap = (last - first - total) / (order.Count - 1), at = first;
        Edit(null, () =>
        {
            foreach (var e in order)
            {
                if (across) { e.X = at; at += e.W + gap; } else { e.Y = at; at += e.H + gap; }
            }
        }, arrangeOnly: true);
    }

    // ── Fill-in mode ──
    // A finished template is locked for staff: they fill in the marked fields (names, numbers, photos) in a simple
    // form or on the card, and nothing else can move or change by accident.

    /// <summary>Switches fill-in mode on or off (off asks first: it unlocks the whole design).</summary>
    void SetFillIn(bool on)
    {
        if (on == project.FillIn) return;
        if (on && !project.Elements.SelectMany(l => l).Any(e => e.Field))
        {
            Msg.Info(this, "First mark the items staff may fill in: select an item and choose Fill-in field in Properties (for example the name, the department and the photo).");
            SyncFillInButton();
            return;
        }
        if (!on && !Msg.Confirm(this, "Edit the whole design?\n\nFill-in mode keeps the layout locked so only the marked fields change. Turn it off to move, add or delete items.", "Edit the design"))
        {
            SyncFillInButton();
            return;
        }
        canvas.Selected = null;
        Edit("fill-in", () => project.FillIn = on, rebuild: true);
    }

    void SyncFillInButton()
    {
        fillInButton.Checked = project.FillIn;
        fillInButton.Text = project.FillIn ? "✎ Fill-in on" : "✎ Fill-in";
        fillInButton.Invalidate();
        canvas.FillIn = project.FillIn;
        // the parts that change the design are put away while staff fill in
        foreach (var c in designOnly) c.Enabled = !project.FillIn;
    }

    /// <summary>The fill-in form: every marked field on both sides, with its content.</summary>
    void BuildFillIn(PropsBuilder b)
    {
        SetPropsTitle("Fill in the card");
        b.Help("Fill in the fields below, or double-click one on the card. Then choose Print cards. The rest of the design is locked (✎ Fill-in in the top bar unlocks it).");
        for (int s = 0; s < 2; s++)
        {
            var fields = project.Elements[s].Where(e => e.Field).ToList();
            if (fields.Count == 0) continue;
            b.Section(s == 0 ? "FRONT" : "BACK");
            foreach (var el in fields)
            {
                var label = el.Name is { Length: > 0 } n && n != el.Text ? n : el.Type == "image" ? "Photo" : "Text";
                if (el.Type == "image")
                {
                    var choose = new FlatButton("Choose photo…") { Primary = true, Size = new Size(124, 30) };
                    choose.Click += async (s2, e2) => await ChooseFieldPhoto(el);
                    var face = new FlatButton("☺ Fit the face") { Quiet = false, Size = new Size(124, 30), Enabled = FaceFit.Available };
                    face.Click += async (s2, e2) => await FitFace(el, quiet: false);
                    b.Row((label, choose, 124), ("", face, 124));
                    var position = new FlatButton("Position…") { Quiet = false, Size = new Size(124, 28) };
                    position.Click += (s2, e2) => { if (side != s) SwitchSide(s); canvas.BeginCrop(el); };
                    b.Field(null, position);
                }
                else
                {
                    bool multi = el.IsText;
                    var box = new TextBox { Text = el.Text.Replace("\n", "\r\n"), Multiline = multi, AcceptsReturn = multi, Height = multi ? 48 : 24, Width = 256, BorderStyle = BorderStyle.FixedSingle };
                    box.TextChanged += (s2, e2) => { if (!syncing) Edit("text:" + el.Id, () => el.Text = box.Text.Replace("\r\n", "\n")); };
                    box.Enter += (s2, e2) => { if (side != s) SwitchSide(s); };
                    b.Field(label, box);
                    if (el.Type == canvas.Selected?.Type && el == canvas.Selected) textField = box;
                }
            }
        }
        b.Gap(12);
    }

    /// <summary>A photo for a fill-in field, framed on the face when one is found.</summary>
    async Task ChooseFieldPhoto(Element el)
    {
        var url = PickPicture("Choose the photo");
        if (url == null) return;
        Edit(null, () => { el.Src = url; el.CropZoom = 1; el.CropX = el.CropY = 0; }, rebuild: true);
        await FitFace(el, quiet: true);   // an ID photo: frame the face straight away
    }

    /// <summary>"Fit the face": finds the face in a picture and frames it like an ID photo.</summary>
    async Task<bool> FitFace(Element el, bool quiet)
    {
        if (!FaceFit.Available || el.Src == null) return false;
        UseWaitCursor = true;
        try
        {
            var src = el.Src;
            var face = await FaceFit.FindFace(src);
            var img = Images.ForScreen(src);
            if (face == null || img == null)
            {
                if (!quiet) Msg.Info(this, "No face was found in this picture. Use Position… to frame it by hand.");
                return false;
            }
            Edit(null, () => FaceFit.Apply(el, project, face.Value, img.Width, img.Height), rebuild: true);
            return true;
        }
        catch (Exception ex) { if (quiet) ErrorLog.Write(ex, "Fit the face"); else Msg.Unexpected(this, ex, "Fit the face", "The face could not be found: "); return false; }
        finally { UseWaitCursor = false; }
    }

    void AddToLibrary(Element el)
    {
        if (el?.Src == null) return;
        try
        {
            Library.AddPicture(el.Src, el.DisplayName);
            Msg.Info(this, $"“{el.DisplayName}” is in the library now: Add → Library inserts it in any design.");
        }
        catch (Exception ex) { Msg.Unexpected(this, ex, "Add to library", "The picture could not be added: "); }
    }

    /// <summary>Keeps a copy of a user font inside the design (once), so the design prints the same anywhere.</summary>
    void KeepFontInDesign(string family)
    {
        if (Card.FontChoices.Any(c => Card.FirstFontName(c).Equals(family, StringComparison.OrdinalIgnoreCase))) return;
        if (project.Fonts.Any(pf => pf.Family.Equals(family, StringComparison.OrdinalIgnoreCase))) return;
        var bytes = Library.FontBytes(family);
        if (bytes != null) project.Fonts.Add(new EmbeddedFont(family, Convert.ToBase64String(bytes)));
    }

    /// <summary>"Add font…": a .ttf / .otf file joins the library and is used for this text right away.</summary>
    void AddFontFor(Element el)
    {
        using var dlg = new OpenFileDialog { Filter = "Fonts|*.ttf;*.otf", Title = "Add a font" };
        if (dlg.ShowDialog(this) != DialogResult.OK) { RebuildProperties(true); return; }
        try
        {
            var family = Library.AddFont(dlg.FileName);
            Edit(null, () => { el.Font = family + ", sans-serif"; KeepFontInDesign(family); }, rebuild: true);
            RebuildProperties(true);
        }
        catch (Exception ex) { Msg.Unexpected(this, ex, "Add font", "That font can't be used: "); RebuildProperties(true); }
    }

    /// <summary>Colour and width of an outline (text, shape) or border (picture frame); width 0 means none.</summary>
    void OutlineFields(PropsBuilder b, Element el, string label)
    {
        var colour = new ColorWell { Value = Colors.Parse(el.Stroke, Color.Black), Size = new Size(64, 30) };
        colour.ColorPicked += c => Edit(null, () => { el.Stroke = Colors.Hex(c); if (el.StrokeWidth <= 0) el.StrokeWidth = 1; }, rebuild: true);
        var width = new NumBox { Minimum = 0, Maximum = 40, DecimalPlaces = 1, Increment = 0.5m, Width = 80, Value = (decimal)Math.Clamp(el.StrokeWidth, 0, 40), BorderStyle = BorderStyle.FixedSingle };
        width.ValueChanged += (s, e) => Edit("stroke:" + el.Id, () => { el.StrokeWidth = (double)width.Value; el.Stroke ??= "#000000"; });
        b.Row(($"{label} colour", colour, 100), ("Width (px, 0: none)", width, 120));
    }

    void SetArrange(Element el, string key, double v)
    {
        double mmX = Card.W / project.Width, mmY = Card.H / project.Height;
        switch (key)
        {
            case "w":   // a new size keeps the item on the card, like the resize handles do
                el.W = Math.Clamp(v * mmX, 1, Card.W);
                if (el.Angle % 360 == 0) el.X = Math.Max(0, Math.Min(el.X, Card.W - el.W));
                break;
            case "h":
                el.H = Math.Clamp(v * mmY, 1, Card.H);
                if (el.Angle % 360 == 0) el.Y = Math.Max(0, Math.Min(el.Y, Card.H - el.H));
                break;
            case "x": el.X = v * mmX; break;
            case "y": el.Y = v * mmY; break;
            case "angle": el.Angle = v; break;
            case "opacity": el.Opacity = Math.Clamp(v / 100, 0, 1); break;
        }
    }

    void SyncArrange()
    {
        var el = canvas.Selected;
        if (el == null || arrange.Count == 0) return;
        syncing = true;
        double mmX = project.Width / Card.W, mmY = project.Height / Card.H;
        void Set(string key, double v) { if (arrange.TryGetValue(key, out var n) && !n.Focused) n.Value = Math.Clamp((decimal)Math.Round(v, n.DecimalPlaces), n.Minimum, n.Maximum); }
        Set("w", el.W * mmX); Set("h", el.H * mmY); Set("x", el.X * mmX); Set("y", el.Y * mmY);
        Set("angle", el.Angle); Set("opacity", el.Opacity * 100);
        syncing = false;
    }

    // ── Files ──

    void NewProject()
    {
        if (!Msg.Confirm(this, "Start a new card design?\n\nThe current design will be replaced. It is kept in Versions, and until you close Card Studio, Undo can bring it back too.", "New design")) return;
        Versions.Keep(project, "Before a new design");
        ReplaceProject(new Project(), null);
    }

    void OpenProject()
    {
        using var dlg = new OpenFileDialog { Filter = "Card Studio projects|*.json|All files|*.*", Title = "Open project" };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            var p = ProjectFile.Parse(File.ReadAllText(dlg.FileName), out int skipped);
            Versions.Keep(project, "Before opening " + Path.GetFileName(dlg.FileName));
            ReplaceProject(p, null);
            if (skipped > 0) Msg.Info(this, $"{skipped} item{(skipped == 1 ? "" : "s")} in this file could not be read and {(skipped == 1 ? "was" : "were")} left out.");
        }
        catch { Msg.Error(this, "That file is not a Card Studio project, or it is damaged."); }
    }

    void SaveProjectAs()
    {
        using var dlg = new SaveFileDialog { Filter = "Card Studio projects|*.json", FileName = Templates.SafeFileName(project.Name) + ".json", Title = "Save project" };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        try { File.WriteAllText(dlg.FileName, ProjectFile.ToJson(project)); Versions.Keep(project, "Saved as " + Path.GetFileName(dlg.FileName)); }
        catch (Exception ex) { Msg.Unexpected(this, ex, "Save project", "The project could not be saved:\n"); }
    }

    void OpenTemplates()
    {
        using var f = new TemplateForm(project, settings);
        if (f.ShowDialog(this) != DialogResult.OK || f.Chosen == null) return;
        Versions.Keep(project, "Before the template " + f.Chosen.Name);
        ReplaceProject(f.Chosen, null);
    }

    void OpenVersions()
    {
        SaveNow();
        using var f = new VersionsForm(project);
        if (f.ShowDialog(this) != DialogResult.OK || f.Chosen == null) return;
        Versions.Keep(project, "Before restoring a version");
        ReplaceProject(f.Chosen, null);
    }

    void OpenPrint() => OpenPrint(this, null, null);

    /// <summary>The print dialog; with rows to print (the card database), <paramref name="printed"/> hears which of
    /// them printed correctly (0-based rows of <paramref name="rows"/>, wherever they are in the run).</summary>
    void OpenPrint(IWin32Window owner, DataSource rows, Action<IReadOnlyList<int>> printed)
    {
        SaveNow();
        Versions.Keep(project, "When printing");
        using var f = new PrintForm(project, settings);
        if (rows != null)
        {
            f.SetData(rows);
            f.RowsPrinted += (data, done) => { if (data == rows) printed?.Invoke(done); };
        }
        f.ShowDialog(owner);
        settings.Save();
    }

    void OpenDatabase()
    {
        DatabaseForm f;
        try { f = new DatabaseForm(OpenPrint, settings); }
        catch (UserError ex) { Msg.Error(this, ex.Message); return; }
        using (f) f.ShowDialog(this);
    }

    // ── Keys ──

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        bool typing = ActiveControl is TextBoxBase || ActiveControl is NumericUpDown || ActiveControl?.Parent is NumericUpDown || ActiveControl is ComboBox;
        switch (keyData)
        {
            case Keys.Control | Keys.S: SaveProjectAs(); return true;
            case Keys.Control | Keys.O: OpenProject(); return true;
            case Keys.Control | Keys.P: OpenPrint(); return true;
            case Keys.Alt | Keys.D1: SwitchSide(0); return true;
            case Keys.Alt | Keys.D2: SwitchSide(1); return true;
        }
        // fill-in mode: the shortcuts that change the design itself do nothing
        if (!typing && project.FillIn && keyData is (Keys.Control | Keys.D) or (Keys.Control | Keys.X) or (Keys.Control | Keys.V) or (Keys.Control | Keys.OemCloseBrackets) or (Keys.Control | Keys.OemOpenBrackets)
            or (Keys.Control | Keys.Shift | Keys.OemCloseBrackets) or (Keys.Control | Keys.Shift | Keys.OemOpenBrackets)) return true;
        if (!typing)
        {
            switch (keyData)
            {
                case Keys.Control | Keys.Z: Undo(); return true;
                case Keys.Control | Keys.Y:
                case Keys.Control | Keys.Shift | Keys.Z: Redo(); return true;
                case Keys.Control | Keys.D: DuplicateSelected(); return true;
                case Keys.Control | Keys.C: CopySelected(); return true;
                case Keys.Control | Keys.X: CopySelected(cut: true); return true;
                case Keys.Control | Keys.V: Paste(); return true;
                case Keys.Control | Keys.A: SelectAll(); return true;
                case Keys.Control | Keys.OemCloseBrackets: MoveLayer(+1); return true;
                case Keys.Control | Keys.OemOpenBrackets: MoveLayer(-1); return true;
                case Keys.Control | Keys.Shift | Keys.OemCloseBrackets: BringSelectedToFront(); return true;
                case Keys.Control | Keys.Shift | Keys.OemOpenBrackets: SendSelectedToBack(); return true;
                case Keys.Control | Keys.D0: SetZoom((int)Math.Round(canvas.FitZoom() * 100)); return true;
            }
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        canvas.Focus();
        RecoverPrintingRun();
        pendingTimer.Tick += (s, a) =>
        {
            Pending.FlushInBackground(Jumpers.Writer);
            foreach (var book in new[] { settings.ThisPc.LogBook, settings.ThisPc.RequestBook }) CloudFiles.KeepWorkbook(book);
        };
        pendingTimer.Start();
        Pending.FlushInBackground(Jumpers.Writer);   // changes left waiting when Card Studio last closed
    }

    /// <summary>After Card Studio closed while printing (a printer driver can take it down): the run goes into the
    /// print history as "unknown", the card number moves past it so no number is printed twice, and the person is told
    /// to check the cards that came out.</summary>
    public void RecoverPrintingRun()
    {
        if (settings.PrintingRun is not { } run) return;
        PrintHistory.Add(run);
        string next = settings.PrintingRunNext;
        if (next != "") settings.NextCardNumber = Numbering.Furthest(settings.NextCardNumber, next);
        settings.PrintingRun = null; settings.PrintingRunNext = "";
        settings.Save();
        string what = run.First != "" ? $" ({run.Numbers})" : run.DataFile != "" ? $" ({run.DataFile}, rows {run.Rows})" : "";
        Msg.Info(this, $"The last print run did not finish: Card Studio closed while printing {run.Cards}{what}. Some of them may have printed.\n\n" +
            (next != "" ? $"So that no card number is used twice, the next card number is now {settings.NextCardNumber}. " : "") +
            (run.Start == "" && run.First != "" ? "Tags from the Database that printed may not be marked Issued in the Jumper log yet: check them there. " : "") +
            "Check the cards that came out. To print missing ones again, open Print cards → History… and choose the run marked \"unknown\".");
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        // the last changes must be on disk before the window goes; if they can't be, ask rather than lose them quietly
        if (!SaveNow() && !Msg.Confirm(this, "Your latest changes could not be saved:\n\n" + storageNote.Text +
                "\n\nClose Card Studio anyway? Those changes will be lost. (Cancel, then use Save project to keep them in a file.)", "Not saved"))
        {
            e.Cancel = true;
            return;
        }
        settings.Save();
        pendingTimer.Stop();
        base.OnFormClosing(e);
    }
}

static class ControlExt
{
    public static T At<T>(this T c, int x, int y) where T : Control { c.Location = new Point(x, y); return c; }
}

/// <summary>Stacks property fields down the right-hand panel.</summary>
sealed class PropsBuilder
{
    // Laid out in 100 % pixels (X, Width, y); each control is scaled for the screen as it is placed, because the
    // window was scaled before these fields exist.
    readonly Panel host;
    int y = 4;
    const int X = 18, Width = 256;
    public PropsBuilder(Panel host) { this.host = host; }

    static Point At(int x, int y) => new(Dpi.S(x), Dpi.S(y));
    /// <summary>Places a control made in 100 % pixels.</summary>
    void Place(Control c, int x, int top) { Dpi.Scale(c); c.Location = At(x, top); host.Controls.Add(c); }
    /// <summary>Places a label (sized by its text, which is already at the screen's scale).</summary>
    void Label(Control c, int x, int top) { c.Location = At(x, top); host.Controls.Add(c); }
    static int H(Control c) => Dpi.Unscale(c.Height);

    public void Gap(int h) => y += h;
    /// <summary>Gives the host its content height, so the glass scroller knows how far it scrolls.</summary>
    public void Finish() => host.Height = Dpi.S(y + 8);
    public void Section(string title)
    {
        y += 10;
        Place(new SidePanel { Size = new Size(Width, 1), Edges = AnchorStyles.Top }, X, y);
        y += 10;
        Label(new Caption(title, Theme.Eyebrow, Caption.Kind.Muted), X, y);
        y += 18;
    }
    public void Field(string label, Control c)
    {
        if (label != null) { Label(new Caption(label, Theme.Small, Caption.Kind.Muted), X, y); y += 17; }
        if (c.Width > Width) c.Width = Width;
        Place(c, X, y);
        y += H(c) + 8;
    }
    public void Row(params (string label, Control c, int w)[] cells)
    {
        int x = X, h = 0;
        foreach (var (label, c, w) in cells)
        {
            Label(new Caption(label, Theme.Small, Caption.Kind.Muted), x, y);
            Place(c, x, y + 17);
            h = Math.Max(h, H(c));
            x += w + 8;
        }
        y += 17 + h + 8;
    }
    Caption Wrapped(string text, Caption.Kind role, int extra)
    {
        var c = new Caption(text, Theme.Small, role) { AutoSize = false, Size = new Size(Dpi.S(Width), 0) };
        c.Height = TextRenderer.MeasureText(text, c.Font, new Size(c.Width, 0), TextFormatFlags.WordBreak).Height + Dpi.S(extra);
        return c;
    }
    public void Help(string text)
    {
        var c = Wrapped(text, Caption.Kind.Muted, 2);
        Label(c, X, y - 4);
        y += H(c) + 2;
    }
    public void Note(string text)
    {
        var c = Wrapped(text, Caption.Kind.Accent, 4);
        Label(c, X, y + 6);
        y += H(c) + 10;
    }
    public void Empty(string title, string text)
    {
        y += 40;
        Label(new Caption("↖", new Font("Segoe UI Symbol", 22f * Dpi.Boost), Caption.Kind.Accent), X + Width / 2 - 14, y);
        y += 48;
        Label(new Caption(title, Theme.Bold) { AutoSize = false, Size = Dpi.S(new Size(Width, 22)), TextAlign = ContentAlignment.MiddleCenter }, X, y);
        y += 24;
        Label(new Caption(text, Theme.Small, Caption.Kind.Muted) { AutoSize = false, Size = Dpi.S(new Size(Width, 40)), TextAlign = ContentAlignment.TopCenter }, X, y);
        y += 40;
    }
    public void Tip(string title, string text)
    {
        Label(new Caption("✦  " + title, Theme.SmallBold, Caption.Kind.Accent), X, y);
        y += 18;
        Help(text);
    }
}

/// <summary>The layer list: top item first, with a lock toggle on each row.</summary>
sealed class LayerList : ListBox
{
    public event Action<Element> LockClicked, AddClicked;
    /// <summary>Whether an item is in the canvas selection (several can be).</summary>
    public Func<Element, bool> IsMarked;
    public LayerList()
    {
        DrawMode = DrawMode.OwnerDrawFixed; ItemHeight = Dpi.S(32); BorderStyle = BorderStyle.None; IntegralHeight = false;
        SetStyle(ControlStyles.OptimizedDoubleBuffer, true);
    }
    protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
    protected override void OnDrawItem(DrawItemEventArgs e)
    {
        var g = e.Graphics;
        var bounds = e.Bounds;
        using (var bg = new SolidBrush(Theme.Surface)) g.FillRectangle(bg, bounds);
        if (e.Index < 0 || e.Index >= Items.Count) return;
        var el = (Element)Items[e.Index];
        bool sel = (e.State & DrawItemState.Selected) != 0 || IsMarked?.Invoke(el) == true;   // every selected item is highlighted
        // the selected row is a filled accent pill, like TeamWork's selected side-bar item
        if (sel) Theme.PaintFill(g, new RectangleF(bounds.X + 2, bounds.Y + 2, bounds.Width - 4, bounds.Height - 4), Dpi.S(10f), alpha: Theme.Dark ? 200 : 235);
        string glyph = el.Type switch { "text" => "T", "image" => "▧", "qr" => "▦", "barcode" => "▥", "number" => "#", _ => "◩" };
        var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine;
        TextRenderer.DrawText(g, glyph, Theme.Glyph9, new Rectangle(bounds.X + Dpi.S(10), bounds.Y, Dpi.S(20), bounds.Height), sel ? Theme.OnAccent : Enabled ? Theme.Accent : Theme.Muted, flags);
        var name = el.DisplayName.Replace("\n", " ");
        TextRenderer.DrawText(g, name, Theme.UiFont, new Rectangle(bounds.X + Dpi.S(32), bounds.Y, bounds.Width - Dpi.S(64), bounds.Height), sel ? Theme.OnAccent : Enabled ? Theme.Text : Theme.Muted, flags);
        TextRenderer.DrawText(g, el.Locked ? "🔒" : "🔓", Theme.Emoji8, new Rectangle(bounds.Right - Dpi.S(30), bounds.Y, Dpi.S(24), bounds.Height), sel ? Theme.OnAccent : el.Locked ? Theme.Text : Theme.Muted, flags);
    }
    protected override void OnMouseDown(MouseEventArgs e)
    {
        int i = IndexFromPoint(e.Location);
        if (i >= 0 && e.X >= Width - Dpi.S(32) && Items[i] is Element el) { LockClicked?.Invoke(el); return; }
        if (i >= 0 && (ModifierKeys & (Keys.Control | Keys.Shift)) != 0 && Items[i] is Element add) { AddClicked?.Invoke(add); return; }   // add to or take from the selection
        base.OnMouseDown(e);
    }
    protected override void OnPaintBackground(PaintEventArgs e) { using var b = new SolidBrush(Theme.Surface); e.Graphics.FillRectangle(b, ClientRectangle); }
}

/// <summary>The brand in the top bar: the gradient mark, as TeamWork's logo tile.</summary>
sealed class BrandMark : Control
{
    static Bitmap logo;
    public BrandMark() { Size = new Size(200, 42); SetStyle(ControlStyles.SupportsTransparentBackColor | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint, true); BackColor = Color.Transparent; }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        logo ??= AppIcon.Picture(Dpi.S(42));   // the app icon, drawn at its own size
        g.DrawImageUnscaled(logo, -Dpi.S(2), 0);
        TextRenderer.DrawText(g, "card", Theme.Brand, new Point(Dpi.S(46), Dpi.S(3)), Theme.Text, TextFormatFlags.NoPadding);
        int w = TextRenderer.MeasureText(g, "card", Theme.Brand, Size.Empty, TextFormatFlags.NoPadding).Width;
        TextRenderer.DrawText(g, "studio", Theme.BrandLight, new Point(Dpi.S(46) + w, Dpi.S(3)), Theme.Accent, TextFormatFlags.NoPadding);
        TextRenderer.DrawText(g, "DESIGN · PERSONALIZE · PRINT", Theme.Eyebrow, new Point(Dpi.S(47), Dpi.S(27)), Theme.Muted, TextFormatFlags.NoPadding);
    }
}

/// <summary>The print shortcut at the bottom of the properties panel: a glass tile with the gradient icon.</summary>
sealed class PrintShortcut : Control
{
    bool hover, down;
    public PrintShortcut()
    {
        SetStyle(ControlStyles.SupportsTransparentBackColor | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw, true);
        BackColor = Color.Transparent; Cursor = Cursors.Hand;
    }
    protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hover = false; down = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { down = true; Invalidate(); } base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { down = false; Invalidate(); base.OnMouseUp(e); }
    protected override void OnClick(EventArgs e) { if (down) { down = false; Invalidate(); Update(); } base.OnClick(e); }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        var r = new RectangleF(Dpi.S(14), Dpi.S(6), Width - Dpi.S(30), Height - Dpi.S(14));
        if (down) r = Theme.PressInset(r);
        Theme.PaintGlass(g, r, 14, strong: true, shadow: !down, tint: hover ? (Theme.Dark ? Color.FromArgb(170, 54, 58, 70) : Color.FromArgb(240, 255, 255, 255)) : null);
        float iconSize = Dpi.S(34f);
        var icon = new RectangleF(r.X + Dpi.S(10), r.Y + (r.Height - iconSize) / 2, iconSize, iconSize);
        Theme.PaintFill(g, icon, 10);
        TextRenderer.DrawText(g, "▣", Theme.Glyph12, Rectangle.Round(icon), Theme.OnAccent, TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter);
        TextRenderer.DrawText(g, "Print cards", Theme.Bold, new Point((int)r.X + Dpi.S(54), (int)r.Y + Dpi.S(10)), Theme.Text, TextFormatFlags.NoPadding);
        TextRenderer.DrawText(g, "One card, or a numbered run", Theme.Small, new Point((int)r.X + Dpi.S(54), (int)r.Y + Dpi.S(29)), Theme.Muted, TextFormatFlags.NoPadding);
        TextRenderer.DrawText(g, "→", Theme.Bold, new Rectangle((int)r.Right - Dpi.S(30), (int)r.Y, Dpi.S(20), (int)r.Height), Theme.Accent, TextFormatFlags.VerticalCenter);
    }
}

/// <summary>Message boxes with the app's title.</summary>
static class Msg
{
    /// <summary>Tests: messages are recorded instead of shown, and questions answer yes (nothing waits for a click).</summary>
    public static bool Silent;
    public static readonly List<string> Shown = new();
    static DialogResult Show(IWin32Window owner, string text, string title, MessageBoxButtons buttons, MessageBoxIcon icon, DialogResult silentAnswer)
    {
        if (Silent) { lock (Shown) Shown.Add(text); return silentAnswer; }
        return MessageBox.Show(owner, text, title, buttons, icon);
    }
    public static void Info(IWin32Window owner, string text) => Show(owner, text, "Card Studio", MessageBoxButtons.OK, MessageBoxIcon.Information, DialogResult.OK);
    public static void Error(IWin32Window owner, string text) => Show(owner, text, "Card Studio", MessageBoxButtons.OK, MessageBoxIcon.Warning, DialogResult.OK);
    /// <summary>An error nobody expected: shown, and written to the error log. <paramref name="where"/> is what the app
    /// was doing; <paramref name="lead"/> says it to the person.</summary>
    public static void Unexpected(IWin32Window owner, Exception ex, string where, string lead = "Something went wrong:\n\n")
    {
        bool written = ErrorLog.Write(ex, where);
        var place = Application.OpenForms.OfType<MainForm>().Any() ? "Help → About Card Studio → Error log" : ErrorLog.FilePath;
        Error(owner, lead + ex.Message + (written ? $"\n\nThe details are in the error log ({place}). Send that file with your question." : ""));
    }
    public static bool Confirm(IWin32Window owner, string text, string title = "Card Studio") =>
        Show(owner, text, title, MessageBoxButtons.OKCancel, MessageBoxIcon.Question, DialogResult.OK) == DialogResult.OK;
    public static DialogResult YesNo(IWin32Window owner, string text) => Show(owner, text, "Card Studio", MessageBoxButtons.YesNo, MessageBoxIcon.Question, DialogResult.Yes);
    public static DialogResult YesNoCancel(IWin32Window owner, string text, string title = "Card Studio") => Show(owner, text, title, MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question, DialogResult.Yes);
}
