using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace CardStudio.Model;

/// <summary>
/// One item on a card side. Positions and sizes are in card units: the card is always <see cref="Card.W"/> ×
/// <see cref="Card.H"/> units, whatever its shape, so one unit is a different length across and down unless the
/// card is CR80-shaped. Font sizes and corner radii are in "canvas pixels": the card drawn at most 520 × 328 px
/// (see <see cref="Card.CanvasSize"/>). The same numbers are used by the web version's project files.
/// </summary>
public sealed class Element
{
    public string Id = Card.NewId(), Type = "text", Name = "", Text = "";
    public double X, Y, W = 100, H = 40, Angle, Size = 18, Weight = 400, Radius, Opacity = 1;
    public bool? Bold;                       // null: follow Weight (older files)
    public bool Italic, Underline, Strike, Locked;
    public string Font = Card.DefaultFont, Color = "#172224", Fill = "#dff0e9", Align = "left", Fit = "cover";
    public string Src;                       // image: a data: URL (the original file, full resolution)
    public string ShapeKind;                 // shape: rect, roundRect, ellipse, triangle, diamond, pentagon, hexagon, star
    // Styling (new in the native app; the web version keeps these fields and ignores them):
    public string Stroke;                    // outline colour of a shape, text or picture frame; null: none
    public double StrokeWidth;               // outline width in canvas px
    public string Fill2;                     // shape: second colour of a gradient fill; null: plain fill
    public double GradientAngle = 90;        // shape: gradient direction in degrees (90: top to bottom)
    // Picture framing:
    public string Frame = "rect";            // image: rect, rounded (Radius) or circle
    public string Symbology = "code128";     // barcode: code128, code39, ean13, datamatrix or pdf417 (Render/Barcodes.cs)
    public double CropZoom = 1;              // image: zoom inside the frame (1: as fitted)
    public double CropX, CropY;              // image: where the picture sits in the frame, -1 (left/top) … 1 (right/bottom)
    public double Brightness, Contrast;      // image: -100 … 100 (0: as taken)
    public bool Grayscale;                   // image: black and white
    public bool AutoFit;                     // text: shrink the font until the text fits its box
    public bool Field;                       // fill-in mode: staff can change this item's content (and nothing else)
    /// <summary>Which ribbon panel prints the item: null (automatic: near-black prints with the black panel, pictures in
    /// colour), "black" (its dark parts in solid black resin, K) or "color" (the colour panels only, never K).</summary>
    public string Ribbon;
    public const string RibbonBlack = "black", RibbonColor = "color";
    /// <summary>Pictures always print with the colour panels: resin black is for text, codes and shapes.</summary>
    public bool CanUseBlackRibbon => Type != "image";

    public bool IsText => Type is "text" or "number";
    public bool IsBold => Bold ?? Weight >= 600;
    /// <summary>The weight used for drawing: Bold wins over Weight when it was set.</summary>
    public int DrawWeight => Bold == null ? (int)Weight : Bold.Value ? 700 : 400;
    public string DisplayName => !string.IsNullOrWhiteSpace(Name) ? Name : !string.IsNullOrWhiteSpace(Text) ? Text : Type;

    public Element Clone() => (Element)MemberwiseClone();   // strings are shared, so images are never copied
}

public sealed class Project
{
    public string Name = "Untitled card";
    public double Width = 85.6, Height = 54;
    /// <summary>Per side (0 front, 1 back): a colour such as #ffffff, or a picture's data: URL (files write it as url("…")).</summary>
    public string[] Background = { "#ffffff", "#ffffff" };
    public string[] BackgroundFit = { "cover", "cover" };
    public List<Element>[] Elements = { new(), new() };
    /// <summary>Fonts added by the user, kept inside the design so it prints the same on any computer.</summary>
    public List<EmbeddedFont> Fonts = new();
    /// <summary>Opens in fill-in mode: staff fill in the marked fields; the design itself is locked.</summary>
    public bool FillIn;

    public Project Clone()
    {
        var p = (Project)MemberwiseClone();
        p.Background = (string[])Background.Clone();
        p.BackgroundFit = (string[])BackgroundFit.Clone();
        p.Elements = new[] { Elements[0].Select(e => e.Clone()).ToList(), Elements[1].Select(e => e.Clone()).ToList() };
        p.Fonts = Fonts.ToList();   // font files are shared (they never change)
        return p;
    }

