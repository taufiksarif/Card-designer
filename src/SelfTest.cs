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
        ErrorLog.TestMode = true;   // never the real error log
        Pending.BackgroundAllowed = false;   // tests write workbooks only where they say so, never from the main window's timer
        try
        {
            switch (args[0])
            {
                case "--selftest" when args.Length >= 2: return Tests(args[1]);
                case "--shots" when args.Length >= 2: return Shots(args[1], args.Length > 2 ? args[2] : null);
                case "--interact" when args.Length >= 2: return Interact(args[1]);
                case "--typing" when args.Length >= 2:
                    Msg.Silent = true;
                    Directory.CreateDirectory(args[1]);
                    Storage.OverrideDir = Path.Combine(args[1], "data");
                    SelfTestTyping.Run(args[1], Check);
                    File.WriteAllLines(Path.Combine(args[1], "typing.log"), Log);
                    return failures == 0 ? 0 : 1;
                case "--probe" when args.Length >= 2: return Probe(args[1]);
                case "--bench" when args.Length >= 2: return Bench(args[1]);
                case "--excel" when args.Length >= 4: return ExcelTest.Run(args[1], args[2], args[3]);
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

        // ── Themes ──
        var themeBefore = Theme.Preference;
        foreach (var mode in new[] { Theme.Mode.Light, Theme.Mode.Dark, Theme.Mode.Sunrise, Theme.Mode.Sunset })
        {
            Theme.Init(mode);
            var faint = SelfTestFit.Faint();
            Check(faint.Count == 0, $"text is readable (4.5:1) in the {mode} theme" + (faint.Count == 0 ? "" : ": " + string.Join("; ", faint)));
        }
        Theme.Init(themeBefore);

        SelfTestExcel.ErrorLogChecks(dir, Check);

        // ── Model and file format ──
        var jumper = Templates.JumperTagForTests();
        Check(jumper.Elements[0].Count == 4 && jumper.Elements[1].Count == 3, "the Jumper Tag test design has 4 front and 3 back items");
        var sample = Templates.All[0].Create();
        Check(Templates.All[0].Name == "Sample" && sample.Name == "Sample", "the first built-in template is called Sample");
        Check(Templates.All.Select(t => t.Name).SequenceEqual(new[] { "Sample", "Employee ID", "Visitor pass", "Student card" }), "the ready-made templates are there: Employee ID, Visitor pass, Student card");
        Check(sample.Elements[0].Count == 0 && sample.Elements[1].Count == 0 && sample.BackgroundImage(0) != null && sample.BackgroundImage(1) == null, "Sample has no text on either side, only the front side bar");
        var json = ProjectFile.ToJson(jumper);
        var back = ProjectFile.Parse(json, out int skipped);
        Check(skipped == 0 && back.Elements[0].Count == 4 && back.BackgroundImage(0) == jumper.BackgroundImage(0), "project round-trips through JSON");
        Check(ProjectFile.ToJson(back) == json, "round-trip is exact");
        // the earlier web version's built-in template (its templates.js, kept as test data) still opens
        var webTemplates = FindUp(Path.Combine("TestData", "web-templates.json")) ?? FindUp(Path.Combine("src", "TestData", "web-templates.json"));
        if (webTemplates == null) Log.Add("SKIP web version's template: src/TestData/web-templates.json not found");
        else
        {
            var arr = JsonNode.Parse(File.ReadAllText(webTemplates)) as JsonArray;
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
        Check(Numbering.Parse("JTG００１") == null && Numbering.Parse("١٢٣") == null && Numbering.At("A٣-007", 1) == "A٣-008", "only 0-9 count as digits (full-width digits don't crash)");
        Check(Numbering.Furthest("JTG010", "JTG003") == "JTG010" && Numbering.Furthest("JTG010", "JTG011") == "JTG011"
              && Numbering.Furthest("JTG010", "VIS001") == "VIS001" && Numbering.Furthest("JTG010", "bad") == "JTG010",
            "the next card number only moves forward in its series (a reprint never sends it back)");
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
        // every barcode type, drawn on a card as it prints, is read back by a scanner (ZXing)
        foreach (var (type, content, expect) in new[]
        {
            ("code128", "JTG001-x", "JTG001-x"), ("code39", "JTG-001", "JTG-001"), ("ean13", "590123412345", "5901234123457"),
            ("datamatrix", "Anna Berg · Sales · JTG001", "Anna Berg · Sales · JTG001"), ("pdf417", "ANNA BERG|SALES|JTG001|2027-12-31", "ANNA BERG|SALES|JTG001|2027-12-31"),
        })
        {
            var cardWithCode = new Project();
            bool square = type == "datamatrix";
            double cw = square ? 200 : 440, ch = square ? 200 : type == "pdf417" ? 160 : 110;   // centred, as a scanner is aimed at the code
            cardWithCode.Elements[0].Add(new Element { Type = "barcode", Symbology = type, Text = content, X = (Card.W - cw) / 2, Y = (Card.H - ch) / 2, W = cw, H = ch });
            using var printed = CardRenderer.RenderSide(cardWithCode, 0, 300, "", CardRenderer.ColorMode.Standard);
            string read = Scan(printed);
            printed.Save(Path.Combine(dir, $"code-{type}.png"), ImageFormat.Png);
            Check(read == expect, $"{Barcodes.Name(type)} prints and scans back ({read ?? "not read"})");
        }
        Check(!Barcodes.CanEncode("ean13", "5901234123458") && !Barcodes.CanEncode("ean13", "12AB") && !Barcodes.CanEncode("code39", "lower"), "EAN-13 refuses a wrong check digit or letters; Code 39 refuses small letters");
        var withType = new Project(); withType.Elements[0].Add(new Element { Type = "barcode", Symbology = "pdf417", Text = "x" }); withType.Elements[0].Add(new Element { Type = "barcode", Text = "y" });
        var typeJson = ProjectFile.ToJson(withType);
        var roundTrip = ProjectFile.Parse(typeJson, out _);
        Check(roundTrip.Elements[0][0].Symbology == "pdf417" && roundTrip.Elements[0][1].Symbology == "code128" && typeJson.Split("symbology").Length == 2, "the barcode type is saved and opened (Code 128 writes nothing, as the web version)");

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

        // ribbon panels: pure black prints with the black resin (K) panel, everything else with the colour panels
        string darkPhoto; using (var dp = new Bitmap(40, 40)) { using (var g = Graphics.FromImage(dp)) g.Clear(Color.FromArgb(20, 20, 20)); using var ms = new MemoryStream(); dp.Save(ms, ImageFormat.Png); darkPhoto = "data:image/png;base64," + Convert.ToBase64String(ms.ToArray()); }
        var ribbons = new Project { Name = "Ribbons" };
        ribbons.Elements[0].Add(new Element { Type = "image", Src = darkPhoto, X = 0, Y = 0, W = 100, H = 100 });
        ribbons.Elements[0].Add(new Element { Type = "shape", ShapeKind = "rect", X = 120, Y = 0, W = 100, H = 100, Fill = "#1a237e", Ribbon = Element.RibbonBlack });
        ribbons.Elements[0].Add(new Element { Type = "shape", ShapeKind = "rect", X = 240, Y = 0, W = 100, H = 100, Fill = "#101010", Ribbon = Element.RibbonColor });
        ribbons.Elements[0].Add(new Element { Type = "shape", ShapeKind = "rect", X = 360, Y = 0, W = 100, H = 100, Fill = "#101010" });
        ribbons.Elements[0].Add(new Element { Type = "shape", ShapeKind = "rect", X = 0, Y = 60, W = 40, H = 40, Fill = "#000000" });
        ribbons.Elements[0].Add(new Element { Type = "shape", ShapeKind = "rect", X = 120, Y = 150, W = 100, H = 100, Fill = "#c8e6c9", Ribbon = Element.RibbonBlack });
        using (var rb = CardRenderer.RenderSide(ribbons, 0, 300, "", CardRenderer.ColorMode.Vivid))
        {
            Color At(double x, double y) => rb.GetPixel((int)(x / Card.W * rb.Width), (int)(y / Card.H * rb.Height));
            bool Pure(Color c) => c.R == 0 && c.G == 0 && c.B == 0;
            var shadow = At(70, 30);
            Check(!Pure(shadow) && shadow.R <= 40, $"a dark photo prints with the colour panels, not as a black resin block ({shadow.R})");
            Check(Pure(At(170, 50)), "a navy item set to Black resin prints pure black (black panel)");
            var colourOnly = At(290, 50);
            Check(!Pure(colourOnly) && colourOnly.R >= CardRenderer.ColorFloor, "a near-black item set to Colour stays off the black panel");
            Check(Pure(At(410, 50)) && Pure(At(20, 80)), "automatic near-black still prints with the black panel, also over a photo");
            var light = At(170, 200);
            Check(light.G > 150 && !Pure(light), "the light parts of a Black resin item print in colour");
        }
        using (var ed = new Bitmap(520, 328))
        {
            using (var g = Graphics.FromImage(ed)) CardRenderer.Draw(g, ribbons, 0, 520, 328, el => el.Text, CardRenderer.Purpose.Editor);
            var navy = ed.GetPixel(170, 50);
            Check(navy.R == 0 && navy.G == 0 && navy.B == 0, "the editor shows a Black resin item as it prints");
        }
        var ribbonsBack = ProjectFile.Parse(ProjectFile.ToJson(ribbons), out _);
        Check(ribbonsBack.Elements[0][1].Ribbon == Element.RibbonBlack && ribbonsBack.Elements[0][2].Ribbon == Element.RibbonColor && ribbonsBack.Elements[0][3].Ribbon == null
              && !ProjectFile.ToJson(test).Contains("ribbon"), "the print panel is saved (only when chosen)");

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
        int specks = 0;
        foreach (var t in Templates.All.Skip(1))
        {
            var tp = t.Create();
            bool inside = tp.Elements.SelectMany(l => l).All(e => e.X >= -0.01 && e.Y >= -0.01 && e.X + e.W <= Card.W + 0.01 && e.Y + e.H <= Card.H + 0.01);
            var tj = ProjectFile.ToJson(tp);
            var ti = PrintForm.Check(tp, new PrintForm.Options("0001", 2, new[] { 0, 1 }, CardRenderer.ColorMode.Vivid));
            Check(inside && ProjectFile.ToJson(ProjectFile.Parse(tj, out int ts)) == tj && ts == 0 && ti.Blocking.Count == 0 && ti.Warnings.Count == 0
                  && tp.Elements[0].Any(e => e.Field) && tp.Elements[0].Any(e => e.Type == "number") && tp.Elements[1].Count > 0,
                  $"the {t.Name} template fits the card, saves exactly, has fill-in fields and a card number, and is ready to print");
            for (int side = 0; side < 2; side++)
            {
                using var tb = CardRenderer.RenderSide(tp, side, 300, "0001", CardRenderer.ColorMode.Standard);
                tb.Save(Path.Combine(dir, $"template-{Templates.SafeFileName(t.Name)}-{Card.SideNames[side]}.png"), ImageFormat.Png);
                specks += Specks(tb);
            }
        }
        foreach (var side in new[] { 0, 1 })
        {
            using var jb = CardRenderer.RenderSide(jumper, side, 300, "JTH001", CardRenderer.ColorMode.Standard);
            specks += Specks(jb);
        }
        using (var cal = CardRenderer.Calibration(jumper, "FRONT", Color.Red)) specks += Specks(cal);
        Check(specks == 0, $"smoothed text and picture edges print without coloured specks ({specks})");
        Check(Templates.All[1].Create().Elements[0].First(e => e.Type == "image").Src == Templates.All[3].Create().Elements[0].First(e => e.Type == "image").Src, "the templates share one photo placeholder picture (decoded once)");

        // ── Design versions ──
        {
            var vp = Templates.All[1].Create();
            var first = Versions.Keep(vp, "Test");
            var same = Versions.Keep(vp, "Test again");
            vp.Name = "Changed";
            var second = Versions.Keep(vp, "Test");
            var named = Versions.Keep(vp, "Kept by you", "Approved");
            var listed = Versions.List();
            Check(first != null && same == null && second != null && named != null && listed.Count == 3 && listed[0].Named && listed[0].Label == "Approved" && listed[2].Design == "Employee ID",
                "a version is kept only when the design changed (named ones always), newest first");
            var opened = Versions.Load(listed[2]);
            Check(opened.Name == "Employee ID" && opened.Elements[0].First(e => e.Type == "image").Src == Templates.All[1].Create().Elements[0].First(e => e.Type == "image").Src,
                "a version opens again with its pictures");
            Check(File.ReadAllText(listed[2].Path).Length < 20000 && File.ReadAllText(listed[2].Path).Contains("cardstudio-picture:"), "versions keep pictures as files, so they stay small");
            for (int i = 0; i < Versions.MaxAutomatic + 5; i++) { vp.Name = "Step " + i; Versions.Keep(vp, "Test"); }
            listed = Versions.List();
            Check(listed.Count(v => !v.Named) == Versions.MaxAutomatic && listed.Any(v => v.Label == "Approved"), $"only the newest {Versions.MaxAutomatic} automatic versions are kept; named ones stay");
            Versions.KeepWhileEditing(vp);
            Check(Versions.List().Count == listed.Count, "while editing, the first version waits 10 minutes");
            Versions.Rename(listed.First(v => v.Named), null);
            Check(!Versions.List().Any(v => v.Named), "a version's name can be taken away");
            // a picture used only by a version survives the clean-up at start
            Storage.SaveCurrent(new Project());
            Pictures.Clean();
            Check(Versions.Load(Versions.List().Last()).Elements[0].First(e => e.Type == "image").Src != null, "pictures of kept versions are not cleaned up");
            foreach (var v in Versions.List()) Versions.Delete(v);
            Check(Versions.List().Count == 0, "versions can be deleted");
        }

        // ── The Jumper workbooks (the Database page) ──
        {
            Check(Serials.At("JTA01", 98) == "JTA99" && Serials.At("JTA01", 99) == "JTB01" && Serials.At("JTR99", 1) == "JTS01" && Serials.At("JTA01", 26 * 99) == "JUA01",
                "serials run JTA01 … JTA99, then JTB01; after JTR99 comes JTS01");
            Check(Serials.Index("JTQ62") == 16 * 99 + 61 && !Serials.Valid("JT") && !Serials.Valid("JTA00") && Serials.Valid("JKDA019"), "a serial's place in the sequence is worked out from its letter and number");
            Check(Model.Excel.Cells.KeyOf(" jtr\u200B54 ") == "JTR54" && Model.Excel.Cells.KeyOf("TW–0310") == "TW-0310" && Model.Excel.Cells.Canon(12.50) == "12.5" && Model.Excel.Cells.Canon(new DateTime(2026, 12, 7)) == "2026-12-07"
                  && Model.Excel.Cells.Canon("a\r\nb ") == "a\nb" && Model.Excel.Cells.PlainNumber("12345678") && !Model.Excel.Cells.PlainNumber("0042") && !Model.Excel.Cells.PlainNumber("2-15"),
                "keys and values compare the same however they were typed or stored");

            var jdir = Path.Combine(dir, "jumpers"); Directory.CreateDirectory(jdir);
            if (File.Exists(Pending.FilePath)) File.Delete(Pending.FilePath);

            // an odd workbook: a title row above the headings, 1904 dates, a formula column, text that looks like a date
            var odd = Path.Combine(jdir, "odd.xlsx");
            Model.Excel.Xlsx.Write(odd, new[] { new Model.Excel.Xlsx.WSheet("Log", new[] { "No", "Serial  Number", "Name", "8ID", "date", "Twice" }, new List<object[]>
            {
                new object[] { 1.0, "JTA01", "Ann\nLee", 12345678.0, new DateTime(2026, 12, 1), new Model.Excel.XFormula("A4*2", 2.0) },
                new object[] { 2.0, "jta02 ", "Bo", "0042", "2-15", new Model.Excel.XFormula("A5*2", 4.0) },
                new object[] { 3.0, "JTA02", "Cy", 12.5, null, new Model.Excel.XFormula("A6*2", 6.0) },
                new object[] { null, "JTA03\u200B", "Di", null, new DateTime(2026, 12, 3, 14, 30, 0), null },
            }, HeaderRow: 3, Title: "Jumper log 2026"), new Model.Excel.Xlsx.WSheet("Lists", new[] { "Dept" }, new List<object[]> { new object[] { "Service" } }) }, date1904: true);
            var ob = Model.Excel.Xlsx.Read(odd, "Serial Number");
            var os = ob.Sheets.Single();
            Check(os.HeaderRow == 3 && os.Rows.Count == 4 && os.Col("serial number") == 1, "the reader finds the header row under a title, by its heading in any spacing and case");
            Check(os.Rows[0]["date"] is DateTime d1 && d1 == new DateTime(2026, 12, 1) && os.Rows[3]["date"] is DateTime d3 && d3.Hour == 14 && os.Rows[1]["date"] is "2-15",
                "dates are read as dates (in the 1904 date system too); “2-15” stays text");
            Check(os.Rows[0]["Name"] is "Ann\nLee" && os.Rows[2]["8ID"] is 12.5 && os.Rows[1]["8ID"] is "0042" && os.Columns[5].Formula && !os.Columns[3].Formula,
                "text, numbers, a leading zero and line breaks are kept; a formula column is known");
            Check(os.Duplicates.SequenceEqual(new[] { "JTA02" }) && os.Rows[3].Key == "JTA03", "a serial on two rows is found (any case, any spaces); invisible characters don't count");

            // a log and a request workbook laid out as the user's
            string jlogPath = Path.Combine(jdir, "Jumper-log.xlsx"), reqPath = Path.Combine(jdir, "Jumper-request.xlsx");
            void Fresh()
            {
                JumperFixtures.WriteLog(jlogPath, new List<object[]>
                {
                    JumperFixtures.LogRow(1, "JTA01", "Ann Lee", 12345678.0, "Service", "Pin Type", "Issued", new DateTime(2026, 12, 1)),
                    JumperFixtures.LogRow(2, "JTA02", "Bo Tan", "0042", "service", "Probe Type", "issued", new DateTime(2026, 12, 2)),
                    JumperFixtures.LogRow(3, "JKDA019", "Cy Ong", 777.0, "Service", "Clip Type", "Returned", null),
                    JumperFixtures.LogRow(4, "JKDA019", "Cy Ong", 777.0, "Service", "Clip Type", "Lost", null),
                    JumperFixtures.LogRow(null, "JTR97", "Gowtham", 30070737.0, "New Installation", "Pin Type", "created", null),
                    JumperFixtures.LogRow(null, "JTR98", "Gowtham", 30070737.0, "New Installation", "Pin Type", "created", null),
                });
                JumperFixtures.WriteRequests(reqPath, new List<object[]>
                {
                    JumperFixtures.Request(1, new DateTime(2026, 12, 1, 9, 0, 0), "Ann Lee", 12345678.0, "Service", "JTA01, JTA02", 1, 1, 0, "Completed"),
                    JumperFixtures.Request(2, new DateTime(2026, 12, 5, 10, 0, 0), "Dhanaraj Parasuraman", 22223333.0, "Quality Control", "", 2, 1, 0, ""),
                    JumperFixtures.Request(3, new DateTime(2026, 12, 6, 11, 0, 0), "Rahul", 1234.0, "Service", "jta5", 1, 0, 0, "tag created"),
                    JumperFixtures.Request(4, new DateTime(2026, 12, 7, 8, 0, 0), "Vinu Wilson", "0099", "Service Opera", "", 0, 0, 1, ""),
                });
                Model.Excel.Xlsx.Forget(jlogPath); Model.Excel.Xlsx.Forget(reqPath);
            }
            Fresh();
            var fw = new FileWriter();
            var log = JumperLog.Load(jlogPath, fw);
            var req = JumperRequests.Load(reqPath, fw);
            Check(log.Count == 6 && log.Heading(JumperLog.Id8) == "8ID" && log.MissingHeadings.Count == 0 && req.Rows.Count == 4 && req.Sheet.Table == "Jumpers",
                "the Jumper log (sheet Serial Number) and the requests (table Jumpers) are read by their headings");
            Check(log.NextSerials(3).SequenceEqual(new[] { "JTR99", "JTS01", "JTS02" }) && log.NextSerials(2, "JTA01").SequenceEqual(new[] { "JTA03", "JTA04" }),
                $"the next serials follow the log's main series (JTR98 → JTR99, JTS01) and skip serials already there ({string.Join(", ", log.NextSerials(3))})");
            Check(log.Spelling(JumperLog.Status, "issued") == "Issued" && log.Spelling(JumperLog.Status, "tag created") == "tag created" && req.Spelling("completed") == "Completed",
                "statuses are written as the column already spells them");
            Check(req.Quantities(req.Rows[1]).SequenceEqual(new[] { ("Pin Type", 2), ("Probe Type", 1) }) && req.Person(req.Rows[1]) == "Dhanaraj Parasuraman" && req.PersonId(req.Rows[1]) == "22223333",
                "a request's quantities come from its “… Quantity” columns");
            Check(SerialList.Format(new[] { "JTR98", "JTR99", "JTS01", "JTS03" }) == "JTR98–JTS01, JTS03" && SerialList.Parse("JTR54–JTR56, jtr60; JTR62 - JTR63").Count == 6
                  && SerialList.Parse("JTR98–JTS01").SequenceEqual(new[] { "JTR98", "JTR99", "JTS01" }), "a request's serials are written and read as ranges");

            // filters
            Check(log.Shown(new JumperLog.Filter { Dept = "SERVICE" }).Count == 4 && log.Shown(new JumperLog.Filter { From = new DateTime(2026, 12, 2), To = new DateTime(2026, 12, 31) }).SequenceEqual(new[] { 1 })
                  && log.Shown(new JumperLog.Filter { Search = "jtr97" }).SequenceEqual(new[] { 4 }) && log.Shown(new JumperLog.Filter { EmployeeId = "0042" }).SequenceEqual(new[] { 1 }),
                "the filters find rows by Dept (any case), date, search and 8ID");

            // printing chosen rows: each card's number is its serial
            var ds = log.ToDataSource(new[] { 1, 4 });
            var jt = Templates.JumperTagForTests();
            var ojt = new PrintForm.Options("JTH050", 2, new[] { 0 }, CardRenderer.ColorMode.Standard, ds, 0);
            Check(!PrintForm.Check(jt, ojt).Numbered && ojt.CardNo(0, false) == "JTA02" && ojt.CardNo(1, false) == "JTR97" && PrintForm.Check(jt, ojt).Blocking.Count == 0,
                "printing log rows, the card number is each row's Serial Number, not the counter");
            Check(ds.Value(0, "8ID") == "0042" && ds.Value(1, "Employee ID") == "30070737" && ds.Value(0, "Name") == "Bo Tan" && ojt.Label(1, false) == "JTR97 · Gowtham",
                "log rows print with {{Name}}, {{8ID}} (also {{Employee ID}}) and {{Serial Number}}");

            // Make tags: rows at the end of the log on the next serials, then the request is marked
            var made = JumperWork.MakeTags(jlogPath, reqPath, "2", null, fw, out var makeNote);
            var log2 = JumperLog.Load(jlogPath, fw); var req2 = JumperRequests.Load(reqPath, fw);
            int p99 = log2.Find("JTR99"), ps1 = log2.Find("JTS01"), ps2 = log2.Find("JTS02");
            Check(made.SequenceEqual(new[] { "JTR99", "JTS01", "JTS02" }) && log2.Count == 9 && p99 == 6 && ps2 == 8,
                $"Make tags adds a row per jumper at the end of the log on the next serials ({string.Join(", ", made)})");
            Check(log2.Text(p99, JumperLog.Status) == "tag created" && log2.Text(ps2, JumperLog.Type) == "Probe Type" && log2.Text(ps1, JumperLog.Name) == "Dhanaraj Parasuraman"
                  && log2.Raw(ps1, JumperLog.Id8) is 22223333.0 && log2.Text(p99, JumperLog.Dept) == "Quality Control" && log2.Text(ps2, JumperLog.No) == "9",
                "each new row has the person, their 8ID (a number), the department, the type, “tag created” and No = its place");
            var r2 = req2.Find("2");
            Check(req2.Status(r2) == "tag created" && req2.SerialText(r2) == "JTR99–JTS02" && Pending.Load().Count == 0, $"the request becomes “tag created” with its serials ({req2.SerialText(r2)})");

            // printing: Issued with the date; the request is Completed once all its tags are
            Pending.Add(JumperWork.PrintedChanges(log2, req2, new[] { p99, ps1 }, new DateTime(2026, 12, 9)));
            var flushed = Pending.Flush(fw);
            var log3 = JumperLog.Load(jlogPath, fw); var req3 = JumperRequests.Load(reqPath, fw);
            Check(flushed.Written == 4 && log3.Text(p99, JumperLog.Status) == "Issued" && log3.Raw(ps1, JumperLog.Date) is DateTime pd && pd == new DateTime(2026, 12, 9) && log3.Text(ps2, JumperLog.Status) == "tag created"
                  && req3.Status(req3.Find("2")) == "tag created", "printed tags become Issued (as the log spells it), dated; the request waits for its last tag");
            Pending.Add(JumperWork.PrintedChanges(log3, req3, new[] { ps2 }, new DateTime(2026, 12, 9)));
            Pending.Flush(fw);
            Check(JumperRequests.Load(reqPath, fw) is var req4 && req4.Status(req4.Find("2")) == "Completed", "when its last tag is issued, the request becomes Completed");

            // a cell changed in Excel after it was read is a conflict, never overwritten
            var stale = JumperLog.Load(jlogPath, fw);
            int ann = stale.Find("JTA01");
            new FileWriter().Write(jlogPath, stale.Sheet.Name, "Serial Number", new[] { new Model.Excel.CellEdit("JTA01", "Name", "Ann Lee", "Ann Leigh") });   // another PC
            Pending.Add(new[] { Pending.Make(jlogPath, stale.Sheet, "Serial Number", "JTA01", "Name", "Ann Lee", "Ann L.") });
            var conflict = Pending.Flush(fw);
            Check(conflict.Written == 0 && conflict.Problems.Any(p => p.Contains("Ann Leigh")) && JumperLog.Load(jlogPath, fw).Text(ann, JumperLog.Name) == "Ann Leigh" && Pending.Load().Count == 0,
                "a cell someone changed meanwhile is reported, not overwritten");
            Pending.Add(new[] { Pending.Make(jlogPath, stale.Sheet, "Serial Number", "JKDA019", "Status", "Returned", "Lost") });
            Check(Pending.Flush(fw).Problems.Any(p => p.Contains("two rows")), "a serial on two rows is never written to");

            // Excel busy: the change waits (saved on disk), then goes in
            fw.Busy = true;
            Pending.Add(new[] { Pending.Make(jlogPath, stale.Sheet, "Serial Number", "JTA02", "Dept", "service", "Service") });
            var busy = Pending.Flush(fw);
            Check(busy.Waiting == 1 && Pending.Load().Count == 1, "while Excel is busy the change waits, kept on disk");
            fw.Busy = false;
            Check(Pending.Flush(fw).Written == 1 && Pending.Load().Count == 0 && JumperLog.Load(jlogPath, fw).Text(1, JumperLog.Dept) == "Service", "then it is written");

            // another PC took the next serial meanwhile: the serials are worked out again
            fw.BeforeAppend = path =>
            {
                fw.BeforeAppend = null;
                var b = Model.Excel.Xlsx.Read(path, "Serial Number");
                var rows = b.Sheets[0].Rows.Select(r => r.Values).ToList();
                rows.Add(JumperFixtures.LogRow(10, "JTS03", "Other PC", 1.0, "Service", "Pin Type", "tag created", null));
                JumperFixtures.WriteLog(path, rows);
                Model.Excel.Xlsx.Forget(path);
            };
            var again = JumperWork.AddRows(jlogPath, new[] { new JumperWork.NewRow("Walk In", "555", "Service", "Pin Type") }, null, fw, out _);
            Check(again.SequenceEqual(new[] { "JTS04" }) && JumperLog.Load(jlogPath, fw).Find("JTS03") >= 0, $"a serial taken on another PC meanwhile is skipped ({string.Join(", ", again)})");

            // a serial asked for and taken meanwhile: the retry keeps to that series
            fw.BeforeAppend = path =>
            {
                fw.BeforeAppend = null;
                var b = Model.Excel.Xlsx.Read(path, "Serial Number");
                var rows = b.Sheets[0].Rows.Select(r => r.Values).ToList();
                rows.Add(JumperFixtures.LogRow(null, "JKDA050", "Other PC", 1.0, "Service", "Pin Type", "tag created", null));
                JumperFixtures.WriteLog(path, rows);
                Model.Excel.Xlsx.Forget(path);
            };
            var kept = JumperWork.AddRows(jlogPath, new[] { new JumperWork.NewRow("Walk In", "555", "Service", "Pin Type") }, "JKDA050", fw, out _);
            Check(kept.SequenceEqual(new[] { "JKDA051" }), $"a first serial taken on another PC meanwhile: the retry keeps to its series ({string.Join(", ", kept)})");

            // two edits of one cell, the second made before the screen showed the first: the second is no conflict
            var seen = JumperLog.Load(jlogPath, fw);
            int bo = seen.Find("JTA02");
            Pending.Add(new[] { Pending.Make(jlogPath, seen.Sheet, "Serial Number", "JTA02", "Name", seen.Raw(bo, JumperLog.Name), "Bo T.") });
            Pending.Flush(fw);
            Pending.Add(new[] { Pending.Make(jlogPath, seen.Sheet, "Serial Number", "JTA02", "Name", seen.Raw(bo, JumperLog.Name), "Bo Tan Jr") });
            var second = Pending.Flush(fw);
            Check(second.Written == 1 && second.Problems.Count == 0 && JumperLog.Load(jlogPath, fw).Text(bo, JumperLog.Name) == "Bo Tan Jr",
                $"a second edit of a cell made before the first showed is written, not taken for someone else's change ({Pending.Describe(second)})");
            Pending.Add(new[] { Pending.Make(jlogPath, seen.Sheet, "Serial Number", "JTA02", "Name", "Bo Tan Jr", "Bo Tan Jr") });
            Pending.Flush(fw);
            var other = JumperLog.Load(jlogPath, fw);
            var stranger = new FileWriter();   // another PC changed it after our last write
            stranger.Write(jlogPath, other.Sheet.Name, "Serial Number", new[] { new Model.Excel.CellEdit("JTA02", "Name", "Bo Tan Jr", "Robert Tan") });
            Pending.Add(new[] { Pending.Make(jlogPath, other.Sheet, "Serial Number", "JTA02", "Name", "Bo Tan Jr", "Bo") });
            Check(Pending.Flush(fw).Problems.Any(p => p.Contains("Robert Tan")) && JumperLog.Load(jlogPath, fw).Text(bo, JumperLog.Name) == "Robert Tan",
                "a value someone else wrote after ours is still a conflict, never overwritten");

            // waiting changes go in from the main window's timer too (Database window closed)
            fw.Busy = true;
            Pending.Add(new[] { Pending.Make(jlogPath, other.Sheet, "Serial Number", "JTA01", "Type", "Pin Type", "Pin") });
            Pending.Flush(fw);
            fw.Busy = false;
            Pending.BackgroundAllowed = true;
            using (var flushedNow = new ManualResetEventSlim())
            {
                Pending.FlushInBackground(fw, _ => flushedNow.Set());
                flushedNow.Wait(10000);
            }
            Pending.BackgroundAllowed = false;
            Check(Pending.Load().Count == 0 && JumperLog.Load(jlogPath, fw).Text(0, JumperLog.Type) == "Pin" && Pending.LastReport?.Result.Written == 1,
                "a change left waiting is written in the background without the Database window, and reported");

            // more than one sheet with a Serial Number column: the one named Serial Number, said so
            var twoSheets = Path.Combine(jdir, "two-sheets.xlsx");
            Model.Excel.Xlsx.Write(twoSheets, new[]
            {
                new Model.Excel.Xlsx.WSheet("Archive 2025", JumperFixtures.LogHeaders, Enumerable.Range(0, 5).Select(i => JumperFixtures.LogRow(i + 1, Serials.At("JKA01", i), "Old", 1.0, "Service", "Pin Type", "Returned", null)).ToList()),
                new Model.Excel.Xlsx.WSheet("Serial Number", JumperFixtures.LogHeaders, new List<object[]> { JumperFixtures.LogRow(1, "JTR10", "New", 2.0, "Service", "Pin Type", "Issued", null) }),
            });
            var picked = JumperLog.Load(twoSheets, fw);
            Check(picked.Sheet.Name == "Serial Number" && picked.SheetNote != null && picked.SheetNote.Contains("Archive 2025") && picked.NextSerials(1)[0] == "JTR11",
                $"with two sheets that have a Serial Number column, the sheet named Serial Number is used and the page says so ({picked.SheetNote})");
            var twoReq = Path.Combine(jdir, "two-requests.xlsx");
            Model.Excel.Xlsx.Write(twoReq, new[]
            {
                new Model.Excel.Xlsx.WSheet("Lookup", new[] { "Id", "Dept", "Head" }, new List<object[]> { new object[] { 1.0, "Service", "A" }, new object[] { 2.0, "QC", "B" }, new object[] { 3.0, "IT", "C" } }),
                new Model.Excel.Xlsx.WSheet("Responses", JumperFixtures.RequestHeaders, new List<object[]> { JumperFixtures.Request(7, new DateTime(2026, 12, 1), "Ann", 1.0, "Service", "", 1, 0, 0, "") }, Table: "Jumpers"),
            });
            Check(JumperRequests.Load(twoReq, fw).Sheet.Name == "Responses", "with two sheets that have an Id column, the requests are the Jumpers table");

            SelfTestExcel.Run(jdir, Check);

            // Check workbooks
            Fresh();
            log = JumperLog.Load(jlogPath, fw); req = JumperRequests.Load(reqPath, fw);
            var jissues = JumperWork.Check(log, req);
            Check(jissues.Any(i => i.Kind == "Serial on two rows" && i.Where == "JKDA019" && i.Fix == null) && jissues.Count(i => i.Kind == "No out of sequence" && i.Fix != null) == 2
                  && jissues.Any(i => i.Kind == "Status spelled another way" && i.Where == "JTA02" && i.Fix != null) && jissues.Any(i => i.Kind == "Dept spelled another way" && i.Where == "JTA02")
                  && jissues.Any(i => i.Kind == "Serial not in the log" && i.Where == "Request 3" && i.Fix == null),
                "Check workbooks finds a serial on two rows, No out of sequence, other spellings and serials missing from the log: " + string.Join("; ", jissues.Select(i => i.Kind + " " + i.Where)));
            Pending.Add(jissues.Where(i => i.Fix != null).Select(i => i.Fix));
            Pending.Flush(fw);
            var after = JumperWork.Check(JumperLog.Load(jlogPath, fw), JumperRequests.Load(reqPath, fw));
            Check(after.All(i => i.Fix == null) && JumperLog.Load(jlogPath, fw).Text(4, JumperLog.No) == "5", "its fixes go into the workbook and are gone from the next check");

            // the window
            Fresh();
            if (File.Exists(Pending.FilePath)) File.Delete(Pending.FilePath);
            DatabaseForm.RunNowForTests = true; DatabaseForm.AskForWorkbooks = false;
            var dbSettings = new Settings();
            dbSettings.ThisPc.LogBook = jlogPath; dbSettings.ThisPc.RequestBook = reqPath;
            var printedData = new List<DataSource>();
            using var dbf = new DatabaseForm((owner, data, printed) => { printedData.Add(data); printed(Enumerable.Range(0, data.Rows.Count).ToList()); }, dbSettings, fw) { StartPosition = FormStartPosition.Manual, Location = new Point(-3000, 0) };
            dbf.Show(); Application.DoEvents();
            Check(dbf.ShownCount == 6 && dbf.Log != null && dbf.Requests != null, $"the Database window shows the Jumper log ({dbf.ShownCount} rows)");
            Check(FindAll<SmoothGrid>(dbf).All(g => g.Buffered), "the Database tables draw off screen, so scrolling doesn't flicker");
            dbf.SetFilterForTests(deptValue: "Service");
            Check(dbf.ShownCount == 4, $"the Database window filters by Dept ({dbf.ShownCount})");
            dbf.ClearFilter();
            dbf.PasteInto(new List<int> { 4, 5 }, JumperLog.Dept, "Installation");
            Check(JumperLog.Load(jlogPath, fw).Text(5, JumperLog.Dept) == "Installation" && dbf.Log.Text(4, JumperLog.Dept) == "Installation", "a value typed or pasted into chosen rows goes into the workbook");
            dbf.PrintRows(new List<int> { 4 });
            var printedLog = JumperLog.Load(jlogPath, fw);
            Check(printedData.Count == 1 && printedData[0].Value(0, "Serial Number") == "JTR97" && printedLog.Text(4, JumperLog.Status) == "Issued" && JumperLog.DateOf(printedLog.Raw(4, JumperLog.Date)) == DateTime.Today,
                "rows printed from the Database window become Issued, dated today, in the workbook");

            // the calendar on a date cell
            dbf.ChooseForTests(new[] { 0 });
            dbf.PickDate(0);
            Application.DoEvents();
            var cal = DatePopup.OpenForTests;
            Check(cal != null && cal.Month == new DateTime(2026, 12, 1), "double-clicking a date opens a calendar at that row's month");
            cal?.Choose(new DateTime(2026, 12, 25));
            Application.DoEvents();
            Check(JumperLog.DateOf(JumperLog.Load(jlogPath, fw).Raw(0, JumperLog.Date)) == new DateTime(2026, 12, 25) && DatePopup.OpenForTests == null, "a day chosen in the calendar goes into the workbook");

            // requests: not completed first; Make tags and print
            dbf.ShowPage(1);
            Check(dbf.Page == 1 && dbf.ShownRequestCount == 3, $"the Requests page shows the requests not completed ({dbf.ShownRequestCount})");
            dbf.MakeTags("4", null);
            var madeLog = JumperLog.Load(jlogPath, fw); var madeReq = JumperRequests.Load(reqPath, fw);
            int vinu = madeLog.Find("JTR99");
            Check(vinu == 6 && madeLog.Text(vinu, JumperLog.Name) == "Vinu Wilson" && madeLog.Text(vinu, JumperLog.Id8) == "0099" && madeLog.Text(vinu, JumperLog.Status) == "Issued"
                  && printedData.Count == 2 && printedData[1].Rows.Count == 1 && madeReq.Status(madeReq.Find("4")) == "Completed" && madeReq.SerialText(madeReq.Find("4")) == "JTR99",
                $"Make tags and print: the tag is made, printed, Issued, and the request Completed ({madeReq.Status(madeReq.Find("4"))}, {madeReq.SerialText(madeReq.Find("4"))})");
            Check(dbf.Page == 0 && Pending.Load().Count == 0, "after making tags the page shows the log, with nothing left waiting");
            Check(dbf.HelpTopic == "database" && Manual.HelpTopics.Contains("database"), "F1 in the Database window opens its topic");
            dbf.Close();
            DatabaseForm.RunNowForTests = false;
        }

        // ── Equal spacing while dragging ──
        {
            var ep = new Project();
            ep.Elements[0].Add(new Element { Type = "shape", X = 10, Y = 100, W = 50, H = 40 });
            ep.Elements[0].Add(new Element { Type = "shape", X = 110, Y = 100, W = 50, H = 40 });   // a 50-unit gap
            using var ec = new CardCanvas { Project = ep };
            var moving = new HashSet<Element> { new Element() };
            var eq = ((double Shift, List<(bool Across, double A, double B, double At)> Marks)?)CallWith(ec, "EqualGap", true, 206.0, 256.0, 105.0, 135.0, moving, 10.0);
            Check(eq != null && Math.Abs(eq.Value.Shift - 4) < 1e-6 && eq.Value.Marks.Count == 2, "a dragged item snaps to the same gap as its neighbours, and both gaps are marked");
            var mid = ((double Shift, List<(bool Across, double A, double B, double At)> Marks)?)CallWith(ec, "EqualGap", true, 63.0, 103.0, 105.0, 135.0, moving, 10.0);
            Check(mid != null && Math.Abs(63.0 + mid.Value.Shift - 65) < 1e-6, "a dragged item snaps to the middle between two items");
            var far = CallWith(ec, "EqualGap", true, 230.0, 280.0, 105.0, 135.0, moving, 10.0);
            var otherRow = CallWith(ec, "EqualGap", true, 206.0, 256.0, 200.0, 240.0, moving, 10.0);
            Check(far == null && otherRow == null, "no equal-spacing snap when it is far, or in another row");
        }
        var unfilled = new Project(); unfilled.Elements[0].Add(new Element { Type = "text", Text = "{{Name}}", W = 50, H = 20 });
        issues = PrintForm.Check(unfilled, new PrintForm.Options("1", 1, new[] { 0 }, CardRenderer.ColorMode.Vivid));
        Check(issues.Warnings.Any(w => w.Contains("{{Name}}")), "unfilled placeholders are reported");

        // ── Styling, framing, data merge, print history ──
        var styled = new Project();
        var grad = new Element { Type = "shape", ShapeKind = "rect", X = 0, Y = 0, W = 260, H = 328, Fill = "#ff0000", Fill2 = "#0000ff", GradientAngle = 90, Stroke = "#00ff00", StrokeWidth = 6 };
        var outlined = new Element { Type = "text", Text = "OUTLINE", X = 280, Y = 20, W = 230, H = 80, Size = 40, Color = "#ffffff", Stroke = "#000000", StrokeWidth = 3 };
        var photo = new Element { Type = "image", Src = jumper.BackgroundImage(0), X = 300, Y = 140, W = 160, H = 160, Frame = "circle", CropZoom = 2, CropX = -1, CropY = 0.5, Stroke = "#123456", StrokeWidth = 2 };
        styled.Elements[0].AddRange(new[] { grad, outlined, photo });
        var styledBack = ProjectFile.Parse(ProjectFile.ToJson(styled), out _);
        var sb2 = styledBack.Elements[0];
        Check(sb2[0].Fill2 == "#0000ff" && sb2[0].Stroke == "#00ff00" && sb2[0].StrokeWidth == 6 && sb2[2].Frame == "circle" && sb2[2].CropZoom == 2 && sb2[2].CropX == -1 && sb2[2].CropY == 0.5,
            "outlines, gradients and picture framing are saved and opened");
        using (var stImg = CardRenderer.RenderSide(styled, 0, 300, "", CardRenderer.ColorMode.Standard))
        {
            stImg.Save(Path.Combine(dir, "styled-front.png"), ImageFormat.Png);
            var top = stImg.GetPixel(stImg.Width / 8, 30); var bottom = stImg.GetPixel(stImg.Width / 8, stImg.Height - 30);
            Check(top.R > 200 && top.B < 60 && bottom.B > 200 && bottom.R < 60, "a gradient fill runs from its first colour to its second");
            var edge = stImg.GetPixel(3, stImg.Height / 2);
            Check(edge.G > 200 && edge.R < 60, "a shape's outline is drawn");
            var corner = stImg.GetPixel((int)(302 / Card.W * stImg.Width), (int)(142 / Card.H * stImg.Height));
            Check(corner.R > 240 && corner.G > 240 && corner.B > 240, "a round picture frame cuts off the corners");
            int black = 0;
            for (int x = (int)(280 / Card.W * stImg.Width); x < (int)(510 / Card.W * stImg.Width); x++)
                for (int y = (int)(20 / Card.H * stImg.Height); y < (int)(100 / Card.H * stImg.Height); y++) { var c = stImg.GetPixel(x, y); if (c.R < 30 && c.G < 30 && c.B < 30) black++; }
            Check(black > 500, "outlined text gets its outline");
        }

        // data merge: a CSV with names and photo file names
        var mergeDir = Path.Combine(dir, "merge"); Directory.CreateDirectory(mergeDir);
        using (var ph = new Bitmap(60, 80)) { using (var g = Graphics.FromImage(ph)) g.Clear(Color.FromArgb(10, 160, 20)); ph.Save(Path.Combine(mergeDir, "anna.png"), ImageFormat.Png); }
        File.WriteAllText(Path.Combine(mergeDir, "staff.csv"), "First name;Department;Photo\r\nAnna;Sales;anna.png\r\n\"Bo, Jr\";Lab;missing.png\r\n");
        var staff = DataSource.Open(Path.Combine(mergeDir, "staff.csv"));
        Check(staff.Rows.Count == 2 && staff.Value(1, "FIRST_NAME") == "Bo, Jr" && staff.Value(0, "department") == "Sales" && staff.Value(0, "Nope") == null, "a spreadsheet's columns are read (semicolons, quotes, any spelling of a name)");
        var badge = new Project();
        var nameItem = new Element { Type = "text", Text = "{{First name}} · {{Department}} · {{Year}}", X = 10, Y = 10, W = 400, H = 40 };
        var face = new Element { Type = "image", Src = jumper.BackgroundImage(0), Text = "{{Photo}}", X = 420, Y = 10, W = 90, H = 120 };
        badge.Elements[0].AddRange(new[] { nameItem, face });
        Check(Numbering.ElementValue(nameItem, "", c => staff.Value(0, c)) == $"Anna · Sales · {DateTime.Now.Year}", "placeholders are filled from the row");
        Check(staff.UsedOn(badge, 0) && !staff.UsedOn(badge, 1), "a side that uses the spreadsheet is known");

        // an Excel workbook: dates are stored as day numbers and decimals as doubles, but read as Excel shows them
        var xlsxPath = Path.Combine(mergeDir, "dates.xlsx");
        using (var zip = System.IO.Compression.ZipFile.Open(xlsxPath, System.IO.Compression.ZipArchiveMode.Create))
        {
            void Part(string name, string xml) { using var w = new StreamWriter(zip.CreateEntry(name).Open()); w.Write(xml); }
            const string xm = "http://schemas.openxmlformats.org/spreadsheetml/2006/main", xr = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
            Part("xl/workbook.xml", $"<workbook xmlns=\"{xm}\" xmlns:r=\"{xr}\"><sheets><sheet name=\"Staff\" sheetId=\"1\" r:id=\"rId1\"/></sheets></workbook>");
            Part("xl/_rels/workbook.xml.rels", "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"x\" Target=\"worksheets/sheet1.xml\"/></Relationships>");
            Part("xl/styles.xml", $"<styleSheet xmlns=\"{xm}\"><numFmts count=\"1\"><numFmt numFmtId=\"164\" formatCode=\"[$-409]dd/mm/yyyy\\ hh:mm\"/></numFmts>" +
                "<cellXfs count=\"4\"><xf numFmtId=\"0\"/><xf numFmtId=\"14\"/><xf numFmtId=\"164\"/><xf numFmtId=\"20\"/></cellXfs></styleSheet>");
            string Str(string cell, string text) => $"<c r=\"{cell}\" t=\"inlineStr\"><is><t>{text}</t></is></c>";
            Part("xl/worksheets/sheet1.xml", $"<worksheet xmlns=\"{xm}\"><sheetData>" +
                $"<row r=\"1\">{Str("A1", "Name")}{Str("B1", "Born")}{Str("C1", "Score")}{Str("D1", "Id")}{Str("E1", "Start")}{Str("F1", "At")}</row>" +
                $"<row r=\"2\">{Str("A2", "Anna")}<c r=\"B2\" s=\"1\"><v>45000</v></c><c r=\"C2\"><v>0.30000000000000004</v></c><c r=\"D2\"><v>12345678901234567</v></c>" +
                "<c r=\"E2\" s=\"2\"><v>45000.5</v></c><c r=\"F2\" s=\"3\"><v>0.75</v></c></row></sheetData></worksheet>");
        }
        var xl = DataSource.Open(xlsxPath);
        Check(xl.Value(0, "Born") == new DateTime(2023, 3, 15).ToShortDateString() && xl.Value(0, "Start") == new DateTime(2023, 3, 15, 12, 0, 0).ToString("g")
              && xl.Value(0, "At") == new DateTime(2000, 1, 1, 18, 0, 0).ToShortTimeString(),
            $"Excel dates and times are read as dates, not day numbers ({xl.Value(0, "Born")}, {xl.Value(0, "Start")}, {xl.Value(0, "At")})");
        Check(xl.Value(0, "Score") == "0.3" && xl.Value(0, "Id") == "12345678901234567", $"Excel decimals lose their float noise, long numbers stay whole ({xl.Value(0, "Score")}, {xl.Value(0, "Id")})");
        var annaPic = staff.Picture(face, 0, out _);
        staff.Picture(face, 1, out var picProblem);
        Check(annaPic != null && ReferenceEquals(annaPic, staff.Picture(face, 0, out _)) && picProblem?.Contains("missing.png") == true, "a row's picture file is used (and a missing one reported)");
        using (var card0 = CardRenderer.RenderSide(badge, 0, 150, "", CardRenderer.ColorMode.Standard, staff, 0))
        {
            var px = card0.GetPixel((int)(465 / Card.W * card0.Width), (int)(70 / Card.H * card0.Height));
            Check(px.G > 120 && px.R < 60, "the row's photo is printed in the picture item");
        }
        var mergeIssues = PrintForm.Check(badge, new PrintForm.Options("1", 2, new[] { 0 }, CardRenderer.ColorMode.Vivid, staff, 0));
        Check(mergeIssues.Blocking.Count == 0 && mergeIssues.Warnings.Any(w => w.Contains("not found")) && !mergeIssues.Warnings.Any(w => w.Contains("{{")), "the print checks know the spreadsheet");

        // print history
        if (File.Exists(PrintHistory.FilePath)) File.Delete(PrintHistory.FilePath);
        PrintHistory.Add(new PrintHistory.Entry { Time = DateTime.Now.AddMinutes(-5), Design = "A", Start = "JTG001", First = "JTG001", Last = "JTG005", Quantity = 5, Sides = "front and back", Result = "printed correctly" });
        PrintHistory.Add(new PrintHistory.Entry { Time = DateTime.Now, Design = "B", Quantity = 1, Sides = "front only", Result = "printed" });
        File.AppendAllText(PrintHistory.FilePath, "{ damaged\n");
        var logged = PrintHistory.Load();
        Check(logged.Count == 2 && logged[0].Design == "B" && logged[1].Numbers == "JTG001 → JTG005" && logged[1].Quantity == 5, "the print history keeps every run, newest first");

        // template pictures
        using (var thumb = TemplateForm.Thumbnail(jumper, 152)) Check(thumb.Width == 152 && thumb.Height == 96, "template pictures are drawn at the card's shape");

        // ── Shrink to fit, photo tools, fonts, library, face framing ──
        Bitmap Side0(Project p) => CardRenderer.RenderSide(p, 0, 300, "", CardRenderer.ColorMode.Standard);
        var longWord = new Project();
        longWord.Elements[0].Add(new Element { Type = "text", Text = "SUPERCALIFRAGILISTIC", X = 20, Y = 20, W = 120, H = 40, Size = 30, Color = "#000000" });
        var fitted = longWord.Clone(); fitted.Elements[0][0].AutoFit = true;
        using (var over = Side0(longWord)) using (var fit = Side0(fitted))
        {
            (int left, int right, int top, int bottom) Ink(Bitmap b)
            {
                int l = b.Width, r = -1, t = b.Height, bo = -1;
                for (int y = 0; y < b.Height / 3; y++) for (int x = 0; x < b.Width; x++) if (b.GetPixel(x, y).R < 100) { l = Math.Min(l, x); r = Math.Max(r, x); t = Math.Min(t, y); bo = Math.Max(bo, y); }
                return (l, r, t, bo);
            }
            var o = Ink(over); var fi = Ink(fit);
            int boxRight = (int)(140 / Card.W * fit.Width);
            Check(fi.right <= boxRight + 1 && fi.right - fi.left > (int)(100 / Card.W * fit.Width) && fi.bottom - fi.top < (o.bottom - o.top) * 0.75,
                "Shrink to fit makes long text fit its box (smaller, and the whole word shows)");
        }
        Check(ProjectFile.Parse(ProjectFile.ToJson(fitted), out _).Elements[0][0].AutoFit, "Shrink to fit is saved");

        var colourful = new Project();
        string RedPicture() { using var b = new Bitmap(40, 40); using (var g = Graphics.FromImage(b)) g.Clear(Color.FromArgb(200, 40, 40)); using var ms = new MemoryStream(); b.Save(ms, ImageFormat.Png); return "data:image/png;base64," + Convert.ToBase64String(ms.ToArray()); }
        var redPic = RedPicture();
        colourful.Elements[0].Add(new Element { Type = "image", Src = redPic, X = 0, Y = 0, W = 100, H = 100 });
        colourful.Elements[0].Add(new Element { Type = "image", Src = redPic, X = 120, Y = 0, W = 100, H = 100, Grayscale = true });
        colourful.Elements[0].Add(new Element { Type = "image", Src = redPic, X = 240, Y = 0, W = 100, H = 100, Brightness = 60 });
        colourful.Elements[0].Add(new Element { Type = "image", Src = redPic, X = 360, Y = 0, W = 100, H = 100, Contrast = -80 });
        using (var cb = Side0(colourful))
        {
            Color At(double x) => cb.GetPixel((int)(x / Card.W * cb.Width), (int)(50 / Card.H * cb.Height));
            Color plain = At(50), gray = At(170), bright = At(290), flat = At(410);
            Check(Math.Abs(gray.R - gray.G) < 3 && Math.Abs(gray.G - gray.B) < 3, "Black and white makes a photo grey");
            Check(bright.G > plain.G + 40 && bright.R >= plain.R, "Brightness lightens a photo");
            Check(Math.Abs(flat.R - flat.G) < Math.Abs(plain.R - plain.G) - 60, "less contrast flattens a photo");
        }
        var adjusted = ProjectFile.Parse(ProjectFile.ToJson(colourful), out _).Elements[0];
        Check(adjusted[1].Grayscale && adjusted[2].Brightness == 60 && adjusted[3].Contrast == -80, "photo settings are saved");

        // a user font: added to the library, kept inside a design that uses it, used for drawing
        var fontFile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), "consola.ttf");
        if (File.Exists(fontFile))
        {
            var family = Library.AddFont(fontFile);
            Check(family == "Consolas" && Library.FontFamilies.Contains("Consolas") && File.Exists(Path.Combine(Library.FontsDir, "consola.ttf")), "a font file joins the library");
            var withFont = new Project();
            withFont.Fonts.Add(new EmbeddedFont(family, Convert.ToBase64String(Library.FontBytes(family))));
            withFont.Elements[0].Add(new Element { Type = "text", Text = "iiiiiiiiii", X = 10, Y = 10, W = 500, H = 40, Size = 30, Font = "Consolas, sans-serif", Color = "#000000" });
            var reopenedFont = ProjectFile.Parse(ProjectFile.ToJson(withFont), out _);
            Check(reopenedFont.Fonts.Count == 1 && reopenedFont.Fonts[0].Family == "Consolas", "a design keeps its fonts inside it");
            var dmSans = withFont.Clone(); dmSans.Elements[0][0].Font = Card.DefaultFont;
            using (var mono = Side0(withFont)) using (var dm = Side0(dmSans))
            {
                int RightMost(Bitmap b) { for (int x = b.Width - 1; x >= 0; x--) for (int y = 0; y < b.Height / 4; y++) if (b.GetPixel(x, y).R < 100) return x; return 0; }
                Check(RightMost(mono) > RightMost(dm) * 1.5, "text is drawn in the user's font (a monospaced i is much wider)");
            }
        }
        else Log.Add("SKIP user font: consola.ttf not found");
        var libPic = Library.AddPicture(redPic, "Red logo.png");
        Check(File.Exists(libPic) && Library.Pictures().Contains(libPic), "pictures join the library");

        // face framing: the face ends up centred across and a little above the middle, about 45 % of the frame high
        var portrait = new Element { Type = "image", Src = redPic, W = 100, H = 140 };
        var cardP = new Project();
        FaceFit.Apply(portrait, cardP, new RectangleF(0.55f, 0.2f, 0.2f, 0.15f), 800, 600);
        {
            double bw = portrait.W / Card.W * cardP.Width, bh = portrait.H / Card.H * cardP.Height;
            double s = Math.Max(bw / 800, bh / 600) * portrait.CropZoom, dw = 800 * s, dh = 600 * s;
            double left = (bw - dw) / 2 * (1 + portrait.CropX), top = (bh - dh) / 2 * (1 + portrait.CropY);
            double fx = left + 0.65 * 800 * s, fy = top + 0.275 * 600 * s, fh = 0.15 * 600 * s;
            Check(Math.Abs(fx / bw - 0.5) < 0.02 && Math.Abs(fy / bh - 0.42) < 0.02 && Math.Abs(fh / bh - 0.45) < 0.02 && left <= 1e-6 && top <= 1e-6 && left + dw >= bw - 1e-6,
                $"Fit the face centres the face and fills the frame (zoom {portrait.CropZoom:0.00})");
        }
        // Windows Server (e.g. GitHub's build machines) may lack face detection: the app then disables Fit the face
        if (FaceFit.Available || Environment.GetEnvironmentVariable("CARDSTUDIO_CI") == null) Check(FaceFit.Available, "Windows face detection is available here");
        else Log.Add("SKIP Windows face detection is not available on this build machine");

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
        // two-sided printing follows the run's sides, whatever the saved preferences say
        Check(CardPrinter.DuplexFor(1, Duplex.Vertical, true) == Duplex.Simplex && CardPrinter.DuplexFor(1, Duplex.Default, false) == Duplex.Simplex,
            "front only turns two-sided printing off, so card 2 never prints on the back of card 1");
        Check(CardPrinter.DuplexFor(2, Duplex.Simplex, true) == Duplex.Vertical && CardPrinter.DuplexFor(2, Duplex.Horizontal, true) == Duplex.Horizontal
              && CardPrinter.DuplexFor(2, Duplex.Default, false) == Duplex.Default,
            "front and back turns two-sided printing on, keeping the driver's flip edge (a printer without it is left alone)");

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

            // the page for the printer: a CR80 page is 1011 × 639 dots at 300 dpi (213 hundredths of an inch) for a card
            // drawn 1011 × 638; it must be copied dot for dot, not resampled
            int Grey(Bitmap b) { int n = 0; for (int y = 0; y < b.Height; y += 2) for (int x = 0; x < b.Width; x += 2) { var px = b.GetPixel(x, y); if (px.R is > 20 and < 235 && Math.Abs(px.R - px.B) < 20) n++; } return n; }
            using (var page = CardPrinter.FitExactly(cb, 1011, 639))
            {
                bool same = true;
                for (int y = 0; y < cb.Height && same; y += 3) for (int x = 0; x < cb.Width; x += 3) if (cb.GetPixel(x, y).ToArgb() != page.GetPixel(x, y).ToArgb()) { same = false; break; }
                Check(page.Width == 1011 && page.Height == 639 && same && Grey(page) == 0, $"a card one dot smaller than the printer's page is copied dot for dot, not blurred ({Grey(page)} grey dots)");
            }
            using (var page = CardPrinter.FitExactly(cb, 1009, 636)) Check(Grey(page) == 0 && page.GetPixel(0, 0).ToArgb() == cb.GetPixel(1, 1).ToArgb(), "a card a few dots larger than the page is trimmed evenly, not blurred");
            using (var page = CardPrinter.FitExactly(cb, 2022, 1276)) Check(page.Width == 2022 && Grey(page) > 0, "a page of a really different size is still resized to fit");
        }
        using (var red = new Bitmap(100, 60, System.Drawing.Imaging.PixelFormat.Format24bppRgb))
        {
            using (var g = Graphics.FromImage(red)) g.Clear(Color.FromArgb(200, 30, 40));
            using var page = CardPrinter.FitExactly(red, 102, 62);
            Check(new[] { (0, 0), (101, 0), (0, 61), (101, 61), (50, 61) }.All(p => page.GetPixel(p.Item1, p.Item2).ToArgb() == Color.FromArgb(200, 30, 40).ToArgb()),
                "the spare dots at the page edge take the card's edge colour (no white line)");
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
            // stop after this card: asked while card 2 prints, the run ends after card 2's back, and what was sent prints
            var stopPdf = Path.Combine(dir, "print-stopped.pdf");
            if (File.Exists(stopPdf)) File.Delete(stopPdf);
            var stopTarget = new CardPrinter.Target { Printer = "Microsoft Print to PDF", ToFile = stopPdf, CardWidthMm = jumper.Width, CardHeightMm = jumper.Height };
            var control = new CardPrinter.RunControl();
            control.PageSent += page => { if (page == 2) control.StopRequested = true; };   // page 2: card 2's front
            var stopOptions = new PrintForm.Options("JTH001", 3, new[] { 0, 1 }, CardRenderer.ColorMode.Vivid);
            var stopped = PrintForm.PrintRun(null, jumper, stopOptions, stopTarget, out var stoppedNumbers, control);
            for (int i = 0; i < 50 && (!File.Exists(stopPdf) || new FileInfo(stopPdf).Length == 0); i++) Thread.Sleep(100);
            int pdfPages = File.Exists(stopPdf) ? System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(stopPdf, System.Text.Encoding.Latin1), @"/Type\s*/Page[^s]").Count : -1;
            Check(stopped == CardPrinter.Result.Stopped && control.CardsSent == 2 && control.PagesSent == 4 && pdfPages == 4,
                $"stop after this card ends a run between cards: 2 of 3 cards sent, front and back ({pdfPages} pages printed)");
            // saved preferences that no longer fit the driver stop the job instead of printing with its defaults
            var stale = new byte[300];
            Check(CardPrinter.PreferencesFit("Microsoft Print to PDF", null) && !CardPrinter.PreferencesFit("Microsoft Print to PDF", stale),
                "saved printer preferences are checked against the installed driver");
            string staleError = null;
            try { CardPrinter.Print(null, 1, (i, dpi) => CardRenderer.RenderSide(jumper, 0, dpi, "JTH001", CardRenderer.ColorMode.Vivid), "Card Studio self-test", true,
                new CardPrinter.Target { Printer = "Microsoft Print to PDF", ToFile = Path.Combine(dir, "print-stale.pdf"), Preferences = stale, CardWidthMm = jumper.Width, CardHeightMm = jumper.Height }); }
            catch (UserError ex) { staleError = ex.Message; }
            Check(staleError != null && staleError.Contains("no longer fit"), $"printing with preferences that no longer fit stops with a message ({staleError ?? "it printed"})");
            var t2 = PrintForm.TargetFor(new Settings(), jumper);
            Check(t2.CardWidthMm == 85.6 && t2.Printer == "", "without a chosen printer the Windows print dialog is used");
        }
        else Log.Add("SKIP printing: Microsoft Print to PDF is not installed");

        // ── The user manual: built in, every F1 topic and every link inside it lead somewhere ──
        var manualHtml = Manual.Html();
        var version = typeof(Manual).Assembly.GetName().Version.ToString(3);
        Check(manualHtml.Contains("Version " + version) && !manualHtml.Contains("{{VERSION}}"), "the manual shows this version: " + version);
        var topics = Manual.Topics();
        Check(topics.Count >= 15, $"the manual has its topics ({topics.Count})");
        var missingTopics = Manual.HelpTopics.Where(t => !topics.Contains(t)).ToList();
        Check(missingTopics.Count == 0, "every F1 topic is in the manual: " + string.Join(", ", missingTopics));
        var brokenLinks = System.Text.RegularExpressions.Regex.Matches(manualHtml, "href=\"#([a-z]+)\"").Select(m => m.Groups[1].Value).Where(t => !topics.Contains(t)).Distinct().ToList();
        Check(brokenLinks.Count == 0, "every link inside the manual leads to a topic: " + string.Join(", ", brokenLinks));
        Check(!System.Text.RegularExpressions.Regex.IsMatch(manualHtml, "Team ?Work", System.Text.RegularExpressions.RegexOptions.IgnoreCase), "the manual is Card Studio's own (no other program named)");
        var go = Manual.Write("print");
        Check(File.Exists(go) && File.ReadAllText(go).Contains("#print") && File.Exists(Path.Combine(Path.GetDirectoryName(go), "Card Studio manual.html")), "F1 writes the manual and a page that opens it at the topic");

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

    /// <summary>What didn't fit in a window --shots took (it also goes into cut-off.txt, and the run then ends with code 1).</summary>
    static readonly List<string> cutOff = new();

    /// <summary>Pictures of every window; with a theme's name only that theme, so the themes can run side by side (each in a folder of its own).</summary>
    static int Shots(string outDir, string only = null)
    {
        cutOff.Clear();
        Directory.CreateDirectory(outDir);
        Storage.OverrideDir = Path.Combine(outDir, "data");
        if (Directory.Exists(Storage.OverrideDir)) Directory.Delete(Storage.OverrideDir, true);
        var settings = new Settings { NextCardNumber = "JTH001" };
        foreach (var mode in new[] { Theme.Mode.Light, Theme.Mode.Dark, Theme.Mode.Sunrise, Theme.Mode.Sunset }.Where(m => only == null || m.ToString().Equals(only, StringComparison.OrdinalIgnoreCase)))
        {
            Theme.Init(mode); bool dark = mode != Theme.Mode.Light; string tag = mode == Theme.Mode.Light ? "" : "-" + mode.ToString().ToLowerInvariant();
            Storage.SaveCurrent(Templates.JumperTagForTests());
            using var main = new MainForm(settings) { StartPosition = FormStartPosition.Manual, Location = new Point(-3000, 0), WindowState = FormWindowState.Normal, Size = Dpi.S(new Size(1366, 728)) };
            main.LoadStartDesign();
            main.Show();
            Application.DoEvents();
            Snap(main, Path.Combine(outDir, $"main{tag}.png"));
            var canvas = FindAll<CardCanvas>(main).First();
            canvas.Selected = canvas.Project.Elements[0][0];
            Application.DoEvents();
            Snap(main, Path.Combine(outDir, $"main-selected{tag}.png"));
            if (mode is Theme.Mode.Light or Theme.Mode.Sunset)
            {
                // several items selected; a picture's properties
                canvas.SetSelection(canvas.Project.Elements[0].Take(3)); Application.DoEvents();
                Snap(main, Path.Combine(outDir, $"main-many{tag}.png"));
                var pic = new Element { Type = "image", Src = canvas.Project.BackgroundImage(1), X = 330, Y = 60, W = 120, H = 120, Frame = "circle", Stroke = "#1f3b63", StrokeWidth = 2, Name = "Photo" };
                canvas.Project.Elements[0].Add(pic); canvas.DesignChanged();
                canvas.Selected = pic; Application.DoEvents();
                Snap(main, Path.Combine(outDir, $"main-picture{tag}.png"));
                canvas.Project.Elements[0].Remove(pic); canvas.Selected = null; canvas.DesignChanged();
            }
            // rulers and the grid, and a picture's photo tools
            canvas.ShowGrid = true;
            var photo = new Element { Type = "image", Src = canvas.Project.BackgroundImage(1), X = 330, Y = 60, W = 120, H = 120, Frame = "circle", Name = "Photo", Brightness = 15, Contrast = 10, Grayscale = true, Field = true };
            canvas.Project.Elements[0].Add(photo); canvas.DesignChanged();
            canvas.Selected = photo; Application.DoEvents();
            var fitFace = FindAll<FlatButton>(main).FirstOrDefault(bt => bt.Text.Contains("Fit the face"));
            if (fitFace != null) FindAll<GlassScroll>(main).First(gs => gs.Contains(fitFace)).ShowControl(fitFace);
            Application.DoEvents();
            Snap(main, Path.Combine(outDir, $"main-photo{tag}.png"));
            canvas.ShowGrid = false;
            // fill-in mode
            var named = canvas.Project.Elements[0].First(e => e.Type == "text" && !e.Locked);
            named.Field = true;
            CallWith(main, "SetFillIn", true); Application.DoEvents();
            Snap(main, Path.Combine(outDir, $"main-fillin{tag}.png"));
            canvas.Project.FillIn = false; canvas.FillIn = false; named.Field = false;
            canvas.Project.Elements[0].Remove(photo); canvas.Selected = null; canvas.DesignChanged();
            CallWith(main, "RefreshAll"); Application.DoEvents();
            // a Data Matrix barcode's properties, the printing window and the after-printing question
            var code = new Element { Type = "barcode", Symbology = "datamatrix", Text = "{{CardNo}}", X = 380, Y = 150, W = 100, H = 100, Name = "Barcode" };
            canvas.Project.Elements[0].Add(code); canvas.DesignChanged();
            canvas.Selected = code; Application.DoEvents();
            Snap(main, Path.Combine(outDir, $"main-barcode{tag}.png"));
            canvas.Project.Elements[0].Remove(code); canvas.Selected = null; canvas.DesignChanged(); Application.DoEvents();
            bool busy = true;
            var progress = new CardPrinter.RunControl { PagesPerCard = 2, Label = i => Numbering.At("JTG001", i) };
            progress.Sent(47);
            using (var pw = new PrintProgressForm(progress, 100, "Card Studio JTG001 → JTG050", "Card Printer", () => busy) { StartPosition = FormStartPosition.Manual, Location = new Point(-3000, 0) })
            {
                pw.Show(); Application.DoEvents(); Thread.Sleep(200); Application.DoEvents();
                Snap(pw, Path.Combine(outDir, $"printing{tag}.png"));
                busy = false; pw.Close();
            }
            using (var ask = new PrintResultForm(50, 24, true, i => Numbering.At("JTG001", i), "The card number moves on past the cards that printed correctly. The rest stay in the print dialog, ready to print again.") { StartPosition = FormStartPosition.Manual, Location = new Point(-3000, 0) })
            {
                ask.Show(); Application.DoEvents();
                var someButton = FindAll<FlatButton>(ask).First(bt => bt.Text.StartsWith("Some"));
                typeof(Control).GetMethod("OnClick", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(someButton, new object[] { EventArgs.Empty });
                Application.DoEvents();
                ask.UntickForTests(2); Application.DoEvents();
                Snap(ask, Path.Combine(outDir, $"printed-some{tag}.png"));
            }
            // the library
            if (Library.Pictures().Count == 0)
            {
                Library.AddPicture(canvas.Project.BackgroundImage(1), "Company logo.png");
                try { Library.AddFont(@"C:\Windows\Fonts\consola.ttf"); } catch { }
                settings.BrandColors.AddRange(new[] { "#1F3B63", "#E8A33D", "#2E8B57", "#C0392B" });
                ColorWell.Brand = settings.BrandColors.ToList();
            }
            using (var lib = new LibraryForm(settings) { StartPosition = FormStartPosition.Manual, Location = new Point(-3000, 0) })
            {
                lib.Show(); Application.DoEvents();
                Snap(lib, Path.Combine(outDir, $"library{tag}.png"));
            }
            // dragging an item to equal spacing: the pink gap marks
            if (mode is Theme.Mode.Light or Theme.Mode.Dark)
            {
                var row = new[] { 60.0, 190.0, 300.0 }.Select(x => new Element { Type = "shape", ShapeKind = "roundRect", Radius = 8, Fill = "#93c5fd", X = x, Y = 150, W = 80, H = 60 }).ToList();
                canvas.Project.Elements[0].AddRange(row); canvas.DesignChanged(); Application.DoEvents();
                var from = canvas.PointOf(row[2]);
                var to = new Point(from.X + (int)((370 - 300) * canvas.Width / 1.0 / 1000), from.Y);   // near 50 units after the middle box
                // drag in screen steps until the box sits a 50-unit gap after the middle one
                Mouse(canvas, 0x0200, from); Mouse(canvas, 0x0201, from, 1);
                for (int dxp = 1; dxp < 400 && Math.Abs(row[2].X - 320) > 0.01; dxp++) Mouse(canvas, 0x0200, new Point(from.X + dxp, from.Y + 2), 1);
                canvas.Refresh();
                Snap(main, Path.Combine(outDir, $"main-spacing{tag}.png"));
                Mouse(canvas, 0x0202, canvas.PointOf(row[2]));
                canvas.Project.Elements[0].RemoveAll(row.Contains); canvas.Selected = null; canvas.DesignChanged(); Application.DoEvents();
            }
            // design versions: a few kept, one with a name
            if (Versions.List().Count == 0)
            {
                Versions.Keep(Templates.All[2].Create(), "Before a new design");
                Versions.Keep(Templates.All[1].Create(), "When printing");
                Versions.Keep(canvas.Project, "Kept by you", "Approved by HR");
            }
            using (var vf = new VersionsForm(canvas.Project) { StartPosition = FormStartPosition.Manual, Location = new Point(-3000, 0) })
            {
                vf.Show(); Application.DoEvents();
                Snap(vf, Path.Combine(outDir, $"versions{tag}.png"));
            }
            // the Database page: a busy Jumper log and a dozen requests
            {
                var sdir = Path.Combine(outDir, "workbooks"); Directory.CreateDirectory(sdir);
                string slog = Path.Combine(sdir, "Jumper-log.xlsx"), sreq = Path.Combine(sdir, "Jumper-request.xlsx");
                JumperFixtures.WriteBusy(slog, sreq, 48);
                if (File.Exists(Pending.FilePath)) File.Delete(Pending.FilePath);
                var dset = new Settings();
                dset.ThisPc.LogBook = slog; dset.ThisPc.RequestBook = sreq;
                DatabaseForm.RunNowForTests = true; DatabaseForm.AskForWorkbooks = false;
                using (var df = new DatabaseForm((o, d, done) => { }, dset, new FileWriter()) { StartPosition = FormStartPosition.Manual, Location = new Point(-3000, 0) })
                {
                    df.Show(); Application.DoEvents();
                    df.ChooseForTests(new[] { 2, 3, 4 });
                    // a change waiting for Excel shows in amber
                    Pending.Add(new[] { Pending.Make(slog, df.Log.Sheet, "Serial Number", df.Log.SerialAt(6), "Status", df.Log.Raw(6, JumperLog.Status), "Lost") });
                    df.Reload(background: false);
                    Application.DoEvents();
                    Snap(df, Path.Combine(outDir, $"database{tag}.png"));
                    File.Delete(Pending.FilePath);
                    df.ShowPage(1);
                    df.ChooseRequestForTests("10");
                    df.ShowPage(1);
                    Application.DoEvents();
                    Snap(df, Path.Combine(outDir, $"database-requests{tag}.png"));
                    df.ShowPage(0);
                    if (!dark)
                    {
                        df.SetFilterForTests(deptValue: "Service", statusValue: "Issued");
                        Application.DoEvents();
                        Snap(df, Path.Combine(outDir, "database-filtered.png"));
                        using (var mt = new MakeTagsForm(df.Log, df.Requests, df.Requests.Find("10"), new List<string>()) { StartPosition = FormStartPosition.Manual, Location = new Point(-3000, 0) })
                        {
                            mt.Show(); Application.DoEvents();
                            Snap(mt, Path.Combine(outDir, "database-maketags.png"));
                        }
                        using (var wf = new WorkbooksForm(slog, sreq) { StartPosition = FormStartPosition.Manual, Location = new Point(-3000, 0) })
                        {
                            wf.Show(); Application.DoEvents();
                            Snap(wf, Path.Combine(outDir, "database-workbooks.png"));
                        }
                    }
                    if (mode is Theme.Mode.Light or Theme.Mode.Dark)
                        using (var cf = new CheckWorkbooksForm(JumperWork.Check(df.Log, df.Requests)) { StartPosition = FormStartPosition.Manual, Location = new Point(-3000, 0) })
                        {
                            cf.Show(); Application.DoEvents();
                            Snap(cf, Path.Combine(outDir, $"database-check{tag}.png"));
                        }
                    if (!dark)
                        using (var af = new AddRowsForm(df.Log) { StartPosition = FormStartPosition.Manual, Location = new Point(-3000, 0) })
                        {
                            af.Show(); Application.DoEvents();
                            Snap(af, Path.Combine(outDir, "database-add.png"));
                        }
                }
                DatabaseForm.RunNowForTests = false;
                using (var calendar = new DatePicker(new DateTime(2026, 12, 7)))
                {
                    calendar.CreateControl();
                    using var bmp = new Bitmap(calendar.Width, calendar.Height);
                    calendar.DrawToBitmap(bmp, new Rectangle(Point.Empty, calendar.Size));
                    bmp.Save(Path.Combine(outDir, $"datepicker{tag}.png"), ImageFormat.Png);
                }
            }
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
                    // printing rows from the card database: each card shows its row's serial
                    var plog = Path.Combine(outDir, "print-log.xlsx");
                    JumperFixtures.WriteLog(plog, Enumerable.Range(0, 3).Select(i => JumperFixtures.LogRow(i + 1, Serials.At("JTR54", i), "Aisyah Rahman", 12345600.0, "Service", "Pin Type", "tag created", null)).ToList());
                    print.SetData(JumperLog.Load(plog, null).ToDataSource(new[] { 0, 1, 2 }));
                    var dataWait = DateTime.Now.AddSeconds(8); int shownBefore = print.PreviewsShown;
                    while (DateTime.Now < dataWait && print.PreviewsShown == shownBefore) { Application.DoEvents(); Thread.Sleep(20); }
                    Application.DoEvents();
                    Snap(print, Path.Combine(outDir, "print-database.png"));
                    print.SetData(null);
                    // a run where cards 2 and 5 misprinted: just those two, ready to print again
                    var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
                    FindAll<NumericUpDown>(print).First(n => n.Maximum == Numbering.MaxQuantity).Value = 2;
                    typeof(PrintForm).GetField("pick", flags).SetValue(print, new[] { 1, 4 });
                    typeof(PrintForm).GetField("resumeNote", flags).SetValue(print, "8 of 10 cards printed. 2 to print again (JTG002, JTG005): load cards or change the ribbon, then print.");
                    shownBefore = print.PreviewsShown;
                    Call(print, "UpdateDialog");
                    dataWait = DateTime.Now.AddSeconds(8);
                    while (DateTime.Now < dataWait && print.PreviewsShown == shownBefore) { Application.DoEvents(); Thread.Sleep(20); }
                    Application.DoEvents();
                    Snap(print, Path.Combine(outDir, "print-again.png"));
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
                    tpl.WaitForPictures(); for (int i = 0; i < 20; i++) { Application.DoEvents(); Thread.Sleep(10); }
                    Snap(tpl, Path.Combine(outDir, "templates.png"));
                }
                // the print dialog with a spreadsheet, and the print history
                var mergeDir = Path.Combine(outDir, "merge"); Directory.CreateDirectory(mergeDir);
                File.WriteAllText(Path.Combine(mergeDir, "staff.csv"), "Name,Department,Photo\nAnna Berg,Sales,anna.png\nBo Lind,Lab,bo.png\nCai Wu,Office,cai.png\n");
                using (var withData = new PrintForm(canvas.Project, settings) { StartPosition = FormStartPosition.Manual, Location = new Point(-3000, 0) })
                {
                    withData.Show();
                    withData.SetData(DataSource.Open(Path.Combine(mergeDir, "staff.csv")));
                    var waitData = DateTime.Now.AddSeconds(8);
                    while (DateTime.Now < waitData && withData.PreviewsShown < 2) { Application.DoEvents(); Thread.Sleep(20); }
                    Application.DoEvents();
                    Snap(withData, Path.Combine(outDir, "print-data.png"));
                }
                PrintHistory.Add(new PrintHistory.Entry { Time = DateTime.Now.AddDays(-1), Design = "Jumper Tag", Start = "JTH001", First = "JTH001", Last = "JTH010", Quantity = 10, Sides = "front and back", Printer = "Card Printer", Result = "printed correctly" });
                PrintHistory.Add(new PrintHistory.Entry { Time = DateTime.Now, Design = "Staff badge", Quantity = 3, Sides = "front only", Printer = "Card Printer", DataFile = "staff.csv", FirstRow = 1, Result = "printed" });
                using (var hist = new HistoryForm { StartPosition = FormStartPosition.Manual, Location = new Point(-3000, 0) })
                {
                    hist.Show(); Application.DoEvents();
                    Snap(hist, Path.Combine(outDir, "history.png"));
                }
                var empty = new Project();
                Storage.SaveCurrent(empty);
                using var blank = new MainForm(settings) { StartPosition = FormStartPosition.Manual, Location = new Point(-3000, 0), WindowState = FormWindowState.Normal, Size = Dpi.S(new Size(1366, 728)) };
                blank.LoadStartDesign();
                blank.Show(); Application.DoEvents();
                Snap(blank, Path.Combine(outDir, "main-empty.png"));
                foreach (int zoomed in new[] { 25, 50, 75, 200 })   // the hint fits a card of any size on screen
                {
                    CallWith(blank, "SetZoom", zoomed); Application.DoEvents();
                    Snap(blank, Path.Combine(outDir, $"main-empty-{zoomed}.png"));
                }
                CallWith(blank, "SetZoom", 100);
                var upright = FindAll<CardCanvas>(blank).First();
                (upright.Project.Width, upright.Project.Height) = (upright.Project.Height, upright.Project.Width);
                upright.DesignChanged(); CallWith(blank, "RefreshAll"); Application.DoEvents();
                Snap(blank, Path.Combine(outDir, "main-empty-upright.png"));
                blank.Close();
            }
            // framing a picture, with its hint
            var framed = new Element { Type = "image", Src = canvas.Project.BackgroundImage(1), X = 330, Y = 60, W = 120, H = 120, Name = "Photo" };
            canvas.Project.Elements[canvas.Side].Add(framed); canvas.DesignChanged(); canvas.BeginCrop(framed); Application.DoEvents();
            Snap(main, Path.Combine(outDir, $"main-framing{tag}.png"));
            (framed.X, framed.Y) = (400, 208); canvas.DesignChanged(); CallWith(main, "SetZoom", 145); Application.DoEvents();   // in the corner: the hint stays in view
            Snap(main, Path.Combine(outDir, $"main-framing-corner{tag}.png"));
            CallWith(main, "SetZoom", 100);
            canvas.EndCrop(); canvas.Project.Elements[canvas.Side].Remove(framed); canvas.Selected = null; canvas.DesignChanged();
            using (var about = new AboutForm { StartPosition = FormStartPosition.Manual, Location = new Point(-3000, 0) })
            {
                about.Show(); Application.DoEvents();
                Snap(about, Path.Combine(outDir, $"about{tag}.png"));
            }
            main.Close();
        }
        File.WriteAllLines(Path.Combine(outDir, "cut-off.txt"), cutOff);
        return cutOff.Count > 0 ? 1 : 0;
    }

    // ── Interaction: drives the real window with mouse and key messages ──

    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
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
    static object CallWith(object o, string method, params object[] args) =>
        o.GetType().GetMethod(method, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public).Invoke(o, args);
    static void Call(object o, string method) => o.GetType().GetMethod(method, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(o, null);

    static int Interact(string dir)
    {
        Msg.Silent = true;   // a message box must never stop the test
        Directory.CreateDirectory(dir);
        Storage.OverrideDir = Path.Combine(dir, "data");
        if (Directory.Exists(Storage.OverrideDir)) Directory.Delete(Storage.OverrideDir, true);
        Storage.SaveCurrent(Templates.JumperTagForTests());
        var settings = new Settings();
        using var main = new MainForm(settings) { StartPosition = FormStartPosition.Manual, Location = new Point(-3000, 0), WindowState = FormWindowState.Normal, Size = Dpi.S(new Size(1366, 728)) };
        main.LoadStartDesign();
        main.Show();
        Application.DoEvents();
        var canvas = FindAll<CardCanvas>(main).First();
        var title = canvas.Project.Elements[0][0];
        double x0 = title.X, y0 = title.Y, w0 = title.W;

        // wait until the window has settled after opening (laid out, and back to fast drawing), so the click lands on
        // the item and the off-screen drawing it switches on is the click's own
        bool Until(Func<bool> done, int ms) { var end = DateTime.Now.AddMilliseconds(ms); while (!done() && DateTime.Now < end) { Application.DoEvents(); Thread.Sleep(10); } return done(); }
        bool settledFirst = Until(() => !main.IsComposited, 3000);
        Pump(100);
        var c = canvas.PointOf(title);
        // a real click goes through the message queue, where the window notices it; record the drawing mode the
        // moment the card gets it
        bool compositedOnClick = false;
        MouseEventHandler onDown = (s, e) => compositedOnClick = main.IsComposited;
        canvas.MouseDown += onDown;
        PostMessage(canvas.Handle, 0x0201, (IntPtr)1, XY(c)); PostMessage(canvas.Handle, 0x0202, IntPtr.Zero, XY(c));
        Until(() => canvas.Selected == title, 3000);
        canvas.MouseDown -= onDown;
        Check(canvas.Selected == title, "clicking an item selects it");
        // no flicker: the click switches the window to off-screen drawing while the panels change, and back later
        var layerList = FindAll<LayerList>(main).First();
        object firstRow = layerList.Items.Count > 0 ? layerList.Items[0] : null;
        Check(settledFirst && compositedOnClick, "a click draws the window off screen while the panels change");
        Check(Until(() => !main.IsComposited, 3000), "off-screen drawing turns off again after the click (dragging stays fast)");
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

        Drag(canvas, c, new Point(c.X + Dpi.S(60), c.Y + Dpi.S(40)));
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

        // ── Multi-select, snapping, copy/paste, zoom, typing on the card, picture framing ──
        var items = canvas.Project.Elements[0];
        var a1 = items.First(e => e.Type == "text" && !e.Locked);
        var a2 = items.Last(e => e.Type == "text" && !e.Locked && e != a1);
        // a box drawn from empty card space selects what it touches
        canvas.Selected = null; Application.DoEvents();
        var pa = canvas.PointOf(a1);
        var corner = new Point(Math.Max(2, pa.X - 200), Math.Max(2, pa.Y - 60));
        Drag(canvas, corner, new Point(pa.X + 2, pa.Y + 2));
        Check(canvas.Selection.Contains(a1), "a box drawn on the card selects the items it touches");
        canvas.SetSelection(new[] { a1, a2 }); Application.DoEvents();
        Check(FindAll<Caption>(main).Any(c => c.Text == "2 items"), "two selected items get the panel for several");
        double a1x = a1.X, a2x = a2.X, a1y = a1.Y;
        Drag(canvas, canvas.PointOf(a1), new Point(canvas.PointOf(a1).X + 20, canvas.PointOf(a1).Y + 7));
        Check(Math.Abs((a1.X - a1x) - (a2.X - a2x)) < 0.01 && a1.X != a1x, "dragging moves all the selected items together");
        Call(main, "Undo");
        canvas.SetSelection(canvas.Project.Elements[0].Where(e => e.Id == a1.Id || e.Id == a2.Id)); Application.DoEvents();
        a1 = canvas.Project.Elements[0].First(e => e.Id == a1.Id); a2 = canvas.Project.Elements[0].First(e => e.Id == a2.Id);
        // align to each other
        ClickControl(FindAll<FlatButton>(main).First(bt => bt.Text == "Left" && bt.Parent is FlowLayoutPanel));
        Application.DoEvents();
        a1 = canvas.Project.Elements[0].First(e => e.Id == a1.Id); a2 = canvas.Project.Elements[0].First(e => e.Id == a2.Id);
        Check(Math.Abs(a1.X - a2.X) < 0.01, "Align left lines up the selected items");
        // snapping: an item dragged near the card's centre lands on it exactly
        canvas.Selected = a1; Application.DoEvents();
        var c1 = canvas.PointOf(a1);
        double target = Card.W / 2 - a1.W / 2 + 1.2;   // a little off the centre
        var cardCentreX = canvas.PointOf(a1).X + (int)Math.Round((target - a1.X) * (double)FindUnit(canvas));
        Drag(canvas, c1, new Point(cardCentreX, c1.Y));
        Check(Math.Abs(a1.X + a1.W / 2 - Card.W / 2) < 0.01, "an item dragged near the card's centre snaps onto it");
        Call(main, "Undo");
        a1 = canvas.Project.Elements[0].First(e => e.Id == a1.Id);
        // copy and paste
        canvas.Selected = a1; Application.DoEvents();
        int countBefore = canvas.Project.Elements[0].Count;
        CallWith(main, "CopySelected", false);
        Call(main, "Paste");
        Check(canvas.Project.Elements[0].Count == countBefore + 1 && canvas.Selected != a1 && canvas.Selected.Text == a1.Text && canvas.Selected.Id != a1.Id, "copy and paste makes a copy beside the original");
        SwitchSideForTest(main, 1);
        int backBefore = canvas.Project.Elements[1].Count;
        Call(main, "Paste");
        Check(canvas.Project.Elements[1].Count == backBefore + 1, "items paste onto the other side");
        SwitchSideForTest(main, 0);
        // zoom around the pointer
        CallWith(canvas, "ZoomAt", 2f, new Point(canvas.Width / 2, canvas.Height / 2));
        Check(Math.Abs(canvas.Zoom - 2f) < 0.01 && FindAll<Caption>(main).Any(c => c.Text == "200%"), "Ctrl + wheel zooms (and the zoom control follows)");
        CallWith(canvas, "ZoomAt", 1f, new Point(canvas.Width / 2, canvas.Height / 2));
        // typing on the card
        a1 = canvas.Project.Elements[0].First(e => e.Id == a1.Id);
        canvas.BeginInlineEdit(a1); Application.DoEvents();
        var typing = FindAll<TextBox>(canvas).FirstOrDefault();
        if (typing != null) { typing.Text = "Typed on the card"; Application.DoEvents(); }
        Check(typing != null && a1.Text == "Typed on the card" && canvas.IsTyping, "double-click text to type on the card");
        canvas.EndInlineEdit();
        // framing a picture
        var framed = new Element { Type = "image", Src = Templates.JumperTagForTests().BackgroundImage(0), X = 300, Y = 100, W = 120, H = 120, Fit = "cover" };
        canvas.Project.Elements[0].Add(framed); canvas.DesignChanged(); Application.DoEvents();
        canvas.BeginCrop(framed); Application.DoEvents();
        var fc = canvas.PointOf(framed);
        Drag(canvas, fc, new Point(fc.X + 25, fc.Y));
        Check(canvas.Cropping == framed && framed.CropX < 0, "dragging inside a framed picture moves the picture, not the frame");
        canvas.EndCrop();

        // ── Grid snapping, rulers, fill-in mode ──
        canvas.ShowGrid = true;
        var gridItem = canvas.Project.Elements[0].First(e => e.Type == "text" && !e.Locked);
        var gp = canvas.PointOf(gridItem);
        Drag(canvas, gp, gp);   // a click: the item on top at that point is the one a drag moves
        gridItem = canvas.Selected ?? gridItem;
        double mmPerUnit = canvas.Project.Width / Card.W, pxPerMm = FindUnit(canvas) / mmPerUnit;
        // aim 0.4 mm past a grid line that no other item's edge or centre is near (those are snap lines too)
        double left0 = gridItem.X * mmPerUnit, wMm0 = gridItem.W * mmPerUnit;
        var others = canvas.Project.Elements[0].Where(e => e != gridItem).SelectMany(e => new[] { e.X, e.X + e.W / 2, e.X + e.W }).Select(u => u * mmPerUnit)
            .Concat(new[] { 0, 3, canvas.Project.Width / 2, canvas.Project.Width - 3, canvas.Project.Width }).ToList();
        double wanted = Enumerable.Range(1, 20).Select(k => k * 5.0).Where(g => g + wMm0 < canvas.Project.Width - 1)
            .OrderBy(g => Math.Abs(g - left0))
            .First(g => new[] { 0, wMm0 / 2, wMm0 }.All(off => others.All(o => Math.Abs(o - (g + 0.4 + off)) > 1.2)));
        Drag(canvas, gp, new Point(gp.X + (int)Math.Round((wanted + 0.4 - left0) * pxPerMm), gp.Y));   // 0.4 mm past a grid line
        double leftMm = gridItem.X * mmPerUnit;
        double wMm = gridItem.W * mmPerUnit;
        double step = pxPerMm >= 8 ? 1 : 5;   // the grid is 1 mm when zoomed in enough
        bool OnGrid(double mm) => Math.Abs(mm / step - Math.Round(mm / step)) * step < 0.05;   // the left edge, centre or right edge, whichever was nearest
        Check(Math.Abs(leftMm - left0) > 0.2 &&(OnGrid(leftMm) || OnGrid(leftMm + wMm / 2) || OnGrid(leftMm + wMm)), $"with the grid on, a dragged item snaps to it (left {leftMm:0.00} mm, width {wMm:0.00} mm)");
        canvas.ShowGrid = false;
        Call(main, "Undo");

        var fieldItem = canvas.Project.Elements[0].First(e => e.Type == "text" && !e.Locked);
        var fixedItem = canvas.Project.Elements[0].Last(e => e.Type == "text" && !e.Locked && e != fieldItem);
        canvas.Selected = fieldItem; Application.DoEvents();
        var fieldButtons = FindAll<FlatButton>(main).Where(bt => bt.Text.EndsWith("Fill-in field")).ToList();
        FindAll<GlassScroll>(main).First(gs => gs.Contains(fieldButtons[0])).ShowControl(fieldButtons[0]); Application.DoEvents();
        ClickControl(fieldButtons[0]);
        Application.DoEvents();
        fieldItem = canvas.Project.Elements[0].First(e => e.Id == fieldItem.Id);
        Check(fieldItem.Field, "an item is marked as a fill-in field");
        CallWith(main, "SetFillIn", true); Application.DoEvents();
        Check(canvas.FillIn && FindAll<Caption>(main).Any(c => c.Text == "Fill in the card"), "fill-in mode shows the fill-in form");
        Check(!FindAll<FlatButton>(main).First(bt => bt.Text == "Text").Enabled && !FindAll<LayerList>(main).First().CanSelect, "fill-in mode puts away the Add buttons and the layers");
        fixedItem = canvas.Project.Elements[0].First(e => e.Id == fixedItem.Id);
        double fx0 = fixedItem.X;
        var fp = canvas.PointOf(fixedItem);
        Drag(canvas, fp, new Point(fp.X + 40, fp.Y + 10));
        Check(fixedItem.X == fx0 && canvas.Selected == null, "in fill-in mode the rest of the design can't be moved or selected");
        var fieldBox = FindAll<TextBox>(main).FirstOrDefault(t => t.Text == fieldItem.Text.Replace("\n", "\r\n"));
        if (fieldBox == null) Log.Add("  field text " + fieldItem.Text + " | boxes: " + string.Join(" | ", FindAll<TextBox>(main).Select(t => t.Text)));
        else { fieldBox.Text = "Filled in"; Application.DoEvents(); }
        fieldItem = canvas.Project.Elements[0].First(e => e.Id == fieldItem.Id);
        Check(fieldItem.Text == "Filled in", "the fill-in form changes the field");
        int beforeDup = canvas.Project.Elements[0].Count;
        canvas.Selected = fieldItem; canvas.Focus();
        typeof(MainForm).GetMethod("ProcessCmdKey", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(main, new object[] { new Message(), Keys.Control | Keys.D });
        Check(canvas.Project.Elements[0].Count == beforeDup, "editing shortcuts do nothing in fill-in mode");
        canvas.Project.FillIn = false; canvas.FillIn = false;   // leave fill-in mode without the confirmation
        CallWith(main, "RefreshAll");

        // F1: the manual opens at the topic for what you are doing
        Manual.TestMode = true;
        bool F1(Form f) { Manual.OpenedForTests = null; typeof(GlassForm).GetMethod("ProcessCmdKey", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(f, new object[] { new Message(), Keys.F1 }); return Manual.OpenedForTests != null; }
        canvas.Selected = canvas.Project.Elements[0].First(e => e.Type == "text"); Application.DoEvents();
        bool onText = F1(main) && Manual.OpenedForTests == "text";
        canvas.Selected = null; Application.DoEvents();
        bool onDesign = F1(main) && Manual.OpenedForTests == "design";
        Check(onText && onDesign, "F1 opens the manual at the topic for the selected item (text) or the design");

        // "Did the cards print correctly?" can't be closed without an answer (Alt+F4 would count as none printed)
        using (var ask = new PrintResultForm(5, 5, false, i => "", "") { StartPosition = FormStartPosition.Manual, Location = new Point(-3000, 0) })
        {
            ask.Show(); Application.DoEvents();
            ask.Close(); Application.DoEvents();
            bool stays = !ask.IsDisposed && ask.Visible;
            var allButton = FindAll<FlatButton>(ask).First(bt => bt.Text.StartsWith("All"));
            typeof(Control).GetMethod("OnClick", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(allButton, new object[] { EventArgs.Empty });
            Application.DoEvents();
            Check(stays && (ask.IsDisposed || !ask.Visible) && ask.Good.SequenceEqual(Enumerable.Range(0, 5)), "the after-printing question stays open until it is answered");
        }
        // "Some printed…": any cards can be unticked, not only the last ones
        using (var ask = new PrintResultForm(5, 5, false, i => Numbering.At("JTG001", i), "") { StartPosition = FormStartPosition.Manual, Location = new Point(-3000, 0) })
        {
            ask.Show(); Application.DoEvents();
            ask.UntickForTests(1); ask.UntickForTests(3);
            ask.OkForTests(); Application.DoEvents();
            Check(ask.Good.SequenceEqual(new[] { 0, 2, 4 }), $"unticking cards 2 and 4 in the after-printing list leaves the others as printed ({string.Join(",", ask.Good)})");
        }

        // a run that only partly printed: the number moves on past the good cards, and the rest stay ready to print
        if (PrinterSettings.InstalledPrinters.Cast<string>().Contains("Microsoft Print to PDF"))
        {
            PrintForm.PrintToFileForTests = Path.Combine(dir, "resume.pdf");
            settings.ThisPc.Printer = "Microsoft Print to PDF";
            PrintResultForm.AnswerForTests = sent => 3;   // "Some printed…", the last good card is card 3
            settings.NextCardNumber = "JTG001";
            using (var pf = new PrintForm(canvas.Project, settings) { StartPosition = FormStartPosition.Manual, Location = new Point(-3000, 0) })
            {
                pf.Show(); Application.DoEvents();
                FindAll<TextBox>(pf).First(t => t.MaxLength == 40).Text = "JTG001";
                FindAll<NumericUpDown>(pf).First(n => n.Maximum == Numbering.MaxQuantity).Value = 5;
                Application.DoEvents();
                int historyBefore = PrintHistory.Load().Count;
                Call(pf, "PrintCards"); Application.DoEvents();
                var hist = PrintHistory.Load();
                Check(!pf.IsDisposed && pf.Visible && settings.NextCardNumber == "JTG004" && FindAll<NumericUpDown>(pf).First(n => n.Maximum == Numbering.MaxQuantity).Value == 2
                      && FindAll<Caption>(pf).Any(c => c.Text.StartsWith("3 of 5 cards printed")),
                    $"after 3 of 5 cards printed, the dialog holds the 2 left, from JTG004 (next {settings.NextCardNumber})");
                Check(F1(pf) && Manual.OpenedForTests == "resume", "F1 in the print dialog of a run being continued opens Stopping and continuing");
                Check(hist.Count == historyBefore + 1 && hist[0].Result.StartsWith("3 of 5 printed correctly, 2 to print"), "the print history says how much of the run printed: " + (hist.Count > 0 ? hist[0].Result : ""));

                // reprint an old card: the next number stays where the run got to
                PrintResultForm.AnswerForTests = sent => sent;
                FindAll<TextBox>(pf).First(t => t.MaxLength == 40).Text = "JTG002";
                FindAll<NumericUpDown>(pf).First(n => n.Maximum == Numbering.MaxQuantity).Value = 1;
                Application.DoEvents();
                Check(settings.NextCardNumber == "JTG004", $"typing a number in the print dialog doesn't change the next number by itself ({settings.NextCardNumber})");
                Call(pf, "PrintCards"); Application.DoEvents();
                Check(settings.NextCardNumber == "JTG004", $"reprinting JTG002 doesn't send the next number back (next {settings.NextCardNumber})");
                if (!pf.IsDisposed) pf.Close();
            }
            // a misprint in the middle of a run: just the bad cards stay, and the number moves on past the last good one
            PrintResultForm.AnswerForTests = null;
            PrintResultForm.FailedForTests = sent => new[] { 2, 6 };   // cards 3 and 7 of 10 came out wrong
            settings.NextCardNumber = "JTG020";
            using (var pf = new PrintForm(canvas.Project, settings) { StartPosition = FormStartPosition.Manual, Location = new Point(-3000, 0) })
            {
                pf.Show(); Application.DoEvents();
                FindAll<TextBox>(pf).First(t => t.MaxLength == 40).Text = "JTG020";
                FindAll<NumericUpDown>(pf).First(n => n.Maximum == Numbering.MaxQuantity).Value = 10;
                Application.DoEvents();
                Call(pf, "PrintCards"); Application.DoEvents();
                var picked = (int[])typeof(PrintForm).GetField("pick", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(pf);
                Check(!pf.IsDisposed && settings.NextCardNumber == "JTG030" && picked != null && picked.SequenceEqual(new[] { 2, 6 })
                      && FindAll<Caption>(pf).Any(c => c.Text.Contains("JTG022") && c.Text.Contains("JTG026")),
                    $"after cards 3 and 7 of 10 misprinted, the dialog holds just JTG022 and JTG026 (next {settings.NextCardNumber})");
                var leftOnClose = (string)typeof(PrintForm).GetField("leftOnClose", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(pf);
                Check(leftOnClose != null && leftOnClose.Contains("JTG022") && leftOnClose.Contains("JTG026"),
                    $"closing the print dialog with misprints the number has moved past asks first ({leftOnClose ?? "no question"})");
                PrintResultForm.FailedForTests = sent => Array.Empty<int>();
                Call(pf, "PrintCards"); Application.DoEvents();
                Check(pf.IsDisposed || !pf.Visible, "printing the two misprinted cards again finishes the run");
                var reprint = PrintHistory.Load()[0];
                Check(reprint.Start == "JTG022" && reprint.Places != null && reprint.Places.SequenceEqual(new[] { 0, 4 }) && reprint.Numbers == "JTG022, JTG026",
                    $"the history keeps the reprint as just those cards, so History… prints the same ones (start {reprint.Start}, places {string.Join(",", reprint.Places ?? Array.Empty<int>())}, {reprint.Numbers})");
                Check(settings.NextCardNumber == "JTG030" && PrintHistory.Load()[0].First == "JTG022" && PrintHistory.Load()[0].Last == "JTG026",
                    $"the reprint is JTG022 and JTG026 and the next number stays JTG030 ({PrintHistory.Load()[0].First} → {PrintHistory.Load()[0].Last}, next {settings.NextCardNumber})");
            }
            PrintResultForm.FailedForTests = null;
            // rows of the Jumper log: chosen rows print through the print dialog; the ones that printed correctly are marked issued
            {
                var ilog = Path.Combine(dir, "interact-log.xlsx");
                JumperFixtures.WriteLog(ilog, Enumerable.Range(0, 5).Select(i => JumperFixtures.LogRow(i + 1, Serials.At("JTA01", i), "Person " + (i + 1), 1000.0 + i, "Service", "Pin Type", "tag created", null)).ToList());
                var jl = JumperLog.Load(ilog, null);
                var rows = jl.ToDataSource(new[] { 0, 1, 2 });
                int firstGood = -1, goodCount = 0;
                string nextBefore = settings.NextCardNumber;
                PrintResultForm.AnswerForTests = sent => 2;   // the first 2 of 3 printed correctly
                using (var pf = new PrintForm(canvas.Project, settings) { StartPosition = FormStartPosition.Manual, Location = new Point(-3000, 0) })
                {
                    pf.SetData(rows);
                    pf.RowsPrinted += (d, done) => { if (d == rows) { firstGood = done.Count > 0 ? done[0] : -1; goodCount = done.Count; } };
                    pf.Show(); Application.DoEvents();
                    FindAll<TextBox>(pf).First(t => t.MaxLength == 40).Text = "JTG010";
                    Application.DoEvents();
                    Call(pf, "PrintCards"); Application.DoEvents();
                    if (!pf.IsDisposed) pf.Close();
                }
                var dbRun = PrintHistory.Load()[0];   // newest first
                Check(settings.NextCardNumber == nextBefore && dbRun.First == "JTA01" && dbRun.Last == "JTA03" && dbRun.Start == "",
                    $"a run of log rows prints the rows' serials and leaves the card counter alone (history {dbRun.First} → {dbRun.Last}, next {settings.NextCardNumber})");
                Check(firstGood == 0 && goodCount == 2, $"only the cards that printed correctly are reported to be marked issued ({goodCount} from row {firstGood + 1})");
                // a misprint in the middle of log rows: only the good rows are issued, the bad ones print again
                var rows5 = jl.ToDataSource(new[] { 0, 1, 2, 3, 4 });
                var issuedRuns = new List<List<int>>();
                PrintResultForm.AnswerForTests = null;
                PrintResultForm.FailedForTests = sent => sent == 5 ? new[] { 1, 3 } : Array.Empty<int>();
                using (var pf = new PrintForm(canvas.Project, settings) { StartPosition = FormStartPosition.Manual, Location = new Point(-3000, 0) })
                {
                    pf.SetData(rows5);
                    pf.RowsPrinted += (d, done) => issuedRuns.Add(done.ToList());
                    pf.Show(); Application.DoEvents();
                    Call(pf, "PrintCards"); Application.DoEvents();
                    bool stillOpen = !pf.IsDisposed && pf.Visible;
                    Call(pf, "PrintCards"); Application.DoEvents();
                    var again = PrintHistory.Load()[0];
                    Check(stillOpen && issuedRuns.Count == 2 && issuedRuns[0].SequenceEqual(new[] { 0, 2, 4 }) && issuedRuns[1].SequenceEqual(new[] { 1, 3 })
                          && again.First == jl.SerialAt(1) && again.Last == jl.SerialAt(3),
                        $"log rows 2 and 4 misprinted: rows 1, 3, 5 are issued, then 2 and 4 print again ({string.Join(" / ", issuedRuns.Select(r => string.Join(",", r)))}; {again.First} → {again.Last})");
                    if (!pf.IsDisposed) pf.Close();
                }
                PrintResultForm.FailedForTests = null;
                var dset = new Settings();
                dset.ThisPc.LogBook = ilog;
                DatabaseForm.RunNowForTests = true; DatabaseForm.AskForWorkbooks = false;
                using var dbf = new DatabaseForm((o, d, done) => { }, dset, new FileWriter()) { StartPosition = FormStartPosition.Manual, Location = new Point(-3000, 0) };
                dbf.Show(); Application.DoEvents();
                Check(F1(dbf) && Manual.OpenedForTests == "database", "F1 in the Database window opens its topic");
                dbf.Close();
                DatabaseForm.RunNowForTests = false;
            }
            PrintResultForm.AnswerForTests = null;
            PrintForm.PrintToFileForTests = null;
            settings.ThisPc.Printer = "";
            // a run is saved before it prints and cleared once answered for; after a crash the next start recovers it
            Check(settings.PrintingRun == null && Settings.Load().PrintingRun == null, "a finished run leaves no run marked as printing");
            settings.NextCardNumber = "JTG100";
            settings.PrintingRun = new PrintHistory.Entry { Time = DateTime.Now, Design = "Crash test", Start = "JTG100", First = "JTG100", Last = "JTG109", Quantity = 10, Sides = "front and back", Result = "unknown: Card Studio closed while printing" };
            settings.PrintingRunNext = "JTG110";
            settings.Save();
            var reloaded = Settings.Load();
            Check(reloaded.PrintingRun?.Last == "JTG109" && reloaded.PrintingRunNext == "JTG110", "the run being printed is saved in the settings before it prints");
            int shownBefore = Msg.Shown.Count;
            main.RecoverPrintingRun();
            var crashed = PrintHistory.Load()[0];
            Check(settings.NextCardNumber == "JTG110" && settings.PrintingRun == null && Settings.Load().PrintingRun == null && crashed.Design == "Crash test" && crashed.Result.StartsWith("unknown")
                  && Msg.Shown.Skip(shownBefore).Any(m => m.Contains("did not finish") && m.Contains("JTG110")),
                $"after closing while printing, the next start moves the number past the run, logs it as unknown and says so (next {settings.NextCardNumber})");
        }
        else Log.Add("SKIP resume: Microsoft Print to PDF is not installed");

        Check(FindAll<FlatButton>(main).Any(b => b.Text == "Database" && b.Visible), "the top bar has a Database button");
        Call(main, "SaveNow");
        var saved = ProjectFile.Parse(File.ReadAllText(Storage.CurrentFile), out _);
        Check(saved.Elements[0].Any(e => e.Text == "Lift Tag"), "the saved design has the changes");
        main.Close();
        foreach (var m in Msg.Shown) Log.Add("MESSAGE " + m.Replace('\n', ' '));
        SelfTestTyping.Run(dir, Check);
        Log.Add(failures == 0 ? "ALL PASSED" : $"{failures} FAILED");
        File.WriteAllLines(Path.Combine(dir, "interact.log"), Log);
        return failures == 0 ? 0 : 1;
    }

    // ── Bench: speed of dragging, printing, preview and autosave on a busy design ──

    /// <summary>A busy card: the Jumper Tag test design, two large photos, many text items, QR codes and a barcode.</summary>
    static Project BusyDesign(string dir)
    {
        var p = Templates.JumperTagForTests();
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
        Storage.SaveCurrent(Templates.JumperTagForTests());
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
        ScrollTiming(main, canvas);
        DatabaseScrollTiming();
        main.Close();
        File.WriteAllLines(Path.Combine(dir, "probe.log"), Log);
        return 0;
    }

    /// <summary>
    /// How long one wheel step of the properties panel (a picture's, the longest) takes to draw. Every see-through
    /// field and label repaints what is behind it, so the glass card behind is drawn once and kept (GlassCard).
    /// </summary>
    static void ScrollTiming(MainForm main, CardCanvas canvas)
    {
        var pic = new Element { Type = "image", Src = canvas.Project.BackgroundImage(0), X = 300, Y = 140, W = 160, H = 160 };
        canvas.Project.Elements[0].Add(pic);
        canvas.Selected = pic;
        Pump(800);
        var scroll = FindAll<GlassScroll>(main).First();
        if (!scroll.Scrollable) { Log.Add("scroll: the panel does not scroll"); return; }
        var times = new List<double>();
        main.SmoothChange();
        for (int k = 0; k < 20; k++)
        {
            var t0 = System.Diagnostics.Stopwatch.StartNew();
            scroll.Wheel(k < 10 ? -120 : 120); main.Update();
            times.Add(t0.Elapsed.TotalMilliseconds);
            Application.DoEvents();
        }
        Log.Add($"scroll: one wheel step of a picture's properties ({FindAll<Control>(scroll).Count()} controls) takes {times.Average():0.0} ms on average, longest {times.Max():0.0} ms");
    }

    /// <summary>How long one wheel step of the Database table takes, with 1,500 rows, and how often the table's
    /// rows are drawn on screen half-done (with the grid drawing straight to the screen).</summary>
    static void DatabaseScrollTiming()
    {
        var tdir = Path.Combine(Path.GetTempPath(), "cardstudio-timing"); Directory.CreateDirectory(tdir);
        string tlog = Path.Combine(tdir, "Jumper-log.xlsx"), treq = Path.Combine(tdir, "Jumper-request.xlsx");
        JumperFixtures.WriteBusy(tlog, treq, 1500);
        var tset = new Settings();
        tset.ThisPc.LogBook = tlog; tset.ThisPc.RequestBook = treq;
        DatabaseForm.RunNowForTests = true; DatabaseForm.AskForWorkbooks = false;
        using var f = new DatabaseForm((o, d, done) => { }, tset, new FileWriter()) { StartPosition = FormStartPosition.CenterScreen };
        DatabaseForm.RunNowForTests = false;
        f.Show(); Pump(500);
        var grid = FindAll<SmoothGrid>(f).First();
        var times = new List<double>();
        for (int k = 0; k < 30; k++)
        {
            var t0 = System.Diagnostics.Stopwatch.StartNew();
            grid.FirstDisplayedScrollingRowIndex = Math.Max(0, grid.FirstDisplayedScrollingRowIndex + (k < 15 ? 3 : -3));
            grid.Update();
            times.Add(t0.Elapsed.TotalMilliseconds);
            Application.DoEvents();
        }
        Log.Add($"database scroll: one wheel step of {grid.DisplayedRowCount(false)} rows takes {times.Average():0.0} ms on average, longest {times.Max():0.0} ms; drawn off screen: {grid.Buffered}");
        f.Close();
    }

    /// <summary>Pure-yellow dots (blue left out) that GDI+ leaves along smoothed edges drawn on a 24-bit picture.</summary>
    static int Specks(Bitmap b)
    {
        var rect = new Rectangle(0, 0, b.Width, b.Height);
        var d = b.LockBits(rect, System.Drawing.Imaging.ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
        var bytes = new byte[d.Stride * b.Height];
        System.Runtime.InteropServices.Marshal.Copy(d.Scan0, bytes, 0, bytes.Length);
        b.UnlockBits(d);
        int n = 0;
        for (int y = 0; y < b.Height; y++)
            for (int x = 0; x < b.Width; x++) { int i = y * d.Stride + 3 * x; if (bytes[i] < 30 && bytes[i + 1] > 200 && bytes[i + 2] > 200) n++; }
        return n;
    }

    /// <summary>Reads the barcode on a picture with ZXing, as a scanner would; null when none is found.</summary>
    static string Scan(Bitmap picture)
    {
        var rect = new Rectangle(0, 0, picture.Width, picture.Height);
        using var rgb = picture.Clone(rect, PixelFormat.Format24bppRgb);
        var data = rgb.LockBits(rect, System.Drawing.Imaging.ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
        var bytes = new byte[picture.Width * 3 * picture.Height];
        for (int y = 0; y < picture.Height; y++) System.Runtime.InteropServices.Marshal.Copy(data.Scan0 + y * data.Stride, bytes, y * picture.Width * 3, picture.Width * 3);
        rgb.UnlockBits(data);
        var reader = new ZXing.BarcodeReaderGeneric { AutoRotate = false, Options = { TryHarder = true, PossibleFormats = new List<ZXing.BarcodeFormat> {
            ZXing.BarcodeFormat.CODE_128, ZXing.BarcodeFormat.CODE_39, ZXing.BarcodeFormat.EAN_13, ZXing.BarcodeFormat.DATA_MATRIX, ZXing.BarcodeFormat.PDF_417, ZXing.BarcodeFormat.QR_CODE } } };
        return reader.Decode(new ZXing.RGBLuminanceSource(bytes, picture.Width, picture.Height, ZXing.RGBLuminanceSource.BitmapFormat.BGR24))?.Text;
    }
    static T GetField<T>(object o, string name) => (T)o.GetType().GetField(name, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(o);
    static void ClickControl(Control c) { var p = new Point(c.Width / 2, c.Height / 2); Mouse(c, 0x0201, p, 1); Mouse(c, 0x0202, p); }
    static float FindUnit(CardCanvas c) => (float)typeof(CardCanvas).GetProperty("UnitX", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(c);
    static void SwitchSideForTest(MainForm m, int side) { typeof(MainForm).GetMethod("SwitchSide", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(m, new object[] { side }); Application.DoEvents(); }

    internal static IEnumerable<T> FindAll<T>(Control root) where T : Control
    {
        foreach (Control c in root.Controls)
        {
            if (c is T t) yield return t;
            foreach (var d in FindAll<T>(c)) yield return d;
        }
    }

    static void Snap(Form f, string path)
    {
        cutOff.AddRange(SelfTestFit.CutOff(f).Select(t => Path.GetFileNameWithoutExtension(path) + ": " + t));
        using var b = new Bitmap(f.Width, f.Height);
        var name = Path.GetFileNameWithoutExtension(path);
        TextDraw.CutOff = t => { if (!cutOff.Contains(name + ": " + t)) cutOff.Add(name + ": " + t); };
        try { f.DrawToBitmap(b, new Rectangle(0, 0, f.Width, f.Height)); } finally { TextDraw.CutOff = null; }
        b.Save(path, ImageFormat.Png);
    }

}
