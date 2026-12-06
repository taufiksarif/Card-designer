using System.Drawing.Text;
using System.Reflection;
using System.Runtime.InteropServices;
using CardStudio.Model;

namespace CardStudio.Render;

/// <summary>
/// Fonts for drawing cards. DM Sans and Manrope ship inside the exe (one file per weight); the other choices
/// are standard Windows fonts. A weight picks the nearest file, like a browser does; italic is slanted by the
/// renderer when a font has no italic face.
/// </summary>
public static class Fonts
{
    sealed class Face { public FontFamily Family; public FontStyle Style; }
    static readonly Dictionary<string, SortedDictionary<int, Face>> Embedded = new(StringComparer.OrdinalIgnoreCase);
    // Per thread: the preview and the printer draw on background threads, and a GDI+ font must not be used by two at once.
    [ThreadStatic] static Dictionary<string, Font> cache;
    static Dictionary<string, Font> Cache => cache ??= new();
    static readonly object Gate = new();
    static readonly List<PrivateFontCollection> Keep = new();   // the collections must outlive their fonts
    static bool loaded;

    static void Load()
    {
        if (loaded) return;
        lock (Gate) { if (!loaded) LoadNow(); }
    }

    static void LoadNow()
    {
        var asm = Assembly.GetExecutingAssembly();
        foreach (var res in asm.GetManifestResourceNames().Where(n => n.StartsWith("fonts.") && n.EndsWith(".ttf")))
        {
            var file = res["fonts.".Length..^4];                 // e.g. dm-sans-semibold
            int dash = file.LastIndexOf('-');
            string family = file[..dash] switch { "dm-sans" => "DM Sans", "manrope" => "Manrope", var f => f };
            int weight = file[(dash + 1)..] switch
            {
                "regular" => 400, "medium" => 500, "semibold" => 600, "bold" => 700, "extrabold" => 800, _ => 400,
            };
            using var s = asm.GetManifestResourceStream(res);
            var bytes = new byte[s.Length];
            s.ReadExactly(bytes);
            var mem = Marshal.AllocCoTaskMem(bytes.Length);    // kept for the life of the app, as GDI+ requires
            Marshal.Copy(bytes, 0, mem, bytes.Length);
            var pfc = new PrivateFontCollection();
            pfc.AddMemoryFont(mem, bytes.Length);
            uint installed = 0;
            AddFontMemResourceEx(mem, (uint)bytes.Length, IntPtr.Zero, ref installed);   // also for text boxes (typing on the card)
            Keep.Add(pfc);
            var fam = pfc.Families[0];
            var style = new[] { FontStyle.Regular, FontStyle.Bold, FontStyle.Italic, FontStyle.Bold | FontStyle.Italic }.FirstOrDefault(fam.IsStyleAvailable);
            if (!Embedded.TryGetValue(family, out var faces)) Embedded[family] = faces = new SortedDictionary<int, Face>();
            faces[weight] = new Face { Family = fam, Style = style };
        }
        loaded = true;
    }

    static readonly Dictionary<string, string> RegisteredFiles = new();   // file hash → family name

