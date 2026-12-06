using QRCoder;

namespace CardStudio.Render;

/// <summary>Code 128 barcodes (code set B: letters, digits and the usual symbols), as in TeamWork.</summary>
public static class Code128
{
    static readonly string[] Patterns = (
        "212222 222122 222221 121223 121322 131222 122213 122312 132212 221213 221312 231212 112232 122132 122231 113222 " +
        "123122 123221 223211 221132 221231 213212 223112 312131 311222 321122 321221 312212 322112 322211 212123 212321 " +
        "232121 111323 131123 131321 112313 132113 132311 211313 231113 231311 112133 112331 132131 113123 113321 133121 " +
        "313121 211331 231131 213113 213311 213131 311123 311321 331121 312113 312311 332111 314111 221411 431111 111224 " +
        "111422 121124 121421 141122 141221 112214 112412 122114 122411 142112 142211 241211 221114 413111 241112 134111 " +
        "111242 121142 121241 114212 124112 124211 411212 421112 421211 212141 214121 412121 111143 111341 131141 114113 " +
        "114311 411113 411311 113141 114131 311141 411131 211412 211214 211232 2331112").Split(' ');
    public const int QuietZone = 10;

    /// <summary>Bar and space widths in modules (bar first), or null when the text can't be encoded.</summary>
    public static List<int> Widths(string text)
    {
        if (string.IsNullOrEmpty(text) || text.Length > 80 || text.Any(c => c < 32 || c > 126)) return null;
        var codes = new List<int> { 104 };
        codes.AddRange(text.Select(c => c - 32));
        int check = 104;
        for (int i = 1; i < codes.Count; i++) check += i * codes[i];
        codes.Add(check % 103);
        codes.Add(106);
        return codes.SelectMany(c => Patterns[c].Select(ch => ch - '0')).ToList();
    }
}

/// <summary>QR codes (error correction M), without the quiet zone: the renderer adds its own margin.</summary>
public static class Qr
{
    static readonly Dictionary<string, bool[,]> Cache = new();

    public static bool[,] Modules(string text)
    {
        text ??= "";
        bool[,] m;
        lock (Cache) if (Cache.TryGetValue(text, out m)) return m;
        try
        {
            using var gen = new QRCodeGenerator();
            using var data = gen.CreateQrCode(text, QRCodeGenerator.ECCLevel.M);
            var rows = data.ModuleMatrix;
            int quiet = 4, n = rows.Count - 2 * quiet;
            m = new bool[n, n];
            for (int r = 0; r < n; r++)
                for (int c = 0; c < n; c++) m[r, c] = rows[r + quiet][c + quiet];
        }
        catch { m = null; }
        lock (Cache) { if (Cache.Count > 500) Cache.Clear(); Cache[text] = m; }
        return m;
    }
}
