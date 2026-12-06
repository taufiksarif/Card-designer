using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Printing;
using System.Text.Json.Nodes;
using CardStudio.Model;
using CardStudio.Render;
using CardStudio.UI;

namespace CardStudio;

/// <summary>
/// Non-interactive modes for testing and building:
///   --selftest &lt;scratch dir&gt;        functional tests (model, numbering, codes, rendering, storage, printing to PDF)
///   --shots &lt;out dir&gt;               renders the windows to PNG at 1366 × 728
///   --render &lt;project.json&gt; &lt;out dir&gt;  draws both sides at 300 DPI
///   --make-icon &lt;out.ico&gt;            draws the app icon
/// </summary>
static class SelfTest
{
    static readonly List<string> Log = new();
    static int failures;

    public static int Run(string[] args)
    {
        try
        {
            switch (args[0])
            {
                case "--selftest" when args.Length >= 2: return Tests(args[1]);
                case "--shots" when args.Length >= 2: return Shots(args[1]);
                case "--interact" when args.Length >= 2: return Interact(args[1]);
                case "--probe" when args.Length >= 2: return Probe(args[1]);
                case "--bench" when args.Length >= 2: return Bench(args[1]);
                case "--render" when args.Length >= 3: return RenderFile(args[1], args[2]);
                case "--make-icon" when args.Length >= 2: AppIcon.WriteIco(args[1]); return 0;
                case "--icon-png" when args.Length >= 3: using (var pic = AppIcon.Picture(int.Parse(args[2]))) pic.Save(args[1], ImageFormat.Png); return 0;
                default: Console.Error.WriteLine("Unknown test mode."); return 2;
            }
        }
        catch (Exception ex) { File.AppendAllText(Path.Combine(Path.GetTempPath(), "cardstudio-selftest-crash.log"), ex + "\n"); Console.Error.WriteLine(ex); return 3; }
    }

    static void Check(bool ok, string what)
    {
        Log.Add((ok ? "PASS " : "FAIL ") + what);
        if (!ok) failures++;
    }

