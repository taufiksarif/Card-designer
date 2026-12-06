using CardStudio.Render;

namespace CardStudio.Model;

/// <summary>
/// The asset library in "Card Studio Data\Library": logos and pictures to reuse (Pictures), and fonts the user added
/// (Fonts), available in every design. A font used in a design is also kept inside it, so it prints anywhere.
/// Brand colours are kept in the settings and appear as the custom colours of every colour picker.
/// </summary>
public static class Library
{
    public static string Dir => Path.Combine(Storage.DataDir, "Library");
    public static string PicturesDir => Path.Combine(Dir, "Pictures");
    public static string FontsDir => Path.Combine(Dir, "Fonts");
    static readonly string[] PictureTypes = { ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".tif", ".tiff" };
    static readonly Dictionary<string, string> fontFiles = new(StringComparer.OrdinalIgnoreCase);   // family → file

    public static List<string> Pictures()
    {
        if (!Directory.Exists(PicturesDir)) return new();
        return Directory.EnumerateFiles(PicturesDir).Where(f => PictureTypes.Contains(Path.GetExtension(f).ToLowerInvariant()))
            .OrderBy(f => Path.GetFileName(f), StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>Copies a picture (a file, or a picture in the design) into the library.</summary>
    public static string AddPicture(string dataUrl, string name)
    {
        Directory.CreateDirectory(PicturesDir);
        int comma = dataUrl.IndexOf(',');
        string type = dataUrl[11..dataUrl.IndexOf(';')].ToLowerInvariant();
        string ext = type == "jpeg" ? ".jpg" : "." + (type.All(char.IsLetterOrDigit) ? type : "png");
        var baseName = Templates.SafeFileName(Path.GetFileNameWithoutExtension(string.IsNullOrWhiteSpace(name) ? "picture" : name));
        var path = Path.Combine(PicturesDir, baseName + ext);
        for (int i = 2; File.Exists(path); i++) path = Path.Combine(PicturesDir, $"{baseName} {i}{ext}");
        File.WriteAllBytes(path, Convert.FromBase64String(dataUrl[(comma + 1)..]));
        return path;
    }

    /// <summary>Adds a font file to the library and to the app; returns its family name.</summary>
    public static string AddFont(string file)
    {
        var bytes = File.ReadAllBytes(file);
        var family = Fonts.Register(bytes);   // throws when it isn't a font
        Directory.CreateDirectory(FontsDir);
        var target = Path.Combine(FontsDir, Path.GetFileName(file));
        if (!File.Exists(target)) File.Copy(file, target);
        fontFiles[family] = target;
        return family;
    }

    /// <summary>Makes the library's fonts available (at start-up).</summary>
    public static void LoadFonts()
    {
        if (!Directory.Exists(FontsDir)) return;
        foreach (var file in Directory.EnumerateFiles(FontsDir).Where(f => Path.GetExtension(f).ToLowerInvariant() is ".ttf" or ".otf"))
            try { fontFiles[Fonts.Register(File.ReadAllBytes(file))] = file; } catch { }
    }

    /// <summary>The font file of a family from the library (to keep it inside a design), or null.</summary>
    public static byte[] FontBytes(string family) => fontFiles.TryGetValue(family, out var f) && File.Exists(f) ? File.ReadAllBytes(f) : null;

    public static void RemoveFont(string family)
    {
        if (fontFiles.TryGetValue(family, out var f)) { try { File.Delete(f); } catch { } fontFiles.Remove(family); }
    }

    public static IEnumerable<string> FontFamilies => fontFiles.Keys.OrderBy(k => k, StringComparer.CurrentCultureIgnoreCase);
}
