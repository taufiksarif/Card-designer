using CardStudio.Model;
using CardStudio.Render;

namespace CardStudio.UI;

/// <summary>
/// Templates as a gallery: built-in templates and templates saved in a folder (the data folder's Templates folder
/// unless another one is chosen), each shown as a small picture of its card's front, drawn in the background.
/// Loading one replaces the current design.
/// </summary>
public class TemplateForm : GlassForm
{
    readonly Project project;
    readonly Settings settings;
    readonly TextBox name;
    readonly Caption folderName, status;
    readonly Panel gallery;
    public Project Chosen;
    readonly ToolTip tips = new();
    // card pictures already drawn, kept while the app runs: by template (and, for files, when they last changed)
    static readonly Dictionary<string, Bitmap> Thumbs = new();
    Task drawing = Task.CompletedTask;
    bool closed;
    const int TileW = 172, TileH = 190, ThumbW = 152, ThumbH = 96;

    string Folder => string.IsNullOrEmpty(settings.TemplateFolder) ? Storage.DefaultTemplateDir : settings.TemplateFolder;

    public TemplateForm(Project project, Settings settings)
    {
        this.project = project; this.settings = settings;
        Text = "Templates";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false; ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(760, Math.Min(640, Screen.PrimaryScreen.WorkingArea.Height - 60));

        Controls.Add(new Caption("REUSE YOUR DESIGN", Theme.Eyebrow, Caption.Kind.Muted).At(24, 18));
        Controls.Add(new Caption("Templates", Theme.Title).At(22, 32));

        int y = 76;
        Controls.Add(new Caption("SAVE THIS DESIGN AS A TEMPLATE", Theme.Eyebrow, Caption.Kind.Muted).At(24, y));
        name = new TextBox { Location = new Point(24, y + 18), Width = 370, MaxLength = 80, Text = project.Name, BorderStyle = BorderStyle.FixedSingle, Font = new Font("Segoe UI", 10f * Dpi.Boost) };
        Controls.Add(name);
        var save = new FlatButton("Save template") { Primary = true, Location = new Point(404, y + 16), Size = new Size(140, 30) };
        save.Click += (s, e) => SaveTemplate();
        Controls.Add(save);
        var choose = new FlatButton("Choose folder…") { Quiet = false, Location = new Point(552, y + 16), Size = new Size(130, 30) };
        choose.Click += (s, e) => ChooseFolder();
        Controls.Add(choose);
        var refresh = new FlatButton("↻") { Quiet = false, Location = new Point(690, y + 16), Size = new Size(46, 30) };
        tips.SetToolTip(refresh, "Look in the folder again");
        refresh.Click += (s, e) => RefreshGallery();
        Controls.Add(refresh);
        Controls.Add(new Caption("▰", new Font("Segoe UI Symbol", 11f * Dpi.Boost), Caption.Kind.Accent).At(24, y + 52));
        folderName = new Caption("", Theme.Small, Caption.Kind.Muted) { AutoSize = false, AutoEllipsis = true, Location = new Point(46, y + 55), Size = new Size(690, 18) };
        Controls.Add(folderName);
        y += 82;

        gallery = new Panel { Location = new Point(16, y), Size = new Size(730, ClientSize.Height - y - 40), AutoScroll = true, Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right };
        Controls.Add(gallery);
        status = new Caption("", Theme.Small, Caption.Kind.Muted) { AutoSize = false, Location = new Point(24, ClientSize.Height - 30), Size = new Size(712, 20), Anchor = AnchorStyles.Bottom | AnchorStyles.Left };
        Controls.Add(status);
        Dpi.ScaleForm(this);
        Theme.Apply(this);
        RefreshGallery();
        FormClosed += (s, e) => { closed = true; tips.Dispose(); };
    }