    static int Tests(string dir)
    {
        Directory.CreateDirectory(dir);
        Storage.OverrideDir = Path.Combine(dir, "data");
        if (Directory.Exists(Storage.OverrideDir)) Directory.Delete(Storage.OverrideDir, true);

        // ── Model and file format ──
        var jumper = Templates.All[0].Create();
        Check(jumper.Elements[0].Count == 4 && jumper.Elements[1].Count == 3, "built-in template has 4 front and 3 back items");
        var json = ProjectFile.ToJson(jumper);
        var back = ProjectFile.Parse(json, out int skipped);
        Check(skipped == 0 && back.Elements[0].Count == 4 && back.BackgroundImage(0) == jumper.BackgroundImage(0), "project round-trips through JSON");
        Check(ProjectFile.ToJson(back) == json, "round-trip is exact");
        var webTemplates = FindUp("templates.js");
        if (webTemplates != null)
        {
            var js = File.ReadAllText(webTemplates);
            int start = js.IndexOf('['), end = js.LastIndexOf(']');
            var arr = JsonNode.Parse(js[start..(end + 1)]) as JsonArray;
            var web = ProjectFile.FromJson((JsonObject)arr[0]["design"], out int webSkipped);
            bool same = webSkipped == 0;
            for (int s = 0; s < 2; s++)
                for (int i = 0; i < web.Elements[s].Count; i++)
                {
                    var a = web.Elements[s][i]; var b = jumper.Elements[s][i];
                    same &= a.Id == b.Id && a.Text == b.Text && Math.Abs(a.X - b.X) < 1e-9 && Math.Abs(a.Size - b.Size) < 1e-9 && a.Bold == b.Bold && a.Color == b.Color;
                }
            Check(same && web.BackgroundImage(1) == jumper.BackgroundImage(1), "web version's template file opens and matches the built-in one");
        }
        var bad = """{"name":"x","width":"90","height":50,"elements":{"front":[{"type":"image","id":"a","x":0,"y":0,"w":10,"h":10,"src":"javascript:1"},{"type":"text","id":"b","x":1,"y":2,"w":30,"h":10,"text":"Hi"}],"back":[]}}""";
        var badP = ProjectFile.Parse(bad, out int badSkipped);
        Check(badSkipped == 1 && badP.Elements[0].Count == 1 && badP.Width == 90, "an unusable item is left out, the rest opens");
        bool threw = false;
        try { ProjectFile.Parse("{\"hello\":1}", out _); } catch { threw = true; }
        Check(threw, "a file that isn't a project is refused");
        Check(Colors.Parse("#abc", Color.Empty) == Color.FromArgb(0xaa, 0xbb, 0xcc) && Colors.IsColor("red") && !Colors.IsColor("url(x)"), "colours parse");

        // ── Numbering ──
        Check(Numbering.At("JTG001", 0) == "JTG001" && Numbering.At("JTG001", 4) == "JTG005", "card numbers count up");
        Check(Numbering.At("JTG999", 1) == "JTG1000", "card numbers grow past their padding");
        Check(Numbering.At("A-009-X", 1) == "A-010-X", "letters after the digits are kept");
        Check(Numbering.At("JTG{{YY}}-001", 1) == $"JTG{DateTime.Now.Year % 100:00}-002", "date placeholders in card numbers");
        Check(Numbering.Parse("ABC") == null && Numbering.Parse(new string('1', 41)) == null, "bad card numbers are refused");
        var numbered = new Project(); numbered.Elements[0].Add(new Element { Type = "text", Text = "No {{card_no}}" });
        Check(Numbering.UsesCardNumber(numbered, new[] { 0 }) && Numbering.Fill("No {{card_no}}", "7") == "No 7", "{{card_no}} counts as the card number everywhere");
        Check(Numbering.ElementValue(new Element { Type = "number", Text = "JTH001" }, "X5") == "X5", "a No. item always shows the card number");

        // ── Codes ──
        var bars = Code128.Widths("A");
        Check(bars != null && bars.Sum() == 46, "Code 128 of one letter is 46 modules");
        Check(Code128.Widths("é") == null && Code128.Widths("") == null, "Code 128 refuses what it can't encode");
        var qr = Qr.Modules("https://example.com");
        bool finder = qr != null && Enumerable.Range(0, 7).All(i => qr[0, i] && qr[i, 0] && qr[6, i]) && !qr[1, 1] && qr[2, 2];
        Check(finder, "QR has its finder pattern at the corner (no quiet zone)");
        Check(Qr.Modules(new string('x', 5000)) == null, "QR refuses content that is too long");

        // ── Rendering ──
        using (var front = CardRenderer.RenderSide(jumper, 0, 300, "JTH042", CardRenderer.ColorMode.Standard))
        {
            Check(front.Width == 1011 && front.Height == 638, "CR80 at 300 DPI is 1011 × 638");
            front.Save(Path.Combine(dir, "jumper-front.png"), ImageFormat.Png);
            // the serial number box (424,302 … 504,320 units) has black text in it
            Check(DarkPixels(front, Box(jumper, 424, 302, 80, 18, front)) > 20, "card number is drawn");
            Check(DarkPixels(front, Box(jumper, 54.52, 39.66, 165, 34, front)) > 200, "title text is drawn");
        }
        using (var backSide = CardRenderer.RenderSide(jumper, 1, 300, "", CardRenderer.ColorMode.Vivid)) backSide.Save(Path.Combine(dir, "jumper-back.png"), ImageFormat.Png);

        var test = new Project { Name = "Test" };
        test.Elements[0].Add(new Element { Type = "shape", ShapeKind = "rect", X = 0, Y = 0, W = 260, H = 328, Fill = "#ff0000" });
        test.Elements[0].Add(new Element { Type = "qr", Text = "Card {{CardNo}}", X = 300, Y = 20, W = 120, H = 120 });
        test.Elements[0].Add(new Element { Type = "barcode", Text = "{{CardNo}}", X = 280, Y = 200, W = 220, H = 80 });
        test.Elements[0].Add(new Element { Type = "shape", ShapeKind = "ellipse", X = 20, Y = 20, W = 60, H = 60, Fill = "#202020" });
        test.Elements[0].Add(new Element { Type = "text", Text = "Rotated italic text", Italic = true, Underline = true, X = 20, Y = 150, W = 220, H = 40, Size = 20, Angle = -12, Color = "#ffffff", Align = "center" });
        using (var t = CardRenderer.RenderSide(test, 0, 300, "AB12", CardRenderer.ColorMode.Vivid))
        {
            t.Save(Path.Combine(dir, "test-front.png"), ImageFormat.Png);
            var red = t.GetPixel(t.Width / 8, t.Height - 20);
            Check(red.R > 240 && red.G < 10 && red.B < 10, "red stays red after the vivid finish");
            var nearBlack = t.GetPixel((int)(50 / Card.W * t.Width), (int)(50 / Card.H * t.Height));
            Check(nearBlack.R == 0 && nearBlack.G == 0 && nearBlack.B == 0, "near-black prints as pure black");
            Check(DarkPixels(t, Box(test, 280, 200, 220, 80, t)) > 2000, "barcode is drawn");
        }
        using (var cal = CardRenderer.Calibration(jumper, "FRONT", Color.Red)) Check(cal.Width == 1011, "alignment test page is card-sized");

        // ── Storage ──
        Storage.SaveCurrent(jumper);
        var loaded = Storage.LoadCurrent(out var recovery, out _);
        Check(loaded != null && recovery == null && loaded.Elements[1].Count == 3, "autosaved design opens again");
        // autosave keeps pictures as files: a small design file, each picture once
        var twice = jumper.Clone();
        twice.Elements[0].Add(new Element { Type = "image", Src = jumper.BackgroundImage(0), W = 50, H = 30 });
        Storage.SaveCurrent(twice);
        var saved = File.ReadAllText(Storage.CurrentFile);
        var pictureFiles = Directory.GetFiles(Pictures.Dir);
        Check(saved.Length < 8000 && !saved.Contains("base64") && pictureFiles.Length == 2, $"autosave keeps pictures as files ({saved.Length} bytes, {pictureFiles.Length} pictures for 3 uses)");
        var reopened = Storage.LoadCurrent(out _, out int reopenSkipped);
        Check(reopenSkipped == 0 && reopened.BackgroundImage(0) == jumper.BackgroundImage(0) && reopened.Elements[0][^1].Src == jumper.BackgroundImage(0)
              && ReferenceEquals(reopened.Elements[0][^1].Src, reopened.BackgroundImage(0)), "autosaved pictures come back exactly, shared as one");
        Check(ProjectFile.ToJson(reopened).Contains("base64"), "Save project still puts the pictures inside the file");
        File.WriteAllBytes(Path.Combine(Pictures.Dir, "0123456789abcdef0123456789abcdef.png"), new byte[] { 1 });
        Pictures.Clean();
        Check(Directory.GetFiles(Pictures.Dir).Length == 2, "unused picture files are cleaned up at start");
        File.Delete(Directory.GetFiles(Pictures.Dir).First(f => saved.Contains(Path.GetFileName(f)) && reopened.BackgroundImage(1) != null && Pictures.Store(reopened.BackgroundImage(1)).EndsWith(Path.GetFileName(f))));
        var missing = Storage.LoadCurrent(out _, out _);
        Check(missing != null && missing.BackgroundImage(1) == null && missing.Elements[1].Count == 3, "a missing picture file loses only that picture");
        Storage.SaveCurrent(jumper);

        File.WriteAllText(Storage.CurrentFile, "{ not json");
        loaded = Storage.LoadCurrent(out recovery, out _);
        Check(loaded == null && recovery != null && File.Exists(recovery) && !File.Exists(Storage.CurrentFile), "a damaged design is kept as a recovery file");
        var settings = new Settings { NextCardNumber = "JTG123", PrintColor = "extra", PrintBothSides = false };
        settings.Save();
        var s2 = Settings.Load();
        Check(s2.NextCardNumber == "JTG123" && s2.PrintColor == "extra" && !s2.PrintBothSides, "settings are kept");
        var tpl = Path.Combine(dir, "t" + Templates.Extension);
        File.WriteAllText(tpl, ProjectFile.TemplateJson(jumper, "My template"));
        Check(ProjectFile.Parse(File.ReadAllText(tpl), out _).Elements[0].Count == 4, "template files open");

        // ── Print checks ──
        var issues = PrintForm.Check(jumper, new PrintForm.Options("JTH", 1, new[] { 0, 1 }, CardRenderer.ColorMode.Vivid));
        Check(issues.Numbered && issues.Blocking.Count == 1, "a card number without digits stops printing");
        issues = PrintForm.Check(jumper, new PrintForm.Options("JTH001", 3, new[] { 0, 1 }, CardRenderer.ColorMode.Vivid));
        Check(issues.Blocking.Count == 0 && issues.Warnings.Count == 0, "the built-in template is ready to print");
        var unfilled = new Project(); unfilled.Elements[0].Add(new Element { Type = "text", Text = "{{Name}}", W = 50, H = 20 });
        issues = PrintForm.Check(unfilled, new PrintForm.Options("1", 1, new[] { 0 }, CardRenderer.ColorMode.Vivid));
        Check(issues.Warnings.Any(w => w.Contains("{{Name}}")), "unfilled placeholders are reported");

        // ── Printing, the TeamWork way: a printer per computer, straight to it ──
        // paper: card printers list their card sizes in portrait
        PaperSize P(string n, int w, int h) => new(n, w, h);
        var cardPapers = new[] { P("Letter", 850, 1100), P("CR80", 213, 337) };
        var (paper, landscape) = CardPrinter.PickPaper(cardPapers, 85.6, 54);
        Check(paper.PaperName == "CR80" && landscape, "a landscape CR80 card uses the printer's CR80 paper, turned");
        (paper, landscape) = CardPrinter.PickPaper(cardPapers, 54, 85.6);
        Check(paper.PaperName == "CR80" && !landscape, "a portrait CR80 card uses it as it is");
        (paper, landscape) = CardPrinter.PickPaper(cardPapers, 105, 74);
        Check(paper.Width == 291 && paper.Height == 413 && landscape, "a size the printer doesn't list becomes a custom size");

        // QR and barcode modules are whole printer dots
        var codes = new Project();
        codes.Elements[0].Add(new Element { Type = "barcode", Text = "JTG001", X = 101.3, Y = 40, W = 300, H = 60 });
        codes.Elements[0].Add(new Element { Type = "qr", Text = "JTG001", X = 40.7, Y = 150, W = 130, H = 130 });
        using (var cb = CardRenderer.RenderSide(codes, 0, 300, "", CardRenderer.ColorMode.Standard))
        {
            int row = (int)(70 / Card.H * cb.Height);
            var runs = new List<int>(); int run = 0; bool? dark = null;
            for (int x = 0; x < cb.Width; x++)
            {
                var px = cb.GetPixel(x, row);
                bool d = px.R < 128;
                if (px.R is > 20 and < 235) { runs.Clear(); runs.Add(-1); break; }   // a grey edge: not on whole dots
                if (d == dark) run++; else { if (dark == true) runs.Add(run); run = 1; dark = d; }
            }
            int unitDots = runs.Count > 0 && runs[0] > 0 ? runs.Min() : -1;
            Check(unitDots >= 1 && runs.All(r => r % unitDots == 0), $"barcode bars are whole printer dots ({unitDots} per module), with no grey edges");
            int qrRow = (int)(200 / Card.H * cb.Height), grey = 0;
            for (int x = 0; x < cb.Width / 2; x++) { var px = cb.GetPixel(x, qrRow); if (px.R is > 20 and < 235) grey++; }
            Check(grey == 0, "QR modules are whole printer dots, with no grey edges");
        }

        // a printer that isn't installed: a plain message, nothing printed
        bool told = false;
        try { CardPrinter.Print(null, 1, (i, dpi) => new Bitmap(10, 10), "x", false, new CardPrinter.Target { Printer = "No Such Printer 123" }); }
        catch (UserError e) { told = e.Message.Contains("not installed"); }
        Check(told, "a missing printer is reported in plain words");

        // the printer, position and preferences are kept per computer
        var st = new Settings();
        st.ThisPc.Printer = "Card Printer"; st.ThisPc.OffsetX = 1.5; st.ThisPc.OffsetY = -0.5; st.ThisPc.Preferences = "AAEC";
        st.Printers["OTHER-PC"] = new Settings.PcPrinter { Printer = "Elsewhere" };
        st.Save();
        var st2 = Settings.Load();
        Check(st2.ThisPc.Printer == "Card Printer" && st2.ThisPc.OffsetX == 1.5 && st2.ThisPc.OffsetY == -0.5 && st2.ThisPc.Preferences == "AAEC" && st2.Printers["OTHER-PC"].Printer == "Elsewhere",
            "each computer keeps its own printer, position and preferences");

        // straight to a printer, without any dialog (Microsoft Print to PDF stands in for the card printer)
        if (PrinterSettings.InstalledPrinters.Cast<string>().Contains("Microsoft Print to PDF"))
        {
            var pdf = Path.Combine(dir, "print-test.pdf");
            if (File.Exists(pdf)) File.Delete(pdf);
            int drawn = 0, usedDpi = 0;
            var target = new CardPrinter.Target { Printer = "Microsoft Print to PDF", ToFile = pdf, OffsetX = 1, OffsetY = 0.5, CardWidthMm = jumper.Width, CardHeightMm = jumper.Height };
            var result = CardPrinter.Print(null, 4, (i, dpi) => { drawn++; usedDpi = dpi; return CardRenderer.RenderSide(jumper, i % 2, dpi, Numbering.At("JTH001", i / 2), CardRenderer.ColorMode.Vivid); },
                "Card Studio self-test", true, target);
            for (int i = 0; i < 50 && (!File.Exists(pdf) || new FileInfo(pdf).Length == 0); i++) Thread.Sleep(100);
            Check(result == CardPrinter.Result.Printed && drawn == 4 && File.Exists(pdf) && new FileInfo(pdf).Length > 10000, $"prints 4 pages straight to the printer, drawn at its {usedDpi} dpi");
            var t2 = PrintForm.TargetFor(new Settings(), jumper);
            Check(t2.CardWidthMm == 85.6 && t2.Printer == "", "without a chosen printer the Windows print dialog is used");
        }
        else Log.Add("SKIP printing: Microsoft Print to PDF is not installed");

        var logPath = Path.Combine(dir, "selftest.log");
        Log.Add(failures == 0 ? "ALL PASSED" : $"{failures} FAILED");
        File.WriteAllLines(logPath, Log);
        Console.WriteLine(string.Join(Environment.NewLine, Log));
        return failures == 0 ? 0 : 1;
    }

