using System.Text.Json;
using System.Text.Json.Nodes;

namespace CardStudio.Model;

/// <summary>
/// Where the app keeps its files: a "Card Studio Data" folder next to the exe, so designs, templates and settings
/// travel with it (for example on a USB stick). If that folder can't be written to, %APPDATA%\Card Studio is used
/// instead. Neither needs administrator rights.
/// </summary>
public static class Storage
{
    static string dir;
    public static string OverrideDir;   // tests

    public static string DataDir
    {
        get
        {
            if (OverrideDir != null) { Directory.CreateDirectory(OverrideDir); return OverrideDir; }
            if (dir != null) return dir;
            var exeDir = Path.GetDirectoryName(Environment.ProcessPath) ?? AppContext.BaseDirectory;
            foreach (var candidate in new[] { Path.Combine(exeDir, "Card Studio Data"), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Card Studio") })
            {
                try
                {
                    Directory.CreateDirectory(candidate);
                    var probe = Path.Combine(candidate, ".write-test");
                    File.WriteAllText(probe, "");
                    File.Delete(probe);
                    return dir = candidate;
                }
                catch { }
            }
            return dir = Path.GetTempPath();
        }
    }

    public static string CurrentFile => Path.Combine(DataDir, "current-design.json");
    public static string SettingsFile => Path.Combine(DataDir, "settings.json");
    public static string DefaultTemplateDir => Path.Combine(DataDir, "Templates");

    /// <summary>Writes a file in one go: a half-written file never replaces a good one.</summary>
    public static void WriteAtomic(string path, string text)
    {
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, text);
        if (File.Exists(path)) File.Replace(tmp, path, null, true);
        else File.Move(tmp, path);
    }

    /// <summary>
    /// The design that was open last time. One that can't be read is renamed to a recovery file instead of being
    /// overwritten by the next autosave; <paramref name="recovery"/> names it.
    /// </summary>
    public static Project LoadCurrent(out string recovery, out int skipped)
    {
        recovery = null; skipped = 0;
        var path = CurrentFile;
        if (!File.Exists(path)) return null;
        try
        {
            try { return ProjectFile.Parse(File.ReadAllText(path), out skipped, Pictures.Resolve); }
            finally { Pictures.EndLoad(); }
        }
        catch
        {
            recovery = Path.Combine(DataDir, $"recovered-design-{DateTime.Now:yyyyMMdd-HHmmss}.json");
            try { File.Move(path, recovery); } catch { recovery = null; }
            return null;
        }
    }

    /// <summary>Autosave: the design with its pictures as references to files in the Pictures folder, so the file is
    /// a few kilobytes instead of megabytes. (Save project and templates still put the pictures inside the file.)</summary>
    public static void SaveCurrent(Project p) => WriteAtomic(CurrentFile, ProjectFile.ToJson(p, indented: false, Pictures.Store));
}

/// <summary>App settings (settings.json in the data folder).</summary>
public sealed class Settings
{
    public string Theme = "System";   // System, Light, Dark, Sunrise or Sunset (TeamWork's themes)
    public string NextCardNumber = "001";
    public bool PrintBothSides = true;
    public string PrintColor = "vivid";   // vivid, extra, standard
    public string TemplateFolder;
    public int Zoom = 100;
    public bool ShowSafeArea = true, ShowGrid;
    public List<string> BrandColors = new();   // #rrggbb, shown as the custom colours of every colour picker

    /// <summary>A run that is printing now, saved before its first card goes out and cleared once the run is answered
    /// for, so a crash (a printer driver can take the program down) can't lose which numbers were used. Null: none.</summary>
    public PrintHistory.Entry PrintingRun;
    /// <summary>The card number after <see cref="PrintingRun"/> (the counter's next number if it all printed), or "".</summary>
    public string PrintingRunNext = "";

