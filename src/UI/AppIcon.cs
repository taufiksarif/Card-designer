using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace CardStudio.UI;

/// <summary>
/// The app icon: a yellow ID card with a photo and three text lines, on its own (the icon's shape is the card's rounded
/// rectangle, with nothing behind it). Drawn as vectors at every
/// size, so it is sharp from 16 px to 1024 px. The card is the user's own artwork, traced at its exact colours and
/// proportions (measured in its 1000 × 1000 drawing, which the code below keeps as its coordinate space). Small
/// sizes get thicker outlines and drop the finest detail, so the icon still reads on the taskbar.
/// </summary>
public static class AppIcon
{
    static Color C(int rgb) => Color.FromArgb(255, (rgb >> 16) & 255, (rgb >> 8) & 255, rgb & 255);
    static readonly Color Navy = C(0x013668), Yellow = C(0xFFDC6A), Bar = C(0x7C7C7C), PhotoBg = C(0xFFFBED),
        Hair = C(0x6A6A6A), Skin = C(0xF1D6C8), Suit = C(0x899298), Tie = C(0x80A2FF);

    /// <summary>Draws the icon into a square of <paramref name="size"/> pixels at the graphics' origin.</summary>
    public static void Draw(Graphics g, float size)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.CompositingQuality = CompositingQuality.HighQuality;
        bool tiny = size <= 24, small = size <= 48;