    /// <summary>Lists the built-in and saved templates as tiles in rows; their pictures follow as they are drawn.</summary>
    void RefreshGallery()
    {
        folderName.Text = Folder;
        tips.SetToolTip(folderName, Folder);
        gallery.SuspendLayout();
        foreach (Control c in gallery.Controls.Cast<Control>().ToList()) c.Dispose();
        gallery.Controls.Clear();
        int y = 0;
        y = Heading("BUILT-IN TEMPLATES", y);
        y = Tiles(Templates.All.Select(t => (t.Name, "Built-in", t.Description, "builtin:" + t.Name, t.Create)).ToList(), y);
        y = Heading("SAVED TEMPLATES", y + Dpi.S(6));
        List<(string Name, string Path)> files;
        try { files = Templates.InFolder(Folder); }
        catch { files = new(); status.Text = "This folder can't be read. Choose another one."; }
        if (files.Count == 0)
            gallery.Controls.Add(new Caption("No saved templates yet. Save your first one above.", Theme.Small, Caption.Kind.Muted) { Location = new Point(Dpi.S(8), y) });
        else
            Tiles(files.Select(f =>
            {
                var changed = File.GetLastWriteTime(f.Path);
                var path = f.Path;
                return (f.Name, changed.ToString("d"), path, $"file:{path}|{changed.Ticks}", (Func<Project>)(() => ProjectFile.Parse(File.ReadAllText(path), out _)));
            }).ToList(), y);
        gallery.ResumeLayout();
        Theme.Apply(gallery);
    }

    int Heading(string text, int y)
    {
        gallery.Controls.Add(new Caption(text, Theme.Eyebrow, Caption.Kind.Muted) { Location = new Point(Dpi.S(8), y + Dpi.S(4)) });
        return y + Dpi.S(24);
    }

    /// <summary>Lays tiles out in rows that fit the gallery's width; returns the y under them.</summary>
    int Tiles(List<(string title, string detail, string tip, string key, Func<Project> create)> list, int y)
    {
        int perRow = Math.Max(1, (gallery.ClientSize.Width - Dpi.S(20)) / Dpi.S(TileW + 10));
        for (int i = 0; i < list.Count; i++)
        {
            var (title, detail, tip, key, create) = list[i];
            var tile = Tile(title, detail, tip, key, create);
            tile.Location = new Point(Dpi.S(4) + (i % perRow) * Dpi.S(TileW + 10), y + (i / perRow) * Dpi.S(TileH + 10));
        }
        int rows = (list.Count + perRow - 1) / perRow;
        return y + rows * Dpi.S(TileH + 10);
    }

    Control Tile(string title, string detail, string tip, string key, Func<Project> create)
    {
        var tile = new SurfaceCard { Size = new Size(TileW, TileH), Shadow = false, Radius = 12, Padding = new Padding(0), Cursor = Cursors.Hand };
        var pic = new PictureBox { Location = new Point(10, 10), Size = new Size(ThumbW, ThumbH), SizeMode = PictureBoxSizeMode.Zoom, BackColor = Theme.Line };
        var t = new Caption(title, Theme.Bold) { AutoSize = false, AutoEllipsis = true, Location = new Point(10, 114), Size = new Size(ThumbW, 20) };
        var d = new Caption(detail, Theme.Small, Caption.Kind.Muted) { AutoSize = false, AutoEllipsis = true, Location = new Point(10, 134), Size = new Size(ThumbW, 16) };
        var load = new FlatButton("Load") { Quiet = false, Location = new Point(10, 152), Size = new Size(72, 28) };
        load.Click += (s, e) => LoadTemplate(title, create);
        pic.Click += (s, e) => LoadTemplate(title, create);
        pic.Cursor = Cursors.Hand;
        tips.SetToolTip(pic, tip);
        tips.SetToolTip(t, tip);
        tile.Controls.AddRange(new Control[] { pic, t, d, load });
        Dpi.Scale(tile);   // made after the window was scaled
        gallery.Controls.Add(tile);
        if (Thumbs.TryGetValue(key, out var known)) { pic.Image = known; return tile; }
        // drawn one after another in the background, then shown
        int width = pic.Width;
        drawing = drawing.ContinueWith(_ =>
        {
            Bitmap thumb = null;
            try { thumb = Thumbnail(create(), width); } catch { }
            if (closed) return;
            try
            {
                BeginInvoke(() =>
                {
                    if (thumb == null) return;
                    lock (Thumbs) Thumbs[key] = thumb;
                    if (!pic.IsDisposed) pic.Image = thumb;
                });
            }
            catch { }
        }, TaskScheduler.Default);
        return tile;
    }

