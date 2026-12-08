using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace CardStudio.Model;

/// <summary>
/// A log of every print run, in "print-history.jsonl" in the data folder (one line per run, newest last), so it
/// is clear which card numbers were printed when, and a run can be printed again. It travels with the data folder.
/// </summary>
public static class PrintHistory
{
    public sealed class Entry
    {
        public DateTime Time;
        public string Design = "", Start = "", First = "", Last = "", Sides = "", Printer = "", Computer = "", DataFile = "", Result = "";
        public int Quantity, FirstRow;
        /// <summary>A run of cards here and there (misprints printed again): each card's place after the first
        /// (0, 4, …), so card i is Start (and FirstRow) moved on by Places[i]. Null: the cards follow one another.</summary>
        public int[] Places;

        public string Cards => Quantity == 1 ? "1 card" : $"{Quantity} cards";
        public string Numbers => First == "" ? "—" : Quantity == 1 ? First : Places != null ? $"{First}{(Quantity > 2 ? ", …" : "")}, {Last}" : $"{First} → {Last}";
        /// <summary>The spreadsheet rows (1-based) the run printed.</summary>
        public string Rows => Places != null ? string.Join(", ", Places.Take(6).Select(p => FirstRow + p)) + (Places.Length > 6 ? ", …" : "")
            : Quantity <= 1 ? $"{FirstRow}" : $"{FirstRow}–{FirstRow + Quantity - 1}";
    }

    public static string FilePath => Path.Combine(Storage.DataDir, "print-history.jsonl");

    public static void Add(Entry e)
    {
        try { File.AppendAllText(FilePath, ToJson(e).ToJsonString() + Environment.NewLine); }
        catch { }   // the log never stops a print
    }

    public static JsonObject ToJson(Entry e)
    {
        var o = new JsonObject
        {
            ["time"] = e.Time.ToString("o", CultureInfo.InvariantCulture), ["design"] = e.Design, ["start"] = e.Start, ["first"] = e.First,
            ["last"] = e.Last, ["quantity"] = e.Quantity, ["sides"] = e.Sides, ["printer"] = e.Printer, ["computer"] = e.Computer,
            ["dataFile"] = e.DataFile, ["firstRow"] = e.FirstRow, ["result"] = e.Result,
        };
        if (e.Places != null) o["places"] = new JsonArray(e.Places.Select(p => (JsonNode)p).ToArray());   // only for a run here and there
        return o;
    }

    public static Entry FromJson(JsonObject o)
    {
        string S(string k) => o[k] is JsonValue v && v.TryGetValue(out string s) ? s ?? "" : "";
        int I(string k) => o[k] is JsonValue v && v.TryGetValue(out int n) ? n : 0;
        return new Entry
        {
            Time = DateTime.TryParse(S("time"), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var t) ? t.ToLocalTime() : DateTime.MinValue,
            Design = S("design"), Start = S("start"), First = S("first"), Last = S("last"), Quantity = I("quantity"), Sides = S("sides"),
            Printer = S("printer"), Computer = S("computer"), DataFile = S("dataFile"), FirstRow = I("firstRow"), Result = S("result"),
            Places = o["places"] is JsonArray a ? a.Select(n => n is JsonValue v && v.TryGetValue(out int p) ? p : -1).ToArray() is var ps && ps.Length > 0 && ps.All(p => p >= 0) ? ps : null : null,
        };
    }

    /// <summary>The runs, newest first.</summary>
    public static List<Entry> Load()
    {
        var list = new List<Entry>();
        try
        {
            if (!File.Exists(FilePath)) return list;
            foreach (var line in File.ReadLines(FilePath))
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                try
                {
                    if (JsonNode.Parse(line) is not JsonObject o) continue;
                    list.Add(FromJson(o));
                }
                catch { }   // a damaged line is skipped
            }
        }
        catch { }
        list.Reverse();
        return list;
    }
}
