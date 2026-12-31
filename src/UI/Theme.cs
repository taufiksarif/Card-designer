using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace CardStudio.UI;

/// <summary>
/// Look and feel, brought over from TeamWork's "glass" style: translucent rounded panels over a softly blurred colour
/// backdrop, pill buttons, segment bars and a title bar in the window's colour. Five themes as in TeamWork: System,
/// Light, Dark, and the two gradient themes Sunset (dark) and Sunrise (light), which use a purple (bottom left) to
/// orange (top right) backdrop and the brand accents #7000BD, #C4456A and #F06A0B. Custom controls read the palette when they paint;
/// <see cref="Apply"/> colours the standard controls; switching themes re-themes every open window.
/// </summary>
public static class Theme
{
    public enum Mode { System, Light, Dark, Sunset, Sunrise }

    public static Mode ParseMode(string name) => (name ?? "").Trim().ToLowerInvariant() switch
    {
        "tke" => Mode.Sunset,
        "tkelight" => Mode.Sunrise,
        var n => Enum.TryParse<Mode>(n, true, out var m) && Enum.IsDefined(m) ? m : Mode.System,
    };
    public static Mode Preference { get; private set; } = Mode.System;
    public static bool Dark { get; private set; }
    public static bool Gradient { get; private set; }
    public static event Action Changed;

    static Color P(Color light, Color dark, Color sunrise, Color sunset) => Gradient ? (Dark ? sunset : sunrise) : Dark ? dark : light;
    static Color C(int r, int g, int b) => Color.FromArgb(r, g, b);

    // ── palette (TeamWork's) ──
    public static Color Window => P(C(0xF3, 0xF5, 0xF9), C(0x16, 0x17, 0x1C), C(0xF8, 0xF2, 0xF6), C(0x1A, 0x12, 0x20));      // dialogs
    public static Color Surface => P(C(0xFF, 0xFF, 0xFF), C(0x1E, 0x1F, 0x25), C(0xFF, 0xFF, 0xFF), C(0x22, 0x17, 0x28));     // solid cards, lists
    public static Color Panel => Surface;
    public static Color Input => P(C(0xFF, 0xFF, 0xFF), C(0x26, 0x27, 0x2E), C(0xFF, 0xFF, 0xFF), C(0x2B, 0x1F, 0x31));
    public static Color Text => Dark ? C(0xF2, 0xF2, 0xF5) : C(0x1D, 0x1D, 0x1F);
    public static Color Muted => P(C(0x6E, 0x6E, 0x76), C(0x9C, 0x9C, 0xA6), C(0x6C, 0x60, 0x72), C(0xB4, 0xA2, 0xBC));
    /// <summary>Accent for text, icons, focus rings and outlines.</summary>
    public static Color Accent => P(C(0x0A, 0x7A, 0xF5), C(0x3D, 0x9B, 0xFF), C(0x70, 0x00, 0xBD), C(0xF0, 0x6A, 0x0B));
    public static Color AccentDeep => P(C(0x00, 0x5F, 0xD8), C(0x1F, 0x6F, 0xE0), C(0x58, 0x00, 0x9A), C(0xC4, 0x45, 0x6A));
    /// <summary>A solid accent fill under white text.</summary>
    public static Color AccentFill => Gradient ? (Dark ? C(0xC4, 0x45, 0x6A) : C(0x70, 0x00, 0xBD)) : Accent;
    /// <summary>Primary buttons and selected items: the brand purple to magenta (gradient themes; white text is too faint on the orange), else the accent.</summary>
    public static Color FillFrom => Gradient ? C(0x70, 0x00, 0xBD) : Accent;
    public static Color FillTo => Gradient ? C(0xC4, 0x45, 0x6A) : AccentDeep;
    public static float FillAngle => Gradient ? 0f : 90f;
    public static Color Line => P(C(0xE2, 0xE5, 0xEB), C(0x30, 0x31, 0x39), C(0xEC, 0xE0, 0xEA), C(0x3C, 0x2C, 0x42));
    /// <summary>Selected rows and toggles (soft).</summary>
    public static Color AccentSoft => P(C(0xD5, 0xE7, 0xFF), C(0x1F, 0x3B, 0x63), C(0xFD, 0xE0, 0xC8), C(0x5E, 0x2C, 0x14));
    /// <summary>Text on <see cref="AccentSoft"/> (a switched-on button): the accent, but plain text in Sunset, where orange on brown is too faint.</summary>
    public static Color OnAccentSoft => Gradient && Dark ? Text : Accent;
    /// <summary>The strip behind the rulers' numbers: denser over the bright gradients, so the numbers stay readable.</summary>
    public static Color RulerFill => Color.FromArgb(Gradient ? 200 : Dark ? 120 : 170, Surface);
    /// <summary>The selection outline on the card.</summary>
    public static Color Selection => Accent;
    public static Color Warn => Dark ? C(0x45, 0x37, 0x17) : C(0xFF, 0xF0, 0xD2);
    public static Color WarnText => Dark ? C(0xF2, 0xD4, 0x8A) : C(0x6B, 0x4A, 0x00);
    public static Color Danger => Dark ? C(0xFF, 0x6B, 0x60) : C(0xD7, 0x26, 0x1E);
    public static Color DangerBg => Dark ? C(0x4A, 0x1F, 0x1F) : C(0xFF, 0xE1, 0xDE);
    public static Color Success => Dark ? C(0x4A, 0xD6, 0x6D) : C(0x1E, 0x9E, 0x45);
    public static Color SuccessBg => Dark ? C(0x17, 0x3D, 0x26) : C(0xD9, 0xF5, 0xE1);
    public static Color GlassFill => P(Color.FromArgb(150, 255, 255, 255), Color.FromArgb(120, 44, 47, 58), Color.FromArgb(150, 255, 251, 253), Color.FromArgb(125, 34, 18, 40));
    public static Color GlassFillStrong => P(Color.FromArgb(185, 255, 255, 255), Color.FromArgb(165, 34, 36, 45), Color.FromArgb(190, 255, 251, 253), Color.FromArgb(170, 28, 15, 33));
    public static Color GlassEdge => Dark ? Color.FromArgb(70, 255, 255, 255) : Color.FromArgb(230, 255, 255, 255);
    public static Color GlassOutline => Dark ? Color.FromArgb(120, 0, 0, 0) : Color.FromArgb(28, 20, 40, 80);
    public static Color Hover => Dark ? Color.FromArgb(40, 255, 255, 255) : Color.FromArgb(22, 20, 60, 120);
    public static Color Pressed => Dark ? Color.FromArgb(72, 255, 255, 255) : Color.FromArgb(44, 20, 60, 120);
    public static Color OnAccent => Color.White;
    /// <summary>The colour under the backdrop (and the main window's title bar).</summary>
    public static Color Backdrop => P(C(0xEE, 0xF2, 0xF8), C(0x0E, 0x10, 0x15), C(0xF3, 0xE6, 0xF0), C(0x2B, 0x14, 0x31));

    public const float PressDepth = 1.25f;
    /// <summary>The press effect: the shape shrinks a little and moves down half a step, as if pushed in.</summary>
    public static RectangleF PressInset(RectangleF r) { float d = Dpi.S(PressDepth); return new RectangleF(r.X + d, r.Y + d * 1.4f, r.Width - 2 * d, r.Height - 2 * d); }

