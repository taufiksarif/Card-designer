using CardStudio.UI;

namespace CardStudio;

/// <summary>Checks from the glass-interface skill: texts and buttons that don't fit their place (used by --shots on every
/// window it takes), and the contrast of text on every theme's own colours (used by --selftest).</summary>
internal static class SelfTestFit
{
    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "GetWindowLongW")] static extern int GetWindowLong(IntPtr window, int index);
    /// <summary>The bar Windows really shows (style WS_HSCROLL): it can stay when the panel says there is none.</summary>
    static bool HasSidewaysBar(Control c) => c.IsHandleCreated && (GetWindowLong(c.Handle, -16) & 0x00100000) != 0;

    /// <summary>What is cut off in a window that is open (it may be off screen).</summary>
    public static List<string> CutOff(Control window)
    {
        var list = new List<string>();
        int slack = Dpi.S(2);
        static string Short(string s) { s = (s ?? "").Replace("\r", "").Replace("\n", " / "); return s.Length > 60 ? s[..60] + "…" : s; }
        static int Wide(string text, Font font) => TextRenderer.MeasureText(text, font, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine).Width;
        static bool Shows(Control c) => c is Label or FlatButton or TextBoxBase or ComboBox or NumericUpDown or Segmented or ColorWell;
        void Walk(Control c, bool scrolls)
        {
            if (!c.Visible) return;
            string at = $"{c.GetType().Name} \"{Short(c is TextBoxBase or DataGridView ? "" : c.Text)}\"";
            // outside its panel, which doesn't scroll
            if (Shows(c) && !scrolls && c.Parent is { } p && c.Width > 0 && (c is not Label || c.Text != "") &&
                (c.Right > p.ClientSize.Width + slack || c.Bottom > p.ClientSize.Height + slack || c.Left < -slack || c.Top < -slack))
                list.Add($"{at} is outside its panel: {c.Bounds} in {p.ClientSize}");
            // text longer than its own box
            if (c is Label { AutoEllipsis: false } and not LinkLabel && c.Text != "")
            {
                var inner = c.ClientSize - c.Padding.Size;
                var need = TextRenderer.MeasureText(c.Text, c.Font, new Size(Math.Max(1, inner.Width + slack), int.MaxValue), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
                if (need.Height > inner.Height + Dpi.S(4) || need.Width > inner.Width + Dpi.S(8)) list.Add($"{at} is cut: needs {need}, has {inner}");
            }
            if (c is FlatButton b && !string.IsNullOrEmpty(b.Text))
            {
                bool above = b.Icon != null && b.Height >= Dpi.S(40);
                int need = Wide(b.Text, above ? Theme.Small : b.Segment ? Theme.Bold : b.Font) + (b.Icon != null && !above ? Wide(b.Icon, b.IconFont ?? b.Font) + 6 : 0);
                if (need > b.Width) list.Add($"{at} is cut: needs {need}, has {b.Width}");
            }
            if (c is ComboBox { DropDownStyle: ComboBoxStyle.DropDownList } box && box.Text != "")
            {
                int need = Wide(box.Text, box.Font) + SystemInformation.VerticalScrollBarWidth;
                if (need > box.Width + Dpi.S(4)) list.Add($"{at} is cut: needs {need}, has {box.Width}");
            }
            // two controls on top of each other
            if (c is Panel or Form && c is not FlowLayoutPanel and not TableLayoutPanel)
            {
                var parts = c.Controls.Cast<Control>().Where(x => x.Visible && x.Dock == DockStyle.None && x.Width > 0 && Shows(x) && (x is not Label || x.Text != "")).ToList();
                for (int i = 0; i < parts.Count; i++)
                    for (int k = i + 1; k < parts.Count; k++)
                        if (Rectangle.Intersect(parts[i].Bounds, parts[k].Bounds) is var o && o.Width > Dpi.S(3) && o.Height > Dpi.S(4))
                            list.Add($"{parts[i].GetType().Name} \"{Short(parts[i].Text)}\" and {parts[k].GetType().Name} \"{Short(parts[k].Text)}\" are on top of each other");
            }
            if (c is DataGridView g)
            {
                foreach (DataGridViewColumn col in g.Columns)   // a heading wraps between words, so its longest word must fit
                    if (col.Visible && g.ColumnHeadersVisible && col.HeaderText != "" &&
                        col.HeaderText.Split(' ').Max(w => Wide(w, g.ColumnHeadersDefaultCellStyle.Font ?? g.Font)) is var w && w > col.Width)
                        list.Add($"heading \"{col.HeaderText}\" needs {w}, has {col.Width}");
                return;
            }
            if (c is TextBoxBase or ComboBox or UpDownBase or ListControl) return;
            if (c is ScrollableControl { AutoScroll: true } s)
            {
                if (s.HorizontalScroll.Visible || HasSidewaysBar(s)) list.Add($"{at} scrolls sideways: {s.DisplayRectangle.Width} in {s.ClientSize.Width}");
                var last = s.Controls.Cast<Control>().Where(x => x.Visible && x.Dock == DockStyle.None).Select(x => x.Bottom).DefaultIfEmpty(0).Max();
                if (last > s.DisplayRectangle.Bottom + slack && last > s.ClientSize.Height) list.Add($"{at} doesn't scroll to its end: {last} of {s.DisplayRectangle.Bottom}");
            }
            foreach (Control x in c.Controls) Walk(x, c is ScrollableControl { AutoScroll: true } or Segmented);
        }
        Walk(window, false);
        return list.Distinct().ToList();
    }

    static double Light(Color c)
    {
        static double Part(byte v) { double s = v / 255.0; return s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4); }
        return 0.2126 * Part(c.R) + 0.7152 * Part(c.G) + 0.0722 * Part(c.B);
    }
    internal static double Contrast(Color a, Color b) { double x = Light(a), y = Light(b); return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05); }

    /// <summary>Text and fill pairs below 4.5:1, in the theme that is on now. The plain themes' blue is left out where it is
    /// the glass-interface palette's own choice (white on it, and blue text, are about 3:1 to 4:1).</summary>
    public static List<string> Faint()
    {
        var list = new List<string>();
        void Pair(string name, Color text, Color under) { var c = Contrast(text, under); if (c < 4.5) list.Add($"{Theme.Preference}: {name} {c:0.00}"); }
        foreach (var (name, under) in new[] { ("window", Theme.Window), ("surface", Theme.Surface), ("input", Theme.Input) })
        {
            Pair("text on " + name, Theme.Text, under);
            Pair("muted text on " + name, Theme.Muted, under);
            if (Theme.Gradient) Pair("accent on " + name, Theme.Accent, under);
        }
        Pair("text on a selected row", Theme.Text, Theme.AccentSoft);
        Pair("text on a warning", Theme.WarnText, Theme.Warn);
        var behind = Theme.Gradient ? BackdropPanel.GradientStops(Theme.Dark) : new[] { Theme.Backdrop };
        foreach (var b in behind)
        {
            Pair($"text on glass over #{b.R:X2}{b.G:X2}{b.B:X2}", Theme.Text, Theme.Blend(Theme.GlassFillStrong, b));
            Pair($"muted text on glass over #{b.R:X2}{b.G:X2}{b.B:X2}", Theme.Muted, Theme.Blend(Theme.GlassFillStrong, b));
            Pair($"ruler numbers over #{b.R:X2}{b.G:X2}{b.B:X2}", Theme.Muted, Theme.Blend(Theme.RulerFill, b));
        }
        if (Theme.Gradient)
        {
            Pair("white on a button's left end", Theme.OnAccent, Theme.FillFrom);
            Pair("white on a button's right end", Theme.OnAccent, Theme.FillTo);
            Pair("white on a ticked box", Theme.OnAccent, Theme.AccentFill);
            Pair("a switched-on button", Theme.OnAccentSoft, Theme.AccentSoft);
        }
        return list;
    }
}
