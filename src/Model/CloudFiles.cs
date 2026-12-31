using System.Collections.Concurrent;
using System.Runtime.InteropServices;

namespace CardStudio.Model;

/// <summary>
/// The shared workbooks in OneDrive, as in TeamWork: which folders OneDrive syncs on this PC, and marking a workbook
/// "Always keep on this device" so reading it never waits for a download or fails offline. Never throws.
/// </summary>
public static class CloudFiles
{
    const uint Normal = 0x80, Offline = 0x1000, Pinned = 0x80000, Unpinned = 0x100000, RecallOnOpen = 0x40000, RecallOnDataAccess = 0x400000;
    /// <summary>The attributes SetFileAttributes accepts: read-only, hidden, system, archive, temporary, offline, not indexed, pinned, unpinned.</summary>
    const uint Settable = 0x1 | 0x2 | 0x4 | 0x20 | 0x100 | Offline | 0x2000 | Pinned | Unpinned;
    const uint Invalid = 0xFFFFFFFF;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern uint GetFileAttributesW(string path);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] static extern bool SetFileAttributesW(string path, uint attributes);

    static readonly ConcurrentDictionary<string, DateTime> keptAt = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Marks a workbook in OneDrive "Always keep on this device" (looked at every 10 minutes at most). A file
    /// outside OneDrive is left as it is.</summary>
    public static void KeepWorkbook(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        if (keptAt.TryGetValue(path, out var at) && DateTime.UtcNow - at < TimeSpan.FromMinutes(10)) return;
        keptAt[path] = DateTime.UtcNow;
        try { if (File.Exists(path) && IsSynced(path)) Keep(path); } catch { }
    }

    /// <summary>Sets the mark; whether it is set afterwards.</summary>
    public static bool Keep(string path)
    {
        var a = GetFileAttributesW(path);
        if (a == Invalid) return false;
        if ((a & Pinned) != 0 && (a & Unpinned) == 0) return true;
        var want = ((a & Settable) | Pinned) & ~Unpinned;
        return SetFileAttributesW(path, want == 0 ? Normal : want);
    }

    public static bool IsSynced(string path)
    {
        string full;
        try { full = Path.GetFullPath(path); } catch { return false; }
        if (Folders().Any(f => full.StartsWith(f + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))) return true;
        var a = GetFileAttributesW(full);
        return a != Invalid && (a & (Pinned | Unpinned | Offline | RecallOnOpen | RecallOnDataAccess)) != 0;
    }

    /// <summary>The folders OneDrive syncs for this Windows account: the synced SharePoint libraries and shortcuts, and
    /// the personal and work OneDrive.</summary>
    public static List<string> Folders()
    {
        var list = new List<string>();
        void Add(string folder)
        {
            if (string.IsNullOrWhiteSpace(folder)) return;
            try
            {
                var full = Path.GetFullPath(folder.Trim()).TrimEnd(Path.DirectorySeparatorChar);
                if (full.Length > 3 && !list.Contains(full, StringComparer.OrdinalIgnoreCase)) list.Add(full);
            }
            catch { }
        }
        foreach (var name in new[] { "OneDriveCommercial", "OneDrive", "OneDriveConsumer" }) Add(Environment.GetEnvironmentVariable(name));
        try
        {
            using var providers = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\SyncEngines\Providers\OneDrive");
            foreach (var name in providers?.GetSubKeyNames() ?? Array.Empty<string>())
            {
                using var k = providers.OpenSubKey(name);
                Add(k?.GetValue("MountPoint") as string);
            }
        }
        catch { }
        return list;
    }
}