    /// <summary>
    /// The card printer of one computer, as in TeamWork: chosen once, then cards print straight to it without the
    /// Windows print dialog. The data folder travels with the app (a USB stick), so each computer keeps its own
    /// entry, found by its name.
    /// </summary>
    public sealed class PcPrinter
    {
        public string Printer = "";          // empty: ask with the Windows print dialog each time
        public double OffsetX, OffsetY;      // mm: moves the printed card right / down on this printer (minus: left / up)
        public string Preferences;           // the printer driver's settings (DEVMODE), base64; null: the driver's defaults
        // the Database page's two workbooks on this computer (each PC has its own OneDrive folder path); "" = not chosen
        public string LogBook = "", RequestBook = "";
    }
    public Dictionary<string, PcPrinter> Printers = new(StringComparer.OrdinalIgnoreCase);
    public PcPrinter ThisPc
    {
        get
        {
            var key = Environment.MachineName;
            if (!Printers.TryGetValue(key, out var p)) Printers[key] = p = new PcPrinter();
            return p;
        }
    }

    public static Settings Load()
    {
        var s = new Settings();
        try
        {
            if (JsonNode.Parse(File.ReadAllText(Storage.SettingsFile)) is not JsonObject o) return s;
            if (o["theme"] is JsonValue th && th.TryGetValue(out string theme)) s.Theme = theme;
            if (o["nextCardNumber"] is JsonValue n && n.TryGetValue(out string next)) s.NextCardNumber = next;
            if (o["printBothSides"] is JsonValue b && b.TryGetValue(out bool both)) s.PrintBothSides = both;
            if (o["printColor"] is JsonValue c && c.TryGetValue(out string color) && color is "vivid" or "extra" or "standard") s.PrintColor = color;
            if (o["templateFolder"] is JsonValue t && t.TryGetValue(out string folder)) s.TemplateFolder = folder;
            if (o["zoom"] is JsonValue z && z.TryGetValue(out int zoom)) s.Zoom = Math.Clamp(zoom, 25, 400);
            if (o["showSafeArea"] is JsonValue sa && sa.TryGetValue(out bool showSafe)) s.ShowSafeArea = showSafe;
            if (o["showGrid"] is JsonValue sg && sg.TryGetValue(out bool showGrid)) s.ShowGrid = showGrid;
            if (o["brandColors"] is JsonArray bc) s.BrandColors = bc.Select(n => n is JsonValue v && v.TryGetValue(out string c) && Colors.IsColor(c) ? c : null).Where(c => c != null).Take(16).ToList();
            if (o["printingRun"] is JsonObject pr) s.PrintingRun = PrintHistory.FromJson(pr);
            if (o["printingRunNext"] is JsonValue prn && prn.TryGetValue(out string runNext)) s.PrintingRunNext = runNext ?? "";
            if (o["printers"] is JsonObject printers)
                foreach (var (pc, node) in printers)
                {
                    if (node is not JsonObject po) continue;
                    var p = new PcPrinter();
                    if (po["printer"] is JsonValue pn && pn.TryGetValue(out string name)) p.Printer = name ?? "";
                    if (po["offsetX"] is JsonValue ox && ox.TryGetValue(out double dx)) p.OffsetX = Math.Clamp(dx, -10, 10);
                    if (po["offsetY"] is JsonValue oy && oy.TryGetValue(out double dy)) p.OffsetY = Math.Clamp(dy, -10, 10);
                    if (po["preferences"] is JsonValue pp && pp.TryGetValue(out string prefs)) p.Preferences = prefs;
                    if (po["logBook"] is JsonValue lb && lb.TryGetValue(out string logBook)) p.LogBook = logBook ?? "";
                    if (po["requestBook"] is JsonValue rb && rb.TryGetValue(out string requestBook)) p.RequestBook = requestBook ?? "";
                    s.Printers[pc] = p;
                }
        }
        catch { }
        return s;
    }

