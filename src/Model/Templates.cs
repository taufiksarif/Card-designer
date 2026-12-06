using CardStudio.Render;

namespace CardStudio.Model;

/// <summary>Built-in templates, and template files (*.cardtemplate.json) in a folder.</summary>
public static class Templates
{
    public record Builtin(string Name, string Description, Func<Project> Create);

    public static readonly Builtin[] All =
    {
        new("Sample",
            "A blank CR80 card with a purple-to-orange side bar on the front and an empty back, ready for your own text, pictures and codes.",
            Sample),
    };

    static Element Text(string id, string name, string value, double x, double y, double w, double h, double size, bool? bold = false, double weight = 400, string color = "#000000") =>
        new() { Id = id, Type = "text", Name = name, Text = value, X = x, Y = y, W = w, H = h, Size = size, Bold = bold, Weight = weight, Color = color };

    static Project Sample()
    {
        var p = new Project { Name = "Sample", Width = 85.6, Height = 54 };
        p.SetBackgroundImage(0, Images.FromResource("templates.jumper-tag-front.png"));
        return p;
    }

    /// <summary>The earlier built-in Jumper Tag design. The self-test uses it to check that the web version's files open the same.</summary>
    internal static Project JumperTagForTests()
    {
        var p = new Project { Name = "Jumper Tag", Width = 85.6, Height = 54 };
        p.SetBackgroundImage(0, Images.FromResource("templates.jumper-tag-front.png"));
        p.SetBackgroundImage(1, Images.FromResource("templates.jumper-tag-back.png"));
        p.Elements[0].AddRange(new[]
        {
            Text("cardtitle", "Jumper Tag title", "Jumper Tag", 54.52, 39.66, 165, 34, 27.77, bold: null, weight: 500),
            Text("footer", "Contact text", "Jumper can only be placed/removed by this card holder.\nIf found please contact : 800-8497736", 54.52, 289.57, 285, 26, 10.29),
            Text("seriallabel", "Serial Number label", "Serial Number:", 350.78, 301.92, 72, 18, 10.29),
            new Element { Id = "serialno", Type = "number", Name = "Serial number", Text = "JTH001", X = 424, Y = 302, W = 80, H = 18, Size = 10.3, Bold = true, Weight = 700, Color = "#000000" },
        });
        p.Elements[1].AddRange(new[]
        {
            Text("title", "Jumpers title", "Jumpers", 37.55, 48.95, 150, 24, 19.57, bold: true),
            Text("warning", "Warning", "Always count jumpers before and after use.", 37.55, 72.75, 440, 17, 13.78, bold: true, color: "#F26522"),
            Text("rules", "Jumper rules", "Inspect jumpers for damage. Only use approved jumpers.\nJumpers may not be installed on the safety circuit when the elevator is in automatic operation. Always notify co-workers when jumpers are being used.", 37.55, 90.38, 448, 67, 13.78),
        });
        return p;
    }

    public const string Extension = ".cardtemplate.json";

    public static List<(string Name, string Path)> InFolder(string folder)
    {
        var list = new List<(string, string)>();
        if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return list;
        foreach (var f in Directory.EnumerateFiles(folder, "*" + Extension))
            list.Add((Path.GetFileName(f)[..^Extension.Length], f));
        return list.OrderBy(t => t.Item1, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    public static string SafeFileName(string name)
    {
        var bad = Path.GetInvalidFileNameChars();
        var s = new string(name.Trim().Select(c => bad.Contains(c) ? '-' : c).ToArray());
        return string.IsNullOrWhiteSpace(s) ? "template" : s;
    }
}