    /// <summary>The data: URL of a side's background image, or null when the side has a plain colour.</summary>
    // In memory a background picture is its data: URL itself (files write it as url("…")). Reading it must give the
    // same string object every time: picture caches are keyed by the string, and cutting it out of url("…") on each
    // read made a new copy, so the background was decoded again on every draw.
    public string BackgroundImage(int side) => Background[side] != null && Background[side].StartsWith("data:", StringComparison.Ordinal) ? Background[side] : null;
    public void SetBackgroundImage(int side, string dataUrl) => Background[side] = dataUrl;
    /// <summary>The background as the file format writes it: a colour, or url("data:…").</summary>
    public string BackgroundCss(int side) => BackgroundImage(side) is { } img ? $"url(\"{img}\")" : Background[side];
}

public static class Card
{
    public const double W = 520, H = 328, MinMm = 25, MaxMm = 300;
    public const string DefaultFont = "DM Sans, sans-serif";
    public static readonly string[] SideNames = { "front", "back" };
    public static readonly string[] FontChoices =
    {
        "DM Sans, sans-serif", "Manrope, sans-serif", "Arial, sans-serif", "Helvetica, Arial, sans-serif", "Georgia, serif",
        "'Times New Roman', serif", "Verdana, sans-serif", "Tahoma, sans-serif", "'Trebuchet MS', sans-serif", "'Courier New', monospace",
    };
    public static readonly string[] ElementTypes = { "text", "number", "image", "qr", "barcode", "shape" };
    public static readonly string[] ShapeKinds = { "rect", "roundRect", "ellipse", "triangle", "diamond", "pentagon", "hexagon", "star" };

    public record Preset(string Key, string Name, double W, double H);
    public static readonly Preset[] Presets =
    {
        new("cr80", "CR80 / ID-1", 85.6, 54), new("cr79", "CR79", 83.9, 51), new("cr100", "CR100", 98.5, 67),
        new("id2", "ISO ID-2", 105, 74), new("id3", "ISO ID-3", 125, 88),
    };

    static readonly Random Rng = new();
    public static string NewId()
    {
        const string chars = "abcdefghijklmnopqrstuvwxyz0123456789";
        var sb = new StringBuilder("e");
        lock (Rng) for (int i = 0; i < 7; i++) sb.Append(chars[Rng.Next(chars.Length)]);
        return sb.ToString();
    }

    public static double ClampMm(double v, double fallback = 85.6) =>
        double.IsFinite(v) ? Math.Max(MinMm, Math.Min(MaxMm, v)) : fallback;

    /// <summary>The card drawn on screen at 100 % zoom, in pixels: at most 520 × 328, keeping the card's shape.
    /// Font sizes and corner radii are measured in these pixels.</summary>
    public static SizeF CanvasSize(double wMm, double hMm)
    {
        double ratio = wMm / hMm, width = W, height = width / ratio;
        if (height > H) { height = H; width = height * ratio; }
        return new SizeF((float)width, (float)height);
    }
    public static SizeF CanvasSize(Project p) => CanvasSize(p.Width, p.Height);

    public static string ImageFromCss(string css)
    {
        if (string.IsNullOrEmpty(css) || !css.StartsWith("url(", StringComparison.Ordinal)) return null;
        var raw = css.Substring(4, css.Length - 5).Trim();
        if (raw.Length >= 2 && (raw[0] == '"' || raw[0] == '\'') && raw[^1] == raw[0]) raw = raw[1..^1];
        return raw;
    }

    public static string FirstFontName(string font) =>
        (font ?? DefaultFont).Split(',')[0].Trim().Trim('"', '\'');

    public static string ShapeName(string kind) => kind switch
    {
        "roundRect" => "Rounded rectangle", "ellipse" => "Ellipse", "triangle" => "Triangle", "diamond" => "Diamond",
        "pentagon" => "Pentagon", "hexagon" => "Hexagon", "star" => "Star", _ => "Rectangle",
    };
}

/// <summary>CSS colours: #rgb, #rrggbb and colour names.</summary>
public static class Colors
{
    public static bool TryParse(string v, out Color c)
    {
        c = Color.Empty;
        if (string.IsNullOrWhiteSpace(v)) return false;
        v = v.Trim();
        if (v[0] == '#')
        {
            var hex = v[1..];
            if (hex.Length == 3) hex = string.Concat(hex.Select(ch => $"{ch}{ch}"));
            if (hex.Length != 6 || !int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int n)) return false;
            c = Color.FromArgb(255, (n >> 16) & 255, (n >> 8) & 255, n & 255);
            return true;
        }
        if (!v.All(char.IsLetter) || v.Length > 20) return false;
        var named = Color.FromName(v);
        if (!named.IsKnownColor || named.IsSystemColor) return false;
        c = Color.FromArgb(255, named.R, named.G, named.B);
        return true;
    }
    public static bool IsColor(string v) => TryParse(v, out _);
    public static Color Parse(string v, Color fallback) => TryParse(v, out var c) ? c : fallback;
    public static string Hex(Color c) => $"#{c.R:x2}{c.G:x2}{c.B:x2}";
}

