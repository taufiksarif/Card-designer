using CardStudio.Model;
using CardStudio.Render;

namespace CardStudio.UI;

/// <summary>
/// The asset library: logos and pictures to insert in any design, fonts added to Card Studio, and brand colours
/// (the custom colours of every colour picker). Everything is kept in "Card Studio Data\Library".
/// </summary>
public class LibraryForm : GlassForm
{
    readonly Settings settings;
    readonly Panel content;
    readonly Caption status;
    readonly ToolTip tips = new();
    readonly List<Image> thumbs = new();
    /// <summary>The library picture to insert (a file path), when one was chosen.</summary>
    public string ChosenPicture;
    const int Tile = 132;

    public LibraryForm(Settings settings)
    {
        this.settings = settings;
        Text = "Library";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false; ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(760, Math.Min(620, Screen.PrimaryScreen.WorkingArea.Height - 60));
        Controls.Add(new Caption("FOR EVERY DESIGN", Theme.Eyebrow, Caption.Kind.Muted).At(24, 18));
        Controls.Add(new Caption("Library", Theme.Title).At(22, 32));
        Controls.Add(new Caption("Logos, pictures, fonts and brand colours you use again and again.", Theme.Small, Caption.Kind.Muted).At(24, 68));
        content = new Panel { Location = new Point(16, 92), Size = new Size(730, ClientSize.Height - 92 - 40), AutoScroll = true, Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right };
        Controls.Add(content);
        status = new Caption("", Theme.Small, Caption.Kind.Muted) { AutoSize = false, Location = new Point(24, ClientSize.Height - 30), Size = new Size(712, 20), Anchor = AnchorStyles.Bottom | AnchorStyles.Left };
        Controls.Add(status);
        Dpi.ScaleForm(this);
        Theme.Apply(this);
        Build();
        FormClosed += (s, e) => { tips.Dispose(); foreach (var t in thumbs) t.Dispose(); };
    }

    public override string HelpTopic => "library";

    // Everything below is made after the window was scaled: sizes go through Dpi.S.
    int S(int v) => Dpi.S(v);

    void Build()
    {
        content.SuspendLayout();
        foreach (Control c in content.Controls.Cast<Control>().ToList()) c.Dispose();
        content.Controls.Clear();
        foreach (var t in thumbs) t.Dispose();
        thumbs.Clear();
        int y = 0;

        // ── pictures ──
        y = Heading("PICTURES AND LOGOS", y, "Add picture…", AddPicture);
        var pictures = Library.Pictures();
        int perRow = Math.Max(1, (content.ClientSize.Width - S(20)) / S(Tile + 10));
        for (int i = 0; i < pictures.Count; i++)
        {
            var path = pictures[i];
            var tile = new SurfaceCard { Size = new Size(S(Tile), S(150)), Shadow = false, Radius = 12, Padding = new Padding(0), Location = new Point(S(4) + i % perRow * S(Tile + 10), y + i / perRow * S(160)) };
            var pic = new PictureBox { Location = new Point(S(8), S(8)), Size = new Size(S(Tile - 16), S(76)), SizeMode = PictureBoxSizeMode.Zoom, Cursor = Cursors.Hand };
            try { using var full = Image.FromFile(path); var t = new Bitmap(full, Fit(full.Size, pic.Size)); thumbs.Add(t); pic.Image = t; } catch { }
            var name = new Caption(Path.GetFileNameWithoutExtension(path), Theme.Small) { AutoSize = false, AutoEllipsis = true, Location = new Point(S(8), S(88)), Size = new Size(S(Tile - 16), S(18)) };
            var insert = new FlatButton("Insert") { Primary = true, Location = new Point(S(8), S(110)), Size = new Size(S(64), S(28)) };
            var remove = new FlatButton("✕") { Quiet = false, Location = new Point(S(Tile - 44), S(110)), Size = new Size(S(34), S(28)) };
            tips.SetToolTip(remove, "Remove from the library");
            insert.Click += (s, e) => { ChosenPicture = path; DialogResult = DialogResult.OK; Close(); };
            pic.Click += (s, e) => { ChosenPicture = path; DialogResult = DialogResult.OK; Close(); };
            remove.Click += (s, e) => { if (Msg.Confirm(this, $"Remove “{name.Text}” from the library? Designs that use it keep their copy.")) { try { File.Delete(path); } catch { } Build(); } };
            tile.Controls.AddRange(new Control[] { pic, name, insert, remove });
            content.Controls.Add(tile);
        }
        y += pictures.Count == 0 ? Note("No pictures yet. Add a logo here, or right-click a picture on the card → Add to library.", y) : (pictures.Count + perRow - 1) / perRow * S(160);

        // ── fonts ──
        y = Heading("FONTS", y + S(8), "Add font…", AddFont);
        var families = Library.FontFamilies.ToList();
        foreach (var family in families)
        {
            var row = new SurfaceCard { Location = new Point(S(4), y), Size = new Size(S(700), S(46)), Shadow = false, Radius = 12, Padding = new Padding(0) };
            Font sample;
            try { sample = Fonts.ForEditing(family + ", sans-serif", 400, false, S(20)); } catch { sample = Theme.UiFont; }
            row.Controls.Add(new Caption(family + " — Aa Bb 123", sample) { Location = new Point(S(12), S(10)) });
            var remove = new FlatButton("Remove") { Quiet = false, Location = new Point(S(610), S(8)), Size = new Size(S(80), S(28)) };
            remove.Click += (s, e) => { if (Msg.Confirm(this, $"Remove the font “{family}” from the library? Designs that use it keep their copy.")) { Library.RemoveFont(family); Build(); } };
            row.Controls.Add(remove);
            content.Controls.Add(row);
            y += S(52);
        }
        if (families.Count == 0) y += Note("No fonts yet. Add a .ttf or .otf file, for example your company's font. It appears in every font list, and a design that uses it keeps a copy, so it prints on any computer.", y);

        // ── brand colours ──
        y = Heading("BRAND COLOURS", y + S(8), "Add colour", AddColour);
        int x = S(4);
        foreach (var hex in settings.BrandColors.ToList())
        {
            var well = new ColorWell { Location = new Point(x, y), Size = new Size(S(56), S(34)), Value = Colors.Parse(hex, Color.White) };
            tips.SetToolTip(well, hex + " · click to change, right-click to remove");
            int index = settings.BrandColors.IndexOf(hex);
            well.ColorPicked += c => { settings.BrandColors[index] = Colors.Hex(c); SaveBrand(); };
            well.MouseUp += (s, e) => { if (e.Button == MouseButtons.Right) { settings.BrandColors.RemoveAt(index); SaveBrand(); Build(); } };
            content.Controls.Add(well);
            x += S(62);
        }
        if (settings.BrandColors.Count == 0) Note("No brand colours yet. They appear as the custom colours of every colour picker.", y);
        content.ResumeLayout();
        Theme.Apply(content);
    }