    // ── fonts (Windows 11 "Segoe UI Variable", falling back to Segoe UI, as in TeamWork) ──
    static readonly bool hasVariable = FontFamily.Families.Any(f => f.Name == "Segoe UI Variable Text");
    public static readonly Font UiFont = hasVariable ? new Font("Segoe UI Variable Text", 9.5f * Dpi.Boost) : new Font("Segoe UI", 9f * Dpi.Boost);
    public static readonly Font Bold = hasVariable ? new Font("Segoe UI Variable Text Semibold", 9.5f * Dpi.Boost) : new Font("Segoe UI Semibold", 9f * Dpi.Boost);
    public static readonly Font Small = hasVariable ? new Font("Segoe UI Variable Small", 8f * Dpi.Boost) : new Font("Segoe UI", 8f * Dpi.Boost);
    public static readonly Font SmallBold = hasVariable ? new Font("Segoe UI Variable Small Semibol", 8f * Dpi.Boost) : new Font("Segoe UI Semibold", 8f * Dpi.Boost);
    public static readonly Font Heading = hasVariable ? new Font("Segoe UI Variable Display Semib", 13f * Dpi.Boost) : new Font("Segoe UI Semibold", 12.5f * Dpi.Boost);
    public static readonly Font Title = hasVariable ? new Font("Segoe UI Variable Display Semib", 17f * Dpi.Boost) : new Font("Segoe UI Semibold", 15f * Dpi.Boost);
    public static readonly Font Eyebrow = new("Segoe UI Semibold", 7f * Dpi.Boost);
    public static readonly Font Glyph9 = new("Segoe UI Symbol", 9f * Dpi.Boost), Glyph12 = new("Segoe UI Symbol", 12f * Dpi.Boost), Glyph16 = new("Segoe UI Symbol", 16f * Dpi.Boost), Emoji8 = new("Segoe UI Emoji", 8f * Dpi.Boost);
    public static readonly Font Brand = new("Segoe UI Semibold", 13f * Dpi.Boost), BrandLight = new("Segoe UI", 13f * Dpi.Boost);

    // ── mode ──
    public static void Init(Mode pref)
    {
        Preference = pref;
        Gradient = pref is Mode.Sunset or Mode.Sunrise;
        Dark = pref is Mode.Sunset or Mode.Dark || pref == Mode.System && SystemPrefersDark();
        Native.AllowDarkApp(Dark);
    }

    /// <summary>Switches the theme and re-themes every open window.</summary>
    public static void SetPreference(Mode pref)
    {
        Init(pref);
        foreach (Form f in Application.OpenForms.Cast<Form>().ToList()) { (f as GlassForm)?.SmoothChange(); Apply(f); }
        Changed?.Invoke();
    }

    static bool SystemPrefersDark()
    {
        try
        {
            using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return k?.GetValue("AppsUseLightTheme") is int v && v == 0;
        }
        catch { return false; }
    }

    public static string ModeName(Mode m) => m switch
    {
        Mode.System => "Same as Windows", Mode.Sunset => "Sunset (dark gradient)", Mode.Sunrise => "Sunrise (light gradient)", _ => m.ToString(),
    };

    // ── painting helpers ──
    public static GraphicsPath Round(RectangleF r, float radius)
    {
        var path = new GraphicsPath();
        float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        if (d <= 1) { path.AddRectangle(r); return path; }
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    /// <summary>Paints a frosted glass panel: soft shadow, translucent fill, top sheen, light rim.</summary>
    public static void PaintGlass(Graphics g, RectangleF r, float radius, bool strong = false, Color? tint = null, bool shadow = true)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        if (shadow)
            for (int i = 1; i <= 4; i++)
            {
                using var sp = Round(new RectangleF(r.X - i * 0.5f, r.Y + i, r.Width + i, r.Height + i * 0.5f), radius + i);
                using var sb = new SolidBrush(Color.FromArgb(Dark ? 22 : 9, 0, 10, 40));
                g.FillPath(sb, sp);
            }
        using var path = Round(r, radius);
        using (var fb = new SolidBrush(tint ?? (strong ? GlassFillStrong : GlassFill))) g.FillPath(fb, path);
        var sheenRect = new RectangleF(r.X, r.Y, r.Width, Math.Max(2, r.Height * 0.55f));
        using (var sheen = new LinearGradientBrush(sheenRect, Color.FromArgb(Dark ? 26 : 70, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), 90f))
        { var st = g.Save(); g.SetClip(path); g.FillRectangle(sheen, sheenRect); g.Restore(st); }
        using (var outline = new Pen(GlassOutline, 1f)) g.DrawPath(outline, path);
        var inner = RectangleF.Inflate(r, -1, -1);
        using var ip = Round(inner, Math.Max(0, radius - 1));
        using var rim = new LinearGradientBrush(new RectangleF(inner.X, inner.Y - 1, inner.Width, inner.Height + 2), GlassEdge, Color.FromArgb(Dark ? 10 : 60, 255, 255, 255), 90f);
        using var rimPen = new Pen(rim, 1f);
        g.DrawPath(rimPen, ip);
    }

    /// <summary>The accent gradient fill of primary buttons and selected items, with a sheen.</summary>
    public static void PaintFill(Graphics g, RectangleF r, float radius, bool hover = false, bool down = false, bool enabled = true, int alpha = 255)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var c1 = FillFrom; var c2 = FillTo;
        if (!enabled) { c1 = Color.FromArgb(120, c1); c2 = Color.FromArgb(120, c2); }
        else if (down) c1 = c2;
        else if (hover) c1 = ControlPaint.Light(c1, 0.15f);
        if (alpha < 255) { c1 = Color.FromArgb(Math.Min(alpha, c1.A), c1); c2 = Color.FromArgb(Math.Min(alpha, c2.A), c2); }
        using var path = Round(r, radius);
        using (var b = new LinearGradientBrush(r, c1, c2, FillAngle)) g.FillPath(b, path);
        using var sheen = new LinearGradientBrush(new RectangleF(r.X, r.Y, r.Width, r.Height / 2 + 1), Color.FromArgb(60, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), 90f);
        var st = g.Save(); g.SetClip(path); g.FillRectangle(sheen, r.X, r.Y, r.Width, r.Height / 2); g.Restore(st);
    }

    // ── applying the theme to a control tree ──

    /// <summary>Themes a window or control and everything inside it.</summary>
    public static void Apply(Control root)
    {
        if (root is Form f)
        {
            f.BackColor = f is MainForm ? Backdrop : Window;
            f.ForeColor = Text;
            Native.StyleWindow(f);
        }
        ApplyTree(root);
        root.Invalidate(true);
    }

    static void ApplyTree(Control c)
    {
        foreach (Control child in c.Controls) { Style(child); ApplyTree(child); }
    }

    static void Style(Control c)
    {
        switch (c)
        {
            case GlassCard or SurfaceCard or BackdropPanel or FlatButton or Segmented or ColorWell or GlassScroll: c.Invalidate(); break;
            case LinkLabel ll: ll.LinkColor = Accent; ll.ActiveLinkColor = AccentDeep; ll.VisitedLinkColor = Accent; ll.BackColor = Color.Transparent; break;
            case Caption cap: cap.BackColor = Color.Transparent; cap.ForeColor = cap.Role switch { Caption.Kind.Muted => Muted, Caption.Kind.Accent => Accent, Caption.Kind.Danger => Danger, _ => Text }; break;
            case LayerList: c.BackColor = Surface; c.ForeColor = Text; Native.DarkScroll(c); break;
            case ListView lv: lv.BackColor = Surface; lv.ForeColor = Text; Native.DarkScroll(lv, "ItemsView"); break;
            case TrackBar: c.BackColor = SolidBehind(c); break;
            case TextBox t: t.BackColor = Input; t.ForeColor = Text; if (t.Multiline) Native.DarkScroll(t); break;
            case ComboBox cb: cb.BackColor = Input; cb.ForeColor = Text; cb.FlatStyle = FlatStyle.Standard; Native.DarkScroll(cb, "CFD"); break;
            case NumericUpDown n: n.BackColor = Input; n.ForeColor = Text; n.BorderStyle = BorderStyle.FixedSingle; break;
            case ListBox lb: lb.BackColor = Surface; lb.ForeColor = Text; Native.DarkScroll(lb); break;
            case DataGridView grid: StyleGrid(grid); break;
            case Label or CheckBox or RadioButton: c.BackColor = Color.Transparent; c.ForeColor = Text; break;
            case PictureBox pb: pb.BackColor = Color.White; break;
            case SidePanel: c.BackColor = Color.Transparent; c.Invalidate(); break;
            case ScrollableControl sc when sc.AutoScroll: sc.BackColor = SolidBehind(sc); Native.DarkScroll(sc); break;
            case System.Windows.Forms.Panel or FlowLayoutPanel or TableLayoutPanel: c.BackColor = Color.Transparent; c.ForeColor = Text; break;
        }
    }

    /// <summary>A table in the theme's colours: plain rows on the surface, a quiet header, the accent for the selection.</summary>
    public static void StyleGrid(DataGridView g)
    {
        g.BackgroundColor = Surface;
        g.GridColor = Line;
        g.BorderStyle = BorderStyle.None;
        g.EnableHeadersVisualStyles = false;
        g.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
        g.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.Single;
        var cell = g.DefaultCellStyle;
        cell.BackColor = Surface; cell.ForeColor = Text;
        cell.SelectionBackColor = AccentSoft; cell.SelectionForeColor = Text;
        g.AlternatingRowsDefaultCellStyle.BackColor = Mix(Surface, Line, 0.35);
        g.AlternatingRowsDefaultCellStyle.SelectionBackColor = AccentSoft;
        g.AlternatingRowsDefaultCellStyle.SelectionForeColor = Text;
        var head = g.ColumnHeadersDefaultCellStyle;
        head.BackColor = Window; head.ForeColor = Muted;
        head.SelectionBackColor = Window; head.SelectionForeColor = Muted;
        g.RowHeadersDefaultCellStyle.BackColor = Window;
        g.RowHeadersDefaultCellStyle.SelectionBackColor = AccentSoft;
        foreach (DataGridViewColumn c in g.Columns)
            if (c.ReadOnly) { c.DefaultCellStyle.ForeColor = Muted; c.DefaultCellStyle.SelectionForeColor = Muted; }
        Native.DarkScroll(g);
        foreach (var bar in g.Controls.OfType<ScrollBar>()) Native.DarkScroll(bar);   // a table's bars are controls of their own
        g.Invalidate();
    }

    static Color Mix(Color a, Color b, double t) =>
        Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));

    /// <summary>An opaque colour close to what is behind a control (for the few controls that can't be see-through).</summary>
    static Color SolidBehind(Control c)
    {
        for (var p = c.Parent; p != null; p = p.Parent)
        {
            if (p is SurfaceCard) return Surface;
            if (p is GlassCard gc) return Blend(gc.Strong ? GlassFillStrong : GlassFill, Backdrop);
            if (p is Form f) return f.BackColor;
        }
        return Window;
    }
    internal static Color Blend(Color top, Color under)
    {
        float a = top.A / 255f;
        return Color.FromArgb((int)(top.R * a + under.R * (1 - a)), (int)(top.G * a + under.G * (1 - a)), (int)(top.B * a + under.B * (1 - a)));
    }
}