        // ── the card alone, filling the icon's width: no tile behind it (the icon's shape is the card's own
        //    rounded rectangle). Drawn in the artwork's own 1000-unit space (card outline centre: 121..887 × 289..719).
        float margin = Math.Max(0.5f, size * 0.01f);
        float extraPx = tiny ? 1.3f : small ? 1.15f : 0f;   // small sizes get a thicker outline, so it reads
        float k = (size - 2 * margin - extraPx) / 776f;      // 766 wide plus the 10-unit outline
        var state = g.Save();
        g.TranslateTransform(size / 2 - 504 * k, size / 2 - 504 * k);
        g.ScaleTransform(k, k);
        float stroke = Math.Max(10f, extraPx / k);
        using var navyPen = new Pen(Navy, stroke) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round };

        var card = new RectangleF(121, 289, 766, 430);
        using (var cp = Theme.Round(card, 40))
        {
            using (var yb = new SolidBrush(Yellow)) g.FillPath(yb, cp);
            g.DrawPath(navyPen, cp);
        }

        // the three text lines: grey pills outlined in navy
        using (var bar = new SolidBrush(Bar))
            foreach (var (x0, x1, y) in new[] { (181f, 419f, 414.5f), (181f, 515f, 504.5f), (181f, 600f, 594.5f) })
            {
                float h = tiny ? 36 : 23;
                using var bp = Theme.Round(new RectangleF(x0, y - h / 2, x1 - x0, h), h / 2);
                if (tiny) { using var nb = new SolidBrush(Navy); g.FillPath(nb, bp); continue; }
                g.FillPath(bar, bp);
                g.DrawPath(navyPen, bp);
            }

        // the photo
        var photo = new RectangleF(654.5f, 336.5f, 185, 185);
        using (var pp = Theme.Round(photo, 26))
        {
            using (var pb = new SolidBrush(PhotoBg)) g.FillPath(pb, pp);
            var st = g.Save();
            g.SetClip(pp);
            DrawPerson(g, tiny);
            g.Restore(st);
            using var photoPen = new Pen(Navy, Math.Max(5f, stroke * (small ? 1f : 0.5f))) { LineJoin = LineJoin.Round };
            g.DrawPath(photoPen, pp);
        }
        g.Restore(state);
    }

    static void DrawPerson(Graphics g, bool tiny)
    {
        using var line = new Pen(Navy, tiny ? 9 : 5) { LineJoin = LineJoin.Round };
        // body (suit), shoulders down to the bottom of the photo
        using (var body = new GraphicsPath())
        {
            body.AddLine(677, 530, 679, 488);
            body.AddBezier(679, 488, 681, 470, 695, 462, 712, 456);
            body.AddLine(712, 456, 730, 449);
            body.AddLine(730, 449, 762, 449);
            body.AddLine(762, 449, 780, 456);
            body.AddBezier(780, 456, 797, 462, 811, 470, 813, 488);
            body.AddLine(813, 488, 815, 530);
            body.CloseFigure();
            using var b = new SolidBrush(Suit);
            g.FillPath(b, body);
            g.DrawPath(line, body);
        }
        // neck
        using (var neck = new GraphicsPath())
        {
            neck.AddRectangle(new RectangleF(732, 428, 28, 26));
            using var b = new SolidBrush(Skin);
            g.FillPath(b, neck);
            g.DrawLine(line, 732, 428, 732, 452);
            g.DrawLine(line, 760, 428, 760, 452);
        }
        if (!tiny)
        {
            // white collar, then the tie
            using var white = new SolidBrush(Color.White);
            foreach (var pts in new[]
            {
                new PointF[] { new(730, 449), new(746, 468), new(736, 480), new(723, 458) },
                new PointF[] { new(762, 449), new(746, 468), new(756, 480), new(769, 458) },
            })
            { g.FillPolygon(white, pts); g.DrawPolygon(line, pts); }
            using var tie = new SolidBrush(Tie);
            var knot = new PointF[] { new(739, 465), new(753, 465), new(751, 478), new(741, 478) };
            var blade = new PointF[] { new(741, 478), new(751, 478), new(759, 508), new(746, 524), new(733, 508) };
            g.FillPolygon(tie, blade); g.DrawPolygon(line, blade);
            g.FillPolygon(tie, knot); g.DrawPolygon(line, knot);
        }
        // head: face, then hair over the top with its fringe
        var face = new RectangleF(719, 371, 54, 70);
        using (var fb = new SolidBrush(Skin)) g.FillEllipse(fb, face);
        using (var hair = new GraphicsPath())
        {
            hair.AddBezier(713, 404, 708, 372, 722, 348, 746, 348);
            hair.AddBezier(746, 348, 772, 348, 786, 370, 779, 404);
            hair.AddBezier(779, 404, 775, 394, 773, 388, 770, 384);
            hair.AddBezier(770, 384, 752, 386, 735, 384, 722, 384);
            hair.AddBezier(722, 384, 719, 390, 717, 396, 713, 404);
            hair.CloseFigure();
            using var hb = new SolidBrush(Hair);
            g.FillPath(hb, hair);
            g.DrawPath(line, hair);
        }
        // the face's outline below the hair
        var st = g.Save();
        g.SetClip(new RectangleF(700, 386, 100, 80));
        g.DrawEllipse(line, face);
        g.Restore(st);
    }

    /// <summary>The icon as a picture.</summary>
    public static Bitmap Picture(int size)
    {
        var b = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(b);
        g.Clear(Color.Transparent);
        Draw(g, size);
        return b;
    }

    /// <summary>Writes a Windows .ico with every size drawn on its own (PNG-compressed entries).</summary>
    public static void WriteIco(string path)
    {
        int[] sizes = { 16, 20, 24, 32, 40, 48, 64, 96, 128, 256 };
        var pngs = new List<byte[]>();
        foreach (int s in sizes)
        {
            using var b = Picture(s);
            using var ms = new MemoryStream();
            b.Save(ms, ImageFormat.Png);
            pngs.Add(ms.ToArray());
        }
        using var o = new BinaryWriter(File.Create(path));
        o.Write((short)0); o.Write((short)1); o.Write((short)sizes.Length);
        int offset = 6 + 16 * sizes.Length;
        for (int i = 0; i < sizes.Length; i++)
        {
            o.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i])); o.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
            o.Write((byte)0); o.Write((byte)0); o.Write((short)1); o.Write((short)32);
            o.Write(pngs[i].Length); o.Write(offset);
            offset += pngs[i].Length;
        }
        foreach (var p in pngs) o.Write(p);
    }
}
