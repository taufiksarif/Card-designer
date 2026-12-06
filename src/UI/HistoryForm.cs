using CardStudio.Model;

namespace CardStudio.UI;

/// <summary>The print history: every run, newest first. Choose one and "Print again" to put it back in the print dialog.</summary>
public class HistoryForm : GlassForm
{
    readonly ListView list;
    readonly List<PrintHistory.Entry> runs = PrintHistory.Load();
    public PrintHistory.Entry Chosen;

    public HistoryForm()
    {
        Text = "Print history";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false; ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(904, Math.Min(520, Screen.PrimaryScreen.WorkingArea.Height - 60));

        Controls.Add(new Caption("EVERY PRINT RUN", Theme.Eyebrow, Caption.Kind.Muted).At(24, 18));
        Controls.Add(new Caption("Print history", Theme.Title).At(22, 32));
        Controls.Add(new Caption(runs.Count == 0 ? "Nothing has been printed yet." : $"{runs.Count} run{(runs.Count == 1 ? "" : "s")}, newest first. Choose one and Print again to put it back in the print dialog.", Theme.Small, Caption.Kind.Muted).At(24, 68));

        var card = new SurfaceCard { Location = new Point(18, 92), Size = new Size(868, ClientSize.Height - 92 - 60), Shadow = false, Radius = 12, Padding = new Padding(8, 8, 10, 14), Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right };
        list = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, MultiSelect = false, HideSelection = false, BorderStyle = BorderStyle.None, HeaderStyle = ColumnHeaderStyle.Nonclickable };
        foreach (var (title, width) in new[] { ("When", 140), ("Design", 130), ("Cards", 64), ("Card numbers", 190), ("Sides", 105), ("Printer", 110), ("Result", 115) })
            list.Columns.Add(title, width);
        foreach (var r in runs)
        {
            var item = new ListViewItem(new[]
            {
                r.Time == DateTime.MinValue ? "" : r.Time.ToString("g"), r.Design, r.Cards,
                r.DataFile == "" ? r.Numbers : (r.First == "" ? "" : r.Numbers + " · ") + $"{r.DataFile}, rows {r.FirstRow}–{r.FirstRow + r.Quantity - 1}", r.Sides, r.Printer, r.Result,
            }) { Tag = r };
            list.Items.Add(item);
        }
        card.Controls.Add(list);
        Controls.Add(card);

        var again = new FlatButton("Print again →") { Primary = true, Size = new Size(140, 32), Location = new Point(ClientSize.Width - 164, ClientSize.Height - 46), Enabled = false, Anchor = AnchorStyles.Bottom | AnchorStyles.Right };
        var close = new FlatButton("Close") { Quiet = false, Size = new Size(80, 32), Location = new Point(ClientSize.Width - 252, ClientSize.Height - 46), Anchor = AnchorStyles.Bottom | AnchorStyles.Right };
        again.Click += (s, e) => Choose();
        close.Click += (s, e) => Close();
        list.SelectedIndexChanged += (s, e) => again.Enabled = list.SelectedItems.Count == 1;
        list.DoubleClick += (s, e) => Choose();
        Controls.AddRange(new Control[] { again, close });
        Dpi.ScaleForm(this);
        Theme.Apply(this);
    }

    void Choose()
    {
        if (list.SelectedItems.Count != 1) return;
        Chosen = (PrintHistory.Entry)list.SelectedItems[0].Tag;
        DialogResult = DialogResult.OK;
        Close();
    }

    public override string HelpTopic => "history";

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape) { Close(); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }
}
