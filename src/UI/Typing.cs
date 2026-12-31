using System.Runtime.InteropServices;
using System.Text;

namespace CardStudio.UI;

/// <summary>Suggesting known names while someone types (the typing-suggestions skill, from MendKeeper): what was typed
/// is theirs, and is changed only to a known name's capitals, when the box is left.</summary>
static class Typing
{
    /// <summary>The known spelling of a name that differs from it only in capitals. A spelling that is known too stays as
    /// typed, and so does a correction of <paramref name="own"/>, the value the field had.</summary>
    public static string KnownSpelling(IEnumerable<string> known, string typed, string own = "")
    {
        typed = (typed ?? "").Trim();
        if (typed == "" || string.Equals(typed, own, StringComparison.OrdinalIgnoreCase)) return typed;
        string found = null;
        foreach (var k in known)
        {
            if (k == typed) return typed;
            if (found == null && string.Equals(k, typed, StringComparison.OrdinalIgnoreCase)) found = k;
        }
        return found ?? typed;
    }

    /// <summary>Fills a box's drop-down list and its suggestions. Only while the box is being made: changing the list of a
    /// box someone is typing in closes the app without a message (Windows goes on with memory that is already free).</summary>
    public static void Suggest(ChoiceBox box, IEnumerable<string> names)
    {
        var list = names.Where(n => !string.IsNullOrEmpty(n)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        box.Items.AddRange(list);
        box.AutoCompleteCustomSource.AddRange(list);
        box.AutoCompleteMode = AutoCompleteMode.SuggestAppend;
        box.AutoCompleteSource = AutoCompleteSource.CustomSource;
        TakeKnownSpelling(box, list);
    }

    /// <summary>The same for a plain text box (no arrow). With <paramref name="append"/> off, the list shows but nothing is
    /// added to what was typed.</summary>
    public static void Suggest(TextBox box, IEnumerable<string> names, bool append = true)
    {
        var list = names.Where(n => !string.IsNullOrEmpty(n)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        box.AutoCompleteCustomSource.AddRange(list);
        box.AutoCompleteMode = append ? AutoCompleteMode.SuggestAppend : AutoCompleteMode.Suggest;
        box.AutoCompleteSource = AutoCompleteSource.CustomSource;
        box.TextChanged += (s, e) => { if (box.Focused) DarkList.Look(); };
        TakeKnownSpelling(box, list);
    }

    static void TakeKnownSpelling(Control box, string[] list) => box.Leave += (s, e) =>
    {
        var known = KnownSpelling(list, box.Text);
        if (known != box.Text.Trim()) box.Text = known;
    };
}

/// <summary>
/// Windows' own list of suggestions in the dark themes. It draws every row black on white whatever colours it is given, so
/// each row is turned round right after it is drawn. The list comes a moment after the letter: it is looked for during half
/// a second.
/// </summary>
static class DarkList
{
    delegate bool Each(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] static extern bool EnumThreadWindows(uint thread, Each each, IntPtr l);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder name, int max);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string kind, string text);
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int message, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern bool RedrawWindow(IntPtr h, IntPtr area, IntPtr region, uint how);
    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] static extern int SetWindowTheme(IntPtr h, string app, string ids);
    [DllImport("gdi32.dll")] static extern bool PatBlt(IntPtr dc, int x, int y, int w, int h, uint how);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr what);
    [DllImport("gdi32.dll")] static extern IntPtr CreateSolidBrush(int colour);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr what);

    static readonly Dictionary<IntPtr, Hook> hooks = new();
    static System.Windows.Forms.Timer timer;
    static int looks;

    public static void Look()
    {
        if (timer == null)
        {
            if (!Theme.Dark) return;   // white is right
            timer = new() { Interval = 25 };
            timer.Tick += (s, e) => { Find(); if (++looks > 20) timer.Stop(); };
        }
        looks = 0;
        timer.Start();
    }

    static void Find() => EnumThreadWindows(GetCurrentThreadId(), (h, l) =>
    {
        var name = new StringBuilder(40);
        GetClassName(h, name, 40);
        if (name.ToString() == "Auto-Suggest Dropdown")
        {
            if (!hooks.TryGetValue(h, out var hook)) hooks[h] = hook = new Hook(h);
            hook.Colour();
        }
        return true;
    }, IntPtr.Zero);

    sealed class Hook : NativeWindow
    {
        bool dark;
        Color back;
        public Hook(IntPtr h) => AssignHandle(h);

        public void Colour()
        {
            bool now = Theme.Dark && SystemColors.Window.GetBrightness() > 0.9f;   // not with high contrast colours
            if (now == dark && (!dark || back == Theme.Input)) return;
            dark = now; back = Theme.Input;
            SendMessage(FindWindowEx(Handle, IntPtr.Zero, "SysListView32", null), 0x1001 /* LVM_SETBKCOLOR */, IntPtr.Zero, ColorTranslator.ToWin32(dark ? back : SystemColors.Window));
            for (IntPtr bar = IntPtr.Zero; (bar = FindWindowEx(Handle, bar, "ScrollBar", null)) != IntPtr.Zero;) SetWindowTheme(bar, dark ? "DarkMode_Explorer" : null, null);
            RedrawWindow(Handle, IntPtr.Zero, IntPtr.Zero, 0x585);
        }

        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            if (m.Msg != 0x2B /* WM_DRAWITEM */ || !dark || m.LParam == IntPtr.Zero) return;
            var item = m.LParam;   // DRAWITEMSTRUCT in a 64-bit app: itemState 16, hDC 32, rcItem 40
            if ((Marshal.ReadInt32(item, 16) & 1) != 0) return;   // the chosen row is blue: leave it
            var dc = Marshal.ReadIntPtr(item, 32);
            int x = Marshal.ReadInt32(item, 40), y = Marshal.ReadInt32(item, 44), w = Marshal.ReadInt32(item, 48) - x, h = Marshal.ReadInt32(item, 52) - y;
            PatBlt(dc, x, y, w, h, 0x00550009);   // turned round: white on black
            var brush = CreateSolidBrush(ColorTranslator.ToWin32(back));
            var before = SelectObject(dc, brush);
            PatBlt(dc, x, y, w, h, 0x00FA0089);   // brush OR what is there: black becomes the boxes' colour, white stays
            SelectObject(dc, before);
            DeleteObject(brush);
        }

        protected override void OnHandleChange()
        {
            if (Handle == IntPtr.Zero) foreach (var gone in hooks.Where(x => x.Value == this).Select(x => x.Key).ToList()) hooks.Remove(gone);
        }
    }
}