/// <summary>
/// Display scaling, as in TeamWork: windows are laid out in 100 % pixels and then scaled once by <see cref="Scale"/>
/// (positions and sizes; fonts are in points, so Windows already draws them larger). Hand-drawn controls use
/// <see cref="S(int)"/> for their own measurements. CARDSTUDIO_SCALE (e.g. 1.5) pretends a scale for tests on a 100 %
/// screen; then <see cref="Boost"/> also enlarges the theme's fonts, as Windows would.
/// </summary>
public static class Dpi
{
    static float? f, real;
    /// <summary>The screen's scale: 1 at 100 %, 1.5 at 150 %.</summary>
    public static float F => f ??= Override() ?? Real;
    static float Real => real ??= Read();
    static float? Override() =>
        float.TryParse(Environment.GetEnvironmentVariable("CARDSTUDIO_SCALE"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) && v is >= 1 and <= 3 ? v : null;
    static float Read() { try { using var g = Graphics.FromHwnd(IntPtr.Zero); return Math.Max(1f, g.DpiX / 96f); } catch { return 1f; } }
    /// <summary>How much larger the theme's fonts are made than Windows already makes them (1 except in tests).</summary>
    public static float Boost => F / Real;
    public static int S(int v) => (int)Math.Round(v * F);
    public static float S(float v) => v * F;
    public static Size S(Size s) => new(S(s.Width), S(s.Height));
    /// <summary>A width measured from text, back in 100 % pixels (before the window is scaled).</summary>
    public static int Unscale(int v) => (int)Math.Round(v / F);

    /// <summary>Scales a control's position and size, and everything in it, once.</summary>
    public static void Scale(Control c)
    {
        ShrinkToContent(c);
        if (F != 1f) c.Scale(new SizeF(F, F));
    }

    /// <summary>A panel that measures itself must be able to shrink too (WinForms lets it only grow): its texts have this
    /// screen's size already, so scaling makes it too big and it would stay so.</summary>
    static void ShrinkToContent(Control c)
    {
        if (c is FlowLayoutPanel { AutoSize: true } or TableLayoutPanel { AutoSize: true }) ((Panel)c).AutoSizeMode = AutoSizeMode.GrowAndShrink;
        foreach (Control child in c.Controls) ShrinkToContent(child);
    }

    /// <summary>Scales a finished window: its contents and its client size, kept on the screen.</summary>
    public static void ScaleForm(Form form)
    {
        if (F == 1f) return;
        var client = form.ClientSize;
        // Anchors are held while the parts are scaled and the window takes its full scaled size, so they measure
        // their distances from the right edges; then a window too tall for the screen is capped, and the parts
        // anchored to its bottom (a footer, a list) follow.
        var anchors = form.Controls.Cast<Control>().ToDictionary(c => c, c => c.Anchor);
        foreach (var c in anchors.Keys) c.Anchor = AnchorStyles.Top | AnchorStyles.Left;
        foreach (var c in anchors.Keys) Scale(c);
        form.ClientSize = new Size(S(client.Width), S(client.Height));
        foreach (var (c, a) in anchors) c.Anchor = a;
        var area = Screen.PrimaryScreen.WorkingArea;
        form.ClientSize = new Size(Math.Min(S(client.Width), area.Width - 16), Math.Min(S(client.Height), area.Height - 40));
    }
}

static class Native
{
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int val, int size);
    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] static extern int SetWindowTheme(IntPtr h, string app, string idList);
    [DllImport("uxtheme.dll", EntryPoint = "#135")] static extern int SetPreferredAppMode(int mode);
    [DllImport("uxtheme.dll", EntryPoint = "#136")] static extern void FlushMenuThemes();
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern bool RedrawWindow(IntPtr h, IntPtr rect, IntPtr rgn, uint flags);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] static extern IntPtr GetWindowLongPtr(IntPtr h, int i);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] static extern IntPtr SetWindowLongPtr(IntPtr h, int i, IntPtr v);

    public static void AllowDarkApp(bool dark) { try { SetPreferredAppMode(dark ? 2 : 3); FlushMenuThemes(); } catch { } }

    public static void StyleWindow(Form f)
    {
        void Do()
        {
            try
            {
                int dark = Theme.Dark ? 1 : 0;
                DwmSetWindowAttribute(f.Handle, 20, ref dark, 4);                    // immersive dark title bar
                int corner = 2; DwmSetWindowAttribute(f.Handle, 33, ref corner, 4);   // rounded corners
                int caption = ColorRef(f.BackColor); DwmSetWindowAttribute(f.Handle, 35, ref caption, 4);
                int text = ColorRef(Theme.Text); DwmSetWindowAttribute(f.Handle, 36, ref text, 4);
                int border = ColorRef(Theme.Dark ? Color.FromArgb(0x33, 0x35, 0x3D) : Color.FromArgb(0xD5, 0xDA, 0xE2));
                DwmSetWindowAttribute(f.Handle, 34, ref border, 4);
            }
            catch { }
        }
        if (f.IsHandleCreated) Do(); else f.HandleCreated += (s, e) => Do();
    }
    static int ColorRef(Color c) => c.R | (c.G << 8) | (c.B << 16);

    public const int WS_EX_COMPOSITED = 0x02000000;
    public static void SetExStyle(IntPtr h, int flag, bool on)
    {
        long ex = GetWindowLongPtr(h, -20).ToInt64();
        long next = on ? ex | (uint)flag : ex & ~(long)(uint)flag;
        if (next != ex) SetWindowLongPtr(h, -20, new IntPtr(next));
    }

    /// <summary>Runs a change with painting paused on a control, then repaints it once.</summary>
    public static void Frozen(Control c, Action change)
    {
        if (!c.IsHandleCreated) { change(); return; }
        SendMessage(c.Handle, 0x000B, IntPtr.Zero, IntPtr.Zero);
        try { change(); }
        finally
        {
            SendMessage(c.Handle, 0x000B, (IntPtr)1, IntPtr.Zero);
            RedrawWindow(c.Handle, IntPtr.Zero, IntPtr.Zero, 0x0001 | 0x0004 | 0x0080 | 0x0100 | 0x0400);
        }
    }

    [StructLayout(LayoutKind.Sequential)] struct ScrollInfo { public int Size, Mask, Min, Max, Page, Pos, TrackPos; }
    [DllImport("user32.dll")] static extern int SetScrollInfo(IntPtr window, int bar, ref ScrollInfo info, bool redraw);
    static void NoRange(Control c, int bar) { var i = new ScrollInfo { Size = Marshal.SizeOf<ScrollInfo>(), Mask = 1 /* SIF_RANGE */ }; SetScrollInfo(c.Handle, bar, ref i, true); }

    public static void DarkScroll(Control c, string kind = "Explorer")
    {
        void Do()
        {
            if (c is ScrollableControl s)
            {
                // Windows looks at the scroll range again when it gets new colours. WinForms leaves the old range there
                // when a bar goes, and the bar came back and stayed.
                if (!s.HorizontalScroll.Visible) NoRange(s, 0);
                if (!s.VerticalScroll.Visible) NoRange(s, 1);
            }
            try { SetWindowTheme(c.Handle, Theme.Dark ? "DarkMode_" + kind : kind == "CFD" ? null : "Explorer", null); } catch { }
        }
        if (c.IsHandleCreated) Do(); else c.HandleCreated += (s, e) => Do();
    }
}

