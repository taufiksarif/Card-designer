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
    readonly CheckedListBox list;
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
        list = new CheckedListBox { Location = new Point(0, 26), Size = new Size(452, 146), CheckOnClick = true, BorderStyle = BorderStyle.FixedSingle, IntegralHeight = false };
        for (int i = 0; i < sent; i++)
        {
            var name = label(i);
            list.Items.Add($"Card {i + 1}{(name != "" ? " · " + name : "")}", true);
        }
        someNote = new Caption("", Theme.Small, Caption.Kind.Muted) { AutoSize = false, AutoEllipsis = true, Location = new Point(0, 184), Size = new Size(310, 18) };
        var ok = new FlatButton("OK") { Primary = true, Location = new Point(372, 178), Size = new Size(80, 30) };
        ok.Click += (s, e) => Done(Enumerable.Range(0, sent).Where(i => list.GetItemChecked(i)).ToList());
        list.ItemCheck += (s, e) => BeginInvoke(SyncNote);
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
        ClientSize = new Size(ClientSize.Width, ClientSize.Height + grow);
        SyncNote();
        list.Focus();
    }

    /// <summary>Unticks a card in the list, as a click does (tests).</summary>
    public void UntickForTests(int card) { ShowList(); list.SetItemChecked(card, false); SyncNote(); }

    /// <summary>Presses OK under the list (tests).</summary>
    public void OkForTests() => Done(Enumerable.Range(0, sent).Where(i => list.GetItemChecked(i)).ToList());

    void SyncNote()
    {
        int bad = sent - list.CheckedIndices.Count;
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
