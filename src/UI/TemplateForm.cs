using CardStudio.Model;

namespace CardStudio.UI;

/// <summary>Built-in templates, and templates saved as files in a folder (the data folder's Templates folder
/// unless another one is chosen). Loading one replaces the current design.</summary>
public class TemplateForm : GlassForm
{
    readonly Project project;
    readonly Settings settings;
    readonly TextBox name;
    readonly Caption folderName, status;
    readonly Panel savedList;
    public Project Chosen;
    readonly ToolTip tips = new();

    string Folder => string.IsNullOrEmpty(settings.TemplateFolder) ? Storage.DefaultTemplateDir : settings.TemplateFolder;

    public TemplateForm(Project project, Settings settings)
    {
        this.project = project; this.settings = settings;
        Text = "Templates";
        Font = Theme.UiFont;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false; ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(560, Math.Min(600, Screen.PrimaryScreen.WorkingArea.Height - 60));

        Controls.Add(new Caption("REUSE YOUR DESIGN", Theme.Eyebrow, Caption.Kind.Muted).At(24, 18));
        Controls.Add(new Caption("Templates", Theme.Title).At(22, 32));

        int y = 76;
        Controls.Add(new Caption("BUILT-IN TEMPLATES", Theme.Eyebrow, Caption.Kind.Muted).At(24, y)); y += 18;
        foreach (var t in Templates.All)
        {
            Controls.Add(Row(y, "★", t.Name, t.Description, "Load", () => LoadTemplate(t.Name, t.Create)));
            y += 42;
        }
        y += 10;
        Controls.Add(new SidePanel { Location = new Point(24, y), Size = new Size(512, 1), Edges = AnchorStyles.Top }); y += 14;

        Controls.Add(new Caption("SAVE THIS DESIGN AS A TEMPLATE", Theme.Eyebrow, Caption.Kind.Muted).At(24, y)); y += 18;
        name = new TextBox { Location = new Point(24, y), Width = 360, MaxLength = 80, Text = project.Name, BorderStyle = BorderStyle.FixedSingle, Font = new Font("Segoe UI", 10f * Dpi.Boost) };
        Controls.Add(name);
        var save = new FlatButton("Save template") { Primary = true, Location = new Point(396, y - 2), Size = new Size(140, 30) };
        save.Click += (s, e) => SaveTemplate();
        Controls.Add(save);
        y += 36;
        Controls.Add(new Caption("▰", new Font("Segoe UI Symbol", 12f * Dpi.Boost), Caption.Kind.Accent).At(24, y + 2));
        folderName = new Caption("", Theme.Small, Caption.Kind.Muted) { AutoSize = false, AutoEllipsis = true, Location = new Point(48, y + 6), Size = new Size(330, 18) };
        Controls.Add(folderName);
        var choose = new FlatButton("Choose folder…") { Quiet = false, Location = new Point(396, y), Size = new Size(140, 30) };
        choose.Click += (s, e) => ChooseFolder();
        Controls.Add(choose);
        y += 44;

        Controls.Add(new Caption("SAVED TEMPLATES", Theme.Eyebrow, Caption.Kind.Muted).At(24, y));
        var refresh = new FlatButton("Refresh") { Location = new Point(466, y - 7), Size = new Size(70, 26) };
        refresh.Click += (s, e) => RefreshList();
        Controls.Add(refresh);
        y += 22;
        savedList = new Panel { Location = new Point(18, y), Size = new Size(524, ClientSize.Height - y - 48), AutoScroll = true, Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left };
        Controls.Add(savedList);
        status = new Caption("", Theme.Small, Caption.Kind.Muted) { AutoSize = false, Location = new Point(24, ClientSize.Height - 34), Size = new Size(512, 20), Anchor = AnchorStyles.Bottom | AnchorStyles.Left };
        Controls.Add(status);
        Dpi.ScaleForm(this);
        Theme.Apply(this);
        RefreshList();
        FormClosed += (s, e) => tips.Dispose();
    }

    Control Row(int y, string icon, string title, string tip, string action, Action click, int x = 24, int width = 512)
    {
        var row = new SurfaceCard { Location = new Point(x, y), Size = new Size(width, 44), Shadow = false, Radius = 12, Padding = new Padding(0) };
        row.Controls.Add(new Caption(icon, new Font("Segoe UI Symbol", 10f * Dpi.Boost), Caption.Kind.Accent).At(10, 8));
        var t = new Caption(title, Theme.Bold) { AutoSize = false, AutoEllipsis = true, Location = new Point(34, 9), Size = new Size(width - 130, 20) };
        row.Controls.Add(t);
        if (tip != null) tips.SetToolTip(t, tip);
        var b = new FlatButton(action) { Quiet = false, Location = new Point(width - 82, 3), Size = new Size(76, 30) };
        b.Click += (s, e) => click();
        row.Controls.Add(b);
        return row;
    }

    void RefreshList()
    {
        folderName.Text = Folder;
        tips.SetToolTip(folderName, Folder);
        foreach (Control c in savedList.Controls.Cast<Control>().ToList()) c.Dispose();
        savedList.Controls.Clear();
        List<(string Name, string Path)> files;
        try { files = Templates.InFolder(Folder); }
        catch { status.Text = "This folder can't be read. Choose another one."; return; }
        int y = 0;
        foreach (var (n, path) in files)
        {
            var row = Row(y, "▧", n, path, "Load", () => LoadTemplate(n, () => ProjectFile.Parse(File.ReadAllText(path), out _)), x: 6, width: 494);
            Dpi.Scale(row);   // made after the window was scaled
            savedList.Controls.Add(row);
            y += 40;
        }
        if (files.Count == 0) savedList.Controls.Add(new Caption("No saved templates yet. Save your first one above.", Theme.Small, Caption.Kind.Muted).At(Dpi.S(6), Dpi.S(6)));
        Theme.Apply(savedList);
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
        RefreshList();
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
            RefreshList();
        }
        catch (Exception ex) { status.Text = "Could not save the template: " + ex.Message; status.ForeColor = Theme.Danger; }
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape) { Close(); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }
}

public class AboutForm : GlassForm
{
    public static void ShowAbout(IWin32Window owner) { using var f = new AboutForm(); f.ShowDialog(owner); }

    AboutForm()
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
        Dpi.ScaleForm(this);
        Theme.Apply(this);
        link.BackColor = Color.Transparent;
        link.LinkColor = Theme.Accent;
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData is Keys.Escape or Keys.Enter) { Close(); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }
}