    /// <summary>
    /// Adds a font file the user chose (kept inside designs), so items can use it like DM Sans: for drawing and for
    /// typing on the card. Returns its family name. A file added twice is only registered once.
    /// </summary>
    public static string Register(byte[] bytes)
    {
        Load();
        string hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));
        lock (Gate)
        {
            if (RegisteredFiles.TryGetValue(hash, out var known)) return known;
            var mem = Marshal.AllocCoTaskMem(bytes.Length);   // kept for the life of the app, as GDI+ requires
            Marshal.Copy(bytes, 0, mem, bytes.Length);
            var pfc = new PrivateFontCollection();
            pfc.AddMemoryFont(mem, bytes.Length);
            if (pfc.Families.Length == 0) { Marshal.FreeCoTaskMem(mem); throw new InvalidDataException("That file is not a font Windows can read."); }
            var fam = pfc.Families[0];
            RegisteredFiles[hash] = fam.Name;
            Keep.Add(pfc);
            uint installed = 0;
            AddFontMemResourceEx(mem, (uint)bytes.Length, IntPtr.Zero, ref installed);
            var style = new[] { FontStyle.Regular, FontStyle.Bold, FontStyle.Italic, FontStyle.Bold | FontStyle.Italic }.First(fam.IsStyleAvailable);
            int weight = style.HasFlag(FontStyle.Bold) ? 700 : 400;
            if (!Embedded.TryGetValue(fam.Name, out var faces)) Embedded[fam.Name] = faces = new SortedDictionary<int, Face>();
            faces[weight] = new Face { Family = fam, Style = style };
            Cache.Clear();
            return fam.Name;
        }
    }

    /// <summary>The fonts added by the user so far (their family names).</summary>
    public static IEnumerable<string> Added() { Load(); lock (Gate) return Embedded.Keys.Where(k => k is not ("DM Sans" or "Manrope")).ToList(); }

    public static bool IsEmbedded(string name) { Load(); return Embedded.ContainsKey(name); }

    /// <summary>A font for card text, sized in pixels. <paramref name="slant"/> is true when the caller must
    /// slant the text itself because the font has no italic face.</summary>
    public static Font Get(string css, int weight, bool italic, float px, out bool slant)
    {
        Load();
        px = Math.Max(0.5f, px);
        if (Cache.Count > 300) Trim();
        string name = Card.FirstFontName(css);
        if (name.Equals("Helvetica", StringComparison.OrdinalIgnoreCase)) name = "Arial";
        string key = $"{name}|{weight}|{italic}|{px:0.###}";
        slant = false;
        if (Embedded.TryGetValue(name, out var faces))
        {
            slant = italic;
            if (Cache.TryGetValue(key, out var f)) return f;
            // the nearest weight, as CSS picks it: at or below 500 look down first, above 500 look up first
            int best = faces.Keys.OrderBy(w => Math.Abs(w - weight) * 2 + (weight > 500 ? (w < weight ? 1 : 0) : (w > weight ? 1 : 0))).First();
            var face = faces[best];
            return Cache[key] = new Font(face.Family, px, face.Style, GraphicsUnit.Pixel);
        }
        if (Cache.TryGetValue(key, out var sys)) { slant = italic && !sys.Italic; return sys; }
        var family = SystemFamily(name);
        var st = (weight >= 600 ? FontStyle.Bold : FontStyle.Regular) | (italic ? FontStyle.Italic : 0);
        if (!family.IsStyleAvailable(st)) st &= ~FontStyle.Italic;
        if (!family.IsStyleAvailable(st)) st = new[] { FontStyle.Regular, FontStyle.Bold }.FirstOrDefault(family.IsStyleAvailable);
        var font = new Font(family, px, st, GraphicsUnit.Pixel);
        slant = italic && !font.Italic;
        return Cache[key] = font;
    }

    /// <summary>Every zoom level, print resolution and item size makes its own font; past a few hundred they are let go
    /// (fonts are only used while one item is drawn, so none is in use here).</summary>
    static void Trim()
    {
        foreach (var f in Cache.Values) f.Dispose();
        Cache.Clear();
    }

    static readonly Dictionary<string, FontFamily> Families = new(StringComparer.OrdinalIgnoreCase);
    static FontFamily SystemFamily(string name)
    {
        lock (Gate)
        {
            if (Families.TryGetValue(name, out var f)) return f;
            try { f = new FontFamily(name); }
            catch { f = Embedded.TryGetValue("DM Sans", out var dm) ? dm[400].Family : FontFamily.GenericSansSerif; }
            return Families[name] = f;
        }
    }

    [System.Runtime.InteropServices.DllImport("gdi32.dll")] static extern IntPtr AddFontMemResourceEx(IntPtr font, uint length, IntPtr reserved, ref uint installed);

    /// <summary>A font for a text box over the card (typing on the card): the item's font at its size on screen.
    /// Text boxes can only show regular or bold, so other weights show as the nearer of the two.</summary>
    public static Font ForEditing(string css, int weight, bool italic, float px)
    {
        Load();
        px = Math.Max(1, px);
        string name = Card.FirstFontName(css);
        if (name.Equals("Helvetica", StringComparison.OrdinalIgnoreCase)) name = "Arial";
        FontFamily family;
        if (Embedded.TryGetValue(name, out var faces)) family = faces[faces.Keys.OrderBy(w => Math.Abs(w - weight)).First()].Family;
        else family = SystemFamily(name);
        var style = (weight >= 600 ? FontStyle.Bold : FontStyle.Regular) | (italic ? FontStyle.Italic : 0);
        foreach (var s in new[] { style, style & ~FontStyle.Italic, FontStyle.Regular, FontStyle.Bold })
            if (family.IsStyleAvailable(s)) return new Font(family, px, s, GraphicsUnit.Pixel);
        return new Font(FontFamily.GenericSansSerif, px, GraphicsUnit.Pixel);
    }

    /// <summary>The font's ascent and descent in pixels (the line box of CSS line-height is built from them).</summary>
    public static (float ascent, float descent) Metrics(Font font)
    {
        var fam = font.FontFamily;
        float em = fam.GetEmHeight(font.Style);
        return (fam.GetCellAscent(font.Style) * font.Size / em, fam.GetCellDescent(font.Style) * font.Size / em);
    }
}