/// <summary>Reads and writes project files. The format is the web version's, so files move both ways.</summary>
public static class ProjectFile
{

    /// <summary>Reads a project. Items that can't be used are left out and counted in <paramref name="skipped"/>;
    /// a file that isn't a project at all throws.</summary>
    /// <param name="picture">Turns a stored picture reference back into a data: URL (autosave keeps pictures as files).</param>
    public static Project Parse(string json, out int skipped, Func<string, string> picture = null)
    {
        var root = JsonNode.Parse(json, documentOptions: new JsonDocumentOptions { AllowTrailingCommas = true }) as JsonObject;
        if (root == null) throw new InvalidDataException("This is not a Card Studio project.");
        if (root["format"]?.GetValueKind() == JsonValueKind.String && root["design"] is JsonObject design) root = design;   // a template file
        return FromJson(root, out skipped, picture);
    }

    public static Project FromJson(JsonObject o, out int skipped, Func<string, string> picture = null)
    {
        skipped = 0;
        if (o["elements"] is not JsonObject elements) throw new InvalidDataException("This is not a Card Studio project.");
        var p = new Project
        {
            Name = Str(o["name"]) is { Length: > 0 } n ? Truncate(n, 120) : "Untitled card",
            Width = Card.ClampMm(Num(o["width"], 85.6)),
            Height = Card.ClampMm(Num(o["height"], 54), 54),
        };
        p.FillIn = Bool(o["fillIn"]) == true;
        if (o["fonts"] is JsonArray fontList)
            foreach (var fn in fontList.OfType<JsonObject>())
                if (Str(fn["family"]) is { Length: > 0 and <= 100 } fam && Str(fn["data"]) is { Length: > 0 } data)
                {
                    p.Fonts.Add(new EmbeddedFont(fam, data));
                    try { CardStudio.Render.Fonts.Register(Convert.FromBase64String(data)); } catch { }   // a broken font is skipped
                }
        for (int side = 0; side < 2; side++)
        {
            var name = Card.SideNames[side];
            var bg = Str(o["background"]?[name]);
            // a stored picture comes back as the very string the items using it get, so it is kept once in memory
            string bgImage = Card.ImageFromCss(bg);
            if (picture != null && bgImage != null) bgImage = picture(bgImage);
            if (Colors.IsColor(bg)) p.Background[side] = bg;
            else if (bgImage != null && IsImageUrl(bgImage)) p.SetBackgroundImage(side, bgImage);
            p.BackgroundFit[side] = Str(o["backgroundFit"]?[name]) == "contain" ? "contain" : "cover";
            if (elements[name] is not JsonArray list) continue;
            foreach (var node in list)
            {
                var el = ReadElement(node as JsonObject, picture);
                if (el == null) skipped++;
                else p.Elements[side].Add(el);
            }
        }
        return p;
    }

