using System.Drawing.Drawing2D;
using CardStudio.Model;
using CardStudio.Render;

namespace CardStudio.UI;

/// <summary>
/// The card being designed.
/// <list type="bullet">
/// <item>Click to select; Shift or Ctrl + click adds or removes; drag on empty card space to select with a box.</item>
/// <item>Drag to move (Shift: straight; Alt: no snapping). Items snap to the card's edges and centre, the 3 mm safe
/// area and other items' edges and centres, with guide lines, and to equal spacing: the same gap as other items in
/// the row or column, or the middle between two items, marked with the gap in mm.</item>
/// <item>Handles resize one item (Shift on a corner keeps the proportions; edges snap too); the round handle rotates
/// (Shift: 15° steps). Moving and resizing work in the item's own turned frame.</item>
/// <item>Double-click text to type on the card; double-click a picture to frame it (drag the picture, wheel to zoom,
/// Enter or Escape to finish).</item>
/// <item>Ctrl + wheel zooms around the pointer (25–400 %); the wheel and Shift + wheel scroll a card larger than the
/// view; the middle button drags it.</item>
/// <item>Arrow keys nudge (Shift: 10), Delete removes, Escape deselects; right-click opens the item menu.</item>
/// </list>
/// </summary>
public class CardCanvas : Control
{
    public Project Project;
    public int Side;
    float zoom = 1;
    PointF pan;
    Element selected, hover;
    readonly List<Element> selection = new();
    public bool ShowSafeArea = true;
    public bool ShowGrid;
    /// <summary>Fill-in mode: only items marked as fields can be selected, and only their content changes.</summary>
    public bool FillIn;
    public event Action<PointF?> PointerMoved;       // the pointer's place on the card in mm (null: off the card)
    public event Action<Element> PictureRequested;   // fill-in mode: double-click on a photo field
    public const double SafeMm = 3;

    public event Action SelectionChanged;
    public event Action<string> Edited;            // a finished change: move, resize, rotate, nudge, crop, text
    public event Action Moving;                    // during a drag: position fields can follow
    public event Action AddTextRequested;
    public event Action DeleteRequested;
    public event Action<Point> ContextRequested;    // right-click (the selection is already updated)
    public event Action<float> ZoomChanged;         // Ctrl + wheel
    public event Action<Element, string> TextTyped; // typing on the card