/// <summary>
/// Base for every Card Studio window, as in TeamWork. Off-screen drawing (WS_EX_COMPOSITED) shows a whole change
/// in one go, so the stacked see-through glass panels never flicker. It is on while something changes — the window
/// opening or resizing, a theme change, and every click or key press in the window (whatever it changes: the
/// properties panel, the layer list, a dialog) — and off again 0.4 s after the last one, so long drags on the card
/// stay fast.
/// </summary>
public class GlassForm : Form, IMessageFilter
{
    bool composited = true, filtering;
    readonly System.Windows.Forms.Timer settle = new() { Interval = 400 };

    public GlassForm()
    {
        Font = Theme.UiFont;
        settle.Tick += (s, e) => { settle.Stop(); SetComposited(false); };
        Shown += (s, e) => { Settle(); if (!filtering) { Application.AddMessageFilter(this); filtering = true; } };
        Resize += (s, e) => { if (IsHandleCreated && Visible) SmoothChange(); };
    }

    protected override CreateParams CreateParams
    {
        get { var cp = base.CreateParams; if (composited) cp.ExStyle |= Native.WS_EX_COMPOSITED; return cp; }
    }

    /// <summary>Draws the next changes off screen (no flicker), then returns to fast drawing.</summary>
    public void SmoothChange() { SetComposited(true); Settle(); }
    void Settle() { settle.Stop(); settle.Start(); }
    void SetComposited(bool on)
    {
        if (on == composited) return;
        composited = on;
        if (IsHandleCreated) Native.SetExStyle(Handle, Native.WS_EX_COMPOSITED, on);
    }

    /// <summary>True while the window draws off screen (for tests).</summary>
    public bool IsComposited => composited;

    /// <summary>The user manual's topic for this window: F1 opens the manual there.</summary>
    public virtual string HelpTopic => "start";

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.F1) { Manual.Open(this, HelpTopic); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    // Mouse presses and releases, double-clicks, wheel and key presses anywhere in this window.
    const int WM_KEYDOWN = 0x0100, WM_SYSKEYDOWN = 0x0104, WM_LBUTTONDOWN = 0x0201, WM_LBUTTONUP = 0x0202, WM_LBUTTONDBLCLK = 0x0203,
              WM_RBUTTONDOWN = 0x0204, WM_RBUTTONUP = 0x0205, WM_MOUSEWHEEL = 0x020A;
    public bool PreFilterMessage(ref Message m)
    {
        if (m.Msg is WM_KEYDOWN or WM_SYSKEYDOWN or WM_LBUTTONDOWN or WM_LBUTTONUP or WM_LBUTTONDBLCLK or WM_RBUTTONDOWN or WM_RBUTTONUP or WM_MOUSEWHEEL
            && IsHandleCreated && Visible)
        {
            var target = Control.FromChildHandle(m.HWnd);
            if (target != null && target.FindForm() == this) SmoothChange();
        }
        return false;   // the message goes on as usual
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { if (filtering) Application.RemoveMessageFilter(this); settle.Dispose(); }
        base.Dispose(disposing);
    }
}

/// <summary>Softly blurred colour backdrop the glass panels sit on (TeamWork's).</summary>
public class BackdropPanel : Panel
{
    Bitmap cache; Size cacheSize; bool cacheDark, cacheGradient;
    public BackdropPanel() { SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true); }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        if (Width <= 0 || Height <= 0) return;
        if (cache == null || cacheSize != Size || cacheDark != Theme.Dark || cacheGradient != Theme.Gradient) Render();
        e.Graphics.DrawImageUnscaled(cache, 0, 0);
    }

    /// <summary>The brand colours behind the glass, purple (bottom left) to orange (top right): as they are (Sunset), or
    /// washed with 65 % white (Sunrise) so dark text stays readable.</summary>
    internal static Color[] GradientStops(bool dark) => dark
        ? new[] { Color.FromArgb(0x70, 0x00, 0xBD), Color.FromArgb(0xC4, 0x45, 0x6A), Color.FromArgb(0xF0, 0x6A, 0x0B) }
        : new[] { Color.FromArgb(0xCD, 0xA6, 0xE8), Color.FromArgb(0xEA, 0xBE, 0xCB), Color.FromArgb(0xFA, 0xCB, 0xAA) };

    void Render()
    {
        cache?.Dispose();
        cacheSize = Size; cacheDark = Theme.Dark; cacheGradient = Theme.Gradient;
        int sw = Math.Max(8, Width / 8), sh = Math.Max(8, Height / 8);
        using var small = new Bitmap(sw, sh);
        using (var g = Graphics.FromImage(small))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            if (Theme.Gradient)
            {
                using var lg = new LinearGradientBrush(new Point(0, sh), new Point(sw, 0), Color.Black, Color.Black)
                {
                    InterpolationColors = new ColorBlend
                    {
                        Colors = GradientStops(Theme.Dark),
                        Positions = new[] { 0f, 0.5f, 1f },
                    },
                };
                g.FillRectangle(lg, 0, 0, sw, sh);
            }
            else
            {
                g.Clear(Theme.Backdrop);
                var blobs = Theme.Dark
                    ? new[] { (0.10f, 0.05f, 0.55f, Color.FromArgb(120, 29, 78, 216)), (0.92f, 0.15f, 0.50f, Color.FromArgb(95, 109, 40, 217)),
                              (0.35f, 0.95f, 0.55f, Color.FromArgb(90, 14, 116, 144)), (0.95f, 0.92f, 0.45f, Color.FromArgb(55, 180, 83, 9)) }
                    : new[] { (0.10f, 0.05f, 0.55f, Color.FromArgb(150, 125, 179, 255)), (0.92f, 0.15f, 0.50f, Color.FromArgb(120, 185, 165, 255)),
                              (0.35f, 0.95f, 0.55f, Color.FromArgb(120, 143, 227, 215)), (0.95f, 0.92f, 0.45f, Color.FromArgb(110, 255, 200, 168)) };
                foreach (var (x, y, r, col) in blobs)
                {
                    float rad = r * Math.Max(sw, sh);
                    using var path = new GraphicsPath();
                    path.AddEllipse(x * sw - rad, y * sh - rad, rad * 2, rad * 2);
                    using var pb = new PathGradientBrush(path) { CenterColor = col, SurroundColors = new[] { Color.FromArgb(0, col) } };
                    g.FillPath(pb, path);
                }
            }
        }
        cache = new Bitmap(Width, Height);
        using var gg = Graphics.FromImage(cache);
        gg.InterpolationMode = InterpolationMode.HighQualityBicubic;
        gg.PixelOffsetMode = PixelOffsetMode.HighQuality;
        gg.DrawImage(small, new Rectangle(-4, -4, Width + 8, Height + 8));
    }

    protected override void Dispose(bool disposing) { if (disposing) cache?.Dispose(); base.Dispose(disposing); }
}