    static Element ReadElement(JsonObject o, Func<string, string> picture)
    {
        if (o == null) return null;
        var type = Str(o["type"]);
        if (!Card.ElementTypes.Contains(type)) return null;
        double x = Num(o["x"], double.NaN), y = Num(o["y"], double.NaN), w = Num(o["w"], double.NaN), h = Num(o["h"], double.NaN);
        if (!new[] { x, y, w, h }.All(v => double.IsFinite(v) && Math.Abs(v) <= 10000)) return null;
        var src = Str(o["src"]);
        if (picture != null && src != null) src = picture(src);
        if (type == "image" && !IsImageUrl(src)) return null;
        var font = Str(o["font"]);
        var el = new Element
        {
            Id = Str(o["id"]) is { Length: > 0 } id ? Truncate(id, 80) : Card.NewId(),
            Type = type,
            Name = Truncate(Str(o["name"]) ?? "", 120),
            Text = Truncate(Str(o["text"]) ?? "", 10000),
            X = x, Y = y, W = Math.Max(1, w), H = Math.Max(1, h),
            Angle = Num(o["angle"], 0),
            Size = Math.Max(6, Math.Min(120, Num(o["size"], 18) is var s && s > 0 ? s : 18)),
            Weight = Math.Max(100, Math.Min(900, Num(o["weight"], 400) is var wt && wt > 0 ? wt : 400)),
            Radius = Math.Max(0, Math.Min(100, Num(o["radius"], 0))),
            Opacity = o["opacity"] == null ? 1 : Math.Max(0, Math.Min(1, Num(o["opacity"], 1))),
            Bold = Bool(o["bold"]),
            Italic = Bool(o["italic"]) == true, Underline = Bool(o["underline"]) == true, Strike = Bool(o["strike"]) == true,
            Locked = Bool(o["locked"]) == true,
            Stroke = Colors.IsColor(Str(o["stroke"])) ? Str(o["stroke"]) : null,
            StrokeWidth = Math.Clamp(Num(o["strokeWidth"], 0), 0, 40),
            Fill2 = Colors.IsColor(Str(o["fill2"])) ? Str(o["fill2"]) : null,
            GradientAngle = Num(o["gradientAngle"], 90) is var ga && double.IsFinite(ga) ? ga : 90,
            Frame = Str(o["frame"]) is "rounded" or "circle" ? Str(o["frame"]) : "rect",
            Symbology = CardStudio.Render.Barcodes.Normal(Str(o["symbology"])),
            CropZoom = Math.Clamp(Num(o["cropZoom"], 1), 1, 8),
            CropX = Math.Clamp(Num(o["cropX"], 0), -1, 1),
            CropY = Math.Clamp(Num(o["cropY"], 0), -1, 1),
            Brightness = Math.Clamp(Num(o["brightness"], 0), -100, 100),
            Contrast = Math.Clamp(Num(o["contrast"], 0), -100, 100),
            Grayscale = Bool(o["grayscale"]) == true,
            AutoFit = Bool(o["autoFit"]) == true,
            Field = Bool(o["field"]) == true,
            Ribbon = Str(o["ribbon"]) is Element.RibbonBlack or Element.RibbonColor ? Str(o["ribbon"]) : null,
            Font = Card.FontChoices.Contains(font) || font != null && font.Length is > 0 and <= 100 && font.All(c => char.IsLetterOrDigit(c) || " ,'-".Contains(c)) ? font : Card.DefaultFont,
            Color = Colors.IsColor(Str(o["color"])) ? Str(o["color"]) : "#172224",
            Fill = Colors.IsColor(Str(o["fill"])) ? Str(o["fill"]) : "#dff0e9",
            Align = Str(o["align"]) is "left" or "center" or "right" or "justify" ? Str(o["align"]) : "left",
            Fit = Str(o["fit"]) == "contain" ? "contain" : "cover",
            Src = type == "image" ? src : null,
            ShapeKind = type == "shape" ? (Card.ShapeKinds.Contains(Str(o["shapeKind"])) ? Str(o["shapeKind"]) : "rect") : null,
        };
        if (!double.IsFinite(el.Angle)) el.Angle = 0;
        return el;
    }

