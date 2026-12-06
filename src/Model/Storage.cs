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
        try { return ProjectFile.Parse(File.ReadAllText(path), out skipped); }
        catch
        {
            recovery = Path.Combine(DataDir, $"recovered-design-{DateTime.Now:yyyyMMdd-HHmmss}.json");
            try { File.Move(path, recovery); } catch { recovery = null; }
            return null;
        }
    }

    public static void SaveCurrent(Project p) => WriteAtomic(CurrentFile, ProjectFile.ToJson(p, indented: false));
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
            if (o["zoom"] is JsonValue z && z.TryGetValue(out int zoom)) s.Zoom = Math.Clamp(zoom, 50, 200);
            if (o["printers"] is JsonObject printers)
                foreach (var (pc, node) in printers)
                {
                    if (node is not JsonObject po) continue;
                    var p = new PcPrinter();
                    if (po["printer"] is JsonValue pn && pn.TryGetValue(out string name)) p.Printer = name ?? "";
                    if (po["offsetX"] is JsonValue ox && ox.TryGetValue(out double dx)) p.OffsetX = Math.Clamp(dx, -10, 10);
                    if (po["offsetY"] is JsonValue oy && oy.TryGetValue(out double dy)) p.OffsetY = Math.Clamp(dy, -10, 10);
                    if (po["preferences"] is JsonValue pp && pp.TryGetValue(out string prefs)) p.Preferences = prefs;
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
                ["printColor"] = PrintColor, ["templateFolder"] = TemplateFolder, ["zoom"] = Zoom,
            };
            var printers = new JsonObject();
            foreach (var (pc, p) in Printers)
                printers[pc] = new JsonObject { ["printer"] = p.Printer, ["offsetX"] = p.OffsetX, ["offsetY"] = p.OffsetY, ["preferences"] = p.Preferences };
            o["printers"] = printers;
            Storage.WriteAtomic(Storage.SettingsFile, o.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }
}