/// <summary>Rounded translucent ("frosted") panel. Children are laid out inside its Padding.</summary>
public class GlassCard : Panel
{
    /// <summary>How many times it painted (tests).</summary>
    public int Paints;
    public float Radius { get; set; } = 16;
    public bool Strong { get; set; }
    public Func<Color?> TintOf { get; set; }
    public bool Shadow { get; set; } = true;
    public GlassCard()
    {
        SetStyle(ControlStyles.SupportsTransparentBackColor | ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        BackColor = Color.Transparent; Padding = new Padding(12);
    }
    // The card's finished look (what is behind it plus the glass), drawn once: every see-through field and label on
    // the card repaints the card behind itself, so without this one scroll step of the properties panel drew the
    // glass and the backdrop some 30 times and scrolling flickered.
    Bitmap look;
    (Size size, Point at, Size parent, Theme.Mode theme, bool dark, Color? tint, bool strong, bool shadow, float radius) lookKey;

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        if (Width <= 0 || Height <= 0) return;
        var key = (Size, Location, Parent?.Size ?? Size.Empty, Theme.Preference, Theme.Dark, TintOf?.Invoke(), Strong, Shadow, Dpi.S(Radius));
        if (look == null || !key.Equals(lookKey))
        {
            look?.Dispose();
            look = new Bitmap(Width, Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(look))
            {
                if (Parent != null)
                {
                    // What the parent shows behind the card, as WinForms paints a see-through control's background.
                    g.TranslateTransform(-Left, -Top);
                    using var pe = new PaintEventArgs(g, Bounds);
                    InvokePaintBackground(Parent, pe);
                    InvokePaint(Parent, pe);
                    g.ResetTransform();
                }
                Theme.PaintGlass(g, new RectangleF(3, 2, Width - 7, Height - 8), key.Item9, Strong, key.Item6, Shadow);
            }
            lookKey = key;
        }
        var r = Rectangle.Intersect(e.ClipRectangle, ClientRectangle);
        if (r.Width > 0 && r.Height > 0) e.Graphics.DrawImage(look, r, r, GraphicsUnit.Pixel);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Paints++;
        base.OnPaint(e);
    }

    protected override void Dispose(bool disposing) { if (disposing) look?.Dispose(); base.Dispose(disposing); }
}

/// <summary>Rounded opaque card for lists (so they blend in with no square corners).</summary>
public class SurfaceCard : Panel
{
    public float Radius { get; set; } = 14;
    public bool Shadow { get; set; } = true;
    public SurfaceCard()
    {
        SetStyle(ControlStyles.SupportsTransparentBackColor | ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        BackColor = Color.Transparent; Padding = new Padding(8);
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
        var r = new RectangleF(3, 2, Width - 7, Height - 8);
        if (Shadow)
            for (int i = 1; i <= 4; i++)
            {
                using var sp = Theme.Round(new RectangleF(r.X - i * 0.5f, r.Y + i, r.Width + i, r.Height + i * 0.5f), Dpi.S(Radius) + i);
                using var sb = new SolidBrush(Color.FromArgb(Theme.Dark ? 22 : 9, 0, 10, 40));
                g.FillPath(sb, sp);
            }
        using var path = Theme.Round(r, Dpi.S(Radius));
        using (var b = new SolidBrush(Theme.Surface)) g.FillPath(b, path);
        using (var p = new Pen(Theme.GlassOutline)) g.DrawPath(p, path);
        base.OnPaint(e);
    }
}

/// <summary>
/// A see-through scrolling area (TeamWork's GlassScroll): the content moves under a thin overlay bar that widens on
/// hover, so the glass behind shows through instead of a grey system scroll bar.
/// </summary>
public class GlassScroll : Panel
{
    readonly Control inner;
    int offset, dragY = -1, dragOffset;
    bool hoverBar;

    public GlassScroll(Control content)
    {
        SetStyle(ControlStyles.SupportsTransparentBackColor | ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        BackColor = Color.Transparent;
        inner = content;
        inner.Dock = DockStyle.None;
        inner.Location = Point.Empty;
        Controls.Add(inner);
        inner.SizeChanged += (s, e) => Fit();
    }

    protected override CreateParams CreateParams
    {
        get { var cp = base.CreateParams; cp.ExStyle |= Native.WS_EX_COMPOSITED; return cp; }
    }

    int BarW => Dpi.S(10);
    int Max => Math.Max(0, inner.Height - Height);
    public bool Scrollable => Max > 0;
    public int Offset => offset;

    protected override void OnResize(EventArgs e) { base.OnResize(e); Fit(); }

    void Fit()
    {
        var w = Math.Max(0, Width - (Scrollable ? BarW : 0));
        if (inner.Width != w) inner.Width = w;
        SetOffset(offset);
        Invalidate();
    }

    /// <summary>Back to the top without painting on the spot (the window paints the change with everything else).</summary>
    public void ScrollToTop() { if (offset == 0 && inner.Top == 0) return; offset = 0; inner.Top = 0; Invalidate(true); }

    /// <summary>Scrolls just enough to show a control inside the content.</summary>
    public void ShowControl(Control c)
    {
        var r = inner.RectangleToClient(c.RectangleToScreen(c.ClientRectangle));   // in content coordinates
        if (r.Top < offset) SetOffset(r.Top - Dpi.S(8));
        else if (r.Bottom > offset + Height) SetOffset(r.Bottom - Height + Dpi.S(8));
    }

    /// <summary>After the content moved (wheel, bar): hide tooltips, which would stay behind or pop up for whatever slides under the pointer.</summary>
    public event Action Scrolled;

    /// <summary>Where the pointer was when a panel last scrolled. While it hasn't moved since, buttons sliding under it
    /// don't light up (one lighting up and going dark again as each passes looked like flicker); they do once it moves.</summary>
    static Point scrolledAt = new(int.MinValue, int.MinValue);
    public static bool PointerStillSinceScroll => Cursor.Position == scrolledAt;

    void SetOffset(int v)
    {
        v = Math.Clamp(v, 0, Max);
        if (v == offset && inner.Top == -v) return;
        if (v != offset) { scrolledAt = Cursor.Position; Scrolled?.Invoke(); }
        offset = v;
        if (IsHandleCreated && Visible) Native.Frozen(this, () => inner.Top = -v);
        else { inner.Top = -v; Invalidate(true); }
    }

    public void Wheel(int delta) { if (Scrollable) SetOffset(offset - delta * Dpi.S(40) / 120); }
    protected override void OnMouseWheel(MouseEventArgs e)
    {
        Wheel(e.Delta);
        if (Scrollable && e is HandledMouseEventArgs h) h.Handled = true;
        base.OnMouseWheel(e);
    }

    public void Reveal(Control c)
    {
        if (!Scrollable || c.Parent != inner) return;
        if (c.Top < offset) SetOffset(c.Top);
        else if (c.Bottom > offset + Height) SetOffset(c.Bottom - Height);
    }

    RectangleF Thumb()
    {
        float track = Height - Dpi.S(8);
        float h = Math.Max(Dpi.S(28), track * Height / Math.Max(1, inner.Height));
        float y = Dpi.S(4) + (Max == 0 ? 0 : (track - h) * offset / Max);
        float w = hoverBar || dragY >= 0 ? Dpi.S(7f) : Dpi.S(4f);
        return new RectangleF(Width - Dpi.S(2f) - w, y, w, h);
    }

    bool OverBar(Point p) => Scrollable && p.X >= Width - BarW;

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (dragY >= 0)
        {
            float track = Height - Dpi.S(8) - Thumb().Height;
            if (track > 0) SetOffset(dragOffset + (int)((e.Y - dragY) * Max / track));
        }
        var over = OverBar(e.Location);
        if (over != hoverBar) { hoverBar = over; Invalidate(); }
        base.OnMouseMove(e);
    }
    protected override void OnMouseLeave(EventArgs e) { if (dragY < 0 && hoverBar) { hoverBar = false; Invalidate(); } base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left && OverBar(e.Location))
        {
            var t = Thumb();
            if (e.Y >= t.Top && e.Y <= t.Bottom) { dragY = e.Y; dragOffset = offset; Capture = true; }
            else SetOffset(offset + (e.Y < t.Top ? -Height : Height) * 3 / 4);
            Invalidate();
        }
        base.OnMouseDown(e);
    }
    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (dragY >= 0) { dragY = -1; Capture = false; hoverBar = OverBar(e.Location); Invalidate(); }
        base.OnMouseUp(e);
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (!Scrollable) return;
        var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
        var t = Thumb();
        if (hoverBar || dragY >= 0)
            using (var track = new SolidBrush(Theme.Hover))
            using (var tp = Theme.Round(new RectangleF(t.X, Dpi.S(4f), t.Width, Height - Dpi.S(8f)), t.Width / 2))
                g.FillPath(track, tp);
        var a = dragY >= 0 ? 200 : hoverBar ? 160 : 110;
        using var b = new SolidBrush(Color.FromArgb(a, Theme.Muted));
        using var path = Theme.Round(t, t.Width / 2);
        g.FillPath(b, path);
    }
}