    static Rectangle Box(Project p, double x, double y, double w, double h, Bitmap b) =>
        Rectangle.FromLTRB((int)(x / Card.W * b.Width), (int)(y / Card.H * b.Height), (int)((x + w) / Card.W * b.Width), (int)((y + h) / Card.H * b.Height));

    static int DarkPixels(Bitmap b, Rectangle r)
    {
        int n = 0;
        for (int y = Math.Max(0, r.Top); y < Math.Min(b.Height, r.Bottom); y++)
            for (int x = Math.Max(0, r.Left); x < Math.Min(b.Width, r.Right); x++)
            {
                var c = b.GetPixel(x, y);
                if (c.R + c.G + c.B < 150) n++;
            }
        return n;
    }

    static string FindUp(string file)
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, file))) return Path.Combine(d.FullName, file);
        return null;
    }

    static int RenderFile(string path, string outDir)
    {
        Directory.CreateDirectory(outDir);
        var p = ProjectFile.Parse(File.ReadAllText(path), out _);
        for (int side = 0; side < 2; side++)
        {
            using var b = CardRenderer.RenderSide(p, side, 300, Numbering.UsesCardNumber(p, new[] { side }) ? "001" : "", CardRenderer.ColorMode.Standard);
            b.Save(Path.Combine(outDir, $"{Card.SideNames[side]}.png"), ImageFormat.Png);
        }
        return 0;
    }

    // ── Screenshots ──

    static int Shots(string outDir)
    {
        Directory.CreateDirectory(outDir);
        Storage.OverrideDir = Path.Combine(outDir, "data");
        if (Directory.Exists(Storage.OverrideDir)) Directory.Delete(Storage.OverrideDir, true);
        var settings = new Settings { NextCardNumber = "JTH001" };
        foreach (var mode in new[] { Theme.Mode.Light, Theme.Mode.Dark, Theme.Mode.Sunrise, Theme.Mode.Sunset })
        {
            Theme.Init(mode); bool dark = mode != Theme.Mode.Light; string tag = mode == Theme.Mode.Light ? "" : "-" + mode.ToString().ToLowerInvariant();
            Storage.SaveCurrent(Templates.All[0].Create());
            using var main = new MainForm(settings) { StartPosition = FormStartPosition.Manual, Location = new Point(-3000, 0), WindowState = FormWindowState.Normal, Size = Dpi.S(new Size(1366, 728)) };
            main.LoadStartDesign();
            main.Show();
            Application.DoEvents();
            Snap(main, Path.Combine(outDir, $"main{tag}.png"));
            var canvas = FindAll<CardCanvas>(main).First();
            canvas.Selected = canvas.Project.Elements[0][0];
            Application.DoEvents();
            Snap(main, Path.Combine(outDir, $"main-selected{tag}.png"));
            if (!dark)
            {
                canvas.Side = 1; canvas.Selected = canvas.Project.Elements[0][3];
                canvas.Selected = null;
                using (var print = new PrintForm(canvas.Project, settings) { StartPosition = FormStartPosition.Manual, Location = new Point(-3000, 0) })
                {
                    print.Show();
                    var timerWait = DateTime.Now.AddSeconds(8);
                    while (DateTime.Now < timerWait && print.PreviewsShown == 0) { Application.DoEvents(); Thread.Sleep(20); }
                    Application.DoEvents();
                    Snap(print, Path.Combine(outDir, "print.png"));
                }
                var installed = CardPrinter.InstalledPrinters();
                if (installed.Count > 0)
                {
                    settings.ThisPc.Printer = installed.Contains("Microsoft Print to PDF") ? "Microsoft Print to PDF" : installed[0];
                    using var direct = new PrintForm(canvas.Project, settings) { StartPosition = FormStartPosition.Manual, Location = new Point(-3000, 0) };
                    direct.Show();
                    var wait = DateTime.Now.AddSeconds(8);
                    while (DateTime.Now < wait && direct.PreviewsShown == 0) { Application.DoEvents(); Thread.Sleep(20); }
                    Application.DoEvents();
                    Snap(direct, Path.Combine(outDir, "print-direct.png"));
                    settings.ThisPc.Printer = "";
                }
                using (var tpl = new TemplateForm(canvas.Project, settings) { StartPosition = FormStartPosition.Manual, Location = new Point(-3000, 0) })
                {
                    tpl.Show(); Application.DoEvents();
                    Snap(tpl, Path.Combine(outDir, "templates.png"));
                }
                var empty = new Project();
                Storage.SaveCurrent(empty);
                using var blank = new MainForm(settings) { StartPosition = FormStartPosition.Manual, Location = new Point(-3000, 0), WindowState = FormWindowState.Normal, Size = Dpi.S(new Size(1366, 728)) };
                blank.LoadStartDesign();
                blank.Show(); Application.DoEvents();
                Snap(blank, Path.Combine(outDir, "main-empty.png"));
                blank.Close();
            }
            main.Close();
        }
        return 0;
    }

    // ── Interaction: drives the real window with mouse and key messages ──

    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] static extern IntPtr GetWindowLongPtr(IntPtr h, int i);
    static bool CompositedStyle(Form f) => (GetWindowLongPtr(f.Handle, -20).ToInt64() & 0x02000000) != 0;
    static IntPtr XY(Point p) => (IntPtr)((p.Y << 16) | (p.X & 0xFFFF));
    static void Mouse(Control c, int msg, Point p, int buttons = 0) { SendMessage(c.Handle, msg, (IntPtr)buttons, XY(p)); Application.DoEvents(); }
    static void Drag(Control c, Point from, Point to)
    {
        Mouse(c, 0x0200, from);                 // WM_MOUSEMOVE
        Mouse(c, 0x0201, from, 1);              // WM_LBUTTONDOWN
        for (int i = 1; i <= 5; i++) Mouse(c, 0x0200, new Point(from.X + (to.X - from.X) * i / 5, from.Y + (to.Y - from.Y) * i / 5), 1);
        Mouse(c, 0x0202, to);                   // WM_LBUTTONUP
    }
    static void Key(Control c, Keys k) { SendMessage(c.Handle, 0x0100, (IntPtr)(int)k, IntPtr.Zero); Application.DoEvents(); }
    static void Call(object o, string method) => o.GetType().GetMethod(method, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(o, null);

    static int Interact(string dir)
    {
        Directory.CreateDirectory(dir);
        Storage.OverrideDir = Path.Combine(dir, "data");
        if (Directory.Exists(Storage.OverrideDir)) Directory.Delete(Storage.OverrideDir, true);
        Storage.SaveCurrent(Templates.All[0].Create());
        var settings = new Settings();
        using var main = new MainForm(settings) { StartPosition = FormStartPosition.Manual, Location = new Point(-3000, 0), WindowState = FormWindowState.Normal, Size = Dpi.S(new Size(1366, 728)) };
        main.LoadStartDesign();
        main.Show();
        Application.DoEvents();
        var canvas = FindAll<CardCanvas>(main).First();
        var title = canvas.Project.Elements[0][0];
        double x0 = title.X, y0 = title.Y, w0 = title.W;

        var c = canvas.PointOf(title);
        Mouse(canvas, 0x0201, c, 1); Mouse(canvas, 0x0202, c);
        Check(canvas.Selected == title, "clicking an item selects it");
        // no flicker: the click switches the window to off-screen drawing while the panels change, and back later
        var layerList = FindAll<LayerList>(main).First();
        object firstRow = layerList.Items.Count > 0 ? layerList.Items[0] : null;
        Check(main.IsComposited, "a click draws the window off screen while the panels change");
        var settleUntil = DateTime.Now.AddMilliseconds(700);
        while (DateTime.Now < settleUntil) { Application.DoEvents(); Thread.Sleep(20); }
        Check(!main.IsComposited, "off-screen drawing turns off again after the click (dragging stays fast)");
        canvas.Selected = canvas.Project.Elements[0][1];
        Application.DoEvents();
        Check(layerList.Items.Count > 0 && ReferenceEquals(layerList.Items[0], firstRow), "selecting another item keeps the layer rows (no rebuild)");
        canvas.Selected = title;
        Application.DoEvents();

        // no flicker in the properties panel: clicks that don't change what it shows don't rebuild it
        canvas.Selected = null;
        Application.DoEvents();
        int rebuildsBefore = main.Rebuilds;
        var sideBar = FindAll<Segmented>(main).First(s => s.Buttons.Any(b => b.Text == "Back"));
        foreach (var btn in new[] { sideBar.Buttons[1], sideBar.Buttons[0] })
        {
            var centre = new Point(btn.Width / 2, btn.Height / 2);
            Mouse(btn, 0x0201, centre, 1); Mouse(btn, 0x0202, centre);
        }
        Check(main.Rebuilds == rebuildsBefore, "switching sides with nothing selected leaves the properties panel alone");
        canvas.Selected = title;
        Application.DoEvents();
        rebuildsBefore = main.Rebuilds;
        var at = canvas.PointOf(title);
        Mouse(canvas, 0x0201, at, 1); Mouse(canvas, 0x0202, at);
        Check(main.Rebuilds == rebuildsBefore, "clicking the item that is already selected leaves the properties panel alone");

        // the wheel over number fields that aren't being edited scrolls the panel and never changes the design
        canvas.Focus();
        var scroller = FindAll<GlassScroll>(main).First();
        var boxes = FindAll<NumBox>(scroller).ToList();
        var valuesBefore = boxes.Select(b => b.Value).ToList();
        double w0Wheel = title.W, a0Wheel = title.Angle;
        foreach (var nb in boxes)
            for (int i = 0; i < 3; i++) SendMessage(nb.Controls[1].Handle, 0x020A, (IntPtr)((-120) << 16), XY(new Point(5, 5)));
        Application.DoEvents();
        Check(boxes.Count >= 6 && boxes.Select(b => b.Value).SequenceEqual(valuesBefore) && title.W == w0Wheel && title.Angle == a0Wheel,
            $"the wheel over {boxes.Count} unfocused number fields changes none of them");
        Check(!scroller.Scrollable || scroller.Offset > 0, "the wheel scrolls the properties panel instead");
        scroller.ScrollToTop();
        var cardW = FindAll<NumBox>(main).First(b => b.Value == 85.6m);
        double wBefore = canvas.Project.Width;
        SendMessage(cardW.Controls[1].Handle, 0x020A, (IntPtr)((-120) << 16), XY(new Point(5, 5)));
        Application.DoEvents();
        Check(canvas.Project.Width == wBefore, "the wheel over the card width field doesn't resize the card");

        // a typed width keeps the item on the card
        var widthBox = boxes.First(b => Math.Abs((double)b.Value - title.W * canvas.Project.Width / Card.W) < 0.06);
        widthBox.Value = 80;   // mm, nearly the whole card
        Application.DoEvents();
        Check(title.X >= 0 && title.X + title.W <= Card.W + 0.01, "a typed width keeps the item on the card");
        Call(main, "Undo");
        title = canvas.Project.Elements[0].First(e => e.Id == title.Id);
        canvas.Selected = title;
        Application.DoEvents();
        Check(FindAll<TextBox>(main).Any(t => t.Text == "Jumper Tag"), "the properties panel shows its text");

        Drag(canvas, c, new Point(c.X + 60, c.Y + 40));
        Check(title.X > x0 + 20 && title.Y > y0 + 20, "dragging moves it");
        Check(main.Controls.Count > 0 && File.Exists(Storage.CurrentFile), "design is autosaved");

        var se = canvas.PointOf(title, "se");
        Drag(canvas, se, new Point(se.X + 50, se.Y + 10));
        Check(title.W > w0 + 20, "dragging the corner handle resizes it");

        var rot = canvas.PointOf(title, "rotate");
        var mid = canvas.PointOf(title);
        Drag(canvas, rot, new Point(mid.X + 80, mid.Y));   // to the right of the centre: 90°
        Check(Math.Abs(title.Angle - 90) <= 2, $"dragging the round handle rotates it ({title.Angle}°)");

        Call(main, "Undo");
        var restored = canvas.Project.Elements[0].First(e => e.Id == title.Id);
        Check(restored.Angle == 0 && Math.Abs(restored.W - title.W) < 0.001, "undo takes back the rotation only");
        Call(main, "Undo"); Call(main, "Undo");
        restored = canvas.Project.Elements[0].First(e => e.Id == title.Id);
        Check(Math.Abs(restored.X - x0) < 0.001 && Math.Abs(restored.W - w0) < 0.001, "undo goes back step by step");
        Call(main, "Redo");
        restored = canvas.Project.Elements[0].First(e => e.Id == title.Id);
        Check(restored.X > x0 + 20, "redo works");

        canvas.Selected = restored;
        Application.DoEvents();
        var box = FindAll<TextBox>(main).First(t => t.Text == "Jumper Tag");
        box.Text = "Lift Tag";
        Application.DoEvents();
        Check(restored.Text == "Lift Tag" && restored.Name == "Lift Tag", "typing changes the text and the layer name");

        var qr = new Element { Type = "qr", Text = "a", W = 80, H = 80, X = 300, Y = 100 };
        canvas.Project.Elements[0].Add(qr);
        canvas.Selected = qr;
        Application.DoEvents();
        var qrBox = FindAll<TextBox>(main).First(t => t.Text == "a");
        qrBox.Text = "https://example.com/{{CardNo}}";
        Application.DoEvents();
        Check(qr.Text.EndsWith("{{CardNo}}"), "QR content follows the field");

        canvas.Focus();
        int before = canvas.Project.Elements[0].Count;
        Key(canvas, Keys.Delete);
        Check(canvas.Project.Elements[0].Count == before - 1 && canvas.Selected == null, "Delete removes the selected item");

        canvas.Selected = canvas.Project.Elements[0][1];
        canvas.Focus();
        double nx = canvas.Selected.X;
        Key(canvas, Keys.Right);
        Check(canvas.Selected.X > nx, "arrow keys nudge");

        Call(main, "SaveNow");
        var saved = ProjectFile.Parse(File.ReadAllText(Storage.CurrentFile), out _);
        Check(saved.Elements[0].Any(e => e.Text == "Lift Tag"), "the saved design has the changes");
        main.Close();

        Log.Add(failures == 0 ? "ALL PASSED" : $"{failures} FAILED");
        File.WriteAllLines(Path.Combine(dir, "interact.log"), Log);
        return failures == 0 ? 0 : 1;
    }

    // ── Bench: speed of dragging, printing, preview and autosave on a busy design ──

    /// <summary>A busy card: the Jumper Tag, two large photos, many text items, QR codes and a barcode.</summary>
    static Project BusyDesign(string dir)
    {
        var p = Templates.All[0].Create();
        string Photo(int seed)
        {
            using var b = new Bitmap(4000, 3000);
            using (var g = Graphics.FromImage(b))
            {
                using var lg = new LinearGradientBrush(new Rectangle(0, 0, 4000, 3000), Color.FromArgb(seed * 40 % 255, 120, 200), Color.FromArgb(240, seed * 70 % 255, 60), 35f);
                g.FillRectangle(lg, 0, 0, 4000, 3000);
                var rnd = new Random(seed);
                for (int i = 0; i < 4000; i++) { using var br = new SolidBrush(Color.FromArgb(rnd.Next(256), rnd.Next(256), rnd.Next(256))); g.FillEllipse(br, rnd.Next(4000), rnd.Next(3000), rnd.Next(8, 90), rnd.Next(8, 90)); }
            }
            var path = Path.Combine(dir, $"photo{seed}.jpg");
            b.Save(path, ImageFormat.Jpeg);
            return Images.ImportFile(path);
        }
        p.Elements[0].Insert(0, new Element { Type = "image", Src = Photo(1), X = 300, Y = 40, W = 150, H = 200, Name = "Photo 1" });
        p.Elements[0].Insert(1, new Element { Type = "image", Src = Photo(2), X = 60, Y = 100, W = 200, H = 150, Fit = "contain", Name = "Photo 2" });
        for (int i = 0; i < 14; i++)
            p.Elements[0].Add(new Element { Type = "text", Text = $"Line {i} of some longer wrapped text for the bench, with words", X = 60 + i % 2 * 200, Y = 120 + i * 12, W = 180, H = 24, Size = 9 + i % 4, Italic = i % 3 == 0, Align = i % 2 == 0 ? "justify" : "left" });
        p.Elements[0].Add(new Element { Type = "qr", Text = "https://example.com/card/{{CardNo}}", X = 440, Y = 200, W = 70, H = 70 });
        p.Elements[0].Add(new Element { Type = "barcode", Text = "{{CardNo}}", X = 300, Y = 260, W = 130, H = 30 });
        return p;
    }

    static int Bench(string dir)
    {
        Directory.CreateDirectory(dir);
        Storage.OverrideDir = Path.Combine(dir, "data");
        if (Directory.Exists(Storage.OverrideDir)) Directory.Delete(Storage.OverrideDir, true);
        var busy = BusyDesign(dir);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        double Ms() { var t = sw.Elapsed.TotalMilliseconds; sw.Restart(); return t; }

        // autosave
        Storage.SaveCurrent(busy); Ms();
        for (int i = 0; i < 3; i++) Storage.SaveCurrent(busy);
        Log.Add($"autosave: {Ms() / 3:0} ms, file {new FileInfo(Storage.CurrentFile).Length / 1024} KB");
        sw.Restart(); var back = Storage.LoadCurrent(out _, out int sk);
        Log.Add($"open saved design: {Ms():0} ms ({back?.Elements[0].Count} items, {sk} skipped)");

        // dragging: frames drawn while an item moves
        using (var main = new MainForm(new Settings()) { StartPosition = FormStartPosition.Manual, Location = new Point(-3000, 0), WindowState = FormWindowState.Normal, Size = Dpi.S(new Size(1366, 728)) })
        {
            main.LoadStartDesign();
            main.Show(); Application.DoEvents();
            var canvas = FindAll<CardCanvas>(main).First();
            var item = canvas.Project.Elements[0].First(e => e.Type == "text");
            using var frame = new Bitmap(canvas.Width, canvas.Height);
            canvas.DrawToBitmap(frame, new Rectangle(0, 0, canvas.Width, canvas.Height));   // warm up
            Ms();
            for (int i = 0; i < 10; i++) canvas.DrawToBitmap(frame, new Rectangle(0, 0, canvas.Width, canvas.Height));
            Log.Add($"canvas frame, idle: {Ms() / 10:0.0} ms");
            using (var direct = new Bitmap(canvas.Width, canvas.Height))
            using (var dg = Graphics.FromImage(direct))
            {
                var cs = Card.CanvasSize(canvas.Project);
                Ms();
                for (int i = 0; i < 10; i++) CardRenderer.Draw(dg, canvas.Project, 0, cs.Width, cs.Height, el => el.Text, CardRenderer.Purpose.Editor);
                Log.Add($"  of which the card itself: {Ms() / 10:0.0} ms");
            }
            var at = canvas.PointOf(item);
            Mouse(canvas, 0x0201, at, 1);
            Ms();
            for (int i = 1; i <= 30; i++)
            {
                Mouse(canvas, 0x0200, new Point(at.X + i * 3, at.Y + i), 1);
                canvas.DrawToBitmap(frame, new Rectangle(0, 0, canvas.Width, canvas.Height));
                if (i == 30) frame.Save(Path.Combine(dir, "drag-frame.png"), ImageFormat.Png);
            }
            Log.Add($"canvas frame while dragging: {Ms() / 30:0.0} ms");
            Mouse(canvas, 0x0202, new Point(at.X + 90, at.Y + 30));
            main.Close();
        }

        // printing
        Ms();
        using (var first = CardRenderer.RenderSide(busy, 0, 300, "JTG000", CardRenderer.ColorMode.Vivid)) first.Save(Path.Combine(dir, "busy-front.png"), ImageFormat.Png);
        Log.Add($"first side at 300 DPI (makes the sized picture copies): {Ms():0} ms");
        for (int i = 1; i <= 4; i++) CardRenderer.RenderSide(busy, 0, 300, "JTG00" + i, CardRenderer.ColorMode.Vivid).Dispose();
        Log.Add($"each further side at 300 DPI (draw + colour finish): {Ms() / 4:0} ms");
        using (var prof = new Bitmap(1011, 638, PixelFormat.Format24bppRgb))
        using (var pg = Graphics.FromImage(prof))
        {
            for (int pass = 0; pass < 2; pass++)   // the second pass shows the cost once caches are warm
            {
                Ms();
                CardRenderer.DrawBackground(pg, busy, 0, 1011, 638, CardRenderer.Purpose.Print);
                var parts = new List<string> { $"background {Ms():0}" };
                foreach (var kind in new[] { "image", "text", "number", "qr", "barcode" })
                {
                    CardRenderer.DrawElements(pg, busy, 0, 1011, 638, el => Numbering.ElementValue(el, "JTG001"), CardRenderer.Purpose.Print, busy.Elements[0].Where(e => e.Type == kind));
                    parts.Add($"{kind} {Ms():0}");
                }
                Log.Add($"  side parts, pass {pass + 1} (ms): " + string.Join(", ", parts));
            }
        }
        using (var plain = CardRenderer.RenderSide(busy, 0, 300, "X", CardRenderer.ColorMode.Standard))
        {
            Ms();
            for (int i = 0; i < 4; i++) CardRenderer.FinishForPrint(plain, CardRenderer.ColorMode.Vivid);
            Log.Add($"  colour finish alone: {Ms() / 4:0} ms");
        }
        if (PrinterSettings.InstalledPrinters.Cast<string>().Contains("Microsoft Print to PDF"))
        {
            var pdf = Path.Combine(dir, "bench.pdf");
            if (File.Exists(pdf)) File.Delete(pdf);
            var settings = new Settings();
            settings.ThisPc.Printer = "Microsoft Print to PDF";
            var target = PrintForm.TargetFor(settings, busy);
            target.ToFile = pdf;
            var o = new PrintForm.Options("JTG001", 15, new[] { 0, 1 }, CardRenderer.ColorMode.Vivid);
            Ms();
            PrintForm.PrintRun(null, busy, o, target, out _);
            Log.Add($"print 15 cards (30 pages) to PDF: {Ms() / 1000:0.0} s");
            // the same 30 pages, blank: the printer driver's own share of that time
            File.Delete(pdf);
            CardPrinter.Print(null, 30, (i, dpi) =>
            {
                var b = new Bitmap((int)Math.Round(busy.Width / 25.4 * dpi), (int)Math.Round(busy.Height / 25.4 * dpi), PixelFormat.Format24bppRgb);
                using (var g = Graphics.FromImage(b)) g.Clear(Color.White);
                return b;
            }, "bench blank", true, target);
            Log.Add($"  the same 30 pages blank (driver only): {Ms() / 1000:0.0} s");
        }

        // print preview: how long the print window is busy drawing first and last card, front and back
        Ms();
        foreach (var side in new[] { 0, 1, 0, 1 }) CardRenderer.RenderSide(busy, side, 150, "JTG001", CardRenderer.ColorMode.Vivid).Dispose();
        Log.Add($"print preview (4 pictures at 150 DPI): {Ms():0} ms");
        using (var pf = new PrintForm(busy, new Settings { NextCardNumber = "JTG001" }) { StartPosition = FormStartPosition.Manual, Location = new Point(-3000, 0) })
        {
            pf.Show();
            var until = DateTime.Now.AddSeconds(10);
            while (pf.PreviewsShown == 0 && DateTime.Now < until) { Application.DoEvents(); Thread.Sleep(5); }
            int shown = pf.PreviewsShown;
            var qty = FindAll<NumBox>(pf).First();
            Ms();
            qty.Value = 5;                     // the dialog updates (summary, checks) ...
            Call(pf, "DrawPreviews");          // ... and starts the preview
            Log.Add($"print dialog busy after a change: {Ms():0} ms");
            until = DateTime.Now.AddSeconds(10);
            while (pf.PreviewsShown == shown && DateTime.Now < until) { Application.DoEvents(); Thread.Sleep(5); }
            Log.Add($"  new preview on screen after: {Ms():0} ms");
            pf.Close();
        }

        File.WriteAllLines(Path.Combine(dir, "bench.log"), Log);
        return 0;
    }

    // ── Probe: which clicks repaint or rebuild the properties panel (a real, on-screen window) ──

    static void Pump(int ms) { var until = DateTime.Now.AddMilliseconds(ms); while (DateTime.Now < until) { Application.DoEvents(); Thread.Sleep(10); } }
    static void Click(Control c, Point p) { Mouse(c, 0x0200, p); Mouse(c, 0x0201, p, 1); Mouse(c, 0x0202, p); Pump(700); }
    static void ClickCentre(Control c) => Click(c, new Point(c.Width / 2, c.Height / 2));

    static int Probe(string dir)
    {
        Directory.CreateDirectory(dir);
        Storage.OverrideDir = Path.Combine(dir, "data");
        if (Directory.Exists(Storage.OverrideDir)) Directory.Delete(Storage.OverrideDir, true);
        Storage.SaveCurrent(Templates.All[0].Create());
        using var main = new MainForm(new Settings()) { StartPosition = FormStartPosition.Manual, Location = new Point(0, 0), WindowState = FormWindowState.Normal, Size = Dpi.S(new Size(1366, 728)) };
        main.LoadStartDesign();
        main.Show();
        Pump(1200);
        var canvas = FindAll<CardCanvas>(main).First();
        var right = FindAll<GlassScroll>(main).First().Parent as GlassCard;
        var buttons = FindAll<FlatButton>(main).ToList();
        FlatButton Btn(Func<FlatButton, bool> f) => buttons.First(f);
        var actions = new (string name, Action act)[]
        {
            ("zoom +", () => ClickCentre(Btn(b => b.Text == "+"))),
            ("Back side", () => ClickCentre(FindAll<Segmented>(main).First(s => s.Buttons.Any(b => b.Text == "Back")).Buttons[1])),
            ("Front side", () => ClickCentre(FindAll<Segmented>(main).First(s => s.Buttons.Any(b => b.Text == "Front")).Buttons[0])),
            ("Landscape (already chosen)", () => ClickCentre(FindAll<Segmented>(main).First(s => s.Buttons.Any(b => b.Text == "Landscape")).Buttons[0])),
            ("empty canvas area", () => Click(canvas, new Point(10, 10))),
            ("card item", () => Click(canvas, canvas.PointOf(canvas.Project.Elements[0][0]))),
            ("same card item again", () => Click(canvas, canvas.PointOf(canvas.Project.Elements[0][0]))),
            ("empty canvas area again", () => Click(canvas, new Point(10, 10))),
            ("undo", () => ClickCentre(Btn(b => b.Icon == "↶"))),
        };
        foreach (var (name, act) in actions)
        {
            int paints = right.Paints, rebuilds = main.Rebuilds;
            bool styleDuringClick = false;
            void Watch(object s, EventArgs e) => styleDuringClick |= CompositedStyle(main);
            right.Paint += Watch;
            act();
            right.Paint -= Watch;
            Log.Add($"{name,-28} rebuilds {main.Rebuilds - rebuilds}   panel paints {right.Paints - paints}   off-screen while painting: {(right.Paints > paints ? styleDuringClick.ToString() : "-")}");
        }
        main.Close();
        File.WriteAllLines(Path.Combine(dir, "probe.log"), Log);
        return 0;
    }

    static IEnumerable<T> FindAll<T>(Control root) where T : Control
    {
        foreach (Control c in root.Controls)
        {
            if (c is T t) yield return t;
            foreach (var d in FindAll<T>(c)) yield return d;
        }
    }

    static void Snap(Form f, string path)
    {
        using var b = new Bitmap(f.Width, f.Height);
        f.DrawToBitmap(b, new Rectangle(0, 0, f.Width, f.Height));
        b.Save(path, ImageFormat.Png);
    }

}