    static Size Fit(Size image, Size box)
    {
        double k = Math.Min((double)box.Width / image.Width, (double)box.Height / image.Height);
        return new Size(Math.Max(1, (int)(image.Width * k)), Math.Max(1, (int)(image.Height * k)));
    }

    int Heading(string text, int y, string action, Action click)
    {
        content.Controls.Add(new Caption(text, Theme.Eyebrow, Caption.Kind.Muted) { Location = new Point(S(8), y + S(10)) });
        var b = new FlatButton(action) { Quiet = false, Size = new Size(S(116), S(28)), Location = new Point(S(588), y + S(2)) };
        b.Click += (s, e) => click();
        content.Controls.Add(b);
        return y + S(38);
    }

    int Note(string text, int y)
    {
        var c = new Caption(text, Theme.Small, Caption.Kind.Muted) { AutoSize = false, Location = new Point(S(8), y), Size = new Size(S(690), S(34)) };
        content.Controls.Add(c);
        return S(40);
    }

    void AddPicture()
    {
        using var dlg = new OpenFileDialog { Filter = "Pictures|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff", Title = "Add a picture to the library", Multiselect = true };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        int added = 0;
        foreach (var file in dlg.FileNames)
            try { Library.AddPicture(Images.ImportFile(file), Path.GetFileName(file)); added++; }
            catch { status.Text = $"{Path.GetFileName(file)} is not a picture Card Studio can read."; }
        if (added > 0) status.Text = $"{added} picture{(added == 1 ? "" : "s")} added.";
        Build();
    }

    void AddFont()
    {
        using var dlg = new OpenFileDialog { Filter = "Fonts|*.ttf;*.otf", Title = "Add a font", Multiselect = true };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        foreach (var file in dlg.FileNames)
            try { status.Text = $"“{Library.AddFont(file)}” added. It is in every font list now."; }
            catch (Exception ex) { ErrorLog.Write(ex, "Add font"); status.Text = $"{Path.GetFileName(file)}: {ex.Message}"; }
        Build();
    }

    void AddColour()
    {
        using var dlg = new ColorDialog { FullOpen = true, AnyColor = true };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        if (settings.BrandColors.Count >= 16) { status.Text = "Up to 16 brand colours."; return; }
        settings.BrandColors.Add(Colors.Hex(dlg.Color));
        SaveBrand();
        Build();
    }

    void SaveBrand()
    {
        ColorWell.Brand = settings.BrandColors.ToList();
        settings.Save();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape) { Close(); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }
}
