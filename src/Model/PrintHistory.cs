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

        public string Cards => Quantity == 1 ? "1 card" : $"{Quantity} cards";
        public string Numbers => First == "" ? "—" : Quantity == 1 ? First : $"{First} → {Last}";
    }

    public static string FilePath => Path.Combine(Storage.DataDir, "print-history.jsonl");

    public static void Add(Entry e)
    {
        try
        {
            var o = new JsonObject
            {
                ["time"] = e.Time.ToString("o", CultureInfo.InvariantCulture), ["design"] = e.Design, ["start"] = e.Start, ["first"] = e.First,
                ["last"] = e.Last, ["quantity"] = e.Quantity, ["sides"] = e.Sides, ["printer"] = e.Printer, ["computer"] = e.Computer,
                ["dataFile"] = e.DataFile, ["firstRow"] = e.FirstRow, ["result"] = e.Result,
            };
            File.AppendAllText(FilePath, o.ToJsonString() + Environment.NewLine);
        }
        catch { }   // the log never stops a print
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
                    string S(string k) => o[k] is JsonValue v && v.TryGetValue(out string s) ? s : "";
                    int I(string k) => o[k] is JsonValue v && v.TryGetValue(out int n) ? n : 0;
                    list.Add(new Entry
                    {
                        Time = DateTime.TryParse(S("time"), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var t) ? t.ToLocalTime() : DateTime.MinValue,
                        Design = S("design"), Start = S("start"), First = S("first"), Last = S("last"), Quantity = I("quantity"), Sides = S("sides"),
                        Printer = S("printer"), Computer = S("computer"), DataFile = S("dataFile"), FirstRow = I("firstRow"), Result = S("result"),
                    });
                }
                catch { }   // a damaged line is skipped
            }
        }
        catch { }
        list.Reverse();
        return list;
    }
}
