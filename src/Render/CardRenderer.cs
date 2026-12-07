using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using CardStudio.Model;

namespace CardStudio.Render;

/// <summary>
/// Draws a card side. The editor, the print preview and the printer all use this code, so what is on screen is
/// what prints. Text follows the web version's layout: wrap at spaces, line height 1.2, start at the top, clip
/// to the box.
/// </summary>
public static class CardRenderer
{
    public enum Purpose { Editor, Print }

    /// <summary>Draws side <paramref name="side"/> into the rectangle (0, 0, width, height) of the graphics'
    /// current transform. <paramref name="valueOf"/> gives the text each element shows.</summary>
    public static void Draw(Graphics g, Project p, int side, float width, float height, Func<Element, string> valueOf, Purpose purpose, Func<Element, string> pictureOf = null)
    {
        DrawBackground(g, p, side, width, height, purpose);
        DrawElements(g, p, side, width, height, valueOf, purpose, p.Elements[side], pictureOf);
    }

    static void Prepare(Graphics g)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAlias;   // no grid fitting: the same layout at every size
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
    }

    /// <summary>The card's white base and its background colour or picture.</summary>
    public static void DrawBackground(Graphics g, Project p, int side, float width, float height, Purpose purpose)
    {
        Prepare(g);
        var full = new RectangleF(0, 0, width, height);
        g.FillRectangle(Brushes.White, full);
        var bgUrl = p.BackgroundImage(side);
        if (bgUrl != null)
        {
            var img = purpose == Purpose.Print ? Images.ForPrint(bgUrl) : Images.ForScreen(bgUrl);
            if (img != null) DrawFitted(g, img, full, p.BackgroundFit[side], 1);
        }
        else
        {
            using var b = new SolidBrush(Colors.Parse(p.Background[side], Color.White));
            g.FillRectangle(b, full);
        }
    }

    /// <summary>Some of a side's elements, in the order given (the editor draws the layers under and over a dragged
    /// item once, then only the dragged item on each frame).</summary>
    /// <param name="pictureOf">A picture to show instead of an item's own (data merge), or null.</param>
    public static void DrawElements(Graphics g, Project p, int side, float width, float height, Func<Element, string> valueOf, Purpose purpose, IEnumerable<Element> elements, Func<Element, string> pictureOf = null)
    {
        Prepare(g);
        var canvas = Card.CanvasSize(p);
        float sx = width / (float)Card.W, sy = height / (float)Card.H, px = width / canvas.Width;
        foreach (var el in elements)
        {
            var state = g.Save();
            try { DrawElement(g, el, valueOf(el), sx, sy, px, purpose, pictureOf?.Invoke(el)); }
            finally { g.Restore(state); }
        }
    }

    /// <summary>Moves the graphics to the element's centre and turns it by its angle; returns the element box
    /// around that centre.</summary>
    public static RectangleF EnterElement(Graphics g, Element el, float sx, float sy)
    {
        float w = (float)el.W * sx, h = (float)el.H * sy;
        g.TranslateTransform((float)el.X * sx + w / 2, (float)el.Y * sy + h / 2);
        g.RotateTransform((float)el.Angle);
        return new RectangleF(-w / 2, -h / 2, w, h);
    }

    static void DrawElement(Graphics g, Element el, string value, float sx, float sy, float px, Purpose purpose, string picture = null)
    {
        if (PanelOf(el) == Panel.Black) el = InBlack(el);   // shown as it prints: its dark parts in solid black
        var r = EnterElement(g, el, sx, sy);
        int alpha = (int)Math.Round(Math.Clamp(el.Opacity, 0, 1) * 255);
        if (alpha == 0) return;
        bool editor = purpose == Purpose.Editor;
        switch (el.Type)
        {
            case "shape":
                using (var path = ShapePath(el, r, (float)el.Radius * px))
                {
                    var c1 = Color.FromArgb(alpha, Colors.Parse(el.Fill, Color.FromArgb(0xdf, 0xf0, 0xe9)));
                    using Brush b = el.Fill2 != null && r.Width > 0 && r.Height > 0
                        ? new LinearGradientBrush(RectangleF.Inflate(r, 0.5f, 0.5f), c1, Color.FromArgb(alpha, Colors.Parse(el.Fill2, c1)), (float)el.GradientAngle)
                        : new SolidBrush(c1);
                    g.FillPath(b, path);
                    using var outline = Outline(el, px, alpha);
                    if (outline != null) g.DrawPath(outline, path);
                }
                break;
            case "image":
                {
                    var src = picture ?? el.Src;
                    var img = editor ? Images.ForScreen(src) : Images.ForPrint(src);
                    using var frame = FramePath(el, r, px);
                    var st = g.Save();
                    g.SetClip(frame, CombineMode.Intersect);
                    if (img != null) DrawFitted(g, img, r, el.Fit, el.Opacity, el.CropZoom, el.CropX, el.CropY, el.Brightness, el.Contrast, el.Grayscale);
                    else if (editor) Placeholder(g, r, "Picture can't be shown");
                    g.Restore(st);
                    using var outline = Outline(el, px, alpha);
                    if (outline != null)
                    {
                        // the border sits inside the frame, so none of it is cut off
                        float inset = outline.Width / 2;
                        using var inner = FramePath(el, RectangleF.Inflate(r, -inset, -inset), px);
                        g.DrawPath(outline, inner);
                    }
                }
                break;
            case "text":
            case "number":
                g.SetClip(r, CombineMode.Intersect);
                DrawText(g, el, value, r, (float)el.Size * px, alpha);
                break;
            case "qr":
                g.SetClip(r, CombineMode.Intersect);
                if (!DrawQr(g, value, r, alpha, !editor) && editor) Placeholder(g, r, "QR content is too long");
                break;
            case "barcode":
                g.SetClip(r, CombineMode.Intersect);
                if (!DrawBarcode(g, el.Symbology, value, r, alpha, !editor) && editor) Placeholder(g, r, Barcodes.Problem(el.Symbology));
                break;
        }
    }

    /// <summary>The outline pen of a shape, text or picture frame, or null when it has none.</summary>
    static Pen Outline(Element el, float px, int alpha)
    {
        if (el.Stroke == null || el.StrokeWidth <= 0) return null;
        return new Pen(Color.FromArgb(alpha, Colors.Parse(el.Stroke, Color.Black)), (float)el.StrokeWidth * px) { LineJoin = LineJoin.Round };
    }

    /// <summary>A picture's frame: a rectangle, a rounded rectangle (Radius) or a circle (an ellipse in a non-square box).</summary>
    public static GraphicsPath FramePath(Element el, RectangleF r, float px)
    {
        var path = new GraphicsPath();
        if (el.Frame == "circle") path.AddEllipse(r);
        else if (el.Frame == "rounded")
        {
            using var rounded = RoundRect(r, Math.Min((float)(el.Radius <= 0 ? 12 : el.Radius) * px, Math.Min(r.Width, r.Height) / 2));
            path.AddPath(rounded, false);
        }
        else path.AddRectangle(r);
        return path;
    }

    static GraphicsPath RoundRect(RectangleF r, float rad)
    {
        var path = new GraphicsPath();
        float d = rad * 2;
        if (d <= 0.01f) { path.AddRectangle(r); return path; }
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    static void Placeholder(Graphics g, RectangleF r, string text)
    {
        using var b = new SolidBrush(Color.FromArgb(0xfb, 0xee, 0xec));
        g.FillRectangle(b, r);
        using var f = new Font("Segoe UI", Math.Max(6f, Math.Min(11f, r.Height / 4)), GraphicsUnit.Pixel);
        using var t = new SolidBrush(Color.FromArgb(0xa6, 0x55, 0x55));
        using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.DrawString(text, f, t, r, sf);
    }

    public static void DrawFitted(Graphics g, Image img, RectangleF box, string fit, double opacity, double zoom = 1, double cropX = 0, double cropY = 0, double brightness = 0, double contrast = 0, bool grayscale = false)
    {
        float scale = fit == "contain" ? Math.Min(box.Width / img.Width, box.Height / img.Height) : Math.Max(box.Width / img.Width, box.Height / img.Height);
        float dw = img.Width * scale, dh = img.Height * scale;
        // zoom enlarges the fitted picture; cropX / cropY (-1 … 1) choose which part shows (0: the middle)
        scale *= (float)Math.Max(1, zoom); dw = img.Width * scale; dh = img.Height * scale;
        var dest = new RectangleF(box.X + (box.Width - dw) / 2 * (1 + (float)cropX), box.Y + (box.Height - dh) / 2 * (1 + (float)cropY), dw, dh);
        var state = g.Save();
        g.SetClip(box, CombineMode.Intersect);
        using var attrs = new ImageAttributes();
        attrs.SetWrapMode(WrapMode.TileFlipXY);   // no pale fringe at the edges
        var adjust = Adjustments(opacity, brightness, contrast, grayscale);
        if (adjust != null) attrs.SetColorMatrix(adjust);
        var pts = new[] { dest.Location, new PointF(dest.Right, dest.Top), new PointF(dest.Left, dest.Bottom) };
        // How many device pixels the picture covers; when it is shrunk, draw a copy made once at that size.
        float[] m; using (var t = g.Transform) m = t.Elements;
        int pw = (int)Math.Round(dw * Math.Sqrt(m[0] * m[0] + m[1] * m[1])), ph = (int)Math.Round(dh * Math.Sqrt(m[2] * m[2] + m[3] * m[3]));
        bool straight = Math.Abs(m[1]) < 1e-4 && Math.Abs(m[2]) < 1e-4;
        Image draw = img;
        if (pw > 0 && ph > 0 && pw <= img.Width && ph <= img.Height && (pw < img.Width || ph < img.Height) && (long)pw * ph < 40_000_000)
            draw = Images.Resampled(img, pw, ph);
        if (draw != img || pw == img.Width && ph == img.Height)
        {
            // already the right size (a sized copy, or a picture made for this size such as a template background):
            // copied straight across, or lightly filtered when turned
            g.InterpolationMode = straight ? InterpolationMode.NearestNeighbor : InterpolationMode.Bilinear;
            g.PixelOffsetMode = straight ? PixelOffsetMode.Half : PixelOffsetMode.HighQuality;
        }
        if (straight && opacity >= 1 && adjust == null && (draw != img || pw == img.Width && ph == img.Height))
        {
            // 1:1 and straight: the plain call lets GDI+ copy the pixels (the edge-fringe setting isn't needed at 1:1
            // and would force the slow path)
            g.CompositingMode = CompositingMode.SourceOver;
            g.DrawImage(draw, new RectangleF(dest.X, dest.Y, dest.Width, dest.Height));
        }
        else g.DrawImage(draw, pts, new RectangleF(0, 0, draw.Width, draw.Height), GraphicsUnit.Pixel, attrs);
        g.Restore(state);
    }

    // Corner points in percent of the box, as the web version's CSS clip paths.
    static readonly Dictionary<string, float[]> Polygons = new()
    {
        ["triangle"] = new float[] { 50, 0, 0, 100, 100, 100 },
        ["diamond"] = new float[] { 50, 0, 100, 50, 50, 100, 0, 50 },
        ["pentagon"] = new float[] { 50, 0, 100, 38, 81, 100, 19, 100, 0, 38 },
        ["hexagon"] = new float[] { 25, 0, 75, 0, 100, 50, 75, 100, 25, 100, 0, 50 },
        ["star"] = new float[] { 50, 0, 61, 36, 98, 36, 68, 58, 79, 94, 50, 72, 21, 94, 32, 58, 2, 36, 39, 36 },
    };

    public static GraphicsPath ShapePath(Element el, RectangleF r, float radius)
    {
        var path = new GraphicsPath();
        if (el.ShapeKind != null && Polygons.TryGetValue(el.ShapeKind, out var pts))
        {
            var points = new PointF[pts.Length / 2];
            for (int i = 0; i < points.Length; i++) points[i] = new PointF(r.X + pts[2 * i] / 100 * r.Width, r.Y + pts[2 * i + 1] / 100 * r.Height);
            path.AddPolygon(points);
        }
        else if (el.ShapeKind == "ellipse") path.AddEllipse(r);
        else if (el.ShapeKind == "roundRect")
        {
            float rad = Math.Min(radius <= 0 ? 12 : radius, Math.Min(r.Width, r.Height) / 2), d = rad * 2;
            if (d <= 0.01f) path.AddRectangle(r);
            else
            {
                path.AddArc(r.X, r.Y, d, d, 180, 90);
                path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
                path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
                path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
                path.CloseFigure();
            }
        }
        else path.AddRectangle(r);
        return path;
    }

    // Per thread: the preview and the printer draw on background threads, and GDI+ objects must not be shared.
    [ThreadStatic] static StringFormat typographic;
    static StringFormat Typographic => typographic ??= MakeFormat();
    // Text layout is measured word by word; the same words in the same font are measured once (per thread).
    [ThreadStatic] static Dictionary<(Font, string), float> widths;
    [ThreadStatic] static Dictionary<(Font, string, int), List<Line>> wrapped;
    static StringFormat MakeFormat()
    {
        var f = (StringFormat)StringFormat.GenericTypographic.Clone();
        f.FormatFlags |= StringFormatFlags.MeasureTrailingSpaces | StringFormatFlags.NoWrap | StringFormatFlags.NoClip;
        return f;
    }

    public static float Measure(Graphics g, string text, Font font)
    {
        if (string.IsNullOrEmpty(text)) return 0;
        widths ??= new();
        if (widths.TryGetValue((font, text), out var w)) return w;
        if (widths.Count > 20000) widths.Clear();
        return widths[(font, text)] = g.MeasureString(text, font, PointF.Empty, Typographic).Width;
    }

    record Line(string Text, bool Last);

    /// <summary>Breaks text into lines the way the editor wraps it: at spaces, keeping line breaks.</summary>
    static List<Line> Wrap(Graphics g, string value, Font font, float width)
    {
        wrapped ??= new();
        var key = (font, value ?? "", (int)Math.Round(width * 100));
        if (wrapped.TryGetValue(key, out var done)) return done;
        if (wrapped.Count > 5000) wrapped.Clear();
        return wrapped[key] = WrapNow(g, value, font, width);
    }

    static List<Line> WrapNow(Graphics g, string value, Font font, float width)
    {
        var lines = new List<Line>();
        foreach (var paragraph in (value ?? "").Replace("\r\n", "\n").Split('\n'))
        {
            var tokens = System.Text.RegularExpressions.Regex.Split(paragraph, @"(\s+)").Where(t => t != "").ToList();
            string line = "";
            foreach (var token in tokens)
            {
                var test = line + token;
                if (line.Trim().Length > 0 && Measure(g, test.TrimEnd(), font) > width + 0.5f)
                {
                    lines.Add(new Line(line, false));
                    line = string.IsNullOrWhiteSpace(token) ? "" : token;
                }
                else line = test;
            }
            lines.Add(new Line(line, true));
        }
        return lines;
    }

    /// <summary>The colour matrix for a picture's opacity, brightness, contrast and black-and-white (null: none).</summary>
    static ColorMatrix Adjustments(double opacity, double brightness, double contrast, bool grayscale)
    {
        if (opacity >= 1 && brightness == 0 && contrast == 0 && !grayscale) return null;
        float c = (float)(1 + Math.Clamp(contrast, -100, 100) / 100.0), b = (float)(Math.Clamp(brightness, -100, 100) / 200.0);
        float t = 0.5f - 0.5f * c + b;   // contrast around mid-grey, then brightness
        // GDI+ multiplies a row of (R, G, B, A, 1) by the matrix: rows are inputs, columns outputs
        float[][] m;
        if (grayscale)
        {
            float r = 0.299f * c, gr = 0.587f * c, bl = 0.114f * c;
            m = new[] { new[] { r, r, r, 0, 0 }, new[] { gr, gr, gr, 0, 0 }, new[] { bl, bl, bl, 0, 0 }, new[] { 0f, 0, 0, 1, 0 }, new[] { t, t, t, 0, 1 } };
        }
        else m = new[] { new[] { c, 0, 0, 0, 0 }, new[] { 0, c, 0, 0, 0 }, new[] { 0, 0, c, 0, 0 }, new[] { 0f, 0, 0, 1, 0 }, new[] { t, t, t, 0, 1 } };
        m[3][3] = (float)Math.Clamp(opacity, 0, 1);
        return new ColorMatrix(m);
    }

    /// <summary>The largest font size up to the item's own at which its text fits the box (in 0.25 px steps).</summary>
    static float FitSize(Graphics g, Element el, string value, RectangleF r, float fontPx)
    {
        bool Fits(float px)
        {
            var font = Fonts.Get(el.Font, el.DrawWeight, el.Italic, px, out _);
            var lines = Wrap(g, value, font, r.Width);
            if (lines.Count * px * 1.2f > r.Height + 0.5f) return false;
            return lines.All(l => Measure(g, l.Text.TrimEnd(), font) <= r.Width + 0.5f);
        }
        if (string.IsNullOrEmpty(value) || Fits(fontPx)) return fontPx;
        float lo = Math.Max(1, fontPx * 0.1f), hi = fontPx;
        for (int i = 0; i < 9; i++)
        {
            float mid = (float)Math.Round((lo + hi) / 2 * 4) / 4;
            if (mid <= lo || mid >= hi) break;
            if (Fits(mid)) lo = mid; else hi = mid;
        }
        return lo;
    }

    static void DrawText(Graphics g, Element el, string value, RectangleF r, float fontPx, int alpha)
    {
        if (el.AutoFit) fontPx = FitSize(g, el, value, r, fontPx);   // shrink until the text fits its box
        var font = Fonts.Get(el.Font, el.DrawWeight, el.Italic, fontPx, out bool slant);
        var (ascent, descent) = Fonts.Metrics(font);
        float lineHeight = fontPx * 1.2f, thickness = Math.Max(fontPx / 14f, 0.6f);
        using var brush = new SolidBrush(Color.FromArgb(alpha, Colors.Parse(el.Color, Color.FromArgb(0x17, 0x22, 0x24))));
        using var outline = Outline(el, fontPx / (float)Math.Max(1, el.Size), alpha);   // outlined text: drawn as shapes
        var lines = Wrap(g, value, font, r.Width);
        for (int i = 0; i < lines.Count; i++)
        {
            float baseline = r.Y + i * lineHeight + (lineHeight - (ascent + descent)) / 2 + ascent;
            if (baseline - ascent > r.Bottom) break;
            string text = lines[i].Text.TrimEnd();
            float width = Measure(g, text, font), startX = r.X, lineWidth = width;
            bool justify = el.Align == "justify" && !lines[i].Last && text.Contains(' ');
            if (justify)
            {
                var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                float gap = (r.Width - words.Sum(w => Measure(g, w, font))) / Math.Max(1, words.Length - 1), cursor = r.X;
                foreach (var word in words) { DrawRun(g, word, font, brush, cursor, baseline, ascent, slant, outline); cursor += Measure(g, word, font) + gap; }
                lineWidth = r.Width;
            }
            else
            {
                if (el.Align == "center") startX = r.X + (r.Width - width) / 2;
                else if (el.Align == "right") startX = r.Right - width;
                DrawRun(g, text, font, brush, startX, baseline, ascent, slant, outline);
            }
            if (el.Underline) g.FillRectangle(brush, startX, baseline + fontPx * 0.1f, lineWidth, thickness);
            if (el.Strike) g.FillRectangle(brush, startX, baseline - fontPx * 0.3f, lineWidth, thickness);
        }
    }

    static void DrawRun(Graphics g, string text, Font font, Brush brush, float x, float baseline, float ascent, bool slant, Pen outline = null)
    {
        if (string.IsNullOrEmpty(text)) return;
        var state = g.Save();
        g.TranslateTransform(x, baseline);
        if (slant) using (var shear = new Matrix(1, 0, -0.2f, 1, 0, 0)) g.MultiplyTransform(shear);
        if (outline == null) g.DrawString(text, font, brush, 0, -ascent, Typographic);
        else
        {
            // the outline behind, the fill over it, so letters keep their shape
            using var path = new GraphicsPath();
            path.AddString(text, font.FontFamily, (int)font.Style, font.Size, new PointF(0, -ascent), Typographic);
            g.DrawPath(outline, path);
            g.FillPath(brush, path);
        }
        g.Restore(state);
    }

    /// <summary>
    /// The offset that turns a coordinate in the current (unturned, unscaled) frame into a whole device pixel, or
    /// null when the frame is turned or scaled (then nothing can be snapped). Used when printing, so every QR and
    /// barcode module covers a whole number of printer dots, as TeamWork prints its tags.
    /// </summary>
    static PointF? PixelGrid(Graphics g)
    {
        using var m = g.Transform;
        var e = m.Elements;
        if (Math.Abs(e[0] - 1) > 1e-4 || Math.Abs(e[3] - 1) > 1e-4 || Math.Abs(e[1]) > 1e-4 || Math.Abs(e[2]) > 1e-4) return null;
        return new PointF(e[4], e[5]);
    }
    static float SnapTo(float v, float offset) => (float)Math.Round(v + offset) - offset;

    static bool DrawQr(Graphics g, string value, RectangleF r, int alpha, bool snap)
    {
        var m = Qr.Modules(value);
        if (m == null) return false;
        float pad = r.Width * 0.05f, size = Math.Min(r.Width - 2 * pad, r.Height - 2 * pad);
        if (size <= 0) return true;
        int n = m.GetLength(0);
        float cell = size / n;
        var grid = snap ? PixelGrid(g) : null;
        if (grid != null && cell >= 1) { cell = (float)Math.Floor(cell); size = cell * n; }   // whole dots per module
        float left = r.X + (r.Width - size) / 2, top = r.Y + (r.Height - size) / 2;
        if (grid != null) { left = SnapTo(left, grid.Value.X); top = SnapTo(top, grid.Value.Y); }
        using var white = new SolidBrush(Color.FromArgb(alpha, Color.White));
        using var black = new SolidBrush(Color.FromArgb(alpha, Color.Black));
        var mode = g.SmoothingMode;
        var offset = g.PixelOffsetMode;
        g.SmoothingMode = SmoothingMode.None;   // no grey seams between modules
        if (grid != null) g.PixelOffsetMode = PixelOffsetMode.Half;
        g.FillRectangle(white, left, top, size, size);
        for (int row = 0; row < n; row++)
            for (int c = 0; c < n; c++)
            {
                if (!m[row, c]) continue;
                int run = 1;
                while (c + run < n && m[row, c + run]) run++;   // one rectangle per run of dark modules
                g.FillRectangle(black, left + c * cell, top + row * cell, cell * run, cell);
                c += run - 1;
            }
        g.SmoothingMode = mode;
        g.PixelOffsetMode = offset;
        return true;
    }

    public static bool CanEncodeBarcode(string type, string value) => Barcodes.CanEncode(type, value);

    static bool DrawBarcode(Graphics g, string type, string value, RectangleF r, int alpha, bool snap)
    {
        var code = Barcodes.Encode(type, value);
        if (code == null) return false;
        if (code.Matrix != null) { DrawMatrix(g, code.Matrix, code.RowAspect, r, alpha, snap); return true; }
        var widths = code.Widths;
        int quiet = code.Quiet, modules = widths.Sum() + 2 * quiet;
        float unit = r.Width / modules, cursor = r.X + quiet * unit;
        var grid = snap ? PixelGrid(g) : null;
        if (grid != null && unit >= 1)
        {
            // whole dots per module, centred in the box (the quiet zones take what is left)
            unit = (float)Math.Floor(unit);
            cursor = SnapTo(r.X + (r.Width - (modules - 2 * quiet) * unit) / 2, grid.Value.X);
        }
        using var white = new SolidBrush(Color.FromArgb(alpha, Color.White));
        using var black = new SolidBrush(Color.FromArgb(alpha, Color.Black));
        var mode = g.SmoothingMode;
        var offset = g.PixelOffsetMode;
        g.SmoothingMode = SmoothingMode.None;
        if (grid != null) g.PixelOffsetMode = PixelOffsetMode.Half;
        g.FillRectangle(white, r);
        for (int i = 0; i < widths.Count; i++)
        {
            if (i % 2 == 0) g.FillRectangle(black, cursor, r.Y, widths[i] * unit, r.Height);
            cursor += widths[i] * unit;
        }
        g.SmoothingMode = mode;
        g.PixelOffsetMode = offset;
        return true;
    }

    /// <summary>A 2D barcode (Data Matrix, PDF417) on white, as large as fits with a small margin, each module whole
    /// printer dots when printing. Rows are <paramref name="rowAspect"/> modules tall.</summary>
    static void DrawMatrix(Graphics g, bool[,] m, float rowAspect, RectangleF r, int alpha, bool snap)
    {
        int rows = m.GetLength(0), cols = m.GetLength(1);
        float pad = Math.Min(r.Width, r.Height) * 0.06f;
        float cell = Math.Min((r.Width - 2 * pad) / cols, (r.Height - 2 * pad) / (rows * rowAspect));
        if (cell <= 0) return;
        var grid = snap ? PixelGrid(g) : null;
        if (grid != null && cell >= 1) cell = (float)Math.Floor(cell);
        float rowH = cell * rowAspect;
        if (grid != null && rowH >= 1) rowH = (float)Math.Round(rowH);
        float w = cell * cols, h = rowH * rows;
        float left = r.X + (r.Width - w) / 2, top = r.Y + (r.Height - h) / 2;
        if (grid != null) { left = SnapTo(left, grid.Value.X); top = SnapTo(top, grid.Value.Y); }
        using var white = new SolidBrush(Color.FromArgb(alpha, Color.White));
        using var black = new SolidBrush(Color.FromArgb(alpha, Color.Black));
        var mode = g.SmoothingMode;
        var offset = g.PixelOffsetMode;
        g.SmoothingMode = SmoothingMode.None;
        if (grid != null) g.PixelOffsetMode = PixelOffsetMode.Half;
        g.FillRectangle(white, r);
        for (int row = 0; row < rows; row++)
            for (int c = 0; c < cols; c++)
            {
                if (!m[row, c]) continue;
                int run = 1;
                while (c + run < cols && m[row, c + run]) run++;
                g.FillRectangle(black, left + c * cell, top + row * rowH, cell * run, rowH);
                c += run - 1;
            }
        g.SmoothingMode = mode;
        g.PixelOffsetMode = offset;
    }

    // ── Ribbon panels ──

    /// <summary>
    /// Which panel of a card printer's ribbon prints a pixel. Dye-sublimation printers mix colours from the Y, M and C
    /// panels, which makes a soft, slightly brownish black; their drivers print pure black (0, 0, 0) pixels with the
    /// resin black (K) panel instead, which is sharp and what barcode scanners read best.
    /// </summary>
    public enum Panel : byte { Auto, Color, Black }

    public static Panel PanelOf(Element el) =>
        el.Type == "image" ? Panel.Color
        : el.Ribbon == Element.RibbonBlack ? Panel.Black
        : el.Ribbon == Element.RibbonColor ? Panel.Color
        : Panel.Auto;

    static bool IsDark(Color c) => 0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B < 128;

    /// <summary>An item printed with the black panel: its dark colours become pure black, at full strength (resin
    /// can't be see-through). Light colours stay as they are and print with the colour panels.</summary>
    static Element InBlack(Element el)
    {
        var b = el.Clone();
        string Black(string css) => css != null && IsDark(Colors.Parse(css, Color.White)) ? "#000000" : css;
        b.Color = Black(b.Color); b.Fill = Black(b.Fill); b.Fill2 = Black(b.Fill2); b.Stroke = Black(b.Stroke);
        b.Opacity = 1;
        return b;
    }

    /// <summary>The pixels an element can cover (its turned box and outline), within a w × h picture.</summary>
    static Rectangle PixelBounds(Element el, float sx, float sy, float px, int w, int h)
    {
        double cx = (el.X + el.W / 2) * sx, cy = (el.Y + el.H / 2) * sy, hw = el.W * sx / 2, hh = el.H * sy / 2;
        double a = el.Angle * Math.PI / 180, cos = Math.Abs(Math.Cos(a)), sin = Math.Abs(Math.Sin(a));
        double ex = hw * cos + hh * sin, ey = hw * sin + hh * cos, margin = Math.Max(0, el.StrokeWidth) * px + 3;
        int left = (int)Math.Floor(cx - ex - margin), top = (int)Math.Floor(cy - ey - margin);
        int right = (int)Math.Ceiling(cx + ex + margin), bottom = (int)Math.Ceiling(cy + ey + margin);
        return Rectangle.Intersect(Rectangle.FromLTRB(left, top, right, bottom), new Rectangle(0, 0, w, h));
    }

    /// <summary>Records which panel prints each pixel the element covers (half or more), and turns the dark parts of
    /// a black-panel item into solid black: its faint edges are dropped, so the resin edge stays sharp.</summary>
    static unsafe void MarkPanels(Bitmap layer, Rectangle box, byte[] panels, int width, Panel panel)
    {
        var data = layer.LockBits(box, ImageLockMode.ReadWrite, PixelFormat.Format32bppPArgb);
        try
        {
            for (int y = 0; y < box.Height; y++)
            {
                byte* row = (byte*)data.Scan0 + y * data.Stride;
                int at = (box.Y + y) * width + box.X;
                for (int x = 0; x < box.Width; x++)
                {
                    byte* p = row + x * 4;   // B, G, R, A (premultiplied)
                    int a = p[3];
                    if (a == 0) continue;
                    if (panel == Panel.Black && 0.2126 * p[2] + 0.7152 * p[1] + 0.0722 * p[0] < a * 0.5)
                    {
                        if (a >= 128) { p[0] = p[1] = p[2] = 0; p[3] = 255; panels[at + x] = (byte)Panel.Black; }
                        else p[0] = p[1] = p[2] = p[3] = 0;
                    }
                    else if (a >= 128) panels[at + x] = (byte)(panel == Panel.Black ? Panel.Color : panel);
                }
            }
        }
        finally { layer.UnlockBits(data); }
    }

    // ── Pictures for printing ──

    /// <summary>Colour settings for dye-sublimation card printers, which print paler than a screen shows.</summary>
    public enum ColorMode { Vivid, Extra, Standard }

    /// <summary>A side drawn at <paramref name="dpi"/> on white, with the print colour finish.</summary>
    /// <param name="data">With a spreadsheet: the row whose values and pictures this card shows.</param>
    public static Bitmap RenderSide(Project p, int side, int dpi, string cardNo, ColorMode color, DataSource data = null, int row = -1)
    {
        int w = Math.Max(1, (int)Math.Round(p.Width / 25.4 * dpi)), h = Math.Max(1, (int)Math.Round(p.Height / 25.4 * dpi));
        // Drawn on a 32-bit picture, then turned into the 24-bit page: GDI+ draws the smoothed edges of text and
        // framed pictures onto a 24-bit picture with stray pure-yellow dots (blue left out), which printed as specks.
        using var work = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
        work.SetResolution(dpi, dpi);
        Func<string, string> column = data == null ? null : c => data.Value(row, c);
        Func<Element, string> valueOf = el => Numbering.ElementValue(el, cardNo, column);
        Func<Element, string> pictureOf = data == null ? null : el => data.Picture(el, row, out _);
        var items = p.Elements[side];
        bool bgPicture = p.BackgroundImage(side) != null;
        if (!bgPicture && items.All(el => PanelOf(el) == Panel.Auto))
        {
            // nothing chooses a panel: every near-black pixel prints with the black panel
            using (var g = Graphics.FromImage(work)) { g.Clear(Color.White); Draw(g, p, side, w, h, valueOf, Purpose.Print, pictureOf); }
            var page = ToPage(work, dpi);
            FinishForPrint(page, color);
            return page;
        }

        // Each item is drawn on a see-through layer, which shows which pixels it covers, then laid on the card: the
        // top item at each pixel decides the panel that prints it.
        var panels = new byte[w * h];
        if (bgPicture) Array.Fill(panels, (byte)Panel.Color);
        using (var g = Graphics.FromImage(work))
        using (var layer = new Bitmap(w, h, PixelFormat.Format32bppPArgb))
        {
            layer.SetResolution(dpi, dpi);
            g.Clear(Color.White);
            DrawBackground(g, p, side, w, h, Purpose.Print);
            g.InterpolationMode = InterpolationMode.NearestNeighbor;   // the layer is laid on pixel for pixel
            g.PixelOffsetMode = PixelOffsetMode.None;
            g.CompositingMode = CompositingMode.SourceOver;
            using var lg = Graphics.FromImage(layer);
            Prepare(lg);
            var canvas = Card.CanvasSize(p);
            float sx = w / (float)Card.W, sy = h / (float)Card.H, px = w / canvas.Width;
            foreach (var el in items)
            {
                var box = PixelBounds(el, sx, sy, px, w, h);
                if (box.Width <= 0 || box.Height <= 0) continue;
                lg.SetClip(box); lg.Clear(Color.Transparent); lg.ResetClip();
                var state = lg.Save();
                try { DrawElement(lg, el, valueOf(el), sx, sy, px, Purpose.Print, pictureOf?.Invoke(el)); }
                finally { lg.Restore(state); }
                MarkPanels(layer, box, panels, w, PanelOf(el));
                g.DrawImage(layer, box, box, GraphicsUnit.Pixel);
            }
        }
        var bmp = ToPage(work, dpi);
        FinishForPrint(bmp, color, panels);
        return bmp;
    }

    /// <summary>The 24-bit page of a drawn (opaque) side, pixel for pixel.</summary>
    static Bitmap ToPage(Bitmap work, int dpi)
    {
        var page = work.Clone(new Rectangle(0, 0, work.Width, work.Height), PixelFormat.Format24bppRgb);
        page.SetResolution(dpi, dpi);
        return page;
    }

    /// <summary>
    /// Vivid strengthens colours and slightly deepens mid-tones; Extra vivid does more of both. Hues are kept (each
    /// colour is stretched away from its own grey). Near-black pixels become pure black, which card printer
    /// drivers can print with the sharp black (K) ribbon panel.
    /// </summary>
    /// <param name="panels">Per pixel (row by row), the <see cref="Panel"/> that prints it, or null for automatic
    /// everywhere: colour pixels are kept off pure black (so the driver doesn't print them with the black panel), and
    /// black-panel pixels are pure black.</param>
    public static unsafe void FinishForPrint(Bitmap bmp, ColorMode color, byte[] panels = null)
    {
        (double sat, double gamma)? boost = color switch { ColorMode.Vivid => (1.3, 1.1), ColorMode.Extra => (1.55, 1.25), _ => null };
        // Math.Pow for every pixel was the slow part: the mid-tone factor depends only on the pixel's lightness, so
        // it is worked out once for 4096 lightness steps.
        double[] lut = null;
        if (boost != null)
        {
            lut = new double[4097];
            for (int i = 1; i <= 4096; i++) { double L = i / 4096.0; lut[i] = Math.Pow(L, boost.Value.gamma) / L; }
            lut[0] = 1;
        }
        double k = boost?.sat ?? 1;
        var data = bmp.LockBits(new Rectangle(0, 0, bmp.Width, bmp.Height), ImageLockMode.ReadWrite, PixelFormat.Format24bppRgb);
        try
        {
            IntPtr scan0 = data.Scan0;
            int stride = data.Stride, width = bmp.Width;
            // rows are independent: shared out over the processor's cores
            Parallel.For(0, bmp.Height, y =>
            {
                byte* row = (byte*)scan0 + y * stride;
                for (int x = 0; x < width; x++)
                {
                    byte* px = row + x * 3;   // B, G, R
                    int b = px[0], gr = px[1], r = px[2];
                    var panel = panels == null ? Panel.Auto : (Panel)panels[y * width + x];
                    if (panel == Panel.Black || (panel == Panel.Auto && r < 48 && gr < 48 && b < 48)) { px[0] = px[1] = px[2] = 0; continue; }
                    if (lut != null && !(r == 255 && gr == 255 && b == 255))
                    {
                        double rf = r / 255.0, gf = gr / 255.0, bf = b / 255.0, L = 0.2126 * rf + 0.7152 * gf + 0.0722 * bf;
                        double f = lut[(int)(L * 4096 + 0.5)];
                        px[2] = Clamp((L + (rf - L) * k) * f);
                        px[1] = Clamp((L + (gf - L) * k) * f);
                        px[0] = Clamp((L + (bf - L) * k) * f);
                    }
                    // colour-panel pixels never reach pure black: dark photo shadows keep their detail
                    if (panel == Panel.Color && px[0] < ColorFloor && px[1] < ColorFloor && px[2] < ColorFloor)
                        px[0] = px[1] = px[2] = ColorFloor;
                }
            });
        }
        finally { bmp.UnlockBits(data); }
    }
    /// <summary>The darkest grey a colour-panel pixel prints as (pure black would go to the black panel).</summary>
    public const byte ColorFloor = 8;
    static byte Clamp(double v) => (byte)Math.Round(Math.Clamp(v, 0, 1) * 255);

    /// <summary>Alignment test: corner and centre targets, drawn at 300 DPI like the cards.</summary>
    public static Bitmap Calibration(Project p, string label, Color color, int dpi = 300)
    {

        int w = (int)Math.Round(p.Width / 25.4 * dpi), h = (int)Math.Round(p.Height / 25.4 * dpi);
        float mm = dpi / 25.4f;
        using var work = new Bitmap(w, h, PixelFormat.Format32bppPArgb);   // 32-bit: see RenderSide
        using var g = Graphics.FromImage(work);
        g.Clear(Color.White);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAlias;
        void Target(float xPct, float yPct, Color c)
        {
            float x = xPct / 100 * w, y = yPct / 100 * h, rad = 3.5f * mm;
            using var pen = new Pen(c, 0.3f * mm);
            g.DrawEllipse(pen, x - rad, y - rad, rad * 2, rad * 2);
            g.DrawLine(pen, x - rad * .6f, y, x + rad * .6f, y);
            g.DrawLine(pen, x, y - rad * .6f, x, y + rad * .6f);
        }
        var ink = Color.FromArgb(0x11, 0x11, 0x11);
        foreach (var (x, y) in new[] { (8f, 15f), (92f, 15f), (8f, 85f), (92f, 85f) }) Target(x, y, ink);
        Target(50, 50, color);
        using var inkBrush = new SolidBrush(ink);
        using var colorBrush = new SolidBrush(color);
        using (var f = new Font("Arial", 3 * mm, FontStyle.Bold, GraphicsUnit.Pixel)) g.DrawString($"{label} · DUPLEX ALIGNMENT TEST", f, inkBrush, 5 * mm, 5 * mm);
        using (var f = new Font("Arial", 2 * mm, GraphicsUnit.Pixel))
        using (var sf = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Far })
            g.DrawString($"{p.Width:0.##} × {p.Height:0.##} mm · 100% scale", f, inkBrush, w - 5 * mm, h - 5 * mm, sf);
        using (var f = new Font("Arial", 2.5f * mm, GraphicsUnit.Pixel))
        using (var sf = new StringFormat { Alignment = StringAlignment.Center })
            g.DrawString($"CENTER {label}", f, colorBrush, w / 2f, h / 2f + 5 * mm, sf);
        g.Flush();
        return ToPage(work, dpi);
    }
}
