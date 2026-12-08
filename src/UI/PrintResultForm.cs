namespace CardStudio.UI;

/// <summary>
/// Asked after a run (or a stopped run): which cards printed correctly. All of them, none, or some: then a list of
/// the cards sent, each ticked, where the ones that came out wrong are unticked, wherever they are in the run (a
/// ribbon wrinkle spoils card 3 of 10, cards 4–10 are fine). The print dialog keeps exactly the cards that didn't
/// print, ready to print again; the card number moves on past the last good card, and cards from the card database
/// are marked issued only when they printed.
/// </summary>
public class PrintResultForm : GlassForm
{
    /// <summary>Tests: answers instead of the window (cards sent → how many, from the first, printed correctly).</summary>
    public static Func<int, int> AnswerForTests;
    /// <summary>Tests: answers instead of the window (cards sent → the cards, 0-based, that did not print).</summary>
    public static Func<int, int[]> FailedForTests;

    /// <summary>The cards (0-based, in order) that printed correctly.</summary>
    public List<int> Good { get; private set; } = new();

    readonly int sent;
    readonly TickList list;
    readonly Panel some;
    readonly Caption footnote, someNote;
    const int SomeHeight = 214;

    /// <param name="footnote">What happens to the cards that printed and the ones that didn't (said under the question).</param>
    public static List<int> Ask(IWin32Window owner, int quantity, int sent, bool stopped, Func<int, string> label, string footnote)
    {
        if (FailedForTests != null) { var bad = FailedForTests(sent).ToHashSet(); return Enumerable.Range(0, sent).Where(i => !bad.Contains(i)).ToList(); }
        if (AnswerForTests != null) return Enumerable.Range(0, Math.Clamp(AnswerForTests(sent), 0, sent)).ToList();
        if (Msg.Silent) return Enumerable.Range(0, sent).ToList();
        using var f = new PrintResultForm(quantity, sent, stopped, label, footnote);
        f.ShowDialog(owner);
        return f.Good;
    }

    internal PrintResultForm(int quantity, int sent, bool stopped, Func<int, string> label, string footnoteText)
    {
        this.sent = sent;
        Text = "Card Studio";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false; ControlBox = false; ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(500, 252);
        string Range(int from, int to) { string a = label(from), b = label(to); return a == "" ? "" : from == to ? a : $"{a} → {b}"; }
        Controls.Add(new Caption("AFTER PRINTING", Theme.Eyebrow, Caption.Kind.Muted).At(24, 18));
        Controls.Add(new Caption(stopped ? "Printing stopped" : sent == 1 ? "Did the card print correctly?" : "Did the cards print correctly?", Theme.Heading).At(22, 34));
        string what = stopped
            ? $"{sent} of {quantity} cards went to the printer{(sent > 0 && Range(0, sent - 1) is { Length: > 0 } r1 ? $" ({r1})" : "")}. Check the cards that came out."
            : $"{sent} card{(sent == 1 ? "" : "s")} went to the printer{(Range(0, sent - 1) is { Length: > 0 } r2 ? $": {r2}" : "")}.";
        Controls.Add(new Caption(what, Theme.UiFont) { AutoSize = false, AutoEllipsis = true, Location = new Point(24, 70), Size = new Size(452, 40) });

        var all = new FlatButton(sent == 1 ? "Yes, it printed" : $"All {sent} printed") { Primary = true, Location = new Point(24, 116), Size = new Size(140, 32) };
        all.Click += (s, e) => Done(Enumerable.Range(0, sent).ToList());
        var someButton = new FlatButton("Some printed…") { Quiet = false, Location = new Point(172, 116), Size = new Size(130, 32), Visible = sent > 1 };
        var none = new FlatButton(sent == 1 ? "No, print it again" : "None printed") { Quiet = false, Location = new Point(sent > 1 ? 310 : 172, 116), Size = new Size(140, 32) };
        none.Click += (s, e) => Done(new List<int>());
        Controls.AddRange(new Control[] { all, someButton, none });

        // some printed: every card sent, ticked; untick the ones that came out wrong
        some = new Panel { Location = new Point(24, 158), Size = new Size(452, SomeHeight), BackColor = Color.Transparent, Visible = false };
        some.Controls.Add(new Caption("Untick the cards that did not print correctly:", Theme.UiFont).At(0, 4));
        list = new TickList { Location = new Point(0, 26), Size = new Size(452, 146) };
        for (int i = 0; i < sent; i++)
        {
            var name = label(i);
            list.Add($"Card {i + 1}{(name != "" ? " · " + name : "")}");
        }
        someNote = new Caption("", Theme.Small, Caption.Kind.Muted) { AutoSize = false, AutoEllipsis = true, Location = new Point(0, 184), Size = new Size(310, 18) };
        var ok = new FlatButton("OK") { Primary = true, Location = new Point(372, 178), Size = new Size(80, 30) };
        ok.Click += (s, e) => Done(list.TickedIndices());
        list.TicksChanged += SyncNote;
        some.Controls.AddRange(new Control[] { list, someNote, ok });
        Controls.Add(some);
        someButton.Click += (s, e) => ShowList();

        footnote = new Caption(footnoteText, Theme.Small, Caption.Kind.Muted) { AutoSize = false, Location = new Point(24, 208), Size = new Size(452, 34) };
        Controls.Add(footnote);
        Dpi.ScaleForm(this);
        Theme.Apply(this);
        AcceptButton = null;
    }

    public override string HelpTopic => "resume";

