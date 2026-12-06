using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace CardStudio.Render;

/// <summary>
/// Pictures of the design, decoded from their data: URLs once and kept. Designs keep each image as one string
/// that every undo step shares, so the caches are keyed by the string object itself (no hashing of megabytes).
/// Two sizes are kept: a screen copy (at most 1400 px) and a print copy (at most 3600 px, enough for 300 DPI on
/// the largest card).
/// </summary>
public static class Images
{
    const int ScreenMax = 1400, PrintMax = 3600;
    static readonly Dictionary<string, Bitmap> Screen = new(ReferenceEqualityComparer.Instance);
    static readonly Dictionary<string, Bitmap> Print = new(ReferenceEqualityComparer.Instance);
    static readonly HashSet<string> Broken = new(ReferenceEqualityComparer.Instance);
    static readonly object Gate = new();   // the preview and the printer draw on background threads

    public static Bitmap ForScreen(string dataUrl) => Get(dataUrl, Screen, ScreenMax);
    public static Bitmap ForPrint(string dataUrl) => Get(dataUrl, Print, PrintMax);
    public static bool CanDecode(string dataUrl) => ForScreen(dataUrl) != null;

    static Bitmap Get(string dataUrl, Dictionary<string, Bitmap> cache, int max)
    {
        if (string.IsNullOrEmpty(dataUrl)) return null;
        lock (Gate)
        {
            if (Broken.Contains(dataUrl)) return null;
            if (cache.TryGetValue(dataUrl, out var b)) return b;
            try
            {
                using var src = Decode(dataUrl);
                b = Scaled(src, max);
            }
            catch { Broken.Add(dataUrl); return null; }
            return cache[dataUrl] = b;
        }
    }

    // ── A picture at the exact size it is drawn ──
    // Shrinking a large photo with high-quality filtering is the slowest part of drawing a card. Each picture is
    // resampled once per size it is drawn at (the card on screen at a zoom level, a side at a printer's resolution)
    // and the copy is drawn 1:1 after that: dragging redraws and every card of a print run reuse it.
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Image, Dictionary<(int, int), Bitmap>> Sized = new();
    const int SizesPerPicture = 6;

    public static Bitmap Resampled(Image src, int w, int h)
    {
        Dictionary<(int, int), Bitmap> sizes;
        lock (Gate) sizes = Sized.GetOrCreateValue(src);
        lock (sizes)
        {
            if (sizes.TryGetValue((w, h), out var b)) return b;
            if (sizes.Count >= SizesPerPicture) { foreach (var old in sizes.Values) old.Dispose(); sizes.Clear(); }
            b = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
            b.SetResolution(96, 96);
            using (var g = Graphics.FromImage(b))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.CompositingMode = CompositingMode.SourceCopy;
                using var attrs = new ImageAttributes();
                attrs.SetWrapMode(WrapMode.TileFlipXY);   // no pale fringe at the edges
                lock (src) g.DrawImage(src, new Rectangle(0, 0, w, h), 0, 0, src.Width, src.Height, GraphicsUnit.Pixel, attrs);
            }
            return sizes[(w, h)] = b;
        }
    }

    static void DropSizes(Image src)
    {
        if (!Sized.TryGetValue(src, out var sizes)) return;
        lock (sizes) { foreach (var b in sizes.Values) b.Dispose(); sizes.Clear(); }
        Sized.Remove(src);
    }

    public static Image Decode(string dataUrl)
    {
        int comma = dataUrl.IndexOf(',');
        var bytes = Convert.FromBase64String(dataUrl[(comma + 1)..]);
        var ms = new MemoryStream(bytes);
        return Image.FromStream(ms);   // the stream stays referenced by the image
    }

    static Bitmap Scaled(Image src, int max)
    {
        double ratio = Math.Min(1.0, (double)max / Math.Max(src.Width, src.Height));
        int w = Math.Max(1, (int)Math.Round(src.Width * ratio)), h = Math.Max(1, (int)Math.Round(src.Height * ratio));
        var b = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
        b.SetResolution(96, 96);
        using var g = Graphics.FromImage(b);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.CompositingMode = CompositingMode.SourceCopy;
        using var attrs = new ImageAttributes();
        attrs.SetWrapMode(WrapMode.TileFlipXY);
        g.DrawImage(src, new Rectangle(0, 0, w, h), 0, 0, src.Width, src.Height, GraphicsUnit.Pixel, attrs);
        return b;
    }

    /// <summary>Drops cached pictures the design and its undo history no longer use.</summary>
    public static void Prune(IEnumerable<string> inUse)
    {
        var keep = new HashSet<string>(inUse.Where(s => s != null), ReferenceEqualityComparer.Instance);
        lock (Gate)
        {
            foreach (var cache in new[] { Screen, Print })
                foreach (var k in cache.Keys.Where(k => !keep.Contains(k)).ToList()) { DropSizes(cache[k]); cache[k].Dispose(); cache.Remove(k); }
            Broken.RemoveWhere(k => !keep.Contains(k));
        }
    }

    /// <summary>
    /// Reads a picture file for the design. PNG and JPEG are kept as they are (turned upright when a camera
    /// saved them on their side); other formats are saved as PNG, so the project file opens anywhere.
    /// </summary>
    public static string ImportFile(string path)
    {
        var bytes = File.ReadAllBytes(path);
        using var img = Image.FromStream(new MemoryStream(bytes));   // throws if it isn't a picture
        bool jpeg = img.RawFormat.Equals(ImageFormat.Jpeg), png = img.RawFormat.Equals(ImageFormat.Png);
        int orientation = 1;
        try { if (img.PropertyIdList.Contains(0x0112)) orientation = img.GetPropertyItem(0x0112).Value[0]; } catch { }
        if ((jpeg || png) && orientation <= 1)
            return $"data:image/{(jpeg ? "jpeg" : "png")};base64,{Convert.ToBase64String(bytes)}";
        using var upright = new Bitmap(img);
        var flip = orientation switch
        {
            2 => RotateFlipType.RotateNoneFlipX, 3 => RotateFlipType.Rotate180FlipNone, 4 => RotateFlipType.Rotate180FlipX,
            5 => RotateFlipType.Rotate90FlipX, 6 => RotateFlipType.Rotate90FlipNone, 7 => RotateFlipType.Rotate270FlipX,
            8 => RotateFlipType.Rotate270FlipNone, _ => RotateFlipType.RotateNoneFlipNone,
        };
        upright.RotateFlip(flip);
        using var ms = new MemoryStream();
        if (jpeg)
        {
            var codec = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
            using var p = new EncoderParameters(1);
            p.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 95L);
            upright.Save(ms, codec, p);
            return "data:image/jpeg;base64," + Convert.ToBase64String(ms.ToArray());
        }
        upright.Save(ms, ImageFormat.Png);
        return "data:image/png;base64," + Convert.ToBase64String(ms.ToArray());
    }

    public static string FromResource(string name)
    {
        using var s = System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream(name);
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return "data:image/png;base64," + Convert.ToBase64String(ms.ToArray());
    }
}
