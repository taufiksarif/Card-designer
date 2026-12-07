using System.Globalization;

namespace CardStudio.UI;

/// <summary>
/// A month calendar in the theme's colours, shown as a pop-up under a date field (<see cref="DatePopup"/>). The
/// Windows MonthCalendar keeps its own light colours and can't follow the dark and gradient themes, so this one is
/// drawn here: ‹ month › on top, the days of the week as this computer starts them, today ringed, the chosen day
/// filled with the accent, and Today and Clear at the bottom.
/// </summary>
public class DatePicker : Control
{
    DateTime month;            // the first day of the month shown
    DateTime? chosen;
    int hover = -1;            // the day cell (0–41) or button (Prev, Next, Today, Clear) under the pointer
    const int Prev = 100, Next = 101, TodayButton = 102, ClearButton = 103;
    readonly int cellW = Dpi.S(34), cellH = Dpi.S(28), pad = Dpi.S(10), headH = Dpi.S(34), weekH = Dpi.S(22), footH = Dpi.S(38);

    /// <summary>A day was chosen (null: Clear).</summary>
    public event Action<DateTime?> Picked;

    public DatePicker(DateTime? value)
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        chosen = value?.Date;
        var start = value ?? DateTime.Today;
        month = new DateTime(start.Year, start.Month, 1);
        Size = new Size(pad * 2 + 7 * cellW, pad + headH + weekH + 6 * cellH + footH);
        Font = Theme.UiFont;
    }

    /// <summary>The month shown (tests).</summary>
    public DateTime Month => month;

    DateTime FirstCell
    {
        get
        {
            var firstDay = CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek;
            int back = ((int)month.DayOfWeek - (int)firstDay + 7) % 7;
            return month.AddDays(-back);
        }
    }

    Rectangle CellRect(int i) => new(pad + i % 7 * cellW, pad + headH + weekH + i / 7 * cellH, cellW, cellH);
    Rectangle PrevRect => new(pad, pad, Dpi.S(30), Dpi.S(26));
    Rectangle NextRect => new(Width - pad - Dpi.S(30), pad, Dpi.S(30), Dpi.S(26));
    Rectangle TodayRect => new(pad, Height - footH + Dpi.S(6), (Width - 3 * pad) / 2, Dpi.S(26));
    Rectangle ClearRect => new(pad * 2 + (Width - 3 * pad) / 2, Height - footH + Dpi.S(6), (Width - 3 * pad) / 2, Dpi.S(26));

    int HitTest(Point p)
    {
        if (PrevRect.Contains(p)) return Prev;
        if (NextRect.Contains(p)) return Next;
        if (TodayRect.Contains(p)) return TodayButton;
        if (ClearRect.Contains(p)) return ClearButton;
        for (int i = 0; i < 42; i++) if (CellRect(i).Contains(p)) return i;
        return -1;
    }

    /// <summary>Moves the month shown by this many months.</summary>
    public void Turn(int months) { month = month.AddMonths(months); Invalidate(); }

    /// <summary>Chooses a day, as a click on it does.</summary>
    public void Choose(DateTime? day) { chosen = day?.Date; Picked?.Invoke(chosen); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        g.Clear(Theme.Surface);
        using (var edge = new Pen(Theme.Line)) g.DrawRectangle(edge, 0, 0, Width - 1, Height - 1);
        const TextFormatFlags centre = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;

        // ‹ March 2027 ›
        void Arrow(Rectangle r, string glyph, int id)
        {
            if (hover == id) using (var b = new SolidBrush(Theme.Hover)) FillRound(g, b, r, Dpi.S(6));
            TextRenderer.DrawText(g, glyph, Theme.Bold, r, Theme.Text, centre);
        }
        Arrow(PrevRect, "‹", Prev);
        Arrow(NextRect, "›", Next);
        TextRenderer.DrawText(g, month.ToString("MMMM yyyy", CultureInfo.CurrentCulture), Theme.Bold, new Rectangle(PrevRect.Right, pad, NextRect.Left - PrevRect.Right, Dpi.S(26)), Theme.Text, centre);

        // the days of the week
        var names = CultureInfo.CurrentCulture.DateTimeFormat.AbbreviatedDayNames;
        int first = (int)CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek;
        for (int c = 0; c < 7; c++)
            TextRenderer.DrawText(g, names[(first + c) % 7], Theme.Small, new Rectangle(pad + c * cellW, pad + headH, cellW, weekH), Theme.Muted, centre);

        // the days
        var day0 = FirstCell;
        for (int i = 0; i < 42; i++)
        {
            var day = day0.AddDays(i);
            var r = CellRect(i); r.Inflate(-Dpi.S(2), -Dpi.S(2));
            bool isChosen = chosen == day, inMonth = day.Month == month.Month, today = day == DateTime.Today;
            if (isChosen) using (var b = new SolidBrush(Theme.AccentFill)) FillRound(g, b, r, Dpi.S(7));
            else if (hover == i) using (var b = new SolidBrush(Theme.Hover)) FillRound(g, b, r, Dpi.S(7));
            if (today && !isChosen) using (var ring = new Pen(Theme.Accent, Dpi.S(1.5f))) DrawRound(g, ring, r, Dpi.S(7));
            var colour = isChosen ? Theme.OnAccent : !inMonth ? Theme.Muted : today ? Theme.Accent : Theme.Text;
            TextRenderer.DrawText(g, day.Day.ToString(CultureInfo.CurrentCulture), isChosen || today ? Theme.Bold : Theme.UiFont, r, colour, centre);
        }

        // Today · Clear
        using (var line = new Pen(Theme.Line)) g.DrawLine(line, pad, Height - footH, Width - pad, Height - footH);
        foreach (var (r, text, id) in new[] { (TodayRect, "Today", TodayButton), (ClearRect, "Clear", ClearButton) })
        {
            if (hover == id) using (var b = new SolidBrush(Theme.Hover)) FillRound(g, b, r, Dpi.S(6));
            TextRenderer.DrawText(g, text, Theme.Bold, r, id == TodayButton ? Theme.Accent : Theme.Muted, centre);
        }
    }

    static System.Drawing.Drawing2D.GraphicsPath Round(Rectangle r, int radius)
    {
        var p = new System.Drawing.Drawing2D.GraphicsPath();
        int d = radius * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }
    static void FillRound(Graphics g, Brush b, Rectangle r, int radius) { using var p = Round(r, radius); g.FillPath(b, p); }
    static void DrawRound(Graphics g, Pen pen, Rectangle r, int radius) { using var p = Round(r, radius); g.DrawPath(pen, p); }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int h = HitTest(e.Location);
        if (h != hover) { hover = h; Invalidate(); }
        Cursor = h >= 0 ? Cursors.Hand : Cursors.Default;
    }

    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); if (hover != -1) { hover = -1; Invalidate(); } }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button != MouseButtons.Left) return;
        switch (HitTest(e.Location))
        {
            case Prev: Turn(-1); break;
            case Next: Turn(1); break;
            case TodayButton: Choose(DateTime.Today); break;
            case ClearButton: Choose(null); break;
            case int i when i >= 0 && i < 42: Choose(FirstCell.AddDays(i)); break;
        }
    }

    protected override void OnMouseWheel(MouseEventArgs e) { base.OnMouseWheel(e); Turn(e.Delta > 0 ? -1 : 1); }

    // the keyboard: arrows move the day, Page Up/Down the month, Enter chooses
    protected override bool IsInputKey(Keys keyData) => keyData is Keys.Left or Keys.Right or Keys.Up or Keys.Down or Keys.Enter or Keys.PageUp or Keys.PageDown || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        var day = chosen ?? DateTime.Today;
        int move = e.KeyCode switch { Keys.Left => -1, Keys.Right => 1, Keys.Up => -7, Keys.Down => 7, _ => 0 };
        if (move != 0) { chosen = day.AddDays(move); month = new DateTime(chosen.Value.Year, chosen.Value.Month, 1); Invalidate(); e.Handled = true; }
        else if (e.KeyCode == Keys.PageUp) Turn(-1);
        else if (e.KeyCode == Keys.PageDown) Turn(1);
        else if (e.KeyCode == Keys.Enter) Choose(day);
    }
}