/// <summary>A see-through area with an optional edge line (dividers and plain areas on glass).</summary>
public class SidePanel : Panel
{
    public AnchorStyles Edges;
    public SidePanel()
    {
        SetStyle(ControlStyles.SupportsTransparentBackColor | ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        BackColor = Color.Transparent;
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using var pen = new Pen(Theme.Line);
        var r = ClientRectangle;
        if (Edges.HasFlag(AnchorStyles.Right)) e.Graphics.DrawLine(pen, r.Right - 1, 0, r.Right - 1, r.Bottom);
        if (Edges.HasFlag(AnchorStyles.Left)) e.Graphics.DrawLine(pen, 0, 0, 0, r.Bottom);
        if (Edges.HasFlag(AnchorStyles.Bottom)) e.Graphics.DrawLine(pen, 0, r.Bottom - 1, r.Right, r.Bottom - 1);
        if (Edges.HasFlag(AnchorStyles.Top)) e.Graphics.DrawLine(pen, 0, 0, r.Right, 0);
    }
}

/// <summary>A label in one of the theme's text roles.</summary>
public class Caption : Label
{
    public enum Kind { Normal, Muted, Accent, Danger }
    public Kind Role;
    public Caption(string text, Font font = null, Kind role = Kind.Normal)
    {
        Text = text; Font = font ?? Theme.UiFont; Role = role; AutoSize = true; BackColor = Color.Transparent;
        UseMnemonic = false;
        DoubleBuffered = true;   // a text change repaints the glass behind it in one go
    }
}

/// <summary>
/// TeamWork's GlassButton look: a glass pill (default), a filled accent pill with a sheen (Primary), or a segment
/// inside a <see cref="Segmented"/> bar (selected: a raised pill). It sinks in while held down.
/// </summary>
public class FlatButton : Control
{
    public bool Primary, Toggle, Checked, Quiet = true, Danger;
    internal bool Segment;          // drawn as a segment of a Segmented bar
    public string Icon;             // drawn above the text when the button is tall, else before it
    public Font IconFont;
    bool hover, down;
    static readonly Font DefaultIcon = new("Segoe UI Symbol", 13f * Dpi.Boost);

    public FlatButton(string text, string icon = null)
    {
        Text = text; Icon = icon; Font = Theme.UiFont;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor | ControlStyles.Selectable, true);
        BackColor = Color.Transparent;
        Cursor = Cursors.Hand;
        TabStop = true;
        // sized in 100 % pixels (text measured at the screen's scale is scaled back): the window scales it once later
        Size = new Size(Math.Max(34, Dpi.Unscale(TextRenderer.MeasureText(text ?? "", Font).Width) + (icon != null ? 34 : 26)), 32);
    }

    public void FitWidth(int padding = 26) =>
        Width = Dpi.Unscale(TextRenderer.MeasureText(Text ?? "", Font).Width) + padding + (Icon != null && Height < 40 ? Dpi.Unscale(TextRenderer.MeasureText(Icon, IconFont ?? Font).Width) + 4 : 0);

