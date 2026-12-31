using System.Diagnostics;
using System.Text;
using CardStudio.Model.Excel;
using CardStudio.Render;

namespace CardStudio.Model;

/// <summary>
/// Unexpected errors, written to one plain text file in the data folder for whoever has to find out what went wrong
/// (as in TeamWork). Nothing is ever sent. A person's own mistake (<see cref="UserError"/>) and a busy Excel
/// (<see cref="LockedException"/>) are not written. At 1 MB the file becomes "….old.txt"; the same error from the
/// same place is written every 10 minutes at most. Never throws. Keep passwords and keys out of exception messages.
/// </summary>
public static class ErrorLog
{
    const long Most = 1_000_000;
    static readonly TimeSpan Again = TimeSpan.FromMinutes(10);
    static readonly object gate = new();
    static readonly Dictionary<string, DateTime> seen = new();

    /// <summary>Test modes write nothing, unless they name their own file.</summary>
    public static bool TestMode;
    public static string TestFile;
    public static string FilePath => TestFile ?? Path.Combine(Storage.DataDir, "CardStudio.errors.txt");
    public static string OldFile => Path.ChangeExtension(FilePath, ".old.txt");

    /// <summary>True when the error is in the file (also when it was written a moment ago).</summary>
    public static bool Write(Exception ex, string where)
    {
        if (ex is null or UserError or LockedException || (TestMode && TestFile == null)) return false;
        try
        {
            lock (gate)
            {
                var key = where + ex;
                if (seen.TryGetValue(key, out var at) && DateTime.UtcNow - at < Again) return true;
                if (seen.Count > 200) seen.Clear();
                var file = FilePath;
                if (File.Exists(file) && new FileInfo(file).Length > Most) File.Move(file, OldFile, true);
                using var me = Process.GetCurrentProcess();
                File.AppendAllText(file, new StringBuilder()
                    .AppendLine($"==== {DateTime.Now:yyyy-MM-dd HH:mm:ss}   Card Studio {typeof(ErrorLog).Assembly.GetName().Version?.ToString(3)}   {Environment.MachineName}   {where}")
                    .AppendLine($"Windows {Environment.OSVersion.Version}, up {(DateTime.Now - me.StartTime).TotalMinutes:0} min")
                    .AppendLine(ex.ToString()).AppendLine().ToString(), Encoding.UTF8);
                seen[key] = DateTime.UtcNow;
                return true;
            }
        }
        catch { return false; }
    }
}
