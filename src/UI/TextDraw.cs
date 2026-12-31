namespace CardStudio.UI;

/// <summary>Draws the text of hand-drawn controls. Use it instead of <see cref="TextRenderer"/>.DrawText: while --shots
/// takes a picture it reports text that doesn't fit the place it is drawn in, which no check of the controls can see.</summary>
internal static class TextDraw
{
    /// <summary>Tests: called with each text that is cut off.</summary>
    [ThreadStatic] public static Action<string> CutOff;

    public static void Draw(Graphics g, string text, Font font, Rectangle r, Color color, TextFormatFlags flags)
    {
        TextRenderer.DrawText(g, text, font, r, color, flags);
        if (CutOff == null || string.IsNullOrEmpty(text) || (flags & TextFormatFlags.NoClipping) != 0) return;
        bool wraps = (flags & TextFormatFlags.WordBreak) != 0, shortens = (flags & TextFormatFlags.EndEllipsis) != 0;
        var need = TextRenderer.MeasureText(g, text, font, wraps ? new Size(r.Width, int.MaxValue) : Size.Empty, flags | TextFormatFlags.NoPadding);
        int slack = Dpi.S(2);
        if (need.Height > r.Height + slack || (!shortens && need.Width > r.Width + slack)) CutOff($"drawn text \"{text}\" is cut: needs {need}, has {r.Size}");
    }

    public static void Draw(Graphics g, string text, Font font, Point at, Color color, TextFormatFlags flags)
    {
        TextRenderer.DrawText(g, text, font, at, color, flags);
        if (CutOff == null || string.IsNullOrEmpty(text)) return;
        var need = new Rectangle(at, TextRenderer.MeasureText(g, text, font, Size.Empty, flags));
        var room = Rectangle.Ceiling(g.VisibleClipBounds);
        int slack = Dpi.S(2);
        if (!room.Contains(at)) return;   // scrolled out of view, such as the rulers of a card that is zoomed in
        if (need.Right > room.Right + slack || need.Bottom > room.Bottom + slack) CutOff($"drawn text \"{text}\" runs out of its control: {need} in {room}");
    }
}
