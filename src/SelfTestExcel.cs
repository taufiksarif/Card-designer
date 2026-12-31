using CardStudio.Model;
using CardStudio.Model.Excel;
using CardStudio.Render;
using CardStudio.UI;

namespace CardStudio;

/// <summary>Checks from the teamwork-excel and error-log skills (used by --selftest).</summary>
static class SelfTestExcel
{
    public static readonly (string, string)[] Lists =
    {
        ("E2:E500", "\"Service,Quality Control\""), ("F:F", "Kinds"), ("G2 G3:G90", "INDIRECT(\"States[State]\")"),
    };

    public static void Run(string dir, Action<bool, string> check)
    {
        var fw = new FileWriter();
        void Forget(params string[] files) { foreach (var f in files) if (File.Exists(f)) File.Delete(f); }
        Forget(Pending.FilePath, WrittenCells.FilePath);

        // the columns' own drop-down lists in Excel
        var path = Path.Combine(dir, "lists.xlsx");
        void Write(string status1, string name1) => Xlsx.Write(path, new[]
        {
            new Xlsx.WSheet("Serial Number", JumperFixtures.LogHeaders, new List<object[]>
            {
                JumperFixtures.LogRow(1, "JTA01", name1, 1.0, "service", "Pin Type", status1, null),
                JumperFixtures.LogRow(2, "JTA02", "Bo", 2.0, "service", "Old Type", "issued", null),
                JumperFixtures.LogRow(3, "JTA03", "Cy", 3.0, "Service", "Pin Type", "issued", null),
                new object[] { 4.0, null, null, null, null, null, null, null },
            }, Lists: Lists.Append(("H2:H9", "Data!$B$2:$B$3")).ToList()),
            new Xlsx.WSheet("Data", new[] { "Kind", "Day" }, new List<object[]> { new object[] { "Pin Type", "Mon" }, new object[] { "Clip Type", "Tue" }, new object[] { null, "Wed" } }),
            new Xlsx.WSheet("States sheet", new[] { "State" }, new List<object[]> { new object[] { "tag created" }, new object[] { "Issued" } }, Table: "States"),
        }, names: new() { ["Kinds"] = "Data!$A$2:$A$9" });
        Write("tag created", "Ann");
        Xlsx.Forget(path);
        var log = JumperLog.Load(path, fw);
        List<string> Of(int f) => log.Sheet.Columns[log.Cols[f]].Choices ?? new();
        check(Of(JumperLog.Dept).SequenceEqual(new[] { "Service", "Quality Control" }) && Of(JumperLog.Type).SequenceEqual(new[] { "Pin Type", "Clip Type" })
              && Of(JumperLog.Status).SequenceEqual(new[] { "tag created", "Issued" }) && Of(JumperLog.Date).SequenceEqual(new[] { "Mon", "Tue" }) && Of(JumperLog.Name).Count == 0,
            $"the drop-down lists Excel has on the columns are read: typed in, a name, a table column, a range ({string.Join(" | ", Enumerable.Range(4, 4).Select(f => string.Join(",", Of(f))))})");
        check(log.Offered(JumperLog.Dept).SequenceEqual(new[] { "Service", "Quality Control" }) && log.Spelling(JumperLog.Status, "ISSUED") == "Issued" && log.Choices(JumperLog.Type).Contains("Old Type"),
            "the list in Excel is offered and gives the spelling, also when most rows spell it another way");
        var issues = JumperWork.Check(log, null);
        check(issues.Count(i => i.Kind == "Status spelled another way" && i.Fix.Value == "Issued") == 2 && issues.All(i => i.Kind != "No serial"),
            "Check workbooks spells values as the list does; a row with nothing but its No is no fault");

        // a change the workbook lost is written again; a person's own value is left alone
        void Put(string key, string column, object was, object value) { Pending.Add(new[] { Pending.Make(path, log.Sheet, "Serial Number", key, column, was, value) }); Pending.Flush(fw); }
        Put("JTA01", "Status", "tag created", "Issued");
        bool remembered = WrittenCells.Any;
        Write("tag created", "Ann"); Xlsx.Forget(path);   // Excel closed without saving, or an older copy won
        JumperLog.Load(path, fw);
        var waiting = Pending.Load();
        check(remembered && waiting.Count == 1 && waiting[0].Key == "JTA01" && waiting[0].Value == "Issued" && waiting[0].Was == "tag created", "a change the workbook lost goes back to the waiting changes");
        Pending.Flush(fw);
        log = JumperLog.Load(path, fw);
        check(log.Text(0, JumperLog.Status) == "Issued" && !WrittenCells.Any && Pending.Load().Count == 0, "it is written again, and once the file has it nothing more is remembered");
        Write("tag created", "Ann"); Xlsx.Forget(path);
        JumperLog.Load(path, fw);
        check(Pending.Load().Count == 0, "a value put back after the change was seen in the file is someone's own: left alone");
        Put("JTA01", "Name", "Ann", "Ann Lee");
        Write("tag created", "Anna"); Xlsx.Forget(path);
        JumperLog.Load(path, fw);
        check(Pending.Load().Count == 0 && !WrittenCells.Any, "so is any other value");
        Put("JTA01", "Name", "Anna", "Ann B"); Put("JTA01", "Name", "Ann B", "Ann C");
        Write("tag created", "Ann B"); Xlsx.Forget(path);
        WrittenCells.CheckAll();
        check(Pending.Load() is { Count: 1 } two && two[0].Value == "Ann C" && two[0].Was == "Ann B", "of two changes to a cell, losing the second is noticed too");
        Forget(Pending.FilePath, WrittenCells.FilePath);

        check(ExcelWriter.HasSheets(new[] { "Lists", "serial  number" }, new[] { "Serial Number" }) && !ExcelWriter.HasSheets(new[] { "Sheet1" }, new[] { "Serial Number" }),
            "a OneDrive workbook of the same name without our sheet is not taken for ours");
        var plain = Path.Combine(dir, "keep.txt"); File.WriteAllText(plain, "x");
        CloudFiles.KeepWorkbook(plain);
        check(((uint)File.GetAttributes(plain) & 0x80000) == 0 || CloudFiles.IsSynced(dir), "a file outside OneDrive is not marked to keep");
        check(CloudFiles.Keep(plain) && ((uint)File.GetAttributes(plain) & 0x80000) != 0 && File.ReadAllText(plain) == "x", "a workbook can be marked “Always keep on this device”");
    }

