using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace CardStudio.Model.Excel;

/// <summary>
/// The drop-down lists Excel itself has on a workbook's columns (Data Validation, List), as in TeamWork: typed in
/// ("Open,Closed"), a range on any sheet, a defined name, a table column, or one of those inside INDIRECT("…").
/// </summary>
sealed class ExcelLists
{
    sealed record Sheet(Func<int, int, object> At, int LastRow, List<(string Name, int R1, int C1, int R2, int C2)> Tables);
    readonly Dictionary<string, Sheet> sheets = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, string> names;

    public ExcelLists(Dictionary<string, string> names) => this.names = names;

    public void Add(string name, Func<int, int, object> at, int lastRow, List<(string, int, int, int, int)> tables) => sheets[name] = new Sheet(at, lastRow, tables);

    /// <summary>Sets each column's <see cref="XColumn.Choices"/> from the lists that cover its first row under the header.</summary>
    public void Fill(XSheet sheet, XDocument doc)
    {
        // by local name: lists with a source on another sheet are kept in Excel's own extension in older files
        foreach (var dv in doc.Root.Descendants().Where(e => e.Name.LocalName == "dataValidation" && (string)e.Attribute("type") == "list"))
        {
            var where = (string)dv.Attribute("sqref") ?? dv.Elements().FirstOrDefault(e => e.Name.LocalName == "sqref")?.Value ?? "";
            var formula = dv.Elements().FirstOrDefault(e => e.Name.LocalName == "formula1")?.Value ?? "";
            var areas = where.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(Area).Where(a => a != null).Select(a => a.Value).ToList();
            int row = sheet.HeaderRow + 1;
            var covered = sheet.Columns.Where(c => !c.Formula && areas.Any(a => row >= a.R1 && row <= a.R2 && c.Index >= a.C1 && c.Index <= a.C2)).ToList();
            if (covered.Count > 0 && Values(formula, sheet.Name, 0) is { Count: > 0 } list)
                foreach (var c in covered) c.Choices = list;
        }
    }

    const int LastExcelRow = 1048576;

    /// <summary>"L2:L500", "$L$2" or a whole column "L:L".</summary>
    static (int R1, int C1, int R2, int C2)? Area(string reference)
    {
        var m = Regex.Match(reference, @"^\$?([A-Z]{1,3})\$?(\d*)(?::\$?([A-Z]{1,3})\$?(\d*))?$", RegexOptions.IgnoreCase);
        if (!m.Success) return null;
        static int Row(string digits, int none) => digits == "" ? none : int.Parse(digits);
        int c1 = Xlsx.ColumnOf(m.Groups[1].Value), r1 = Row(m.Groups[2].Value, 1);
        if (!m.Groups[3].Success) return (r1, c1, Row(m.Groups[2].Value, LastExcelRow), c1);
        return (r1, c1, Row(m.Groups[4].Value, LastExcelRow), Xlsx.ColumnOf(m.Groups[3].Value));
    }

    /// <summary>The values a list's source gives, or null when it is something this can't work out.</summary>
    List<string> Values(string formula, string sheetName, int depth)
    {
        var f = formula.Trim().TrimStart('=').Trim();
        if (f.StartsWith('"')) return f.Trim('"').Split(',').Select(Cells.Canon).Where(v => v != "").Distinct().ToList();
        if (depth > 3 || f == "") return null;
        if (names.TryGetValue(f, out var named)) return Values(named, sheetName, depth + 1);
        var indirect = Regex.Match(f, @"^INDIRECT\(\s*""([^""]+)""\s*\)$", RegexOptions.IgnoreCase);
        if (indirect.Success) return Values(indirect.Groups[1].Value, sheetName, depth + 1);

        var column = Regex.Match(f, @"^([\w.\\]+)\[(?:\[#Data\],\s*\[)?([^\]]+)\]\]?$");
        if (column.Success)
        {
            foreach (var s in sheets.Values)
                foreach (var t in s.Tables.Where(t => Cells.Same(t.Name, column.Groups[1].Value)))
                    for (int c = t.C1; c <= t.C2; c++)
                        if (Cells.Same(Cells.Canon(s.At(t.R1, c)), column.Groups[2].Value)) return From(s, t.R1 + 1, c, t.R2, c);
            return null;
        }

        var range = Regex.Match(f, @"^(?:(?:'((?:[^']|'')+)'|([^!']+))!)?([^!]+)$");
        if (!range.Success || Area(range.Groups[3].Value) is not { } area) return null;
        var from = range.Groups[1].Success ? range.Groups[1].Value.Replace("''", "'") : range.Groups[2].Success ? range.Groups[2].Value : sheetName;
        return sheets.TryGetValue(from, out var source) ? From(source, area.R1, area.C1, area.R2, area.C2) : null;
    }

    static List<string> From(Sheet s, int r1, int c1, int r2, int c2)
    {
        var list = new List<string>();
        for (int r = r1; r <= Math.Min(r2, s.LastRow); r++)
            for (int c = c1; c <= c2; c++)
                if (Cells.Canon(s.At(r, c)) is { Length: > 0 } v && !list.Contains(v)) list.Add(v);
        return list;
    }
}
