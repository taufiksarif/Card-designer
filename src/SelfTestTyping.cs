using System.Diagnostics;
using System.Runtime.InteropServices;
using CardStudio.Model;
using CardStudio.UI;

namespace CardStudio;

/// <summary>Types into the boxes that suggest names like a person does: real key messages, with and without pauses
/// (the typing-suggestions skill; used by --interact). Setting Text finds none of these faults.</summary>
static class SelfTestTyping
{
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr window, int message, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr window, uint which);
    delegate bool Each(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] static extern bool EnumThreadWindows(uint thread, Each each, IntPtr l);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, System.Text.StringBuilder name, int max);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out Box box);
    [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr h, IntPtr dc, uint flags);
    struct Box { public int Left, Top, Right, Bottom; }

    /// <summary>The open list of suggestions as Windows drew it (its own surface), or null.</summary>
    static Bitmap ListPicture()
    {
        Bitmap picture = null;
        EnumThreadWindows(GetCurrentThreadId(), (h, l) =>
        {
            var name = new System.Text.StringBuilder(40);
            GetClassName(h, name, 40);
            if (name.ToString() != "Auto-Suggest Dropdown" || !IsWindowVisible(h) || !GetWindowRect(h, out var b) || b.Right - b.Left < 10 || b.Bottom - b.Top < 5) return true;
            picture = new Bitmap(b.Right - b.Left, b.Bottom - b.Top);
            using var g = Graphics.FromImage(picture);
            var dc = g.GetHdc();
            PrintWindow(h, dc, 2);
            g.ReleaseHdc(dc);
            return false;
        }, IntPtr.Zero);
        return picture;
    }

    static void Pump(int ms) { for (var w = Stopwatch.StartNew(); w.ElapsedMilliseconds < ms;) { Application.DoEvents(); Thread.Sleep(2); } }
    /// <summary>A letter; a space as its key going down (Windows makes the letter of it), because the grid drops a bare one.</summary>
    static void Key(ComboBox box, char letter) => PostMessage(GetWindow(box.Handle, 5), letter == ' ' ? 0x100 : 0x102, letter, 1);

    public static void Run(string dir, Action<bool, string> check)
    {
        var path = Path.Combine(dir, "typing-log.xlsx");
        JumperFixtures.WriteLog(path, new List<object[]>
        {
            JumperFixtures.LogRow(1, "JTA01", "Ann Lee", 12345678.0, "Service", "Pin Type", "Issued", null),
            JumperFixtures.LogRow(2, "JTA02", "Bo Tan", 777.0, "Quality Control", "Clip Type", "Issued", null),
        });
        var log = JumperLog.Load(path, null);
        var before = Theme.Preference;
        foreach (var mode in new[] { Theme.Mode.Light, Theme.Mode.Dark })
        {
            Theme.Init(mode);
            using var f = new AddRowsForm(log) { StartPosition = FormStartPosition.Manual, Location = new Point(-8000, -8000) };
            f.Show(); f.Activate();
            var boxes = f.Controls.OfType<ChoiceBox>().ToList();
            ChoiceBox dept = boxes[0], type = boxes[1];
            Pump(100);
            dept.Focus();
            if (!dept.Focused) { check(false, "the box to type in has the focus"); break; }
            var handle = dept.Handle;

            foreach (var ch in "qual") Key(dept, ch);
            Pump(400);
            check(dept.Text.StartsWith("qual") && dept.Text.Length == "Quality Control".Length && dept.SelectionStart == 4 && dept.Handle == handle, $"{mode}: fast letters: the known name is offered, the added part marked (“{dept.Text}”, {dept.SelectionStart})");

            using (var list = ListPicture())
            {
                list?.Save(Path.Combine(dir, $"suggestions-{mode}.png"));
                var at = list?.GetPixel(list.Width - Dpi.S(30), list.Height / 3) ?? Color.Empty;
                check(list != null && at.GetBrightness() > 0.8f == !Theme.Dark, $"{mode}: the list of suggestions has the theme's background ({at})");
            }

            // another size in the middle of a name: nothing changes, and the next letter follows
            int changes = 0; dept.TextChanged += (s, e) => changes++;
            var (text, start, length) = (dept.Text, dept.SelectionStart, dept.SelectionLength);
            dept.Width += 7; Pump(60);
            check(dept.Text == text && dept.SelectionStart == start && dept.SelectionLength == length && changes == 0, $"{mode}: the box gets another size: what was typed stays (“{dept.Text}”, {dept.SelectionStart}+{dept.SelectionLength}, {changes} changes)");
            Key(dept, 'i'); Pump(350);
            check(dept.Text.StartsWith("quali") && dept.SelectionStart == 5, $"{mode}: the next letter follows (“{dept.Text}”, {dept.SelectionStart})");

            type.Focus(); Pump(60);
            check(dept.Text == "Quality Control" && dept.SelectionLength == 0, $"{mode}: leaving the box gives the known spelling, nothing marked (“{dept.Text}”)");

            // a new name that a known one begins with
            foreach (var ch in "Clip") { Key(type, ch); Pump(330); }
            check(type.SelectionStart == 4, $"{mode}: with a pause after each letter none is lost (“{type.Text}”, {type.SelectionStart})");
            Key(type, '\b'); Pump(60);   // the added part goes
            check(type.Text == "Clip", $"{mode}: Backspace takes the added part away (“{type.Text}”)");
            dept.Focus(); Pump(60);
            type.Width -= 9; Pump(60);
            check(type.Text == "Clip" && type.SelectionLength == 0, $"{mode}: a new name stays when the box is left and gets another size (“{type.Text}”)");
            f.Close();
        }
        Theme.Init(before);

        check(Typing.KnownSpelling(new[] { "Dubai", "Service" }, "service ") == "Service" && Typing.KnownSpelling(new[] { "dubai" }, "Dubai", "dubai") == "Dubai"
              && Typing.KnownSpelling(new[] { "Service", "service" }, "service") == "service" && Typing.KnownSpelling(new[] { "Annex" }, "Ann") == "Ann",
            "only capitals are corrected, never a spelling that is known or a person's correction");

        // a cell of the log: what was typed is what is saved
        var settings = new Settings(); settings.ThisPc.LogBook = path;
        bool now = DatabaseForm.RunNowForTests, ask = DatabaseForm.AskForWorkbooks;
        DatabaseForm.RunNowForTests = true; DatabaseForm.AskForWorkbooks = false;
        try
        {
            using var df = new DatabaseForm((o, d, done) => { }, settings, new FileWriter()) { StartPosition = FormStartPosition.Manual, Location = new Point(-8000, -8000) };
            df.Show(); df.Activate(); Pump(150);
            var grid = SelfTest.FindAll<SmoothGrid>(df).First(g => g.Visible);
            void Cell(string typed)
            {
                grid.Focus();
                grid.CurrentCell = grid.Rows[0].Cells[JumperLog.Dept];
                grid.BeginEdit(true); Pump(60);
                if (grid.EditingControl is ComboBox cb) { cb.SelectAll(); foreach (var ch in typed) { Key(cb, ch); Pump(60); } }
                Pump(300);
                grid.CurrentCell = grid.Rows[0].Cells[JumperLog.Name];   // as Tab does: a typed value goes in when the cell is left
                Pump(100);
            }
            Cell("Serv");
            check(df.Log.Text(0, JumperLog.Dept) == "Serv", $"a cell saves what was typed, not a longer known name (“{df.Log.Text(0, JumperLog.Dept)}”)");
            Cell("QUALITY CONTROL");
            check(df.Log.Text(0, JumperLog.Dept) == "Quality Control", $"a cell takes the known capitals (“{df.Log.Text(0, JumperLog.Dept)}”)");
            Cell("Service");
            check(df.Log.Text(0, JumperLog.Dept) == "Service", $"a known name typed in full goes in (“{df.Log.Text(0, JumperLog.Dept)}”)");
            df.Close();
        }
        finally { DatabaseForm.RunNowForTests = now; DatabaseForm.AskForWorkbooks = ask; }
    }
}
