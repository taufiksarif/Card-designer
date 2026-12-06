using System.Drawing.Drawing2D;
using CardStudio.Model;
using CardStudio.Render;

namespace CardStudio.UI;

/// <summary>
/// The card being designed. Click to select, drag to move (Shift keeps to one direction), drag the handles to
/// resize (Shift on a corner keeps the proportions) or the round handle to rotate (Shift snaps to 15°). Arrow keys
/// nudge, Delete removes, Escape deselects. Moving and resizing work in the element's own turned frame, so
/// rotated items resize the way they look.
/// </summary>
public class CardCanvas : Control
{
    public Project Project;
    public int Side;
    float zoom = 1;
    Element selected, hover;

    public event Action SelectionChanged;
    public event Action<string> Edited;        // a finished change: move, resize, rotate, nudge
    public event Action Moving;                // during a drag: position fields can follow
    public event Action AddTextRequested;
    public event Action<Element> EditTextRequested;
    public event Action DeleteRequested;

    public CardCanvas()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable | ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;   // the glass backdrop shows around the card
        TabStop = true;
    }

    public float Zoom { get => zoom; set { zoom = value; Invalidate(); } }
    public Element Selected
    {
        get => selected;
        set { if (selected == value) return; selected = value; Invalidate(); SelectionChanged?.Invoke(); }
    }

    float Dpi => CardStudio.UI.Dpi.F;   // the same scale as the rest of the window
    SizeF CardSize { get { var s = Card.CanvasSize(Project); return new SizeF(s.Width * zoom * Dpi, s.Height * zoom * Dpi); } }
    PointF Origin { get { var s = CardSize; return new PointF((float)Math.Round((Width - s.Width) / 2), (float)Math.Round((Height - s.Height) / 2)); } }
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

    string HandleAt(Point p)
    {
        if (selected == null || selected.Locked) return null;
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

    RectangleF AddTextButton
    {
        get
        {
            var o = Origin; var s = CardSize;
            float w = 96 * Dpi, h = 30 * Dpi;
            return new RectangleF(o.X + (s.Width - w) / 2, o.Y + s.Height / 2 + 30 * Dpi, w, h);
        }
    }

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

        if (Project.Elements[Side].Count == 0) PaintEmptyPrompt(g, o, size);
        if (guideX != null || guideY != null)
        {
            using var pen = new Pen(Color.FromArgb(200, 0xE0, 0x3E, 0x8C), 1) { DashStyle = DashStyle.Dash };
            if (guideX != null) g.DrawLine(pen, guideX.Value, o.Y, guideX.Value, o.Y + size.Height);
            if (guideY != null) g.DrawLine(pen, o.X, guideY.Value, o.X + size.Width, guideY.Value);
        }
        if (hover != null && hover != selected) Outline(g, hover, Color.FromArgb(150, Theme.Selection), false);
        if (selected != null && Project.Elements[Side].Contains(selected))
        {
            Outline(g, selected, Theme.Selection, selected.Locked);
            if (!selected.Locked) Handles(g, selected);
        }
    }

    void PaintEmptyPrompt(Graphics g, PointF o, SizeF size)
    {
        var mid = o.Y + size.Height / 2;
        var flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPrefix;
        TextRenderer.DrawText(g, "✦", Theme.Glyph16, new Rectangle((int)o.X, (int)(mid - 62 * Dpi), (int)size.Width, 30), Theme.Accent, flags);
        TextRenderer.DrawText(g, "Start your card design", Theme.Bold, new Rectangle((int)o.X, (int)(mid - 30 * Dpi), (int)size.Width, 22), Color.FromArgb(0x1F, 0x2B, 0x28), flags);
        TextRenderer.DrawText(g, "Add text, an image, or a QR code from the toolbar above.", Theme.Small, new Rectangle((int)o.X, (int)(mid - 8 * Dpi), (int)size.Width, 20), Color.FromArgb(0x6F, 0x7E, 0x79), flags);
        var b = AddTextButton;
        Theme.PaintFill(g, b, b.Height / 2);
        TextRenderer.DrawText(g, "Add text", Theme.Bold, Rectangle.Round(b), Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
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
    // Redrawing every picture, text and code on each mouse move made drags stutter on busy cards. While an item is
    // dragged, everything under it and everything over it are drawn once into two pictures; each frame then only
    // draws those two and the moving item between them (so the stacking order stays right).
    Bitmap below, above;
    Element layersFor;
    SizeF layersSize;

    void DrawCard(Graphics g, SizeF size)
    {
        var list = Project.Elements[Side];
        if (mode == Mode.None || selected == null || !list.Contains(selected))
        {
            DropLayers();
            DrawWholeCard(g, size);
            return;
        }
        if (below == null || layersFor != selected || layersSize != size) BuildLayers(size, list);
        var dest = new Rectangle(0, 0, below.Width, below.Height);
        var st = g.Save();
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.DrawImage(below, dest);
        g.Restore(st);
        CardRenderer.DrawElements(g, Project, Side, size.Width, size.Height, el => el.Text, CardRenderer.Purpose.Editor, new[] { selected });
        st = g.Save();
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.DrawImage(above, dest);
        g.Restore(st);
    }

    void BuildLayers(SizeF size, List<Element> list)
    {
        DropLayers();
        int w = Math.Max(1, (int)Math.Ceiling(size.Width)), h = Math.Max(1, (int)Math.Ceiling(size.Height)), index = list.IndexOf(selected);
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
        layersFor = selected;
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

    enum Mode { None, Move, Resize, Rotate }
    Mode mode;
    string resizeDir;
    Point downAt;
    Element start;          // the element as it was when the drag began
    bool changed;
    float? guideX, guideY;

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        if (e.Button != MouseButtons.Left || Project == null) return;
        if (Project.Elements[Side].Count == 0 && AddTextButton.Contains(e.Location)) { AddTextRequested?.Invoke(); return; }
        var handle = HandleAt(e.Location);
        if (handle != null)
        {
            mode = handle == "rotate" ? Mode.Rotate : Mode.Resize;
            resizeDir = handle;
        }
        else
        {
            var hit = selected != null && Hit(selected, e.Location) ? selected : ElementAt(e.Location);
            Selected = hit;
            if (hit == null) return;
            mode = hit.Locked ? Mode.None : Mode.Move;
        }
        if (mode == Mode.None) return;
        downAt = e.Location;
        start = selected.Clone();
        DropLayers();
        changed = false;
        Capture = true;
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        if (selected != null && Hit(selected, e.Location)) EditTextRequested?.Invoke(selected);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (Project == null) return;
        if (mode == Mode.None)
        {
            var handle = HandleAt(e.Location);
            var over = ElementAt(e.Location);
            if (over != hover) { hover = over; Invalidate(); }
            Cursor = handle == "rotate" ? Cursors.Hand : handle != null ? ResizeCursor(handle, selected.Angle)
                : over != null ? (over.Locked ? Cursors.Default : Cursors.SizeAll)
                : Project.Elements[Side].Count == 0 && AddTextButton.Contains(e.Location) ? Cursors.Hand : Cursors.Default;
            return;
        }
        if (!changed && Math.Abs(e.X - downAt.X) + Math.Abs(e.Y - downAt.Y) < 2) return;
        changed = true;
        bool shift = ModifierKeys.HasFlag(Keys.Shift);
        if (mode == Mode.Move) DragMove(e.Location, shift);
        else if (mode == Mode.Resize) DragResize(e.Location, shift);
        else DragRotate(e.Location, shift);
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
        DropLayers();
        guideX = guideY = null;
        Invalidate();
        if (changed) Edited?.Invoke(finished == Mode.Move ? "move" : finished == Mode.Resize ? "resize" : "rotate");
    }

    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); if (hover != null) { hover = null; Invalidate(); } }

    static Cursor ResizeCursor(string dir, double angle)
    {
        double a = dir switch { "n" or "s" => 90, "e" or "w" => 0, "ne" or "sw" => 135, _ => 45 };
        a = ((a + angle) % 180 + 180) % 180;
        return a < 22.5 || a >= 157.5 ? Cursors.SizeWE : a < 67.5 ? Cursors.SizeNWSE : a < 112.5 ? Cursors.SizeNS : Cursors.SizeNESW;
    }

    void DragMove(Point p, bool shift)
    {
        float dx = p.X - downAt.X, dy = p.Y - downAt.Y;
        if (shift) { if (Math.Abs(dx) > Math.Abs(dy)) dy = 0; else dx = 0; }
        double x = start.X + dx / UnitX, y = start.Y + dy / UnitY;
        // snap the centre to the card's centre lines
        guideX = guideY = null;
        double snapX = 5 / UnitX, snapY = 5 / UnitY, cx = x + start.W / 2, cy = y + start.H / 2;
        var o = Origin;
        if (Math.Abs(cx - Card.W / 2) < snapX) { x = Card.W / 2 - start.W / 2; guideX = o.X + CardSize.Width / 2; }
        if (Math.Abs(cy - Card.H / 2) < snapY) { y = Card.H / 2 - start.H / 2; guideY = o.Y + CardSize.Height / 2; }
        if (start.Angle % 360 == 0)   // keep unturned items on the card, like the web version
        {
            x = Math.Max(0, Math.Min(Card.W - start.W, x));
            y = Math.Max(0, Math.Min(Card.H - start.H, y));
        }
        selected.X = x; selected.Y = y;
    }

    void DragResize(Point p, bool shift)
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
        if (start.Angle % 360 == 0)   // keep unturned items on the card
        {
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

    // ── Keyboard ──

    protected override bool IsInputKey(Keys keyData) =>
        (keyData & Keys.KeyCode) is Keys.Left or Keys.Right or Keys.Up or Keys.Down || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (selected == null) return;
        if (e.KeyCode is Keys.Delete or Keys.Back) { e.Handled = true; DeleteRequested?.Invoke(); return; }
        if (e.KeyCode == Keys.Escape) { e.Handled = true; Selected = null; return; }
        if (selected.Locked || e.KeyCode is not (Keys.Left or Keys.Right or Keys.Up or Keys.Down)) return;
        e.Handled = true;
        var canvas = Card.CanvasSize(Project);
        double step = e.Shift ? 10 : 1, sx = step * Card.W / canvas.Width, sy = step * Card.H / canvas.Height;
        if (e.KeyCode == Keys.Left) selected.X = Math.Max(Math.Min(0, selected.X), selected.X - sx);
        if (e.KeyCode == Keys.Right) selected.X = Math.Min(Math.Max(Card.W - selected.W, selected.X), selected.X + sx);
        if (e.KeyCode == Keys.Up) selected.Y = Math.Max(Math.Min(0, selected.Y), selected.Y - sy);
        if (e.KeyCode == Keys.Down) selected.Y = Math.Min(Math.Max(Card.H - selected.H, selected.Y), selected.Y + sy);
        Invalidate();
        Edited?.Invoke("nudge");
    }

    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
}
