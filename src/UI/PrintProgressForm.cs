using System.Drawing.Drawing2D;
using CardStudio.Render;

namespace CardStudio.UI;

/// <summary>
/// Shown while a run prints: which card is going to the printer, how far the run is, and "Stop after this card"
/// (for example when the ribbon or the cards run out). It closes by itself when the job ends.
/// </summary>
public class PrintProgressForm : GlassForm
{
    readonly CardPrinter.RunControl run;
    readonly int pages;
    readonly Func<bool> running;
    readonly Caption heading, detail;
    readonly ProgressLine line;
    readonly FlatButton stop;
    readonly System.Windows.Forms.Timer tick = new() { Interval = 120 };

    public PrintProgressForm(CardPrinter.RunControl run, int pages, string title, string printer, Func<bool> running)
    {
        this.run = run; this.pages = pages; this.running = running;
        Text = "Printing";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false; ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(460, 218);
        Controls.Add(new Caption("PRINTING" + (string.IsNullOrEmpty(printer) ? "" : " ON " + printer.ToUpperInvariant()), Theme.Eyebrow, Caption.Kind.Muted) { AutoSize = false, AutoEllipsis = true, Location = new Point(24, 18), Size = new Size(412, 16) });
        heading = new Caption("Starting…", Theme.Heading) { AutoSize = false, AutoEllipsis = true, Location = new Point(22, 36), Size = new Size(416, 30) };
        detail = new Caption(title, Theme.Small, Caption.Kind.Muted) { AutoSize = false, AutoEllipsis = true, Location = new Point(24, 68), Size = new Size(412, 18) };
        line = new ProgressLine { Location = new Point(24, 96), Size = new Size(412, 10) };
        Controls.AddRange(new Control[] { heading, detail, line });
        Controls.Add(new Caption("Cards already sent still print. Stop to change the ribbon or load cards: you can print the rest afterwards, starting from the next card.",
            Theme.Small, Caption.Kind.Muted) { AutoSize = false, Location = new Point(24, 118), Size = new Size(412, 36) });
        stop = new FlatButton("Stop after this card") { Quiet = false, Location = new Point(276, 168), Size = new Size(160, 32) };
        stop.Click += (s, e) => Stop();
        Controls.Add(stop);
        Dpi.ScaleForm(this);
        Theme.Apply(this);
        tick.Tick += (s, e) => UpdateProgress();
        Shown += (s, e) => { UpdateProgress(); tick.Start(); };
        FormClosing += (s, e) => { if (running()) { e.Cancel = true; Stop(); } };   // closing the window stops after this card
        FormClosed += (s, e) => tick.Dispose();
    }

    public override string HelpTopic => "resume";

    int Cards => Math.Max(1, pages / Math.Max(1, run.PagesPerCard));

    void Stop()
    {
        run.StopRequested = true;
        stop.Enabled = false;
        stop.Text = "Stopping after this card…";
        UpdateProgress();
    }

    void UpdateProgress()
    {
        if (!running()) { tick.Stop(); DialogResult = DialogResult.OK; Close(); return; }
        int sent = run.PagesSent, card = Math.Min(Cards, sent / Math.Max(1, run.PagesPerCard) + 1);
        string label = run.Label?.Invoke(card - 1) ?? "";
        string text = $"Card {card} of {Cards}" + (label != "" ? $" · {label}" : "");
        if (heading.Text != text) heading.Text = text;
        string more = run.StopRequested ? $"Stopping: {run.CardsSent} card{(run.CardsSent == 1 ? "" : "s")} sent so far"
            : run.PagesPerCard > 1 ? $"{sent} of {pages} sides sent to the printer" : $"{sent} of {pages} sent to the printer";
        if (detail.Text != more) detail.Text = more;
        line.Value = pages == 0 ? 0 : (float)sent / pages;
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape) { Stop(); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    /// <summary>A thin rounded progress line in the theme's accent colour.</summary>
    sealed class ProgressLine : Control
    {
        float value;
        public float Value { get => this.value; set { this.value = Math.Clamp(value, 0, 1); Invalidate(); } }
        public ProgressLine()
        {
            SetStyle(ControlStyles.SupportsTransparentBackColor | ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Color.Transparent;
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new RectangleF(0, 0, Width - 1, Height - 1);
            using (var track = new SolidBrush(Theme.Line))
            using (var path = Theme.Round(r, r.Height / 2)) g.FillPath(track, path);
            if (value <= 0) return;
            var done = new RectangleF(0, 0, Math.Max(r.Height, r.Width * value), r.Height);
            using var fill = new SolidBrush(Theme.Accent);
            using var bar = Theme.Round(done, r.Height / 2);
            g.FillPath(fill, bar);
        }
    }
}
