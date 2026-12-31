using System.Diagnostics;
using System.Net;
using System.Reflection;
using System.Text;

namespace CardStudio.UI;

/// <summary>
/// The user manual: one HTML page built into the exe (Help/Manual.html), so it always matches the version in use.
/// It opens in the browser at the topic for the window (and the item) you are on (F1), with a contents list, a search
/// box and printing. The same approach as TeamWork's manual; the text is Card Studio's own.
/// </summary>
public static class Manual
{
    /// <summary>Every topic F1 can open (section ids in Manual.html), for the checks.</summary>
    public static readonly string[] HelpTopics =
    {
        "start", "design", "text", "pictures", "codes", "layers", "rulers", "library", "fillin", "templates",
        "numbers", "print", "resume", "merge", "database", "history", "printer", "ribbon", "versions", "keys",
    };

    /// <summary>The manual's HTML, with this version filled in.</summary>
    public static string Html()
    {
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("Manual.html")
                      ?? throw new InvalidOperationException("The user manual is missing from this copy of Card Studio.");
        using var r = new StreamReader(s, Encoding.UTF8);
        var ver = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "";
        return r.ReadToEnd().Replace("{{VERSION}}", WebUtility.HtmlEncode(ver));
    }

    /// <summary>The section ids the manual has (for checks).</summary>
    public static HashSet<string> Topics() =>
        System.Text.RegularExpressions.Regex.Matches(Html(), "<section id=\"([a-z]+)\"").Select(m => m.Groups[1].Value).ToHashSet();

    /// <summary>
    /// Writes the manual to this PC's temp folder and returns the file to open for a topic. A browser drops the
    /// "#topic" part when a file is opened from Windows, so a tiny page that forwards to it is used for that.
    /// </summary>
    public static string Write(string topic = null)
    {
        var dir = Path.Combine(Path.GetTempPath(), "Card Studio", "manual");
        Directory.CreateDirectory(dir);
        var page = Path.Combine(dir, "Card Studio manual.html");
        File.WriteAllText(page, Html(), Encoding.UTF8);
        if (string.IsNullOrEmpty(topic)) return page;
        var go = Path.Combine(dir, $"open-{topic}.html");
        File.WriteAllText(go, $"<!DOCTYPE html><meta charset=\"utf-8\"><meta http-equiv=\"refresh\" content=\"0; url=Card%20Studio%20manual.html#{topic}\">" +
                              $"<a href=\"Card%20Studio%20manual.html#{topic}\">Open the manual</a>", Encoding.UTF8);
        return go;
    }

    /// <summary>Tests: the topic the last Open asked for, instead of opening the browser.</summary>
    public static string OpenedForTests;
    public static bool TestMode;

    /// <summary>Opens the manual in the browser, at a topic (null = the beginning).</summary>
    public static void Open(IWin32Window owner, string topic = null)
    {
        if (TestMode) { OpenedForTests = topic ?? "start"; return; }
        try { Process.Start(new ProcessStartInfo(Write(topic)) { UseShellExecute = true }); }
        catch (Exception ex) { Msg.Unexpected(owner, ex, "User manual", "The user manual could not be opened: "); }
    }
}
