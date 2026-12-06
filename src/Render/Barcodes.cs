using System.Text.RegularExpressions;
using ZXing;
using ZXing.Common;

namespace CardStudio.Render;

/// <summary>
/// The barcode types a barcode item can be. Code 128 is Card Studio's own encoder (as in TeamWork); Code 39, EAN-13,
/// Data Matrix and PDF417 come from ZXing.Net (Apache 2.0). A code is either bars (1D) or a grid of modules (2D);
/// the renderer draws both so every module covers whole printer dots.
/// </summary>
public static class Barcodes
{
    public static readonly (string Id, string Name)[] Types =
    {
        ("code128", "Code 128"), ("code39", "Code 39"), ("ean13", "EAN-13"), ("datamatrix", "Data Matrix"), ("pdf417", "PDF417"),
    };

    /// <summary>A known type, or Code 128 (older designs and the web version have no type: Code 128).</summary>
    public static string Normal(string id) => Types.Any(t => t.Id == id) ? id : "code128";
    public static string Name(string id) => Types.First(t => t.Id == Normal(id)).Name;
    public static bool IsTwoD(string id) => Normal(id) is "datamatrix" or "pdf417";

    /// <summary>What the type can hold, for Properties and the checks.</summary>
    public static string Hint(string id) => Normal(id) switch
    {
        "code39" => "Code 39: capital letters, digits and - . $ / + % and space (up to 40). Common on asset tags.",
        "ean13" => "EAN-13: 12 digits (the check digit is added) or 13 digits with a correct check digit.",
        "datamatrix" => "Data Matrix: a small square code for any text, also long text. Scanned by 2D scanners and phones.",
        "pdf417" => "PDF417: a wide stacked code for a lot of text, as on ID cards and driving licences.",
        _ => "Code 128: letters, digits and symbols (up to 80). Usually {{CardNo}}.",
    };

    /// <summary>The placeholder shown on the card when the content can't be encoded.</summary>
    public static string Problem(string id) => Normal(id) switch
    {
        "code39" => "Code 39: capital letters, digits, - . $ / + % space",
        "ean13" => "EAN-13: 12 or 13 digits",
        "datamatrix" => "Data Matrix: text up to about 1500 characters",
        "pdf417" => "PDF417: text up to about 1800 characters",
        _ => "Barcode: letters, digits or symbols (max 80)",
    };

    /// <summary>An encoded code: bars and spaces (1D, bar first, in modules) or a grid of dark modules (2D, [row, column]).</summary>
    public sealed class Code
    {
        public List<int> Widths;
        public bool[,] Matrix;
        public int Quiet;         // 1D: light modules each side
        public float RowAspect = 1; // 2D: a row's height in module widths (PDF417 rows are 3 modules tall)
    }

    static readonly Dictionary<(string, string), Code> Cache = new();

    /// <summary>The code for some content, or null when this type can't hold it. Thread-safe and cached.</summary>
    public static Code Encode(string type, string text)
    {
        type = Normal(type);
        text ??= "";
        Code code;
        lock (Cache) if (Cache.TryGetValue((type, text), out code)) return code;
        try { code = Make(type, text); } catch { code = null; }
        lock (Cache) { if (Cache.Count > 500) Cache.Clear(); Cache[(type, text)] = code; }
        return code;
    }

    public static bool CanEncode(string type, string text) => Encode(type, text) != null;