    public CardCanvas()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable | ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;   // the glass backdrop shows around the card
        TabStop = true;
    }

    // ── Selection ──

    /// <summary>The item the properties panel shows: the only selected item, or the one clicked last.</summary>
    public Element Selected
    {
        get => selected;
        set => SetSelection(value == null ? Array.Empty<Element>() : new[] { value }, value);
    }
    public IReadOnlyList<Element> Selection => selection;

    public void SetSelection(IEnumerable<Element> items, Element primary = null)
    {
        var list = items.Where(e => e != null).Distinct().ToList();
        primary ??= list.LastOrDefault();
        if (list.Count == selection.Count && list.All(selection.Contains) && primary == selected) return;
        EndCrop();
        selection.Clear(); selection.AddRange(list);
        selected = primary;
        Invalidate();
        SelectionChanged?.Invoke();
    }

    public void ToggleSelected(Element el)
    {
        var list = selection.ToList();
        if (!list.Remove(el)) list.Add(el);
        SetSelection(list, list.Contains(el) ? el : list.LastOrDefault());
    }

    bool IsSelected(Element e) => selection.Contains(e);

    // ── Zoom and scrolling ──

    public const float MinZoom = 0.25f, MaxZoom = 4f;
    public float Zoom { get => zoom; set { zoom = Math.Clamp(value, MinZoom, MaxZoom); EndInlineEdit(); Invalidate(); } }

    /// <summary>The zoom that fits the whole card in the view, in 5 % steps.</summary>
    public float FitZoom()
    {
        var s = Card.CanvasSize(Project);
        float z = Math.Min((Width - 60 * Dpi) / (s.Width * Dpi), (Height - 60 * Dpi) / (s.Height * Dpi));
        return Math.Clamp((float)Math.Floor(z * 20) / 20, MinZoom, MaxZoom);
    }

    void ZoomAt(float newZoom, Point anchor)
    {
        newZoom = Math.Clamp((float)Math.Round(newZoom * 20) / 20, MinZoom, MaxZoom);
        if (Math.Abs(newZoom - zoom) < 0.001f) return;
        // keep the card point under the pointer in place
        var o = Origin;
        float ux = (anchor.X - o.X) / CardSize.Width, uy = (anchor.Y - o.Y) / CardSize.Height;
        zoom = newZoom;
        var size = CardSize;
        var centred = new PointF((Width - size.Width) / 2, (Height - size.Height) / 2);
        pan = new PointF(anchor.X - ux * size.Width - centred.X, anchor.Y - uy * size.Height - centred.Y);
        EndInlineEdit();
        Invalidate();
        ZoomChanged?.Invoke(zoom);
    }

    float Dpi => CardStudio.UI.Dpi.F;   // the same scale as the rest of the window
    SizeF CardSize { get { var s = Card.CanvasSize(Project); return new SizeF(s.Width * zoom * Dpi, s.Height * zoom * Dpi); } }

    /// <summary>The card's top-left corner: centred while it fits, else where it was scrolled to (kept in view).</summary>
    PointF Origin
    {
        get
        {
            var s = CardSize;
            float m = 24 * Dpi;
            float Axis(float client, float size, ref float p)
            {
                float centred = (client - size) / 2;
                if (size <= client - 2 * m) { p = 0; return (float)Math.Round(centred); }
                p = Math.Clamp(p, client - size - m - centred, m - centred);
                return (float)Math.Round(centred + p);
            }
            float px = pan.X, py = pan.Y;
            float x = Axis(Width, s.Width, ref px), y = Axis(Height, s.Height, ref py);
            pan = new PointF(px, py);
            return new PointF(x, y);
        }
    }
    bool Scrollable => CardSize.Width > Width - 48 * Dpi || CardSize.Height > Height - 48 * Dpi;
    float UnitX => CardSize.Width / (float)Card.W;
    float UnitY => CardSize.Height / (float)Card.H;

    // ── Geometry in screen pixels ──

    PointF Center(Element e) { var o = Origin; return new PointF(o.X + (float)(e.X + e.W / 2) * UnitX, o.Y + (float)(e.Y + e.H / 2) * UnitY); }
    SizeF Half(Element e) => new((float)e.W * UnitX / 2, (float)e.H * UnitY / 2);

    static PointF Rotate(PointF p, double deg)
    {
        double a = deg * Math.PI / 180, c = Math.Cos(a), s = Math.Sin(a);
        return new PointF((float)(p.X * c - p.Y * s), (float)(p.X * s + p.Y * c));
    }
    PointF ToLocal(Element e, Point screen) { var c = Center(e); return Rotate(new PointF(screen.X - c.X, screen.Y - c.Y), -e.Angle); }
    PointF ToScreen(Element e, PointF local) { var c = Center(e); var r = Rotate(local, e.Angle); return new PointF(c.X + r.X, c.Y + r.Y); }

    /// <summary>Where an element's centre, or one of its handles, is on screen (for tests).</summary>
    public Point PointOf(Element e, string handle = null) => Point.Round(handle == null ? Center(e) : handle == "rotate" ? ToScreen(e, RotateHandleLocal(e)) : ToScreen(e, HandleLocal(e, handle)));

    /// <summary>An element's box on screen, ignoring its turn.</summary>
    RectangleF ScreenBox(Element e) { var c = Center(e); var h = Half(e); return new RectangleF(c.X - h.Width, c.Y - h.Height, 2 * h.Width, 2 * h.Height); }

    /// <summary>The box around an element as drawn (its turned corners), in card units.</summary>
    static RectangleF TurnedBounds(Element e)
    {
        double a = e.Angle * Math.PI / 180, bw = Math.Abs(e.W * Math.Cos(a)) + Math.Abs(e.H * Math.Sin(a)), bh = Math.Abs(e.W * Math.Sin(a)) + Math.Abs(e.H * Math.Cos(a));
        return new RectangleF((float)(e.X + (e.W - bw) / 2), (float)(e.Y + (e.H - bh) / 2), (float)bw, (float)bh);
    }

    bool Hit(Element e, Point p, float slack = 2)
    {
        var l = ToLocal(e, p); var h = Half(e);
        return Math.Abs(l.X) <= h.Width + slack && Math.Abs(l.Y) <= h.Height + slack;
    }

    static readonly string[] HandleDirs = { "nw", "n", "ne", "e", "se", "s", "sw", "w" };
    PointF HandleLocal(Element e, string dir)
    {
        var h = Half(e);
        return new PointF(dir.Contains('w') ? -h.Width : dir.Contains('e') ? h.Width : 0, dir.Contains('n') ? -h.Height : dir.Contains('s') ? h.Height : 0);
    }
    PointF RotateHandleLocal(Element e) => new(0, -Half(e).Height - 22 * Dpi);

    bool SingleEditable => selection.Count == 1 && selected != null && !selected.Locked && cropping == null && !FillIn;

    string HandleAt(Point p)
    {
        if (!SingleEditable) return null;
        float r = 6 * Dpi;
        var rot = ToScreen(selected, RotateHandleLocal(selected));
        if (Dist(rot, p) <= r + 1) return "rotate";
        foreach (var dir in HandleDirs) if (Dist(ToScreen(selected, HandleLocal(selected, dir)), p) <= r) return dir;
        return null;
    }
    static float Dist(PointF a, Point b) => (float)Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    Element ElementAt(Point p)
    {
        var list = Project.Elements[Side];
        for (int i = list.Count - 1; i >= 0; i--) if (Hit(list[i], p)) return list[i];
        return null;
    }

    // ── The hint on an empty card ──

    const string PromptStar = "✦", PromptTitle = "Start your card design", PromptHint = "Add text, an image, or a QR code from the toolbar above.";
    const TextFormatFlags PromptFlags = TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak;

    /// <summary>Where the hint's lines and its button go: measured, so they fit at every display scaling. On a card that is
    /// small on screen the star goes first, then the hint, then the title (an empty rectangle: not shown).</summary>
    (Rectangle Star, Rectangle Title, Rectangle Hint, RectangleF Button) PromptLayout()
    {
        var o = Origin; var s = CardSize;
        int side = Dpis(10), width = Math.Max(1, (int)s.Width - 2 * side), left = (int)o.X + side;
        int High(string text, Font font) => TextRenderer.MeasureText(text, font, new Size(width, int.MaxValue), PromptFlags) is var m && m.Width <= width ? m.Height : 0;
        int star = High(PromptStar, Theme.Glyph16), title = High(PromptTitle, Theme.Bold), hint = High(PromptHint, Theme.Small);
        float w = 96 * Dpi, h = 30 * Dpi, gap = 14 * Dpi, room = s.Height - 2 * side;
        if (star + title + hint + gap + h > room) star = 0;
        if (title + hint + gap + h > room) hint = 0;
        if (title + gap + h > room) title = 0;
        int text = star + title + hint;
        float y = o.Y + (s.Height - (text > 0 ? text + gap : 0) - h) / 2;
        Rectangle Next(int high) { var r = high > 0 ? new Rectangle(left, (int)y, width, high) : Rectangle.Empty; y += high; return r; }
        var (a, b, c) = (Next(star), Next(title), Next(hint));
        return (a, b, c, new RectangleF(o.X + (s.Width - w) / 2, y + (text > 0 ? gap : 0), w, h));
    }
    static int Dpis(int v) => CardStudio.UI.Dpi.S(v);
    RectangleF AddTextButton => PromptLayout().Button;

    // ── Painting ──

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        if (Project == null) return;
        var o = Origin; var size = CardSize;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        for (int i = 6; i >= 1; i--)   // soft shadow
        {
            using var b = new SolidBrush(Color.FromArgb(Theme.Dark ? 14 : 7, 20, 40, 30));
            using var sp = Theme.Round(new RectangleF(o.X - i, o.Y - i + 5, size.Width + 2 * i, size.Height + 2 * i), 6 + i);
            g.FillPath(b, sp);
        }
        var state = g.Save();
        using (var clip = Theme.Round(new RectangleF(o.X, o.Y, size.Width, size.Height), 5 * Dpi)) g.SetClip(clip);
        g.TranslateTransform(o.X, o.Y);
        DrawCard(g, size);
        g.Restore(state);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var edge = new Pen(Theme.Dark ? Color.FromArgb(0x81, 0x98, 0x8a) : Color.FromArgb(0x9e, 0xaf, 0xa6)))
        using (var ep = Theme.Round(new RectangleF(o.X - 0.5f, o.Y - 0.5f, size.Width, size.Height), 5 * Dpi))
            g.DrawPath(edge, ep);

        if (ShowGrid) PaintGrid(g, o, size);
        PaintRulers(g, o, size);
        if (ShowSafeArea)
        {
            // the 3 mm safe area: keep important text inside it
            float mx = (float)(SafeMm / Project.Width) * size.Width, my = (float)(SafeMm / Project.Height) * size.Height;
            using var pen = new Pen(Color.FromArgb(110, Theme.Accent), 1) { DashStyle = DashStyle.Dot };
            g.DrawRectangle(pen, o.X + mx, o.Y + my, size.Width - 2 * mx, size.Height - 2 * my);
        }
        if (Project.Elements[Side].Count == 0) PaintEmptyPrompt(g);
        if (guidesX.Count + guidesY.Count > 0)
        {
            using var pen = new Pen(Color.FromArgb(220, 0xE0, 0x3E, 0x8C), 1) { DashStyle = DashStyle.Dash };
            foreach (var x in guidesX) g.DrawLine(pen, x, o.Y - 8 * Dpi, x, o.Y + size.Height + 8 * Dpi);
            foreach (var y in guidesY) g.DrawLine(pen, o.X - 8 * Dpi, y, o.X + size.Width + 8 * Dpi, y);
        }
        if (gapMarks.Count > 0) PaintGapMarks(g, o);
        if (FillIn) foreach (var el in Project.Elements[Side].Where(x => x.Field && !IsSelected(x))) Outline(g, el, Color.FromArgb(170, Theme.Accent), true);   // what staff can fill in
        if (hover != null && !IsSelected(hover) && !FillIn) Outline(g, hover, Color.FromArgb(150, Theme.Selection), false);
        foreach (var el in selection.Where(Project.Elements[Side].Contains))
            Outline(g, el, el == selected || selection.Count == 1 ? Theme.Selection : Color.FromArgb(190, Theme.Selection), el.Locked);
        if (SingleEditable && Project.Elements[Side].Contains(selected)) Handles(g, selected);
        if (cropping != null) PaintCropHint(g);
        if (marquee != null)
        {
            var r = marquee.Value;
            using var fill = new SolidBrush(Color.FromArgb(28, Theme.Selection));
            using var pen = new Pen(Color.FromArgb(200, Theme.Selection), 1) { DashStyle = DashStyle.Dash };
            g.FillRectangle(fill, r);
            g.DrawRectangle(pen, r.X, r.Y, r.Width, r.Height);
        }
        if (Scrollable) PaintScrollHints(g, o, size);
    }

    void PaintScrollHints(Graphics g, PointF o, SizeF size)
    {
        using var b = new SolidBrush(Color.FromArgb(110, Theme.Muted));
        if (size.Width > Width)
        {
            float w = Width * Width / size.Width, x = -o.X / size.Width * Width;
            using var p = Theme.Round(new RectangleF(x, Height - 6 * Dpi, w, 4 * Dpi), 2 * Dpi); g.FillPath(b, p);
        }
        if (size.Height > Height)
        {
            float h = Height * Height / size.Height, y = -o.Y / size.Height * Height;
            using var p = Theme.Round(new RectangleF(Width - 6 * Dpi, y, 4 * Dpi, h), 2 * Dpi); g.FillPath(b, p);
        }
    }

    void PaintEmptyPrompt(Graphics g)
    {
        var (star, title, hint, b) = PromptLayout();
        if (!star.IsEmpty) TextDraw.Draw(g, PromptStar, Theme.Glyph16, star, Theme.Accent, PromptFlags);
        if (!title.IsEmpty) TextDraw.Draw(g, PromptTitle, Theme.Bold, title, Color.FromArgb(0x1F, 0x2B, 0x28), PromptFlags);
        if (!hint.IsEmpty) TextDraw.Draw(g, PromptHint, Theme.Small, hint, Color.FromArgb(0x6F, 0x7E, 0x79), PromptFlags);
        Theme.PaintFill(g, b, b.Height / 2);
        TextDraw.Draw(g, "Add text", Theme.Bold, Rectangle.Round(b), Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
    }

    void Outline(Graphics g, Element e, Color color, bool dashed)
    {
        var h = Half(e);
        var pts = new[] { new PointF(-h.Width, -h.Height), new PointF(h.Width, -h.Height), new PointF(h.Width, h.Height), new PointF(-h.Width, h.Height) }.Select(p => ToScreen(e, p)).ToArray();
        using var pen = new Pen(color, 1.5f * Dpi);
        if (dashed) pen.DashStyle = DashStyle.Dash;
        g.DrawPolygon(pen, pts);
    }

    void Handles(Graphics g, Element e)
    {
        float r = 4.5f * Dpi;
        using var fill = new SolidBrush(Color.White);
        using var pen = new Pen(Theme.Selection, 1.5f * Dpi);
        var top = ToScreen(e, new PointF(0, -Half(e).Height));
        var rot = ToScreen(e, RotateHandleLocal(e));
        g.DrawLine(pen, top, rot);
        g.FillEllipse(fill, rot.X - r - 1, rot.Y - r - 1, 2 * r + 2, 2 * r + 2);
        g.DrawEllipse(pen, rot.X - r - 1, rot.Y - r - 1, 2 * r + 2, 2 * r + 2);
        foreach (var dir in HandleDirs)
        {
            var p = ToScreen(e, HandleLocal(e, dir));
            var state = g.Save();
            g.TranslateTransform(p.X, p.Y);
            g.RotateTransform((float)e.Angle);
            g.FillRectangle(fill, -r, -r, 2 * r, 2 * r);
            g.DrawRectangle(pen, -r, -r, 2 * r, 2 * r);
            g.Restore(state);
        }
    }

    // ── The card between changes ──
    // Hover outlines, selection handles and window repaints don't change the card itself, so the drawn card is kept
    // and only redrawn after the design changes (the main window calls DesignChanged on every change).
    Bitmap whole;
    object wholeFor;
    int designVersion, wholeVersion = -1;
    int wholeSide;
    SizeF wholeSize;

    /// <summary>The design changed: the card is drawn again at the next paint.</summary>
    public void DesignChanged() { designVersion++; Invalidate(); }

    void DrawWholeCard(Graphics g, SizeF size)
    {
        if (whole == null || wholeVersion != designVersion || !ReferenceEquals(wholeFor, Project) || wholeSide != Side || wholeSize != size)
        {
            whole?.Dispose();
            whole = new Bitmap(Math.Max(1, (int)Math.Ceiling(size.Width)), Math.Max(1, (int)Math.Ceiling(size.Height)), System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            using (var wg = Graphics.FromImage(whole))
                CardRenderer.Draw(wg, Project, Side, size.Width, size.Height, el => el.Text, CardRenderer.Purpose.Editor);
            wholeVersion = designVersion; wholeFor = Project; wholeSide = Side; wholeSize = size;
            CardDraws++;
        }
        var st = g.Save();
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.DrawImage(whole, new Rectangle(0, 0, whole.Width, whole.Height));
        g.Restore(st);
    }

    /// <summary>How many times the whole card was drawn (tests).</summary>
    public int CardDraws;

    // ── Drawing while dragging ──
    // Redrawing every picture, text and code on each mouse move made drags stutter on busy cards. While one item is
    // dragged, everything under it and everything over it are drawn once into two pictures; each frame then only
    // draws those two and the moving item between them (so the stacking order stays right). Several items: the
    // card is drawn live (it is fast enough; the layers only pay off for one).
    Bitmap below, above;
    Element layersFor;
    SizeF layersSize;

    void DrawCard(Graphics g, SizeF size)
    {
        var list = Project.Elements[Side];
        bool dragging = mode is Mode.Move or Mode.Resize or Mode.Rotate or Mode.Crop;
        if (!dragging) { DropLayers(); DrawWholeCard(g, size); return; }
        var moving = mode == Mode.Crop ? cropping : selected;
        if (selection.Count > 1 || moving == null || !list.Contains(moving))
        {
            CardRenderer.Draw(g, Project, Side, size.Width, size.Height, el => el.Text, CardRenderer.Purpose.Editor);
            return;
        }
        if (below == null || layersFor != moving || layersSize != size) BuildLayers(size, list, moving);
        var dest = new Rectangle(0, 0, below.Width, below.Height);
        var st = g.Save();
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.DrawImage(below, dest);
        g.Restore(st);
        CardRenderer.DrawElements(g, Project, Side, size.Width, size.Height, el => el.Text, CardRenderer.Purpose.Editor, new[] { moving });
        st = g.Save();
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.DrawImage(above, dest);
        g.Restore(st);
    }

    void BuildLayers(SizeF size, List<Element> list, Element moving)
    {
        DropLayers();
        int w = Math.Max(1, (int)Math.Ceiling(size.Width)), h = Math.Max(1, (int)Math.Ceiling(size.Height)), index = list.IndexOf(moving);
        below = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        above = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(below))
        {
            CardRenderer.DrawBackground(g, Project, Side, size.Width, size.Height, CardRenderer.Purpose.Editor);
            CardRenderer.DrawElements(g, Project, Side, size.Width, size.Height, el => el.Text, CardRenderer.Purpose.Editor, list.Take(index));
        }
        using (var g = Graphics.FromImage(above))
        {
            g.Clear(Color.Transparent);
            CardRenderer.DrawElements(g, Project, Side, size.Width, size.Height, el => el.Text, CardRenderer.Purpose.Editor, list.Skip(index + 1));
        }
        layersFor = moving;
        layersSize = size;
    }

    void DropLayers()
    {
        below?.Dispose(); above?.Dispose();
        below = above = null;
        layersFor = null;
    }

    protected override void Dispose(bool disposing) { if (disposing) { DropLayers(); whole?.Dispose(); } base.Dispose(disposing); }

    // ── Mouse ──

    enum Mode { None, Move, Resize, Rotate, Marquee, Pan, Crop }
    Mode mode;
    string resizeDir;
    Point downAt;
    Dictionary<Element, Element> starts = new();   // each moving element as it was when the drag began
    Element start;                                 // the resized / rotated / framed element as it began
    bool changed;
    readonly List<float> guidesX = new(), guidesY = new();
    /// <summary>Equal-spacing marks while dragging, in card units: a gap from <c>A</c> to <c>B</c> along the axis, drawn
    /// at <c>At</c> across it, labelled with its length in mm.</summary>
    readonly List<(bool Across, double A, double B, double At)> gapMarks = new();
    RectangleF? marquee;
    List<Element> marqueeBase;
    PointF panStart;

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (inline == null) Focus();
        if (Project == null) return;
        if (e.Button == MouseButtons.Middle || e.Button == MouseButtons.Left && spaceDown)
        {
            mode = Mode.Pan; downAt = e.Location; panStart = pan; Capture = true; Cursor = Cursors.SizeAll;
            return;
        }
        var hit = ElementAt(e.Location);
        if (FillIn && e.Button == MouseButtons.Right) return;
        if (e.Button == MouseButtons.Right)
        {
            EndInlineEdit();
            if (hit != null && !IsSelected(hit)) Selected = hit;
            ContextRequested?.Invoke(e.Location);
            return;
        }
        if (e.Button != MouseButtons.Left) return;
        EndInlineEdit();
        if (Project.Elements[Side].Count == 0 && AddTextButton.Contains(e.Location)) { AddTextRequested?.Invoke(); return; }
        downAt = e.Location;
        changed = false;
        if (cropping != null)
        {
            if (Hit(cropping, e.Location)) { mode = Mode.Crop; start = cropping.Clone(); Capture = true; DropLayers(); return; }
            EndCrop();
        }
        if (FillIn) { Selected = hit != null && hit.Field ? hit : null; return; }   // fill-in mode: only the marked fields, and they don't move
        var handle = HandleAt(e.Location);
        if (handle != null)
        {
            mode = handle == "rotate" ? Mode.Rotate : Mode.Resize;
            resizeDir = handle;
            start = selected.Clone();
        }
        else
        {
            bool add = (ModifierKeys & (Keys.Shift | Keys.Control)) != 0;
            if (hit == null)
            {
                // a box selection from empty card space (or around the card)
                marqueeBase = add ? selection.ToList() : new List<Element>();
                if (!add) Selected = null;
                mode = Mode.Marquee;
                Capture = true;
                return;
            }
            if (add) { ToggleSelected(hit); return; }
            if (!IsSelected(hit)) Selected = hit;
            else if (selected != hit) SetSelection(selection, hit);
            if (selection.All(s => s.Locked)) return;
            mode = Mode.Move;
            starts = selection.Where(s => !s.Locked).ToDictionary(s => s, s => s.Clone());
        }
        DropLayers();
        Capture = true;
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        var hit = ElementAt(e.Location);
        if (hit == null || e.Button != MouseButtons.Left) return;
        if (FillIn && !hit.Field) return;
        if (FillIn && hit.Type == "image") { PictureRequested?.Invoke(hit); return; }
        if (hit.IsText) BeginInlineEdit(hit);
        else if (hit.Type == "image" && !hit.Locked) BeginCrop(hit);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (Project == null) return;
        var atMm = MmAt(e.Location);
        if (atMm != pointerMm) { pointerMm = atMm; Invalidate(); }
        PointerMoved?.Invoke(atMm);
        if (mode == Mode.None)
        {
            var handle = HandleAt(e.Location);
            var over = ElementAt(e.Location);
            if (over != hover) { hover = over; Invalidate(); }
            Cursor = spaceDown ? Cursors.SizeAll
                : cropping != null && Hit(cropping, e.Location) ? Cursors.SizeAll
                : handle == "rotate" ? Cursors.Hand : handle != null ? ResizeCursor(handle, selected.Angle)
                : over != null ? (over.Locked ? Cursors.Default : over.IsText ? Cursors.SizeAll : Cursors.SizeAll)
                : Project.Elements[Side].Count == 0 && AddTextButton.Contains(e.Location) ? Cursors.Hand : Cursors.Default;
            return;
        }
        if (mode == Mode.Pan)
        {
            pan = new PointF(panStart.X + e.X - downAt.X, panStart.Y + e.Y - downAt.Y);
            Invalidate();
            return;
        }
        if (mode == Mode.Marquee)
        {
            var r = RectangleF.FromLTRB(Math.Min(downAt.X, e.X), Math.Min(downAt.Y, e.Y), Math.Max(downAt.X, e.X), Math.Max(downAt.Y, e.Y));
            marquee = r;
            var inside = Project.Elements[Side].Where(el => ScreenBox(el).IntersectsWith(r));
            SetSelection(marqueeBase.Concat(inside).Distinct());
            Invalidate();
            return;
        }
        if (!changed && Math.Abs(e.X - downAt.X) + Math.Abs(e.Y - downAt.Y) < 2) return;
        changed = true;
        bool shift = ModifierKeys.HasFlag(Keys.Shift), snap = !ModifierKeys.HasFlag(Keys.Alt);
        if (mode == Mode.Move) DragMove(e.Location, shift, snap);
        else if (mode == Mode.Resize) DragResize(e.Location, shift, snap);
        else if (mode == Mode.Rotate) DragRotate(e.Location, shift);
        else if (mode == Mode.Crop) DragCrop(e.Location);
        Invalidate();
        Moving?.Invoke();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (mode == Mode.None) return;
        var finished = mode;
        mode = Mode.None;
        Capture = false;
        Cursor = Cursors.Default;
        DropLayers();
        guidesX.Clear(); guidesY.Clear(); gapMarks.Clear();
        marquee = null;
        Invalidate();
        if (changed && finished is Mode.Move or Mode.Resize or Mode.Rotate or Mode.Crop)
            Edited?.Invoke(finished switch { Mode.Move => "move", Mode.Resize => "resize", Mode.Rotate => "rotate", _ => "crop:" + cropping?.Id });
    }

    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); PointerMoved?.Invoke(null); pointerMm = null; hover = null; Invalidate(); }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (Project == null) return;
        int notches = e.Delta / 120;
        if (ModifierKeys.HasFlag(Keys.Control)) { ZoomAt(zoom + notches * 0.1f, e.Location); return; }
        if (cropping != null && Hit(cropping, e.Location))
        {
            // zoom the picture inside its frame
            cropping.CropZoom = Math.Clamp(cropping.CropZoom * Math.Pow(1.1, notches), 1, 8);
            DesignChanged();
            Edited?.Invoke("crop:" + cropping.Id);
            return;
        }
        if (!Scrollable) return;
        float step = 60 * Dpi * notches;
        if (ModifierKeys.HasFlag(Keys.Shift)) pan.X += step; else pan.Y += step;
        EndInlineEdit();
        Invalidate();
    }

    static Cursor ResizeCursor(string dir, double angle)
    {
        double a = dir switch { "n" or "s" => 90, "e" or "w" => 0, "ne" or "sw" => 135, _ => 45 };
        a = ((a + angle) % 180 + 180) % 180;
        return a < 22.5 || a >= 157.5 ? Cursors.SizeWE : a < 67.5 ? Cursors.SizeNWSE : a < 112.5 ? Cursors.SizeNS : Cursors.SizeNESW;
    }

    // ── Rulers and grid in millimetres ──

    float PxPerMm => CardSize.Width / (float)Project.Width;
    /// <summary>The grid's step: 1 mm when zoomed in enough to see it, else 5 mm.</summary>
    double GridMm => PxPerMm >= 8 ? 1 : 5;

    void AddGridLines(List<double> xs, List<double> ys)
    {
        double step = GridMm;
        for (double mm = step; mm < Project.Width; mm += step) xs.Add(mm / Project.Width * Card.W);
        for (double mm = step; mm < Project.Height; mm += step) ys.Add(mm / Project.Height * Card.H);
    }

    PointF? MmAt(Point p)
    {
        var o = Origin; var s = CardSize;
        if (p.X < o.X || p.Y < o.Y || p.X > o.X + s.Width || p.Y > o.Y + s.Height) return null;
        return new PointF((p.X - o.X) / s.Width * (float)Project.Width, (p.Y - o.Y) / s.Height * (float)Project.Height);
    }

    void PaintGrid(Graphics g, PointF o, SizeF size)
    {
        float ppm = PxPerMm, step = (float)GridMm;
        using var minor = new Pen(Color.FromArgb(Theme.Dark ? 34 : 26, 20, 60, 140));
        using var major = new Pen(Color.FromArgb(Theme.Dark ? 70 : 55, 20, 60, 140));
        var state = g.Save();
        g.SmoothingMode = SmoothingMode.None;
        g.SetClip(new RectangleF(o.X, o.Y, size.Width, size.Height));
        for (float mm = step; mm < Project.Width; mm += step)
        {
            float x = o.X + mm * ppm;
            g.DrawLine(Math.Abs(mm % 10) < 0.01f ? major : minor, x, o.Y, x, o.Y + size.Height);
        }
        for (float mm = step; mm < Project.Height; mm += step)
        {
            float y = o.Y + mm * ppm;
            g.DrawLine(Math.Abs(mm % 10) < 0.01f ? major : minor, o.X, y, o.X + size.Width, y);
        }
        g.Restore(state);
    }

    /// <summary>Rulers along the card's top and left edges: a tick every mm (or 5 mm when small), numbers every 10 mm.</summary>
    void PaintRulers(Graphics g, PointF o, SizeF size)
    {
        float ppm = PxPerMm, band = 16 * Dpi, gap = 4 * Dpi;
        var top = new RectangleF(o.X, o.Y - band - gap, size.Width, band);
        var left = new RectangleF(o.X - band - gap, o.Y, band, size.Height);
        using var bg = new SolidBrush(Theme.RulerFill);
        using var tick = new Pen(Color.FromArgb(160, Theme.Muted));
        using var fontBrush = new SolidBrush(Theme.Muted);
        var state = g.Save();
        g.SmoothingMode = SmoothingMode.None;
        g.FillRectangle(bg, top);
        g.FillRectangle(bg, left);
        float minorStep = ppm >= 3 ? 1 : 5;
        bool labels = ppm * 10 >= 22 * Dpi;
        for (float mm = 0; mm <= Project.Width + 0.01f; mm += minorStep)
        {
            float x = o.X + mm * ppm, len = Math.Abs(mm % 10) < 0.01f ? band * 0.7f : Math.Abs(mm % 5) < 0.01f ? band * 0.45f : band * 0.25f;
            g.DrawLine(tick, x, top.Bottom, x, top.Bottom - len);
            if (labels && Math.Abs(mm % 10) < 0.01f && mm > 0) TextDraw.Draw(g, ((int)mm).ToString(), Theme.Eyebrow, new Point((int)x + 2, (int)top.Y), Theme.Muted, TextFormatFlags.NoPadding);
        }
        for (float mm = 0; mm <= Project.Height + 0.01f; mm += minorStep)
        {
            float y = o.Y + mm * ppm, len = Math.Abs(mm % 10) < 0.01f ? band * 0.7f : Math.Abs(mm % 5) < 0.01f ? band * 0.45f : band * 0.25f;
            g.DrawLine(tick, left.Right, y, left.Right - len, y);
            if (labels && Math.Abs(mm % 10) < 0.01f && mm > 0) TextDraw.Draw(g, ((int)mm).ToString(), Theme.Eyebrow, new Point((int)left.X, (int)y + 1), Theme.Muted, TextFormatFlags.NoPadding);
        }
        // where the pointer is
        if (pointerMm is { } p)
        {
            using var mark = new Pen(Theme.Accent, 1.5f * Dpi);
            g.DrawLine(mark, o.X + p.X * ppm, top.Y, o.X + p.X * ppm, top.Bottom);
            g.DrawLine(mark, left.X, o.Y + p.Y * ppm, left.Right, o.Y + p.Y * ppm);
        }
        g.Restore(state);
    }
    PointF? pointerMm;

    // ── Snapping ──

    /// <summary>Lines items snap to, in card units: the card's edges and centre, the safe area, and the edges and
    /// centres of items that aren't moving.</summary>
    (List<double> xs, List<double> ys) SnapLines(IEnumerable<Element> moving)
    {
        double sx = SafeMm / Project.Width * Card.W, sy = SafeMm / Project.Height * Card.H;
        var xs = new List<double> { 0, Card.W / 2, Card.W, sx, Card.W - sx };
        var ys = new List<double> { 0, Card.H / 2, Card.H, sy, Card.H - sy };
        if (ShowGrid) AddGridLines(xs, ys);   // with the grid on, items snap to it too
        var set = moving.ToHashSet();
        foreach (var el in Project.Elements[Side].Where(el => !set.Contains(el)))
        {
            var b = TurnedBounds(el);
            xs.AddRange(new double[] { b.Left, b.Left + b.Width / 2, b.Right });
            ys.AddRange(new double[] { b.Top, b.Top + b.Height / 2, b.Bottom });
        }
        return (xs, ys);
    }

    /// <summary>The shift that brings one of <paramref name="edges"/> onto the nearest line within reach, or 0.</summary>
    static double Snap(double[] edges, List<double> lines, double reach, out double? line)
    {
        double best = reach; line = null; double shift = 0;
        foreach (var e in edges)
            foreach (var l in lines)
            {
                double d = Math.Abs(l - e);
                if (d < best) { best = d; shift = l - e; line = l; }
            }
        return shift;
    }

    void ShowGuide(double? x, double? y)
    {
        var o = Origin;
        if (x != null) guidesX.Add(o.X + (float)x.Value * UnitX);
        if (y != null) guidesY.Add(o.Y + (float)y.Value * UnitY);
    }

    /// <summary>
    /// Equal spacing: the shift (within <paramref name="reach"/>) that puts the moving box (<paramref name="lo"/> to
    /// <paramref name="hi"/> along the axis) the same distance from its neighbour as other items in its row or column
    /// are from each other, or in the middle between its two neighbours; with the gaps to mark. Null when none is near.
    /// </summary>
    (double Shift, List<(bool Across, double A, double B, double At)> Marks)? EqualGap(bool across, double lo, double hi, double crossLo, double crossHi, HashSet<Element> moving, double reach)
    {
        // the other items beside the moving one: in its row (across) or column (down)
        var row = Project.Elements[Side].Where(el => !moving.Contains(el)).Select(TurnedBounds)
            .Select(b => across ? (A0: (double)b.Left, A1: (double)b.Right, C0: (double)b.Top, C1: (double)b.Bottom) : (A0: b.Top, A1: b.Bottom, C0: b.Left, C1: b.Right))
            .Where(b => b.C0 < crossHi && b.C1 > crossLo).OrderBy(b => b.A0).ToList();
        if (row.Count == 0) return null;
        // the gaps between neighbours already in the row
        var gaps = new List<(double A, double B, double At)>();
        foreach (var a in row)
        {
            var next = row.Where(b => b.A0 >= a.A1).OrderBy(b => b.A0).FirstOrDefault();
            if (next != default && next.A0 - a.A1 > 0.5)
                gaps.Add((a.A1, next.A0, (Math.Max(a.C0, next.C0) + Math.Min(a.C1, next.C1)) / 2));
        }
        double len = hi - lo, mid = (lo + hi) / 2;
        var before = row.Where(b => b.A1 <= mid).OrderByDescending(b => b.A1).FirstOrDefault();
        var after = row.Where(b => b.A0 >= mid).OrderBy(b => b.A0).FirstOrDefault();
        bool hasBefore = before != default && before.A1 <= lo + reach, hasAfter = after != default && after.A0 >= hi - reach;
        var targets = new List<(double At, double Gap)>();
        if (hasBefore && hasAfter && after.A0 - before.A1 > len) targets.Add(((before.A1 + after.A0 - len) / 2, (after.A0 - before.A1 - len) / 2));   // in the middle
        foreach (var gp in gaps)
        {
            if (hasBefore) targets.Add((before.A1 + (gp.B - gp.A), gp.B - gp.A));
            if (hasAfter) targets.Add((after.A0 - (gp.B - gp.A) - len, gp.B - gp.A));
        }
        double best = reach, at = double.NaN, gap = 0;
        foreach (var t in targets) if (Math.Abs(t.At - lo) < best) { best = Math.Abs(t.At - lo); (at, gap) = t; }
        if (double.IsNaN(at)) return null;
        // mark every gap of that size: the moving item's own and the ones it matches
        var marks = new List<(bool, double, double, double)>();
        if (hasBefore && Math.Abs(at - before.A1 - gap) < 0.5) marks.Add((across, before.A1, at, (Math.Max(before.C0, crossLo) + Math.Min(before.C1, crossHi)) / 2));
        if (hasAfter && Math.Abs(after.A0 - (at + len) - gap) < 0.5) marks.Add((across, at + len, after.A0, (Math.Max(after.C0, crossLo) + Math.Min(after.C1, crossHi)) / 2));
        foreach (var gp in gaps) if (Math.Abs(gp.B - gp.A - gap) < 0.5) marks.Add((across, gp.A, gp.B, gp.At));
        return marks.Count > 0 ? (at - lo, marks) : null;
    }

    /// <summary>Equal-spacing marks: a line with end ticks across each equal gap, and its length in mm.</summary>
    void PaintGapMarks(Graphics g, PointF o)
    {
        var col = Color.FromArgb(230, 0xE0, 0x3E, 0x8C);
        using var pen = new Pen(col, 1.2f * Dpi);
        using var font = new Font("Segoe UI", 7.5f);
        using var text = new SolidBrush(Color.White);
        using var tag = new SolidBrush(col);
        float tick = 4 * Dpi;
        foreach (var (across, a, b, at) in gapMarks)
        {
            double mm = (b - a) * (across ? Project.Width / Card.W : Project.Height / Card.H);
            var label = mm.ToString("0.#") + " mm";
            var ts = g.MeasureString(label, font);
            if (across)
            {
                float x1 = o.X + (float)a * UnitX, x2 = o.X + (float)b * UnitX, y = o.Y + (float)at * UnitY;
                g.DrawLine(pen, x1, y, x2, y);
                g.DrawLine(pen, x1, y - tick, x1, y + tick); g.DrawLine(pen, x2, y - tick, x2, y + tick);
                var r = new RectangleF((x1 + x2 - ts.Width) / 2 - 2, y - ts.Height - 3, ts.Width + 4, ts.Height);
                g.FillRectangle(tag, r); g.DrawString(label, font, text, r.X + 2, r.Y);
            }
            else
            {
                float y1 = o.Y + (float)a * UnitY, y2 = o.Y + (float)b * UnitY, x = o.X + (float)at * UnitX;
                g.DrawLine(pen, x, y1, x, y2);
                g.DrawLine(pen, x - tick, y1, x + tick, y1); g.DrawLine(pen, x - tick, y2, x + tick, y2);
                var r = new RectangleF(x + 4, (y1 + y2 - ts.Height) / 2, ts.Width + 4, ts.Height);
                g.FillRectangle(tag, r); g.DrawString(label, font, text, r.X + 2, r.Y);
            }
        }
    }

    void DragMove(Point p, bool shift, bool snap)
    {
        float dx = p.X - downAt.X, dy = p.Y - downAt.Y;
        if (shift) { if (Math.Abs(dx) > Math.Abs(dy)) dy = 0; else dx = 0; }
        double mx = dx / UnitX, my = dy / UnitY;
        guidesX.Clear(); guidesY.Clear();
        // the moving group's box
        var boxes = starts.Values.Select(TurnedBounds).ToList();
        double left = boxes.Min(b => b.Left) + mx, top = boxes.Min(b => b.Top) + my, right = boxes.Max(b => b.Right) + mx, bottom = boxes.Max(b => b.Bottom) + my;
        gapMarks.Clear();
        if (snap)
        {
            var (xs, ys) = SnapLines(starts.Keys);
            var moving = starts.Keys.ToHashSet();
            if (!(shift && dx == 0))
            {
                // an edge or centre line, or the same gap as other items in the row: whichever is nearer wins
                double s = Snap(new[] { left, (left + right) / 2, right }, xs, 5 / UnitX, out var gx);
                var eq = EqualGap(true, left, right, top, bottom, moving, 5 / UnitX);
                if (eq != null && (gx == null || Math.Abs(eq.Value.Shift) < Math.Abs(s))) { mx += eq.Value.Shift; gapMarks.AddRange(eq.Value.Marks); }
                else { mx += s; ShowGuide(gx, null); }
            }
            if (!(shift && dy == 0))
            {
                double s = Snap(new[] { top, (top + bottom) / 2, bottom }, ys, 5 / UnitY, out var gy);
                var eq = EqualGap(false, top, bottom, left, right, moving, 5 / UnitY);
                if (eq != null && (gy == null || Math.Abs(eq.Value.Shift) < Math.Abs(s))) { my += eq.Value.Shift; gapMarks.AddRange(eq.Value.Marks); }
                else { my += s; ShowGuide(null, gy); }
            }
        }
        // keep the group on the card when nothing in it is turned, like the web version
        if (starts.Values.All(s => s.Angle % 360 == 0))
        {
            double l0 = boxes.Min(b => b.Left), t0 = boxes.Min(b => b.Top), r0 = boxes.Max(b => b.Right), b0 = boxes.Max(b => b.Bottom);
            mx = Math.Clamp(mx, Math.Min(0, -l0), Math.Max(0, Card.W - r0));
            my = Math.Clamp(my, Math.Min(0, -t0), Math.Max(0, Card.H - b0));
        }
        foreach (var (el, s) in starts) { el.X = s.X + mx; el.Y = s.Y + my; }
    }

    void DragResize(Point p, bool shift, bool snap)
    {
        // Work in the element's own frame, in screen pixels: the opposite side or corner stays where it is.
        float ux = UnitX, uy = UnitY, hw = (float)start.W * ux / 2, hh = (float)start.H * uy / 2;
        var c0 = new PointF((float)(start.X + start.W / 2) * ux, (float)(start.Y + start.H / 2) * uy);
        var d = Rotate(new PointF(p.X - downAt.X, p.Y - downAt.Y), -start.Angle);
        float l = -hw, r = hw, t = -hh, b = hh, min = 6 * Dpi;
        if (resizeDir.Contains('e')) r = Math.Max(l + min, r + d.X);
        if (resizeDir.Contains('w')) l = Math.Min(r - min, l + d.X);
        if (resizeDir.Contains('s')) b = Math.Max(t + min, b + d.Y);
        if (resizeDir.Contains('n')) t = Math.Min(b - min, t + d.Y);
        if (shift && resizeDir.Length == 2)
        {
            float k = Math.Max((r - l) / (2 * hw), (b - t) / (2 * hh));
            float w = 2 * hw * k, h = 2 * hh * k;
            if (resizeDir.Contains('e')) r = l + w; else l = r - w;
            if (resizeDir.Contains('s')) b = t + h; else t = b - h;
        }
        var shiftC = Rotate(new PointF((l + r) / 2, (t + b) / 2), start.Angle);
        double nw = (r - l) / ux, nh = (b - t) / uy, ncx = (c0.X + shiftC.X) / ux, ncy = (c0.Y + shiftC.Y) / uy;
        double nx = ncx - nw / 2, ny = ncy - nh / 2;
        guidesX.Clear(); guidesY.Clear();
        if (start.Angle % 360 == 0)
        {
            if (snap && !(shift && resizeDir.Length == 2))
            {
                // the edges being dragged snap to lines too
                var (xs, ys) = SnapLines(new[] { selected });
                if (resizeDir.Contains('e')) { double s = Snap(new[] { nx + nw }, xs, 5 / ux, out var gx); nw += s; ShowGuide(gx, null); }
                if (resizeDir.Contains('w')) { double s = Snap(new[] { nx }, xs, 5 / ux, out var gx); nx += s; nw -= s; ShowGuide(gx, null); }
                if (resizeDir.Contains('s')) { double s = Snap(new[] { ny + nh }, ys, 5 / uy, out var gy); nh += s; ShowGuide(null, gy); }
                if (resizeDir.Contains('n')) { double s = Snap(new[] { ny }, ys, 5 / uy, out var gy); ny += s; nh -= s; ShowGuide(null, gy); }
            }
            // keep unturned items on the card
            if (nx < 0) { nw += nx; nx = 0; }
            if (ny < 0) { nh += ny; ny = 0; }
            nw = Math.Min(nw, Card.W - nx);
            nh = Math.Min(nh, Card.H - ny);
        }
        selected.X = nx; selected.Y = ny; selected.W = Math.Max(2, nw); selected.H = Math.Max(2, nh);
    }

    void DragRotate(Point p, bool shift)
    {
        var c = Center(start);
        double a = Math.Atan2(p.Y - c.Y, p.X - c.X) * 180 / Math.PI + 90;
        a = shift ? Math.Round(a / 15) * 15 : Math.Round(a);
        a = ((a % 360) + 360) % 360;
        if (a > 180) a -= 360;
        selected.Angle = a;
    }

    // ── Framing a picture ──

    Element cropping;
    public Element Cropping => cropping;

    public void BeginCrop(Element el)
    {
        if (el?.Type != "image") return;
        EndInlineEdit();
        if (!IsSelected(el) || selection.Count != 1) Selected = el;
        cropping = el;
        Focus();
        Invalidate();
    }

    public void EndCrop()
    {
        if (cropping == null) return;
        cropping = null;
        if (mode == Mode.Crop) mode = Mode.None;
        Invalidate();
    }

    void DragCrop(Point p)
    {
        var img = Images.ForScreen(start.Src);
        if (img == null) return;
        var box = ScreenBox(start);
        float scale = start.Fit == "contain" ? Math.Min(box.Width / img.Width, box.Height / img.Height) : Math.Max(box.Width / img.Width, box.Height / img.Height);
        scale *= (float)start.CropZoom;
        float dw = img.Width * scale, dh = img.Height * scale;
        var d = Rotate(new PointF(p.X - downAt.X, p.Y - downAt.Y), -start.Angle);
        // the picture's offset is (box − picture) / 2 × (1 + crop): dragging moves it with the pointer
        float freeX = (box.Width - dw) / 2, freeY = (box.Height - dh) / 2;
        if (Math.Abs(freeX) > 0.5f) cropping.CropX = Math.Clamp(start.CropX + d.X / freeX, -1, 1);
        if (Math.Abs(freeY) > 0.5f) cropping.CropY = Math.Clamp(start.CropY + d.Y / freeY, -1, 1);
    }

    void PaintCropHint(Graphics g)
    {
        Outline(g, cropping, Color.FromArgb(230, 0xE0, 0x3E, 0x8C), true);
        var b = ScreenBox(cropping);
        const string text = "Drag the picture · wheel to zoom · Enter when done";
        var size = TextRenderer.MeasureText(text, Theme.Small);
        var r = new RectangleF(b.X + (b.Width - size.Width - 16 * Dpi) / 2, b.Bottom + 8 * Dpi, size.Width + 16 * Dpi, size.Height + 8 * Dpi);
        r.X = Math.Max(0, Math.Min(r.X, Width - r.Width)); r.Y = Math.Max(0, Math.Min(r.Y, Height - r.Height - 2 * Dpi));   // in view, also for a picture at the edge
        using (var path = Theme.Round(r, r.Height / 2)) using (var bg = new SolidBrush(Color.FromArgb(230, 30, 30, 36))) g.FillPath(bg, path);
        TextDraw.Draw(g, text, Theme.Small, Rectangle.Round(r), Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
    }

    // ── Typing on the card ──

    TextBox inline;
    Element inlineFor;
    public bool IsTyping => inline != null;

    public void BeginInlineEdit(Element el)
    {
        if (el == null || !el.IsText) return;
        EndInlineEdit();
        EndCrop();
        if (!IsSelected(el) || selection.Count != 1) Selected = el;
        var box = Rectangle.Round(ScreenBox(el));
        float px = CardSize.Width / Card.CanvasSize(Project).Width;
        Font font;
        try { font = Fonts.ForEditing(el.Font, el.DrawWeight, el.Italic, (float)el.Size * px); }
        catch { font = new Font("Segoe UI", Math.Max(6, (float)el.Size * px), GraphicsUnit.Pixel); }
        var bg = Colors.Parse(Project.Background[Side], Color.White);
        inline = new TextBox
        {
            Multiline = true, AcceptsReturn = true, BorderStyle = BorderStyle.None, WordWrap = true,
            Bounds = new Rectangle(box.X, box.Y, Math.Max(box.Width, (int)(40 * Dpi)), Math.Max(box.Height, font.Height + 4)),
            Font = font, Text = el.Text.Replace("\n", "\r\n"),
            ForeColor = Colors.Parse(el.Color, Color.Black), BackColor = Project.BackgroundImage(Side) != null ? Color.White : bg,
            TextAlign = el.Align switch { "center" => HorizontalAlignment.Center, "right" => HorizontalAlignment.Right, _ => HorizontalAlignment.Left },
        };
        inlineFor = el;
        inline.TextChanged += (s, e) => { if (inlineFor != null) TextTyped?.Invoke(inlineFor, inline.Text.Replace("\r\n", "\n")); };
        inline.KeyDown += (s, e) =>
        {
            if (e.KeyCode == Keys.Escape || e.KeyCode == Keys.Enter && e.Control) { e.SuppressKeyPress = true; EndInlineEdit(); Focus(); }
        };
        inline.LostFocus += (s, e) => { if (IsHandleCreated) BeginInvoke(new Action(EndInlineEdit)); };
        Controls.Add(inline);
        inline.Focus();
        inline.SelectAll();
    }

    public void EndInlineEdit()
    {
        if (inline == null) return;
        var box = inline;
        inline = null;
        inlineFor = null;
        Controls.Remove(box);
        var font = box.Font;
        box.Dispose();
        font.Dispose();
        Invalidate();
    }

    // ── Keyboard ──

    bool spaceDown;

    protected override bool IsInputKey(Keys keyData) =>
        (keyData & Keys.KeyCode) is Keys.Left or Keys.Right or Keys.Up or Keys.Down || base.IsInputKey(keyData);

    protected override void OnKeyUp(KeyEventArgs e)
    {
        base.OnKeyUp(e);
        if (e.KeyCode == Keys.Space) { spaceDown = false; Cursor = Cursors.Default; }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode == Keys.Space) { spaceDown = true; Cursor = Cursors.SizeAll; e.Handled = true; return; }   // Space + drag scrolls
        if (cropping != null && e.KeyCode is Keys.Enter or Keys.Escape) { e.Handled = true; EndCrop(); return; }
        if (selection.Count == 0) return;
        if (FillIn && !(e.KeyCode == Keys.Enter && selected?.IsText == true && selected.Field)) return;   // fill-in mode: the design stays put
        if (e.KeyCode is Keys.Delete or Keys.Back) { e.Handled = true; DeleteRequested?.Invoke(); return; }
        if (e.KeyCode == Keys.Escape) { e.Handled = true; Selected = null; return; }
        if (e.KeyCode == Keys.Enter && selection.Count == 1 && selected.IsText) { e.Handled = true; BeginInlineEdit(selected); return; }
        if (e.KeyCode is not (Keys.Left or Keys.Right or Keys.Up or Keys.Down)) return;
        var movable = selection.Where(s => !s.Locked).ToList();
        if (movable.Count == 0) return;
        e.Handled = true;
        var canvas = Card.CanvasSize(Project);
        double step = e.Shift ? 10 : 1, sx = step * Card.W / canvas.Width, sy = step * Card.H / canvas.Height;
        foreach (var el in movable)
        {
            if (e.KeyCode == Keys.Left) el.X = Math.Max(Math.Min(0, el.X), el.X - sx);
            if (e.KeyCode == Keys.Right) el.X = Math.Min(Math.Max(Card.W - el.W, el.X), el.X + sx);
            if (e.KeyCode == Keys.Up) el.Y = Math.Max(Math.Min(0, el.Y), el.Y - sy);
            if (e.KeyCode == Keys.Down) el.Y = Math.Min(Math.Max(Card.H - el.H, el.Y), el.Y + sy);
        }
        Invalidate();
        Edited?.Invoke("nudge");
    }

    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
}
