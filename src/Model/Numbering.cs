using System.Numerics;
using System.Text.RegularExpressions;

namespace CardStudio.Model;

/// <summary>
/// Card numbers and placeholders. A card number is typed once, e.g. JTG001: its last group of digits counts up
/// and keeps its zero padding (JTG001, JTG002 … JTG999, JTG1000). Placeholders: {{CardNo}} and the date of
/// printing, {{Year}}, {{YY}}, {{Month}}, {{Day}} and {{Today}}. Placeholder names ignore case, spaces and
/// punctuation, so {{Card No}} and {{card_no}} work too.
/// </summary>
public static class Numbering
{
    public const int MaxQuantity = 500;
    static readonly Regex Token = new(@"\{\{\s*([^}]+?)\s*\}\}", RegexOptions.Compiled);
    static readonly Regex NumberShape = new(@"^(.*?)([0-9]+)([^0-9]*)$", RegexOptions.Compiled | RegexOptions.Singleline);

    static string Key(string name) => new string(name.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());

    static string DateToken(string key, DateTime d) => key switch
    {
        "year" => d.Year.ToString("0000"),
        "yy" => (d.Year % 100).ToString("00"),
        "month" => d.Month.ToString("00"),
        "day" => d.Day.ToString("00"),
        "today" => d.ToShortDateString(),
        _ => null,
    };

    public static string ExpandDates(string text, DateTime? now = null)
    {
        var d = now ?? DateTime.Now;
        return Token.Replace(text ?? "", m => DateToken(Key(m.Groups[1].Value), d) ?? m.Value);
    }

    public record Parts(string Prefix, string Digits, string Suffix);
    public static Parts Parse(string text)
    {
        var value = (text ?? "").Trim();
        if (value.Length > 40) return null;
        var m = NumberShape.Match(value);
        return m.Success ? new Parts(m.Groups[1].Value, m.Groups[2].Value, m.Groups[3].Value) : null;
    }

    /// <summary>The number <paramref name="offset"/> places after <paramref name="start"/>, placeholders kept.</summary>
    public static string RawAt(string start, long offset)
    {
        var p = Parse(start);
        if (p == null) return "";
        return p.Prefix + (BigInteger.Parse(p.Digits) + offset).ToString().PadLeft(p.Digits.Length, '0') + p.Suffix;
    }
    public static string At(string start, long offset) => ExpandDates(RawAt(start, offset));

    /// <summary>
    /// The next card number to remember after printing up to <paramref name="printedUpTo"/>: it only moves forward in
    /// the same series (same letters before and after the digits), so reprinting an old card never sends the
    /// sequence back. A number of another series starts that series.
    /// </summary>
    public static string Furthest(string current, string printedUpTo)
    {
        var a = Parse(current); var b = Parse(printedUpTo);
        if (b == null) return current;
        if (a == null || a.Prefix != b.Prefix || a.Suffix != b.Suffix) return printedUpTo.Trim();
        return BigInteger.Parse(b.Digits) > BigInteger.Parse(a.Digits) ? printedUpTo.Trim() : current;
    }

    public static bool HasCardNoToken(string text) => Token.Matches(text ?? "").Any(m => Key(m.Groups[1].Value) == "cardno");

    /// <summary>A side uses card numbers if it has a No. element or {{CardNo}} anywhere.</summary>
    public static bool UsesCardNumber(Project p, IEnumerable<int> sides) =>
        sides.Any(side => p.Elements[side].Any(e => e.Type == "number" || HasCardNoToken(e.Text)));

    /// <param name="column">A data merge row's value for a placeholder name, or null (a spreadsheet column wins over a
    /// date placeholder of the same name).</param>
    public static string Fill(string value, string cardNo, DateTime? now = null, Func<string, string> column = null)
    {
        var d = now ?? DateTime.Now;
        return Token.Replace(value ?? "", m =>
        {
            var key = Key(m.Groups[1].Value);
            if (key == "cardno") return string.IsNullOrEmpty(cardNo) ? m.Value : cardNo;
            if (column?.Invoke(m.Groups[1].Value) is { } v) return v;
            return DateToken(key, d) ?? m.Value;
        });
    }

    /// <summary>The placeholder names in a text, e.g. "Name" for {{Name}}.</summary>
    public static IEnumerable<string> Tokens(string text) => Token.Matches(text ?? "").Select(m => m.Groups[1].Value);

    /// <summary>What an element shows on a printed card. A No. element always shows the card number, even if its
    /// text was typed over with a fixed value.</summary>
    public static string ElementValue(Element e, string cardNo, Func<string, string> column = null)
    {
        if (e.Type == "number" && !HasCardNoToken(e.Text)) return cardNo ?? "";
        return Fill(e.Text, cardNo, null, column);
    }

    /// <summary>What an item shows in a small picture of a design (templates, versions): today's date and a sample
    /// card number filled in. A card-number item with its own number keeps it.</summary>
    public static string Preview(Element e) => e.Type == "number" && !HasCardNoToken(e.Text) ? e.Text : Fill(e.Text, "0001", null, null);

    public static string UnfilledToken(string value)
    {
        var m = Token.Match(value ?? "");
        return m.Success ? m.Value : null;
    }
}
