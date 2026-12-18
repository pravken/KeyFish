using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Automation;
using System.Windows.Forms;

// Live check of the bar with word variants (ClickBar.cs) in the KeyFish being tested, with real mouse clicks:
//   ClickCheck.exe <KeyFish.exe> edge <title part>    the text field of an open browser page (tests\click.html)
//   ClickCheck.exe <KeyFish.exe> box | rich            its own window with a plain text box or a RichEdit one
// Prints one line per check and "clicks passed: N of M"; the exit code is the number of failures.
// Moves the mouse and clicks: run only with the user's permission, as the typing tests
static class ClickCheck
{
    [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr c);
    [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] static extern void mouse_event(uint f, int x, int y, int d, UIntPtr e);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
    delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc p, IntPtr l);
    struct RECT { public int L, T, R, B; }

    const string Sample = "Сегодня хорошая погода. Я севодня приду обезательно. Он неможет ждать. Did you recieve it? See helo.com";
    static IntPtr target;
    static AutomationElement field;
    static string app;
    static int pass, total;
    static readonly List<long> times = new List<long>();

    static void Click(int x, int y)
    {
        SetCursorPos(x, y); Thread.Sleep(60);
        mouse_event(2, 0, 0, 0, UIntPtr.Zero); Thread.Sleep(40); mouse_event(4, 0, 0, 0, UIntPtr.Zero);
    }

    // The bar: a visible window of the tested KeyFish (not its password check), wider than a badge's edge
    static Rectangle BarNow()
    {
        var pids = new HashSet<uint>();
        foreach (var p in Process.GetProcessesByName("KeyFish"))
            try { if (string.Equals(p.MainModule.FileName, app, StringComparison.OrdinalIgnoreCase)) pids.Add((uint)p.Id); } catch { }
        var found = Rectangle.Empty;
        EnumWindows((h, l) =>
        {
            uint pid; GetWindowThreadProcessId(h, out pid);
            RECT r;
            var title = new StringBuilder(64);
            if (pids.Contains(pid) && IsWindowVisible(h) && GetWindowText(h, title, 64) > 0 && title.ToString() == "KeyFish word variants" && GetWindowRect(h, out r)) found = Rectangle.FromLTRB(r.L, r.T, r.R, r.B);
            return true;
        }, IntPtr.Zero);
        return found;
    }

    static Rectangle Place(string word)
    {
        object o;
        if (!field.TryGetCurrentPattern(TextPattern.Pattern, out o)) return Rectangle.Empty;
        var range = ((TextPattern)o).DocumentRange.FindText(word, false, false);
        if (range == null) return Rectangle.Empty;
        var all = range.GetBoundingRectangles();
        if (all.Length == 0) return Rectangle.Empty;
        return new Rectangle((int)all[0].X, (int)all[0].Y, (int)all[0].Width, (int)all[0].Height);
    }

    static string Text()
    {
        object o;
        return field.TryGetCurrentPattern(TextPattern.Pattern, out o) ? ((TextPattern)o).DocumentRange.GetText(2000).Replace("\r", " ").Replace("\n", " ") : "?";
    }

    static void Result(bool ok, string line)
    {
        total++; if (ok) pass++;
        Console.WriteLine((ok ? "ok   " : "FAIL ") + line);
    }

    static Rectangle WaitBar(int ms)
    {
        var clock = Stopwatch.StartNew();
        var bar = BarNow();
        while (clock.ElapsedMilliseconds < ms && bar.IsEmpty) { Thread.Sleep(15); bar = BarNow(); }
        return bar;
    }

    // wants: -1 no bar may come; 0 take the first variant; 8 an early click on the bar changes nothing; 9 the wheel sends it away
    static void Try(string word, int wants, string becomes)
    {
        if (GetForegroundWindow() != target) { SetForegroundWindow(target); Thread.Sleep(300); }
        if (GetForegroundWindow() != target) { Console.WriteLine("     " + word + ": another window is in front, skipped"); return; }
        WaitGone();
        var at = Place(word);
        if (at.IsEmpty) { Result(false, word + ": the test can't find it"); return; }
        Click(at.X + at.Width / 2, at.Y + at.Height / 2);
        var clock = Stopwatch.StartNew();
        var bar = WaitBar(1800);
        long ms = clock.ElapsedMilliseconds;
        if (wants < 0) { Result(bar.IsEmpty, word + ": " + (bar.IsEmpty ? "no bar" : "a bar came")); Thread.Sleep(600); return; }
        if (bar.IsEmpty) { Result(false, word + ": no bar in 1.8 s"); return; }
        times.Add(ms);
        bool covers = bar.IntersectsWith(at) && Rectangle.Intersect(bar, at).Height > 10;
        if (wants == 9)
        {
            Thread.Sleep(150);
            mouse_event(0x0800, 0, 0, 120, UIntPtr.Zero); Thread.Sleep(250);
            Result(BarNow().IsEmpty, word + ": the wheel sends the bar away"); Thread.Sleep(600); return;
        }
        if (wants == 8)
        {
            Thread.Sleep(20);
            string was = Text();
            Click(bar.X + bar.Width / 8, bar.Y + bar.Height / 2); Thread.Sleep(700);
            Result(Text() == was, word + ": an early click on the bar changes nothing");
            mouse_event(0x0800, 0, 0, 120, UIntPtr.Zero); Thread.Sleep(700); return;
        }
        Thread.Sleep(470);
        Click(bar.X + bar.Width / 8, bar.Y + bar.Height / 2);
        Thread.Sleep(1000);
        string now = Text();
        bool good = now.Contains(becomes) && !now.Contains(" " + word + " ") && !covers && BarNow().IsEmpty && GetForegroundWindow() == target;
        Result(good, word + " -> " + becomes + ", the bar after " + ms + " ms" + (covers ? ", COVERS THE WORD" : "") + (BarNow().IsEmpty ? "" : ", THE BAR STAYED") +
                     (GetForegroundWindow() == target ? "" : ", FOCUS LOST") + (now.Contains(becomes) ? "" : " | " + now));
        Thread.Sleep(600);
    }

    static void WaitGone() { for (int i = 0; i < 40 && !BarNow().IsEmpty; i++) Thread.Sleep(50); }

    // A password field of the page: a click on it brings no bar
    static void Password()
    {
        var pw = AutomationElement.FromHandle(target).FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.IsPasswordProperty, true));
        if (pw == null) return;
        var r = pw.Current.BoundingRectangle;
        Click((int)(r.X + r.Width / 3), (int)(r.Y + r.Height / 2));
        Result(WaitBar(1500).IsEmpty, "password field: no bar");
    }

    static int Run()
    {
        Thread.Sleep(1000);
        SetForegroundWindow(target); Thread.Sleep(500);
        RECT w; GetWindowRect(target, out w);
        if (GetForegroundWindow() != target) { Click(w.L + (w.R - w.L) / 3, w.T + 14); Thread.Sleep(500); }
        var root = AutomationElement.FromHandle(target);
        var kinds = new OrCondition(new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit), new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Document));
        for (int i = 0; i < 20 && field == null; i++)
        {
            foreach (AutomationElement f in root.FindAll(TreeScope.Subtree, kinds))
            {
                object o;
                if (!f.TryGetCurrentPattern(TextPattern.Pattern, out o) || !((TextPattern)o).DocumentRange.GetText(400).Contains("севодня")) continue;
                if (f.Current.ControlType == ControlType.Edit || field == null) field = f;
            }
            if (field == null) Thread.Sleep(500);
        }
        if (field == null) { Console.WriteLine("FAIL no text field"); return 1; }
        Console.WriteLine("     field: " + field.Current.ControlType.ProgrammaticName + " " + field.Current.FrameworkId + " " + field.Current.ClassName);
        Try("хорошая", -1, null);         // a right word: nothing
        Thread.Sleep(700);
        Try("хорошая", 9, null);          // the second click on it: similar words
        Try("севодня", 8, null);
        Try("севодня", 0, "сегодня");
        Try("сегодня", 0, "севодня");     // a click on the word put in place offers the old one
        Try("севодня", 0, "сегодня");
        Try("обезательно", 9, null);
        Try("обезательно", 0, "обязательно");
        Try("неможет", 0, "не может");
        Try("recieve", 0, "receive");
        Try("helo", -1, null);            // part of an address
        Password();
        string end = Text();
        Result(end.Contains("Я сегодня приду обязательно. Он не может ждать. Did you receive it? See helo.com"), "the text at the end: " + end);
        if (times.Count > 0)
        {
            times.Sort();
            Console.WriteLine("     the bar came after: median " + times[times.Count / 2] + " ms, longest " + times[times.Count - 1] + " ms");
        }
        Console.WriteLine("clicks passed: " + pass + " of " + total);
        return total - pass;
    }

    [STAThread]
    static int Main(string[] a)
    {
        SetProcessDpiAwarenessContext(new IntPtr(-4));
        Console.OutputEncoding = Encoding.UTF8;
        app = Path.GetFullPath(a[0]);
        if (a[1] == "edge")
        {
            for (int i = 0; i < 60 && target == IntPtr.Zero; i++)
            {
                EnumWindows((h, l) => { var s = new StringBuilder(300); GetWindowText(h, s, 300); if (IsWindowVisible(h) && s.ToString().Contains(a[2])) { target = h; return false; } return true; }, IntPtr.Zero);
                Thread.Sleep(250);
            }
            if (target == IntPtr.Zero) { Console.WriteLine("FAIL no window"); return 1; }
            Thread.Sleep(1500);
            int code = 1;
            var t = new Thread(() => code = Run());
            t.SetApartmentState(ApartmentState.MTA); t.Start(); t.Join();
            return code;
        }
        // Its own window: a plain text box (Edit) or RichEdit, on this thread; the checks on another
        var form = new Form { Text = "KeyFishClickCheck", Width = 1000, Height = 420, StartPosition = FormStartPosition.CenterScreen, TopMost = true };
        TextBoxBase box = a[1] == "rich" ? (TextBoxBase)new RichTextBox() : new TextBox { Multiline = true };
        box.Dock = DockStyle.Fill; box.Font = new Font("Segoe UI", 16); box.Text = Sample;
        var pw = new TextBox { UseSystemPasswordChar = true, Text = "севодня", Dock = DockStyle.Bottom, Font = new Font("Segoe UI", 16) };
        form.Controls.Add(box); form.Controls.Add(pw);
        int result = 1;
        form.Shown += (s, e) =>
        {
            target = form.Handle;
            box.Select(0, 0);
            var t = new Thread(() => { result = Run(); form.BeginInvoke((Action)form.Close); });
            t.SetApartmentState(ApartmentState.MTA); t.IsBackground = true; t.Start();
        };
        Application.Run(form);
        return result;
    }
}