    public void Save()
    {
        try
        {
            var o = new JsonObject
            {
                ["theme"] = Theme, ["nextCardNumber"] = NextCardNumber, ["printBothSides"] = PrintBothSides,
                ["printColor"] = PrintColor, ["templateFolder"] = TemplateFolder, ["zoom"] = Zoom, ["showSafeArea"] = ShowSafeArea, ["showGrid"] = ShowGrid, ["brandColors"] = new JsonArray(BrandColors.Select(c => (JsonNode)c).ToArray()),
            };
            var printers = new JsonObject();
            foreach (var (pc, p) in Printers)
                printers[pc] = new JsonObject { ["printer"] = p.Printer, ["offsetX"] = p.OffsetX, ["offsetY"] = p.OffsetY, ["preferences"] = p.Preferences, ["logBook"] = p.LogBook, ["requestBook"] = p.RequestBook };
            o["printers"] = printers;
            if (PrintingRun != null) { o["printingRun"] = PrintHistory.ToJson(PrintingRun); o["printingRunNext"] = PrintingRunNext; }   // only while printing
            Storage.WriteAtomic(Storage.SettingsFile, o.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }
}

/// <summary>
/// The autosaved design's pictures, as files in "Card Studio Data\Pictures", named by their content (a SHA-256), so
/// each picture is written once however often the design is saved and however many items use it. In the design they
/// appear as "cardstudio-picture:&lt;name&gt;".
/// </summary>
public static class Pictures
{
    const string Prefix = "cardstudio-picture:";
    public static string Dir => Path.Combine(Storage.DataDir, "Pictures");
    // The reference of each picture string, worked out once (pictures are shared strings, so this is by reference).
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<string, string> Refs = new();

    /// <summary>The stored reference for a data: URL, writing its file the first time.</summary>
    public static string Store(string dataUrl)
    {
        if (dataUrl == null || !dataUrl.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase)) return dataUrl;
        if (Refs.TryGetValue(dataUrl, out var known) && File.Exists(Path.Combine(Dir, known[Prefix.Length..]))) return known;
        int comma = dataUrl.IndexOf(',');
        var bytes = Convert.FromBase64String(dataUrl[(comma + 1)..]);
        string type = dataUrl[11..dataUrl.IndexOf(';')].ToLowerInvariant();
        string ext = type switch { "jpeg" => "jpg", "svg+xml" => "svg", var t when t.All(char.IsLetterOrDigit) => t, _ => "img" };
        string name = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes), 0, 16).ToLowerInvariant() + "." + ext;
        var path = Path.Combine(Dir, name);
        if (!File.Exists(path))
        {
            Directory.CreateDirectory(Dir);
            var tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.WriteAllBytes(tmp, bytes);
            try { File.Move(tmp, path); } catch (IOException) { File.Delete(tmp); }   // written meanwhile by another save
        }
        var reference = Prefix + name;
        Refs.AddOrUpdate(dataUrl, reference);
        return reference;
    }

    /// <summary>The data: URL of a stored reference (null when its file is missing); anything else is returned as it is.</summary>
    public static string Resolve(string value)
    {
        if (value == null || !value.StartsWith(Prefix, StringComparison.Ordinal)) return value;
        var name = value[Prefix.Length..];
        if (name.Length == 0 || name.Any(c => !(char.IsAsciiLetterOrDigit(c) || c == '.'))) return null;
        lock (Loaded)
        {
            if (Loaded.TryGetValue(name, out var same)) return same;   // one string per picture, however many items use it
            var path = Path.Combine(Dir, name);
            if (!File.Exists(path)) return null;
            string ext = Path.GetExtension(name).TrimStart('.').ToLowerInvariant();
            string type = ext switch { "jpg" => "jpeg", "svg" => "svg+xml", var e => e };
            var url = $"data:image/{type};base64," + Convert.ToBase64String(File.ReadAllBytes(path));
            Refs.AddOrUpdate(url, value);
            return Loaded[name] = url;
        }
    }
    static readonly Dictionary<string, string> Loaded = new();
    /// <summary>Ends a load: the strings now live in the design (and are remembered by reference for saving).</summary>
    public static void EndLoad() { lock (Loaded) Loaded.Clear(); }

    /// <summary>Deletes picture files the saved design no longer uses (at start-up, before anything else is saved).</summary>
    public static void Clean()
    {
        try
        {
            if (!Directory.Exists(Dir) || !File.Exists(Storage.CurrentFile)) return;
            // the saved design, any recovered designs and the kept versions keep their pictures
            var files = Directory.EnumerateFiles(Storage.DataDir, "*.json").Where(f => !f.EndsWith("settings.json"));
            if (Directory.Exists(Versions.Dir)) files = files.Concat(Directory.EnumerateFiles(Versions.Dir, "*.json"));
            var text = string.Concat(files.Select(File.ReadAllText));
            foreach (var file in Directory.EnumerateFiles(Dir))
            {
                var name = Path.GetFileName(file);
                if (name.EndsWith(".tmp") || !text.Contains(Prefix + name)) File.Delete(file);
            }
        }
        catch { }
    }
}