    /// <summary>A small picture of a design's front, as it prints.</summary>
    public static Bitmap Thumbnail(Project p, int width)
    {
        int height = Math.Max(1, (int)Math.Round(width * p.Height / p.Width));
        var bmp = new Bitmap(width, height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(bmp);
        CardRenderer.Draw(g, p, 0, width, height, Numbering.Preview, CardRenderer.Purpose.Print);
        return bmp;
    }

    void LoadTemplate(string templateName, Func<Project> create)
    {
        if (!Msg.Confirm(this, $"Load “{templateName}”?\n\nThis replaces the current card design. (Undo can bring it back.)", "Load template")) return;
        try { Chosen = create(); }
        catch { status.Text = "Could not open this template. It may be damaged."; status.ForeColor = Theme.Danger; return; }
        DialogResult = DialogResult.OK;
        Close();
    }

    void ChooseFolder()
    {
        using var dlg = new FolderBrowserDialog { Description = "Folder for saved templates", UseDescriptionForTitle = true, SelectedPath = Folder };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        settings.TemplateFolder = dlg.SelectedPath;
        settings.Save();
        RefreshGallery();
        status.Text = "Folder ready. Templates saved here can be loaded on any computer that opens this folder.";
    }

    void SaveTemplate()
    {
        var n = name.Text.Trim();
        if (n == "") { status.Text = "Enter a template name first."; status.ForeColor = Theme.Danger; name.Focus(); return; }
        try
        {
            Directory.CreateDirectory(Folder);
            var path = Path.Combine(Folder, Templates.SafeFileName(n) + Templates.Extension);
            if (File.Exists(path) && !Msg.Confirm(this, $"A template called “{n}” already exists. Replace it?")) return;
            Storage.WriteAtomic(path, ProjectFile.TemplateJson(project, n));
            status.Text = $"“{n}” saved.";
            status.ForeColor = Theme.Accent;
            RefreshGallery();
        }
        catch (Exception ex) { ErrorLog.Write(ex, "Save template"); status.Text = "Could not save the template: " + ex.Message; status.ForeColor = Theme.Danger; }
    }

    /// <summary>Waits for the pictures being drawn (tests).</summary>
    public void WaitForPictures() { try { drawing.Wait(10000); } catch { } }

    public override string HelpTopic => "templates";

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape) { Close(); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }
}

public class AboutForm : GlassForm
{
    public static void ShowAbout(IWin32Window owner) { using var f = new AboutForm(); f.ShowDialog(owner); }

    public AboutForm()
    {
        Text = "About Card Studio";
        Font = Theme.UiFont;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false; ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(460, 250);
        Controls.Add(new BrandMark().At(24, 20));
        var version = typeof(AboutForm).Assembly.GetName().Version;
        Controls.Add(new Caption($"Version {version?.ToString(3)}", Theme.Small, Caption.Kind.Muted).At(26, 70));
        Controls.Add(new Caption("Welcome to Card Studio, the idea came from Taufik, code executed by AI agents.", Theme.UiFont) { AutoSize = false, Location = new Point(24, 96), Size = new Size(412, 40) });
        Controls.Add(new Caption("This app is open source. You can help improve it on its GitHub page:", Theme.UiFont) { AutoSize = false, Location = new Point(24, 136), Size = new Size(412, 20) });
        var link = new LinkLabel { Text = "github.com/taufiksarif/Card-designer", Location = new Point(24, 158), AutoSize = true, LinkColor = Theme.Accent, ActiveLinkColor = Theme.Accent };
        link.LinkClicked += (s, e) => { try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("https://github.com/taufiksarif/Card-designer") { UseShellExecute = true }); } catch { } };
        Controls.Add(link);
        Controls.Add(new Caption($"Your designs and settings are kept in {Storage.DataDir}", Theme.Small, Caption.Kind.Muted) { AutoSize = false, AutoEllipsis = true, Location = new Point(24, 186), Size = new Size(412, 18) });
        var ok = new FlatButton("Close") { Primary = true, Location = new Point(356, 208), Size = new Size(80, 30) };
        ok.Click += (s, e) => Close();
        Controls.Add(ok);
        var errors = new FlatButton("Error log") { Quiet = false, Location = new Point(24, 208), Size = new Size(92, 30) };
        errors.Click += (s, e) => OpenErrorLog();
        Controls.Add(errors);
        Dpi.ScaleForm(this);
        Theme.Apply(this);
        link.BackColor = Color.Transparent;
        link.LinkColor = Theme.Accent;
    }

    /// <summary>Opens the error log in the text editor.</summary>
    public void OpenErrorLog()
    {
        if (!File.Exists(ErrorLog.FilePath)) { Msg.Info(this, "No errors have been recorded on this computer."); return; }
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(ErrorLog.FilePath) { UseShellExecute = true }); }
        catch (Exception ex) { Msg.Error(this, $"{ErrorLog.FilePath} could not be opened: {ex.Message}"); }
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData is Keys.Escape or Keys.Enter) { Close(); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }
}
