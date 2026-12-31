using CardStudio.Model;
using CardStudio.Render;

namespace CardStudio.UI;

/// <summary>
/// Earlier versions of the design (<see cref="Versions"/>): newest first, with pictures of the chosen one's front and
/// back. Restore puts it back as the design (the design it replaces is kept as a version first, and Undo works too);
/// the current design can be kept now under a name.
/// </summary>
public class VersionsForm : GlassForm
{
    readonly Project current;
    readonly ListView list;
    readonly PictureBox front, back;
    readonly Caption frontLabel, backLabel, status;
    readonly TextBox name;
    readonly FlatButton restore, delete;
    public Project Chosen;
    public Versions.Entry ChosenEntry;
    const int PreviewW = 300, PreviewH = 172;

    public VersionsForm(Project current)
    {
        this.current = current;
        Text = "Design versions";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false; ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(840, Math.Min(624, Screen.PrimaryScreen.WorkingArea.Height - 60));

        Controls.Add(new Caption("EARLIER SAVES", Theme.Eyebrow, Caption.Kind.Muted).At(24, 18));
        Controls.Add(new Caption("Design versions", Theme.Title).At(22, 32));
        Controls.Add(new Caption("Kept before a design is replaced, when it is saved to a file or printed, and every 10 minutes while you work. Restore puts one back; Undo brings back the design you had.",
            Theme.Small, Caption.Kind.Muted) { AutoSize = false, Location = new Point(24, 68), Size = new Size(792, 34) });

        Controls.Add(new Caption("KEEP THIS DESIGN NOW", Theme.Eyebrow, Caption.Kind.Muted).At(24, 106));
        name = new TextBox { Location = new Point(24, 124), Width = 300, MaxLength = 80, BorderStyle = BorderStyle.FixedSingle, Font = new Font("Segoe UI", 10f * Dpi.Boost), PlaceholderText = "A name, e.g. Approved by HR" };
        Controls.Add(name);
        var keep = new FlatButton("Keep version") { Primary = true, Location = new Point(334, 122), Size = new Size(130, 30) };
        keep.Click += (s, e) => KeepNow();
        Controls.Add(keep);
        status = new Caption("", Theme.Small, Caption.Kind.Muted) { AutoSize = false, AutoEllipsis = true, Location = new Point(476, 129), Size = new Size(340, 18) };
        Controls.Add(status);

        int top = 166;
        var card = new SurfaceCard { Location = new Point(18, top), Size = new Size(486, ClientSize.Height - top - 60), Shadow = false, Radius = 12, Padding = new Padding(8, 8, 10, 14) };
        list = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, MultiSelect = false, HideSelection = false, BorderStyle = BorderStyle.None, HeaderStyle = ColumnHeaderStyle.Nonclickable };
        foreach (var (title, width) in new[] { ("When", 130), ("Design", 140), ("Kept", 180) }) list.Columns.Add(title, width);
        card.Controls.Add(list);
        Controls.Add(card);

        frontLabel = new Caption("FRONT", Theme.Eyebrow, Caption.Kind.Muted).At(518, top + 2);
        front = new PictureBox { Location = new Point(518, top + 20), Size = new Size(PreviewW, PreviewH), SizeMode = PictureBoxSizeMode.CenterImage, BackColor = Color.Transparent };
        backLabel = new Caption("BACK", Theme.Eyebrow, Caption.Kind.Muted).At(518, top + PreviewH + 30);
        back = new PictureBox { Location = new Point(518, top + PreviewH + 48), Size = new Size(PreviewW, PreviewH), SizeMode = PictureBoxSizeMode.CenterImage, BackColor = Color.Transparent };
        Controls.AddRange(new Control[] { frontLabel, front, backLabel, back });