    public static void ErrorLogChecks(string dir, Action<bool, string> check)
    {
        Exception Thrown(Exception ex) { try { throw ex; } catch (Exception e) { return e; } }
        bool silent = Msg.Silent; Msg.Silent = true;
        var file = Path.Combine(dir, "errors-test.txt");
        foreach (var f in new[] { file, Path.ChangeExtension(file, ".old.txt") }) if (File.Exists(f)) File.Delete(f);
        try
        {
            check(!ErrorLog.Write(Thrown(new InvalidOperationException("none")), "Test") && !File.Exists(ErrorLog.FilePath), "a test run writes nothing to the real error log");
            ErrorLog.TestFile = file;
            check(!ErrorLog.Write(new UserError("a name is missing"), "Test") && !ErrorLog.Write(new LockedException("busy"), "Test") && !File.Exists(file), "a person's own mistake and a busy Excel are not written");
            var odd = Thrown(new InvalidOperationException("the odd one"));
            Msg.Unexpected(null, odd, "Test", "It failed: ");
            var text = File.ReadAllText(file);
            check(text.Contains("System.InvalidOperationException: the odd one") && text.Contains("   at CardStudio.") && text.Contains("Card Studio " + typeof(ErrorLog).Assembly.GetName().Version.ToString(3))
                  && Msg.Shown.Last().StartsWith("It failed: the odd one") && Msg.Shown.Last().Contains("error log"), "an unexpected error is written with its type, place and version, and the message says where");
            check(ErrorLog.Write(odd, "Test") && File.ReadAllText(file) == text, "the same error again is not written twice");
            File.WriteAllText(file, new string('x', 1_000_001));
            check(ErrorLog.Write(Thrown(new InvalidOperationException("after")), "Test") && new FileInfo(file).Length < 5000 && new FileInfo(ErrorLog.OldFile).Length == 1_000_001, "a full error log starts again and leaves the old one beside it");
            using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None))
                check(!ErrorLog.Write(Thrown(new InvalidOperationException("locked")), "Test"), "a locked error log is no new error");
            using var about = new AboutForm();
            check(about.Controls.OfType<FlatButton>().Any(b => b.Text == "Error log"), "About Card Studio has the Error log button");
        }
        finally { ErrorLog.TestFile = null; Msg.Silent = silent; }
    }
}