    public static bool IsImageUrl(string v)
    {
        if (v == null || !v.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase)) return false;
        int comma = v.IndexOf(',');
        return comma > 0 && comma < 100 && v.AsSpan(0, comma).EndsWith(";base64", StringComparison.OrdinalIgnoreCase);
    }

    static string Str(JsonNode n) => n is JsonValue v && v.TryGetValue(out string s) ? s : null;
    static bool? Bool(JsonNode n) => n is JsonValue v && v.TryGetValue(out bool b) ? b : null;
    static double Num(JsonNode n, double fallback)
    {
        if (n is not JsonValue v) return fallback;
        if (v.TryGetValue(out double d)) return d;
        if (v.TryGetValue(out string s) && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) return d;
        return fallback;
    }
    static string Truncate(string s, int max) => s.Length > max ? s[..max] : s;

    /// <param name="picture">Turns a data: URL into what is stored instead (autosave: a reference to a picture file).</param>
    public static string ToJson(Project p, bool indented = true, Func<string, string> picture = null)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = indented, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
            Write(w, p, picture);
        return Encoding.UTF8.GetString(ms.ToArray());
    }

    public static void Write(Utf8JsonWriter w, Project p, Func<string, string> picture = null)
    {
        w.WriteStartObject();
        w.WriteString("name", p.Name);
        w.WriteNumber("width", Math.Round(p.Width, 3));
        w.WriteNumber("height", Math.Round(p.Height, 3));
        w.WriteStartObject("background");
        string Bg(int side) => picture != null && p.BackgroundImage(side) is { } img ? $"url(\"{picture(img)}\")" : p.BackgroundCss(side);
        w.WriteString("front", Bg(0)); w.WriteString("back", Bg(1));
        w.WriteEndObject();
        w.WriteStartObject("backgroundPreview"); w.WriteNull("front"); w.WriteNull("back"); w.WriteEndObject();
        w.WriteStartObject("backgroundFit");
        w.WriteString("front", p.BackgroundFit[0]); w.WriteString("back", p.BackgroundFit[1]);
        w.WriteEndObject();
        if (p.FillIn) w.WriteBoolean("fillIn", true);
        if (p.Fonts.Count > 0)
        {
            w.WriteStartArray("fonts");
            foreach (var font in p.Fonts) { w.WriteStartObject(); w.WriteString("family", font.Family); w.WriteString("data", font.Data); w.WriteEndObject(); }
            w.WriteEndArray();
        }
        w.WriteStartObject("elements");
        for (int side = 0; side < 2; side++)
        {
            w.WriteStartArray(Card.SideNames[side]);
            foreach (var e in p.Elements[side]) WriteElement(w, e, picture);
            w.WriteEndArray();
        }
        w.WriteEndObject();
        w.WriteEndObject();
    }

    static void WriteElement(Utf8JsonWriter w, Element e, Func<string, string> picture)
    {
        w.WriteStartObject();
        w.WriteString("id", e.Id); w.WriteString("type", e.Type); w.WriteString("name", e.Name); w.WriteString("text", e.Text);
        w.WriteNumber("x", Math.Round(e.X, 3)); w.WriteNumber("y", Math.Round(e.Y, 3));
        w.WriteNumber("w", Math.Round(e.W, 3)); w.WriteNumber("h", Math.Round(e.H, 3));
        w.WriteNumber("angle", e.Angle); w.WriteNumber("size", Math.Round(e.Size, 2)); w.WriteNumber("weight", e.Weight);
        if (e.Bold != null) w.WriteBoolean("bold", e.Bold.Value);
        if (e.Italic) w.WriteBoolean("italic", true);
        if (e.Underline) w.WriteBoolean("underline", true);
        if (e.Strike) w.WriteBoolean("strike", true);
        w.WriteNumber("radius", e.Radius); w.WriteNumber("opacity", e.Opacity);
        w.WriteString("font", e.Font); w.WriteString("color", e.Color); w.WriteString("fill", e.Fill);
        w.WriteString("align", e.Align); w.WriteString("fit", e.Fit);
        if (e.Src != null) w.WriteString("src", picture != null ? picture(e.Src) : e.Src);
        if (e.ShapeKind != null) w.WriteString("shapeKind", e.ShapeKind);
        if (e.Locked) w.WriteBoolean("locked", true);
        if (e.Stroke != null && e.StrokeWidth > 0) { w.WriteString("stroke", e.Stroke); w.WriteNumber("strokeWidth", e.StrokeWidth); }
        if (e.Fill2 != null) { w.WriteString("fill2", e.Fill2); w.WriteNumber("gradientAngle", e.GradientAngle); }
        if (e.Type == "image" && e.Frame != "rect") w.WriteString("frame", e.Frame);
        if (e.Type == "barcode" && e.Symbology != "code128") w.WriteString("symbology", e.Symbology);
        if (e.Brightness != 0) w.WriteNumber("brightness", e.Brightness);
        if (e.Contrast != 0) w.WriteNumber("contrast", e.Contrast);
        if (e.Grayscale) w.WriteBoolean("grayscale", true);
        if (e.AutoFit) w.WriteBoolean("autoFit", true);
        if (e.Field) w.WriteBoolean("field", true);
        if (e.Ribbon != null) w.WriteString("ribbon", e.Ribbon);
        if (e.Type == "image" && (e.CropZoom != 1 || e.CropX != 0 || e.CropY != 0)) { w.WriteNumber("cropZoom", Math.Round(e.CropZoom, 4)); w.WriteNumber("cropX", Math.Round(e.CropX, 4)); w.WriteNumber("cropY", Math.Round(e.CropY, 4)); }
        w.WriteEndObject();
    }

    /// <summary>A template file: the design with a name and the time it was saved.</summary>
    public static string TemplateJson(Project p, string name)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            w.WriteStartObject();
            w.WriteString("format", "card-studio-template");
            w.WriteNumber("version", 1);
            w.WriteString("name", name);
            w.WritePropertyName("design");
            Write(w, p);
            w.WriteString("createdAt", DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture));
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(ms.ToArray());
    }
}

/// <summary>A font file the user added, kept inside the design (base64 of the .ttf / .otf file).</summary>
public sealed record EmbeddedFont(string Family, string Data);