    static Code Make(string type, string text)
    {
        if (text.Length == 0) return null;
        var hints = new Dictionary<EncodeHintType, object> { [EncodeHintType.MARGIN] = 0 };
        switch (type)
        {
            case "code39":
                if (text.Length > 40 || !Regex.IsMatch(text, @"^[0-9A-Z\-. $/+%]+$")) return null;
                return Bars(new ZXing.OneD.Code39Writer().encode(text, BarcodeFormat.CODE_39, 0, 0, hints), 10);
            case "ean13":
                var digits = text.Trim();
                if (!Regex.IsMatch(digits, "^[0-9]{12,13}$")) return null;
                if (digits.Length == 12) digits += EanCheck(digits);
                else if (digits[12] - '0' != EanCheck(digits[..12])) return null;
                return Bars(new ZXing.OneD.EAN13Writer().encode(digits, BarcodeFormat.EAN_13, 0, 0, hints), 11);
            case "datamatrix":
                hints[EncodeHintType.DATA_MATRIX_SHAPE] = ZXing.Datamatrix.Encoder.SymbolShapeHint.FORCE_SQUARE;
                return Grid(new ZXing.Datamatrix.DataMatrixWriter().encode(text, BarcodeFormat.DATA_MATRIX, 0, 0, hints), 1);
            case "pdf417":
                hints[EncodeHintType.ERROR_CORRECTION] = 2;
                return Grid(new ZXing.PDF417.PDF417Writer().encode(text, BarcodeFormat.PDF_417, 0, 0, hints), 3);
            default:
                var w = Code128.Widths(text);
                return w == null ? null : new Code { Widths = w, Quiet = Code128.QuietZone };
        }
    }

    /// <summary>The EAN-13 check digit of 12 digits.</summary>
    public static int EanCheck(string twelve)
    {
        int sum = 0;
        for (int i = 0; i < 12; i++) sum += (twelve[i] - '0') * (i % 2 == 0 ? 1 : 3);
        return (10 - sum % 10) % 10;
    }

    static Code Bars(BitMatrix m, int quiet)
    {
        var widths = new List<int>();
        bool dark = true;
        int run = 0;
        for (int x = 0; x < m.Width; x++)
        {
            if (m[x, 0] == dark) { run++; continue; }
            widths.Add(run); dark = !dark; run = 1;
        }
        widths.Add(run);
        if (widths.Count % 2 == 0) widths.RemoveAt(widths.Count - 1);   // drop a trailing space
        return new Code { Widths = widths, Quiet = quiet };
    }

    /// <summary>A 2D code. ZXing draws PDF417 rows several pixels tall: they are folded back to one row each, and
    /// <paramref name="rowAspect"/> gives rows their proper height when drawn.</summary>
    static Code Grid(BitMatrix m, float rowAspect)
    {
        int rows = m.Height, cols = m.Width;
        var grid = new bool[rows, cols];
        for (int r = 0; r < rows; r++)
            for (int c = 0; c < cols; c++) grid[r, c] = m[c, r];
        return new Code { Matrix = Dedupe(grid), RowAspect = rowAspect };
    }

    /// <summary>Folds repeated identical rows and columns (ZXing's scaling) back to single modules.</summary>
    static bool[,] Dedupe(bool[,] g)
    {
        int rows = g.GetLength(0), cols = g.GetLength(1);
        int RowRun() { int best = int.MaxValue, run = 1; for (int r = 1; r <= rows; r++) { if (r < rows && SameRow(g, r, r - 1)) run++; else { best = Math.Min(best, run); run = 1; } } return best; }
        int ColRun() { int best = int.MaxValue, run = 1; for (int c = 1; c <= cols; c++) { if (c < cols && SameCol(g, c, c - 1)) run++; else { best = Math.Min(best, run); run = 1; } } return best; }
        int ry = Math.Max(1, RowRun()), rx = Math.Max(1, ColRun());
        // only fold when every run is a multiple of the smallest (a true scale), else keep as is
        if (rows % ry != 0 || cols % rx != 0) return g;
        var o = new bool[rows / ry, cols / rx];
        for (int r = 0; r < rows / ry; r++)
            for (int c = 0; c < cols / rx; c++) o[r, c] = g[r * ry, c * rx];
        return o;
    }
    static bool SameRow(bool[,] g, int a, int b) { for (int c = 0; c < g.GetLength(1); c++) if (g[a, c] != g[b, c]) return false; return true; }
    static bool SameCol(bool[,] g, int a, int b) { for (int r = 0; r < g.GetLength(0); r++) if (g[r, a] != g[r, b]) return false; return true; }
}
