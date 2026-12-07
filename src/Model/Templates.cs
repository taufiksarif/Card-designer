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
        new("Employee ID",
            "A portrait staff card: company band, photo, name, job title, employee number and barcode; a return address, QR code and signature line on the back.",
            EmployeeId),
        new("Visitor pass",
            "A bold orange visitor badge with the visitor, company, host and today's date, a pass number and QR code; the visitor rules on the back.",
            VisitorPass),
        new("Student card",
            "A green school card with photo, student name, student number, class and barcode; terms, a QR code and a signature line on the back.",
            StudentCard),
    };

    /// <summary>
    /// Lays a template out in millimetres (the card's own measure) and converts to card units and canvas pixels.
    /// Font sizes are in points as printed.
    /// </summary>
    sealed class Mm
    {
        readonly Project p;
        readonly double ux, uy, pxPerMm;
        public Mm(Project p) { this.p = p; ux = Card.W / p.Width; uy = Card.H / p.Height; pxPerMm = Card.CanvasSize(p).Width / p.Width; }

        Element Place(Element e, int side, double x, double y, double w, double h)
        {
            e.X = x * ux; e.Y = y * uy; e.W = w * ux; e.H = h * uy;
            p.Elements[side].Add(e);
            return e;
        }
        double Pt(double pt) => Math.Round(pt * 0.3528 * pxPerMm, 2);

        public Element Text(int side, string name, string text, double x, double y, double w, double h, double pt, string color = "#111827", bool bold = false, string align = "left", bool field = false) =>
            Place(new Element { Type = "text", Name = name, Text = text, Size = Pt(pt), Bold = bold, Weight = bold ? 700 : 400, Color = color, Align = align, Field = field, AutoFit = field }, side, x, y, w, h);

        public Element Number(int side, double x, double y, double w, double h, double pt, string color = "#111827", string align = "left") =>
            Place(new Element { Type = "number", Name = "Card number", Text = "{{CardNo}}", Size = Pt(pt), Bold = true, Weight = 700, Color = color, Align = align }, side, x, y, w, h);

        public Element Band(int side, string name, double x, double y, double w, double h, string from, string to = null, double angle = 0) =>
            Place(new Element { Type = "shape", ShapeKind = "rect", Name = name, Fill = from, Fill2 = to, GradientAngle = angle }, side, x, y, w, h);

        public Element Photo(int side, double x, double y, double w, double h, string frame = "rounded") =>
            Place(new Element { Type = "image", Name = "Photo", Src = PhotoPlaceholder, Frame = frame, Radius = frame == "rounded" ? Math.Round(2 * pxPerMm, 1) : 0, Field = true }, side, x, y, w, h);

        public Element Code(int side, string type, string name, string text, double x, double y, double w, double h) =>
            Place(new Element { Type = type, Name = name, Text = text }, side, x, y, w, h);
    }

    /// <summary>A grey head-and-shoulders picture where the photo goes (one string, so it is decoded once).</summary>
    static string PhotoPlaceholder => photoPlaceholder ??= DrawPhotoPlaceholder();
    static string photoPlaceholder;
    static string DrawPhotoPlaceholder()
    {
        using var bmp = new Bitmap(300, 380);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.Clear(Color.FromArgb(0xE5, 0xE7, 0xEB));
            using var b = new SolidBrush(Color.FromArgb(0xB4, 0xB9, 0xC2));
            g.FillEllipse(b, 95, 70, 110, 130);          // head
            g.FillEllipse(b, 30, 220, 240, 260);         // shoulders
        }
        using var ms = new MemoryStream();
        bmp.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
        return "data:image/png;base64," + Convert.ToBase64String(ms.ToArray());
    }

    static Project EmployeeId()
    {
        var p = new Project { Name = "Employee ID", Width = 54, Height = 85.6 };
        var m = new Mm(p);
        const string navy = "#1E3A8A", blue = "#2563EB", grey = "#6B7280";
        m.Band(0, "Top band", 0, 0, 54, 25, navy, "#3B82F6", 0);
        m.Text(0, "Company name", "YOUR COMPANY", 3, 4.5, 48, 6, 11, "#FFFFFF", bold: true, align: "center");
        m.Text(0, "Card title", "EMPLOYEE", 3, 11.5, 48, 4, 7, "#DBEAFE", align: "center");
        var photo = m.Photo(0, 14, 18, 26, 31);
        photo.Stroke = "#FFFFFF"; photo.StrokeWidth = 2;
        m.Text(0, "Full name", "Alex Morgan", 3, 52, 48, 7, 13, bold: true, align: "center", field: true);
        m.Text(0, "Job title", "Job title", 3, 59.5, 48, 5, 9, blue, align: "center", field: true);
        m.Text(0, "Department", "Department", 3, 64.5, 48, 4.5, 7.5, grey, align: "center", field: true);
        m.Number(0, 3, 69.5, 48, 4.5, 8, align: "center");
        m.Code(0, "barcode", "Barcode", "{{CardNo}}", 9, 74.5, 36, 7.5);
        m.Band(0, "Bottom line", 0, 84, 54, 1.6, blue);

        m.Band(1, "Top line", 0, 0, 54, 1.6, blue);
        m.Text(1, "Return title", "If found, please return to:", 5, 7, 44, 5, 8, bold: true);
        m.Text(1, "Return address", "Your Company Ltd.\n123 Example Street\nYour City\nTel. 000 000 000", 5, 12.5, 44, 17, 7.5);
        m.Code(1, "qr", "QR code", "https://example.com", 17, 33, 20, 20);
        m.Text(1, "Property note", "This card is the property of Your Company and must be shown on request.", 5, 57, 44, 10, 6.5, grey, align: "center");
        m.Band(1, "Signature line", 8, 75, 38, 0.3, "#9CA3AF");
        m.Text(1, "Signature label", "Signature", 8, 76, 38, 3.5, 6, grey, align: "center");
        m.Text(1, "Issued", "Issued {{Today}}", 5, 80.5, 44, 3.5, 6, grey, align: "center");
        return p;
    }

    static Project VisitorPass()
    {
        var p = new Project { Name = "Visitor pass", Width = 85.6, Height = 54 };
        var m = new Mm(p);
        const string orange = "#EA580C", grey = "#6B7280";
        m.Band(0, "Top band", 0, 0, 85.6, 14, "#F97316", orange, 0);
        m.Text(0, "Title", "VISITOR", 5, 2.5, 50, 9, 20, "#FFFFFF", bold: true);
        m.Text(0, "Date", "{{Today}}", 50, 4.5, 31, 5, 9, "#FFFFFF", bold: true, align: "right");
        m.Text(0, "Name label", "NAME", 5, 17.5, 40, 3.5, 6.5, grey, bold: true);
        m.Text(0, "Visitor name", "Visitor name", 5, 21, 52, 7, 14, bold: true, field: true);
        m.Text(0, "Company label", "COMPANY", 5, 29.5, 40, 3.5, 6.5, grey, bold: true);
        m.Text(0, "Visitor company", "Company name", 5, 33, 52, 5, 10, field: true);
        m.Text(0, "Host label", "VISITING", 5, 39.5, 40, 3.5, 6.5, grey, bold: true);
        m.Text(0, "Host", "Host name", 5, 43, 52, 5, 10, field: true);
        m.Code(0, "qr", "QR code", "{{CardNo}}", 63.5, 17.5, 17, 17);
        m.Text(0, "Pass label", "PASS NO.", 58, 37.5, 23, 3.5, 6.5, grey, bold: true, align: "right");
        m.Number(0, 52, 41, 29, 8, 15, orange, "right");

        m.Band(1, "Side band", 0, 0, 3, 54, "#F97316", orange, 90);
        m.Text(1, "Rules title", "VISITOR RULES", 8, 6, 72, 6, 11, orange, bold: true);
        m.Text(1, "Rules", "•  Wear this pass where it can be seen at all times.\n•  Stay with your host while you are on site.\n•  Follow the safety signs and what staff tell you.\n•  Return this pass at reception when you leave.", 8, 14, 74, 24, 8.5);
        m.Text(1, "Emergency", "In an emergency, go to the nearest assembly point.", 8, 42, 74, 5, 7.5, bold: true);
        return p;
    }

    static Project StudentCard()
    {
        var p = new Project { Name = "Student card", Width = 85.6, Height = 54 };
        var m = new Mm(p);
        const string green = "#065F46", grey = "#6B7280";
        m.Band(0, "Top band", 0, 0, 85.6, 13, green, "#10B981", 0);
        m.Text(0, "School name", "SCHOOL NAME", 5, 2, 55, 6, 12, "#FFFFFF", bold: true);
        m.Text(0, "Card title", "STUDENT CARD", 5, 7.8, 55, 4, 7, "#D1FAE5");
        m.Text(0, "Year", "{{Year}}", 55, 4.5, 26, 4.5, 8, "#FFFFFF", bold: true, align: "right");
        m.Photo(0, 5, 17, 22, 28);
        m.Text(0, "Name label", "NAME", 31, 16.5, 40, 3.5, 6.5, grey, bold: true);
        m.Text(0, "Student name", "Student name", 31, 20, 50, 6, 12, bold: true, field: true);
        m.Text(0, "Number label", "STUDENT NO.", 31, 27, 40, 3.5, 6.5, grey, bold: true);
        m.Number(0, 31, 30.5, 40, 5, 10, green);
        m.Text(0, "Class label", "PROGRAMME / CLASS", 31, 36.5, 40, 3.5, 6.5, grey, bold: true);
        m.Text(0, "Class", "Programme or class", 31, 40, 50, 5, 9, field: true);
        m.Code(0, "barcode", "Barcode", "{{CardNo}}", 31, 46, 36, 6);
        m.Text(0, "Valid until", "Valid until 31 July", 5, 47, 25, 4.5, 6.5, grey, field: true);

        m.Text(1, "Terms", "This card is personal and must be shown on request. If found, please return it to the school office.", 6, 6, 74, 11, 8);
        m.Text(1, "School address", "School Name  ·  123 Example Street  ·  Your City  ·  000 000 000", 6, 18.5, 74, 4.5, 7, grey);
        m.Code(1, "qr", "QR code", "https://example.com", 6, 28, 18, 18);
        m.Band(1, "Signature line", 30, 42, 50, 0.3, "#9CA3AF");
        m.Text(1, "Signature label", "Student's signature", 30, 43.5, 50, 3.5, 6.5, grey, align: "center");
        m.Band(1, "Bottom band", 0, 51.5, 85.6, 2.5, green, "#10B981", 0);
        return p;
    }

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