        restore = new FlatButton("Restore →") { Primary = true, Size = new Size(130, 32), Location = new Point(ClientSize.Width - 154, ClientSize.Height - 46), Enabled = false };
        var close = new FlatButton("Close") { Quiet = false, Size = new Size(80, 32), Location = new Point(ClientSize.Width - 242, ClientSize.Height - 46) };
        delete = new FlatButton("Delete") { Quiet = false, Danger = true, Size = new Size(90, 32), Location = new Point(18, ClientSize.Height - 46), Enabled = false };
        restore.Click += (s, e) => Restore();
        close.Click += (s, e) => Close();
        delete.Click += (s, e) => DeleteChosen();
        list.SelectedIndexChanged += (s, e) => ShowChosen();
        list.DoubleClick += (s, e) => Restore();
        Controls.AddRange(new Control[] { restore, close, delete });
        Dpi.ScaleForm(this);
        Theme.Apply(this);
        Fill();
        FormClosed += (s, e) => { front.Image?.Dispose(); back.Image?.Dispose(); };
    }

    /// <summary>The versions shown (tests).</summary>
    public int Count => list.Items.Count;

    void Fill(string select = null)
    {
        list.BeginUpdate();
        list.Items.Clear();
        foreach (var v in Versions.List())
        {
            var item = new ListViewItem(new[] { v.Time.ToString("g"), v.Design, v.Why }) { Tag = v };
            if (v.Named) item.Font = new Font(list.Font, FontStyle.Bold);
            list.Items.Add(item);
            if (v.Path == select) item.Selected = true;
        }
        list.EndUpdate();
        if (list.Items.Count == 0) status.Text = "No versions yet: they are kept as you work.";
        if (list.SelectedItems.Count == 0 && list.Items.Count > 0) list.Items[0].Selected = true;
        ShowChosen();
    }

    Versions.Entry Selected => list.SelectedItems.Count == 1 ? (Versions.Entry)list.SelectedItems[0].Tag : null;

    void ShowChosen()
    {
        var v = Selected;
        restore.Enabled = delete.Enabled = v != null;
        front.Image?.Dispose(); back.Image?.Dispose();
        front.Image = back.Image = null;
        if (v == null) return;
        try
        {
            var p = Versions.Load(v);
            front.Image = Picture(p, 0);
            back.Image = Picture(p, 1);
            frontLabel.Text = $"FRONT · {p.Width:0.#} × {p.Height:0.#} mm";
            backLabel.Text = p.Elements[1].Count == 0 && p.BackgroundImage(1) == null && p.Background[1] is "#ffffff" or "#fff" ? "BACK · empty" : "BACK";
        }
        catch { status.Text = "This version can't be opened. It may be damaged."; status.ForeColor = Theme.Danger; }
    }

    /// <summary>A side of a design as it prints, as large as fits the preview.</summary>
    Bitmap Picture(Project p, int side)
    {
        int maxW = front.Width - 2, maxH = front.Height - 2;
        double ratio = p.Width / p.Height;
        int w = Math.Min(maxW, (int)(maxH * ratio)), h = Math.Max(1, (int)Math.Round(w / ratio));
        var bmp = new Bitmap(w + 2, h + 2);
        using var g = Graphics.FromImage(bmp);
        g.Clear(Theme.Line);
        using var card = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        using (var cg = Graphics.FromImage(card)) CardRenderer.Draw(cg, p, side, w, h, Numbering.Preview, CardRenderer.Purpose.Print);
        g.DrawImageUnscaled(card, 1, 1);
        return bmp;
    }

    void KeepNow()
    {
        var n = name.Text.Trim();
        if (n == "") { status.Text = "Type a name for this version first."; status.ForeColor = Theme.Danger; name.Focus(); return; }
        var v = Versions.Keep(current, "Kept by you", n);
        if (v == null) { status.Text = "The version could not be kept."; status.ForeColor = Theme.Danger; return; }
        status.Text = $"“{n}” kept."; status.ForeColor = Theme.Accent;
        name.Text = "";
        Fill(v.Path);
    }

    void Restore()
    {
        var v = Selected;
        if (v == null) return;
        if (!Msg.Confirm(this, $"Restore the version from {v.Time:g}?\n\nIt replaces the current design. The current design is kept as a version first, and Undo can bring it back.", "Restore version")) return;
        try { Chosen = Versions.Load(v); ChosenEntry = v; }
        catch { status.Text = "This version can't be opened. It may be damaged."; status.ForeColor = Theme.Danger; return; }
        DialogResult = DialogResult.OK;
        Close();
    }

    void DeleteChosen()
    {
        var v = Selected;
        if (v == null) return;
        if (!Msg.Confirm(this, $"Delete the version from {v.Time:g}?\n\nIt can't be brought back.", "Delete version")) return;
        try { Versions.Delete(v); } catch (Exception ex) { ErrorLog.Write(ex, "Delete version"); status.Text = "Could not delete it: " + ex.Message; status.ForeColor = Theme.Danger; return; }
        int at = list.SelectedIndices[0];
        Fill();
        if (list.Items.Count > 0) { list.SelectedItems.Cast<ListViewItem>().ToList().ForEach(i => i.Selected = false); list.Items[Math.Min(at, list.Items.Count - 1)].Selected = true; }
    }

    public override string HelpTopic => "versions";

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape) { Close(); return true; }
        if (keyData == Keys.Enter && name.Focused) { KeepNow(); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }
}