    protected override void OnMouseEnter(EventArgs e) { if (!GlassScroll.PointerStillSinceScroll) { hover = true; Invalidate(); } base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { if (hover || down) Invalidate(); hover = false; if (!Capture) down = false; base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { down = true; Invalidate(); } base.OnMouseDown(e); }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (!hover && !GlassScroll.PointerStillSinceScroll && ClientRectangle.Contains(e.Location)) { hover = true; Invalidate(); }
        if (Capture && (MouseButtons & MouseButtons.Left) != 0) { bool d = ClientRectangle.Contains(e.Location); if (d != down) { down = d; Invalidate(); } }
        base.OnMouseMove(e);
    }
    protected override void OnMouseUp(MouseEventArgs e) { down = false; Invalidate(); base.OnMouseUp(e); }
    // Windows raises Click before MouseUp: lift (and draw) first, so a button that opens a dialog doesn't stay pressed behind it
    protected override void OnClick(EventArgs e) { if (down) { down = false; Invalidate(); Update(); } base.OnClick(e); }
    protected override void OnEnabledChanged(EventArgs e) { down = false; Invalidate(); base.OnEnabledChanged(e); }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { down = false; Invalidate(); base.OnLostFocus(e); }
    protected override void OnTextChanged(EventArgs e) { Invalidate(); base.OnTextChanged(e); }
    protected override bool IsInputKey(Keys keyData) => keyData is Keys.Space or Keys.Enter || base.IsInputKey(keyData);
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode is Keys.Space or Keys.Enter) { e.Handled = true; OnClick(EventArgs.Empty); }
        base.OnKeyDown(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var rest = new RectangleF(1, 1, Width - 3, Height - 3);
        bool pressed = down && Enabled;
        var r = pressed ? Theme.PressInset(rest) : rest;
        int dy = pressed ? 1 : 0;
        float rad = Segment || Height < Dpi.S(40) ? r.Height / 2 : Dpi.S(12f);
        Color fore;
        if (Primary)
        {
            if (!pressed)
                using (var shadow = new SolidBrush(Color.FromArgb(Theme.Dark ? 60 : 40, Theme.AccentDeep)))
                { using var sp = Theme.Round(new RectangleF(r.X, r.Y + 1.5f, r.Width, r.Height), rad); g.FillPath(shadow, sp); }
            Theme.PaintFill(g, r, rad, hover, down, Enabled);
            fore = Color.FromArgb(Enabled ? 255 : 170, Theme.OnAccent);
        }
        else if (Segment)
        {
            if (Checked)
            {
                using (var sh = new SolidBrush(Color.FromArgb(Theme.Dark ? 60 : 25, 0, 0, 0))) { using var sp = Theme.Round(new RectangleF(r.X, r.Y + 1, r.Width, r.Height), rad); g.FillPath(sh, sp); }
                using var path = Theme.Round(r, rad);
                using var b = new SolidBrush(Theme.Dark ? Color.FromArgb(235, 70, 74, 88) : Theme.Surface);
                g.FillPath(b, path);
            }
            else if (hover || pressed)
            {
                using var path = Theme.Round(r, rad);
                using var b = new SolidBrush(pressed ? Theme.Pressed : Theme.Hover);
                g.FillPath(b, path);
            }
            fore = !Enabled ? Theme.Muted : Checked ? Theme.Text : Theme.Muted;
        }
        else if (Quiet && !Toggle)
        {
            // a borderless tool button: glass appears on hover
            if (hover || pressed)
                Theme.PaintGlass(g, r, rad, strong: true, shadow: false, tint: pressed ? (Theme.Dark ? Color.FromArgb(150, 60, 64, 78) : Color.FromArgb(200, 225, 232, 245)) : null);
            fore = Enabled ? (Danger ? Theme.Danger : Theme.Text) : Theme.Muted;
        }
        else
        {
            Theme.PaintGlass(g, r, rad, strong: true, shadow: false,
                tint: Toggle && Checked ? Color.FromArgb(Theme.Dark ? 200 : 230, Theme.AccentSoft)
                    : pressed ? (Theme.Dark ? Color.FromArgb(150, 60, 64, 78) : Color.FromArgb(200, 225, 232, 245))
                    : hover ? (Theme.Dark ? Color.FromArgb(170, 54, 58, 70) : Color.FromArgb(235, 255, 255, 255)) : null);
            fore = !Enabled ? Theme.Muted : Danger ? Theme.Danger : Toggle && Checked ? Theme.OnAccentSoft : Theme.Text;
        }
        if (Focused && ShowFocusCues && Enabled)
        {
            using var fp = new Pen(Color.FromArgb(150, Theme.Accent), 1.6f);
            using var path = Theme.Round(RectangleF.Inflate(r, -0.5f, -0.5f), rad);
            g.DrawPath(fp, path);
        }
        var flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
        if (Segment) flags |= TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis;   // the bold selected text needs a little more room
        var font = Segment && Checked ? Theme.Bold : Font;
        if (Icon != null && Height >= Dpi.S(40))
        {
            TextRenderer.DrawText(g, Icon, IconFont ?? DefaultIcon, new Rectangle(0, Dpi.S(3) + dy, Width, Height - Dpi.S(18)), Primary ? fore : Enabled ? Theme.Accent : Theme.Muted, flags);
            TextRenderer.DrawText(g, Text, Theme.Small, new Rectangle(0, Height - Dpi.S(19) + dy, Width, Dpi.S(15)), fore, flags);
        }
        else if (Icon != null && !string.IsNullOrEmpty(Text))
        {
            var iconFont = IconFont ?? Font;
            int iw = TextRenderer.MeasureText(Icon, iconFont, Size.Empty, TextFormatFlags.NoPadding).Width, tw = TextRenderer.MeasureText(Text, font, Size.Empty, TextFormatFlags.NoPadding).Width;
            int x = (Width - iw - tw - 6) / 2;
            TextRenderer.DrawText(g, Icon, iconFont, new Rectangle(x, dy, iw + 2, Height), fore, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
            TextRenderer.DrawText(g, Text, font, new Rectangle(x + iw + 6, dy, tw + 4, Height), fore, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
        }
        else TextRenderer.DrawText(g, Icon ?? Text, Icon != null ? IconFont ?? Font : font, new Rectangle(0, dy, Width, Height), fore, flags);
    }
}

/// <summary>TeamWork's SegmentBar look: a glass pill track holding segments; the chosen one is a raised pill.
/// One is chosen, or several with <see cref="Multi"/>.</summary>
public class Segmented : FlowLayoutPanel
{
    public readonly List<FlatButton> Buttons = new();
    public event Action<int> Picked;
    public bool Multi;
    const int Pad = 3;
    public Segmented(params string[] labels)
    {
        SetStyle(ControlStyles.SupportsTransparentBackColor | ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        AutoSize = false; WrapContents = false; Margin = Padding.Empty; Padding = new Padding(Pad); BackColor = Color.Transparent;
        for (int i = 0; i < labels.Length; i++)
        {
            int index = i;
            var b = new FlatButton(labels[i]) { Toggle = true, Segment = true, Quiet = false, Margin = Padding.Empty, Height = 28 };
            b.Click += (s, e) => { if (!Multi) Select(index); Picked?.Invoke(index); };
            b.SizeChanged += (s, e) => Fit();
            Buttons.Add(b);
            Controls.Add(b);
        }
        Fit();
    }
    /// <summary>Sizes the bar to its segments (known before layout, so callers can stack it).</summary>
    void Fit() => Size = new Size(Buttons.Sum(b => b.Width) + 2 * Pad, (Buttons.Count == 0 ? 28 : Buttons.Max(b => b.Height)) + 2 * Pad);
    public int Value { get => Buttons.FindIndex(b => b.Checked); set => Select(value); }
    public void Select(int index) { for (int i = 0; i < Buttons.Count; i++) { Buttons[i].Checked = i == index; Buttons[i].Invalidate(); } }
    protected override void OnPaint(PaintEventArgs e)
    {
        Theme.PaintGlass(e.Graphics, new RectangleF(0.5f, 0.5f, Width - 2, Height - 2), (Height - 2) / 2f, strong: true, shadow: false);
        base.OnPaint(e);
    }
}

/// <summary>A colour well on glass: shows a colour and opens the colour picker on click.</summary>
public class ColorWell : Control
{
    Color color = Color.White;
    bool hover;
    public event Action<Color> ColorPicked;
    /// <summary>Brand colours (#rrggbb): the custom colours of every colour picker, kept in the settings.</summary>
    public static List<string> Brand = new();
    public static event Action BrandChanged;
    static int Bgr(Color c) => c.R | (c.G << 8) | (c.B << 16);
    static Color FromBgr(int v) => Color.FromArgb(v & 255, (v >> 8) & 255, (v >> 16) & 255);
    public ColorWell()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor | ControlStyles.Selectable, true);
        BackColor = Color.Transparent; Size = new Size(46, 30); Cursor = Cursors.Hand; TabStop = true;
    }
    public Color Value { get => color; set { color = value; Invalidate(); } }
    protected override void OnClick(EventArgs e)
    {
        base.OnClick(e);
        if (e is MouseEventArgs me && me.Button != MouseButtons.Left) return;   // right-click is for other things
        var custom = Brand.Select(h => Bgr(Model.Colors.Parse(h, Color.White))).Concat(Enumerable.Repeat(0xFFFFFF, 16)).Take(16).ToArray();
        using var dlg = new ColorDialog { Color = color, FullOpen = true, AnyColor = true, CustomColors = custom };
        if (dlg.ShowDialog(FindForm()) != DialogResult.OK) return;
        var brand = dlg.CustomColors.Where(v => (v & 0xFFFFFF) != 0xFFFFFF).Select(v => Model.Colors.Hex(FromBgr(v))).ToList();
        if (!brand.SequenceEqual(Brand)) { Brand = brand; BrandChanged?.Invoke(); }   // custom colours added in the picker become brand colours
        Value = dlg.Color;
        ColorPicked?.Invoke(color);
    }
    protected override bool IsInputKey(Keys keyData) => keyData is Keys.Space or Keys.Enter || base.IsInputKey(keyData);
    protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode is Keys.Space or Keys.Enter) { e.Handled = true; OnClick(EventArgs.Empty); } base.OnKeyDown(e); }
    protected override void OnMouseEnter(EventArgs e) { if (!GlassScroll.PointerStillSinceScroll) { hover = true; Invalidate(); } base.OnMouseEnter(e); }
    protected override void OnMouseMove(MouseEventArgs e) { if (!hover && !GlassScroll.PointerStillSinceScroll) { hover = true; Invalidate(); } base.OnMouseMove(e); }
    protected override void OnMouseLeave(EventArgs e) { if (hover) Invalidate(); hover = false; base.OnMouseLeave(e); }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        var r = new RectangleF(1, 1, Width - 3, Height - 3);
        Theme.PaintGlass(g, r, r.Height / 2, strong: true, shadow: false, tint: hover ? (Theme.Dark ? Color.FromArgb(170, 54, 58, 70) : Color.FromArgb(235, 255, 255, 255)) : null);
        var inner = RectangleF.Inflate(r, -4, -4);
        using var ip = Theme.Round(inner, inner.Height / 2);
        using var fill = new SolidBrush(Enabled ? color : Theme.Line);
        g.FillPath(fill, ip);
        using var edge = new Pen(Color.FromArgb(50, 0, 0, 0));
        g.DrawPath(edge, ip);
        if (Focused)
        {
            using var fp = new Pen(Color.FromArgb(150, Theme.Accent), 1.6f);
            using var path = Theme.Round(r, r.Height / 2);
            g.DrawPath(fp, path);
        }
    }
}