    /// <summary>Opens the list of cards (the Some printed… button; tests).</summary>
    public void ShowList()
    {
        if (some.Visible) return;
        some.Visible = true;
        int grow = Dpi.S(SomeHeight - 40);
        footnote.Top += grow;
        var before = Bounds;
        ClientSize = new Size(ClientSize.Width, ClientSize.Height + grow);
        // the window grew downwards: keep it whole on its screen (above the taskbar); a window placed off-screen
        // (tests) stays where it is
        var area = Screen.FromControl(this).WorkingArea;
        if (area.IntersectsWith(before)) Location = new Point(Math.Clamp(Left, area.Left, Math.Max(area.Left, area.Right - Width)), Math.Clamp(Top, area.Top, Math.Max(area.Top, area.Bottom - Height)));
        SyncNote();
        list.Focus();
    }

    /// <summary>Unticks a card in the list, as a click does (tests).</summary>
    public void UntickForTests(int card) { ShowList(); list.SetTicked(card, false); }

    /// <summary>Presses OK under the list (tests).</summary>
    public void OkForTests() => Done(list.TickedIndices());

    void SyncNote()
    {
        int bad = sent - list.TickedIndices().Count;
        someNote.Text = bad == 0 ? "All ticked: every card printed." : $"{bad} card{(bad == 1 ? "" : "s")} to print again, {sent - bad} printed.";
    }

    bool answered;
    void Done(List<int> good) { Good = good; answered = true; DialogResult = DialogResult.OK; Close(); }

    /// <summary>Alt+F4 or Esc is not an answer: closing without one would count every card as not printed, so they
    /// would print again. Only Windows shutting down (or the app ending) closes the window unanswered.</summary>
    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!answered && e.CloseReason is CloseReason.UserClosing or CloseReason.None) { e.Cancel = true; System.Media.SystemSounds.Beep.Play(); }
        base.OnFormClosing(e);
    }
}

/// <summary>A list of cards, each with a themed tick box (all ticked to start): a click or Space ticks or unticks
/// the card. Drawn by hand so the boxes follow the theme (AccentFill and a white tick when ticked, Input with a
/// Muted outline when not), which the native check boxes of a CheckedListBox don't.</summary>
sealed class TickList : ListBox
{
    readonly List<bool> ticks = new();
    public event Action TicksChanged;

    public TickList()
    {
        DrawMode = DrawMode.OwnerDrawFixed; ItemHeight = Dpi.S(26); BorderStyle = BorderStyle.None; IntegralHeight = false;
        SetStyle(ControlStyles.OptimizedDoubleBuffer, true);
    }

    public void Add(string text) { ticks.Add(true); Items.Add(text); }
    public bool IsTicked(int i) => ticks[i];
    public List<int> TickedIndices() => Enumerable.Range(0, ticks.Count).Where(i => ticks[i]).ToList();
    public void SetTicked(int i, bool on)
    {
        if (i < 0 || i >= ticks.Count || ticks[i] == on) return;
        ticks[i] = on;
        Invalidate(GetItemRectangle(i));
        TicksChanged?.Invoke();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        int i = IndexFromPoint(e.Location);
        if (e.Button == MouseButtons.Left && i >= 0 && GetItemRectangle(i).Contains(e.Location)) SetTicked(i, !ticks[i]);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Space && SelectedIndex >= 0) { SetTicked(SelectedIndex, !ticks[SelectedIndex]); e.Handled = e.SuppressKeyPress = true; return; }
        base.OnKeyDown(e);
    }

    protected override void OnDrawItem(DrawItemEventArgs e)
    {
        var g = e.Graphics;
        var b = e.Bounds;
        using (var bg = new SolidBrush(Theme.Surface)) g.FillRectangle(bg, b);
        if (e.Index < 0 || e.Index >= Items.Count) return;
        bool sel = (e.State & DrawItemState.Selected) != 0, on = ticks[e.Index];
        if (sel && Focused) using (var hover = new SolidBrush(Theme.Hover)) g.FillRectangle(hover, b);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        float size = Dpi.S(16f);
        var box = new RectangleF(b.X + Dpi.S(8), b.Y + (b.Height - size) / 2, size, size);
        using (var path = Theme.Round(box, Dpi.S(4f)))
        {
            using (var fill = new SolidBrush(on ? Theme.AccentFill : Theme.Input)) g.FillPath(fill, path);
            if (!on) using (var pen = new Pen(Theme.Muted, Dpi.S(1.2f))) g.DrawPath(pen, path);
        }
        if (on)
            using (var pen = new Pen(Theme.OnAccent, Dpi.S(1.8f)) { StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Round, LineJoin = System.Drawing.Drawing2D.LineJoin.Round })
                g.DrawLines(pen, new[] { new PointF(box.X + size * 0.24f, box.Y + size * 0.52f), new PointF(box.X + size * 0.43f, box.Y + size * 0.70f), new PointF(box.X + size * 0.77f, box.Y + size * 0.32f) });
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.None;
        var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine;
        TextRenderer.DrawText(g, Items[e.Index].ToString(), Theme.UiFont, new Rectangle(b.X + Dpi.S(32), b.Y, b.Width - Dpi.S(36), b.Height), on ? Theme.Text : Theme.Muted, flags);
    }

    protected override void OnPaintBackground(PaintEventArgs e) { using var b = new SolidBrush(Theme.Surface); e.Graphics.FillRectangle(b, ClientRectangle); }
}
