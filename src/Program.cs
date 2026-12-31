using CardStudio.Model;
using CardStudio.UI;

namespace CardStudio;

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        if (args.Length >= 1 && args[0].StartsWith("--")) return SelfTest.Run(args);

        // One window at a time, so two copies never write to the same saved design.
        using var single = new Mutex(true, SingleInstanceName(Storage.DataDir), out bool first);
        if (!first)
        {
            MessageBox.Show("Card Studio is already open.", "Card Studio", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return 0;
        }
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (s, e) => Msg.Unexpected(null, e.Exception, "Screen");
        AppDomain.CurrentDomain.UnhandledException += (s, e) => { if (e.ExceptionObject is Exception ex) Msg.Unexpected(null, ex, "The app had to close"); };
        TaskScheduler.UnobservedTaskException += (s, e) => { ErrorLog.Write(e.Exception, "Background"); e.SetObserved(); };
        var settings = Settings.Load();
        Theme.Init(Theme.ParseMode(settings.Theme));
        using var main = new MainForm(settings);
        main.LoadStartDesign();
        Application.Run(main);
        return 0;
    }

    /// <summary>
    /// The lock's name for a data folder: the same in every process (a SHA-256 of the folder path), so a second
    /// copy using the same folder finds the first. (string.GetHashCode is different in every .NET process.)
    /// </summary>
    public static string SingleInstanceName(string dataDir)
    {
        var path = Path.GetFullPath(dataDir).TrimEnd('\\', '/').ToLowerInvariant();
        var hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(path));
        return @"Local\CardStudio.SingleInstance." + Convert.ToHexString(hash, 0, 16);
    }
}