/// <summary>Opens a <see cref="DatePicker"/> under a date field when it is clicked (or with Alt+Down / F4); the day
/// chosen is written into the field as this computer writes a short date. Typing a date still works.</summary>
public static class DatePopup
{
    /// <summary>The open pop-up (tests).</summary>
    public static DatePicker OpenForTests;

    public static void Attach(TextBox box, Action picked = null)
    {
        box.MouseUp += (s, e) => { if (e.Button == MouseButtons.Left && box.SelectionLength == 0) Show(box, Value(box), d => { box.Text = d?.ToShortDateString() ?? ""; picked?.Invoke(); }); };
        box.KeyDown += (s, e) =>
        {
            if (e.KeyData is (Keys.Alt | Keys.Down) or Keys.F4) { e.Handled = e.SuppressKeyPress = true; Show(box, Value(box), d => { box.Text = d?.ToShortDateString() ?? ""; picked?.Invoke(); }); }
        };
    }

    static DateTime? Value(TextBox box) =>
        DateTime.TryParse(box.Text, CultureInfo.CurrentCulture, DateTimeStyles.AllowWhiteSpaces, out var d) ? d.Date : null;

    /// <summary>Shows the calendar under a rectangle of a control (a field, or a cell of a table).</summary>
    public static void Show(Control owner, DateTime? value, Action<DateTime?> done, Rectangle? under = null)
    {
        var picker = new DatePicker(value);
        var host = new ToolStripControlHost(picker) { Margin = Padding.Empty, Padding = Padding.Empty, AutoSize = false, Size = picker.Size };
        var drop = new ToolStripDropDown { Padding = Padding.Empty, Margin = Padding.Empty, AutoSize = false, Size = picker.Size, DropShadowEnabled = true, Renderer = new PlainRenderer() };
        drop.Items.Add(host);
        picker.Picked += d => { drop.Close(ToolStripDropDownCloseReason.ItemClicked); done(d); };
        drop.Closed += (s, e) => { if (OpenForTests == picker) OpenForTests = null; owner.BeginInvoke(() => drop.Dispose()); };
        var r = under ?? owner.ClientRectangle;
        OpenForTests = picker;
        drop.Show(owner, new Point(r.Left, r.Bottom + Dpi.S(2)));
        picker.Focus();
    }

    /// <summary>Draws the drop-down as the calendar alone (no menu border or margins).</summary>
    sealed class PlainRenderer : ToolStripRenderer
    {
        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e) => e.Graphics.Clear(Theme.Surface);
        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e) { }
    }
}
