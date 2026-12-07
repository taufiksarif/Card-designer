using System.Globalization;
using System.Text.Json.Nodes;

namespace CardStudio.Model;

/// <summary>
/// Earlier versions of the design, kept in "Card Studio Data\Versions" so a design can go back to how it was, also
/// after Card Studio was closed (Undo only reaches back to when it started). A version is kept automatically before
/// the design is replaced (New, Open, a template, restoring a version), when it is saved to a file, when Print cards
/// is opened and every 10 minutes while it is being changed; and whenever the user keeps one with a name. Each is a
/// small file like the autosave, its pictures as references to the Pictures folder. The newest
/// <see cref="MaxAutomatic"/> automatic versions are kept; named ones stay until they are deleted.
/// </summary>
public static class Versions
{
    public const int MaxAutomatic = 40;
    public static readonly TimeSpan EditingInterval = TimeSpan.FromMinutes(10);
    public static string Dir => Path.Combine(Storage.DataDir, "Versions");
    static readonly object Gate = new();
    static DateTime lastWhileEditing = DateTime.MinValue;

    public sealed class Entry
    {
        public string Path;
        public DateTime Time;
        public string Reason = "", Label, Design = "";
        public bool Named => !string.IsNullOrWhiteSpace(Label);
        /// <summary>What the list shows: the name it was kept with, or why it was kept.</summary>
        public string Why => Named ? "“" + Label + "”" : Reason;
    }

    /// <summary>Keeps a version of the design. An automatic one is skipped when the design is the same as the newest
    /// version. Returns the version kept, or null (unchanged, or it could not be written).</summary>
    public static Entry Keep(Project p, string reason, string label = null)
    {
        try
        {
            var design = JsonNode.Parse(ProjectFile.ToJson(p, indented: false, Pictures.Store));
            lock (Gate)
            {
                Directory.CreateDirectory(Dir);
                if (string.IsNullOrWhiteSpace(label) && NewestDesign() == design.ToJsonString()) return null;
                var time = DateTime.Now;
                var path = System.IO.Path.Combine(Dir, time.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture) + ".json");
                while (File.Exists(path)) { time = time.AddMilliseconds(1); path = System.IO.Path.Combine(Dir, time.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture) + ".json"); }
                var o = new JsonObject
                {
                    ["time"] = time.ToString("o", CultureInfo.InvariantCulture),
                    ["reason"] = reason ?? "",
                    ["label"] = string.IsNullOrWhiteSpace(label) ? null : label.Trim(),
                    ["design"] = design,
                };
                Storage.WriteAtomic(path, o.ToJsonString());
                Prune();
                return new Entry { Path = path, Time = time, Reason = reason ?? "", Label = string.IsNullOrWhiteSpace(label) ? null : label.Trim(), Design = p.Name };
            }
        }
        catch { return null; }
    }

    /// <summary>Called with each autosave: keeps a version when the last one kept while editing is
    /// <see cref="EditingInterval"/> old.</summary>
    public static void KeepWhileEditing(Project p)
    {
        lock (Gate)
        {
            if (lastWhileEditing == DateTime.MinValue) lastWhileEditing = DateTime.Now;   // not right at the start
            if (DateTime.Now - lastWhileEditing < EditingInterval) return;
            lastWhileEditing = DateTime.Now;
        }
        Keep(p, "While editing");
    }

    /// <summary>All versions, newest first.</summary>
    public static List<Entry> List()
    {
        var list = new List<Entry>();
        if (!Directory.Exists(Dir)) return list;
        foreach (var f in Directory.EnumerateFiles(Dir, "*.json"))
        {
            try
            {
                if (JsonNode.Parse(File.ReadAllText(f)) is not JsonObject o) continue;
                var e = new Entry { Path = f };
                if (o["time"] is JsonValue t && t.TryGetValue(out string ts) && DateTime.TryParse(ts, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var time)) e.Time = time;
                else e.Time = File.GetLastWriteTime(f);
                if (o["reason"] is JsonValue r && r.TryGetValue(out string reason)) e.Reason = reason;
                if (o["label"] is JsonValue l && l.TryGetValue(out string label)) e.Label = label;
                if (o["design"] is JsonObject d && d["name"] is JsonValue n && n.TryGetValue(out string name)) e.Design = name;
                list.Add(e);
            }
            catch { }
        }
        return list.OrderByDescending(e => e.Time).ToList();
    }

    /// <summary>Opens a version's design (its pictures read back from the Pictures folder).</summary>
    public static Project Load(Entry e)
    {
        if (JsonNode.Parse(File.ReadAllText(e.Path)) is not JsonObject o || o["design"] is not JsonObject d) throw new InvalidDataException("Not a design version.");
        try { return ProjectFile.Parse(d.ToJsonString(), out _, Pictures.Resolve); }
        finally { Pictures.EndLoad(); }
    }

    public static void Delete(Entry e) { lock (Gate) File.Delete(e.Path); }

    /// <summary>Gives a version a name (so it is kept), or takes it away (null).</summary>
    public static void Rename(Entry e, string label)
    {
        lock (Gate)
        {
            if (JsonNode.Parse(File.ReadAllText(e.Path)) is not JsonObject o) return;
            o["label"] = string.IsNullOrWhiteSpace(label) ? null : label.Trim();
            Storage.WriteAtomic(e.Path, o.ToJsonString());
            e.Label = string.IsNullOrWhiteSpace(label) ? null : label.Trim();
        }
    }

    // the newest version's design, as written (to skip keeping the same design twice)
    static string NewestDesign()
    {
        var newest = Directory.EnumerateFiles(Dir, "*.json").OrderByDescending(f => System.IO.Path.GetFileName(f), StringComparer.Ordinal).FirstOrDefault();
        if (newest == null) return null;
        try { return (JsonNode.Parse(File.ReadAllText(newest)) as JsonObject)?["design"]?.ToJsonString(); }
        catch { return null; }
    }

    static void Prune()
    {
        var automatic = List().Where(e => !e.Named).Skip(MaxAutomatic);
        foreach (var e in automatic) try { File.Delete(e.Path); } catch { }
    }
}
