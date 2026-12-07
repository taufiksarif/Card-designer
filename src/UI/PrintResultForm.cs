namespace CardStudio.UI;

/// <summary>
/// Asked after a run (or a stopped run): how many cards, from the first, printed correctly. The card number moves on
/// past those, and the print dialog keeps the rest ready to print, so a run that failed half-way (ribbon or cards
/// ran out) continues from the next card.
/// </summary>
public class PrintResultForm : GlassForm
{
    /// <summary>Tests: answers instead of the window (cards sent → cards that printed correctly).</summary>
    public static Func<int, int> AnswerForTests;

    /// <summary>How many cards, from the first, printed correctly (0 … sent).</summary>
    public int Good { get; private set; }

    readonly int sent;
    readonly Func<int, string> label;
    readonly NumBox lastGood;
    readonly Caption lastGoodNote;
    readonly Panel some;

    public static int Ask(IWin32Window owner, int quantity, int sent, bool stopped, Func<int, string> label)
    {
        if (AnswerForTests != null) return Math.Clamp(AnswerForTests(sent), 0, sent);
        if (Msg.Silent) return sent;
        using var f = new PrintResultForm(quantity, sent, stopped, label);
        f.ShowDialog(owner);
        return f.Good;
    }

    internal PrintResultForm(int quantity, int sent, bool stopped, Func<int, string> label)
    {
        this.sent = sent; this.label = label;
        Text = "Card Studio";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false; ControlBox = false; ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(500, 252);
        string Range(int from, int to) { string a = label(from), b = label(to); return a == "" ? "" : from == to ? a : $"{a} → {b}"; }
        Controls.Add(new Caption("AFTER PRINTING", Theme.Eyebrow, Caption.Kind.Muted).At(24, 18));
        Controls.Add(new Caption(stopped ? "Printing stopped" : sent == 1 ? "Did the card print correctly?" : "Did the cards print correctly?", Theme.Heading).At(22, 34));
        string what = stopped
            ? $"{sent} of {quantity} cards went to the printer{(Range(0, Math.Max(0, sent - 1)) is { Length: > 0 } r1 ? $" ({r1})" : "")}. Check the cards that came out."
            : $"{sent} card{(sent == 1 ? "" : "s")} went to the printer{(Range(0, sent - 1) is { Length: > 0 } r2 ? $": {r2}" : "")}.";
        Controls.Add(new Caption(what, Theme.UiFont) { AutoSize = false, Location = new Point(24, 70), Size = new Size(452, 40) });

        var all = new FlatButton(sent == 1 ? "Yes, it printed" : $"All {sent} printed") { Primary = true, Location = new Point(24, 116), Size = new Size(140, 32) };
        all.Click += (s, e) => Done(sent);
        var someButton = new FlatButton("Some printed…") { Quiet = false, Location = new Point(172, 116), Size = new Size(130, 32), Visible = sent > 1 };
        var none = new FlatButton(sent == 1 ? "No, print it again" : "None printed") { Quiet = false, Location = new Point(sent > 1 ? 310 : 172, 116), Size = new Size(140, 32) };
        none.Click += (s, e) => Done(0);
        Controls.AddRange(new Control[] { all, someButton, none });

        some = new Panel { Location = new Point(24, 158), Size = new Size(452, 40), BackColor = Color.Transparent, Visible = false };
        some.Controls.Add(new Caption("Last card that printed correctly:", Theme.UiFont).At(0, 8));
        lastGood = new NumBox { Location = new Point(214, 5), Width = 64, Minimum = 1, Maximum = Math.Max(1, sent - 1), Value = Math.Max(1, sent - 1), BorderStyle = BorderStyle.FixedSingle, TextAlign = HorizontalAlignment.Center };
        lastGoodNote = new Caption("", Theme.Small, Caption.Kind.Muted) { AutoSize = false, AutoEllipsis = true, Location = new Point(286, 9), Size = new Size(100, 18) };
        var ok = new FlatButton("OK") { Primary = true, Location = new Point(392, 3), Size = new Size(60, 30) };
        ok.Click += (s, e) => Done((int)lastGood.Value);
        some.Controls.AddRange(new Control[] { lastGood, lastGoodNote, ok });
        Controls.Add(some);
        lastGood.ValueChanged += (s, e) => SyncNote();
        someButton.Click += (s, e) => { some.Visible = true; SyncNote(); lastGood.Focus(); lastGood.Select(0, lastGood.Text.Length); };

        Controls.Add(new Caption("The card number moves on past the cards that printed correctly. The rest stay in the print dialog, ready to print.",
            Theme.Small, Caption.Kind.Muted) { AutoSize = false, Location = new Point(24, 208), Size = new Size(452, 34) });
        Dpi.ScaleForm(this);
        Theme.Apply(this);
        AcceptButton = null;
        Good = 0;
    }

    public override string HelpTopic => "resume";

    void SyncNote()
    {
        int n = (int)lastGood.Value;
        string at = label(n - 1);
        lastGoodNote.Text = at != "" ? $"card {n}: {at}" : $"card {n} of {sent}";
    }

    bool answered;
    void Done(int good) { Good = good; answered = true; DialogResult = DialogResult.OK; Close(); }

    /// <summary>Alt+F4 or Esc is not an answer: closing without one would count every card as not printed, so they
    /// would print again. Only Windows shutting down (or the app ending) closes the window unanswered.</summary>
    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!answered && e.CloseReason is CloseReason.UserClosing or CloseReason.None) { e.Cancel = true; System.Media.SystemSounds.Beep.Play(); }
        base.OnFormClosing(e);
    }
}