/// <summary>A glass slider (zoom): a pill track filled with the accent up to a round thumb.</summary>
public class GlassSlider : Control
{
    int min = 0, max = 100, value = 50;
    bool drag, hover;
    public int Step = 5;
    public event EventHandler ValueChanged;
    public GlassSlider()
    {
        SetStyle(ControlStyles.SupportsTransparentBackColor | ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        BackColor = Color.Transparent; Height = 24; Cursor = Cursors.Hand; TabStop = true;
    }
    public int Minimum { get => min; set { min = value; Value = this.value; } }
    public int Maximum { get => max; set { max = value; Value = this.value; } }
    public int Value
    {
        get => value;
        set { int v = Math.Clamp(value, min, Math.Max(min, max)); if (v == this.value) return; this.value = v; Invalidate(); ValueChanged?.Invoke(this, EventArgs.Empty); }
    }
    float Pos => max == min ? 0 : (float)(value - min) / (max - min);
    RectangleF Track => new(Dpi.S(8f), Height / 2f - Dpi.S(2.5f), Width - Dpi.S(16f), Dpi.S(5f));
    void SetFrom(int x) { var t = Track; float f = Math.Clamp((x - t.X) / t.Width, 0, 1); Value = (int)Math.Round((min + f * (max - min)) / Step) * Step; }
    protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { drag = true; Capture = true; Focus(); SetFrom(e.X); } base.OnMouseDown(e); }
    protected override void OnMouseMove(MouseEventArgs e) { if (drag) SetFrom(e.X); base.OnMouseMove(e); }
    protected override void OnMouseUp(MouseEventArgs e) { drag = false; Capture = false; Invalidate(); base.OnMouseUp(e); }
    protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseWheel(MouseEventArgs e) { Value += Math.Sign(e.Delta) * Step; if (e is HandledMouseEventArgs h) h.Handled = true; base.OnMouseWheel(e); }
    protected override bool IsInputKey(Keys k) => k is Keys.Left or Keys.Right or Keys.Up or Keys.Down || base.IsInputKey(k);
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode is Keys.Left or Keys.Down) { Value -= Step; e.Handled = true; }
        if (e.KeyCode is Keys.Right or Keys.Up) { Value += Step; e.Handled = true; }
        base.OnKeyDown(e);
    }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
        var t = Track;
        using (var path = Theme.Round(t, t.Height / 2)) using (var b = new SolidBrush(Theme.Dark ? Color.FromArgb(70, 255, 255, 255) : Color.FromArgb(40, 20, 40, 80))) g.FillPath(b, path);
        var filled = new RectangleF(t.X, t.Y, Math.Max(t.Height, t.Width * Pos), t.Height);
        Theme.PaintFill(g, filled, t.Height / 2);
        float cx = t.X + t.Width * Pos, cy = Height / 2f, r = Dpi.S(drag || hover ? 8f : 7f);
        using (var sh = new SolidBrush(Color.FromArgb(Theme.Dark ? 90 : 45, 0, 10, 40))) g.FillEllipse(sh, cx - r, cy - r + 1.5f, 2 * r, 2 * r);
        using (var b = new SolidBrush(Theme.Dark ? Color.FromArgb(0xE8, 0xE9, 0xEE) : Color.White)) g.FillEllipse(b, cx - r, cy - r, 2 * r, 2 * r);
        using (var p = new Pen(Focused ? Theme.Accent : Theme.GlassOutline, Focused ? 1.6f : 1f)) g.DrawEllipse(p, cx - r, cy - r, 2 * r, 2 * r);
    }
}

/// <summary>Wheel handling shared by <see cref="NumBox"/> and <see cref="ChoiceBox"/>.</summary>
static class WheelGuard
{
    public const int WM_MOUSEWHEEL = 0x020A;
    /// <summary>A wheel turn over a field that isn't being edited scrolls the panel it sits in (or nothing), instead
    /// of changing the field: scrolling past a Width or Angle field must never change the design.</summary>
    public static bool Redirect(Control c, ref Message m)
    {
        if (m.Msg != WM_MOUSEWHEEL || c.ContainsFocus) return false;
        int delta = (short)((long)m.WParam >> 16 & 0xFFFF);
        for (var p = c.Parent; p != null; p = p.Parent)
            if (p is GlassScroll gs) { gs.Wheel(delta); break; }
        m.Result = IntPtr.Zero;
        return true;
    }
}

/// <summary>A number field that only reacts to the mouse wheel while it is being edited.</summary>
public class NumBox : NumericUpDown
{
    protected override void WndProc(ref Message m) { if (!WheelGuard.Redirect(this, ref m)) base.WndProc(ref m); }
    protected override void OnMouseWheel(MouseEventArgs e)
    {
        if (!ContainsFocus) { if (e is HandledMouseEventArgs h) h.Handled = true; return; }
        base.OnMouseWheel(e);
    }
}

/// <summary>A drop-down that only reacts to the mouse wheel while it is being edited. One that can be typed in keeps what
/// was typed: with suggestions on, Windows completes the text to a known name and marks it all whenever the box gets
/// another size or other colours.</summary>
public class ChoiceBox : ComboBox
{
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr window, uint which);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SendMessage(IntPtr window, int message, IntPtr w, string text);
    const int WM_SETTEXT = 0xC, WM_WINDOWPOSCHANGED = 0x47, WM_THEMECHANGED = 0x31A;
    bool restoring;
    bool Typeable => DropDownStyle != ComboBoxStyle.DropDownList && IsHandleCreated;

    protected override void WndProc(ref Message m)
    {
        if (WheelGuard.Redirect(this, ref m)) return;
        if (m.Msg is not (WM_WINDOWPOSCHANGED or WM_THEMECHANGED) || restoring || !Typeable) { base.WndProc(ref m); return; }
        var text = base.Text; int start = SelectionStart, length = SelectionLength;
        base.WndProc(ref m);
        if (!Focused) start = length = 0;
        if (base.Text == text && SelectionStart == start && SelectionLength == length) return;
        restoring = true;
        // straight to the edit box inside: setting Text looks the name up in the list and takes its spelling
        try { if (base.Text != text) SendMessage(GetWindow(Handle, 5 /* GW_CHILD */), WM_SETTEXT, IntPtr.Zero, text); Select(start, length); }
        finally { restoring = false; }
    }

    protected override void OnTextChanged(EventArgs e)
    {
        if (restoring) return;   // to everyone else the text never changed
        if (Focused && Typeable) DarkList.Look();
        base.OnTextChanged(e);
    }

    // only the box someone is in may have marked text
    public override string Text { get => base.Text; set { base.Text = value; Unmark(); } }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Unmark(); }
    void Unmark() { if (Typeable && !Focused && SelectionLength > 0) Select(0, 0); }

    // again each time Windows makes the box anew
    protected override void OnHandleCreated(EventArgs e) { Native.DarkScroll(this, "CFD"); base.OnHandleCreated(e); Unmark(); }
}
