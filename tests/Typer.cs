using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

// End-to-end typing test: opens its own window, types a script with real keystrokes and saves the resulting text.
// Usage: Typer.exe <output file> <script> [full]
// Script: letters and ; . , - are keys, ' ' space, '<' Backspace, '#' CapsLock, '|' Pause, '~' a 60 ms pause,
// '^x' Shift+x, '%x' Ctrl+x, '*x' Alt+x, '[' hold Ctrl, ']' release Ctrl, '«' hold the right Ctrl, '»' release it, '!' a tap of Shift alone, '=' the =/+ key,
// '@' F2, '&' F3, '/' the /? key, '(' Home, ')' End, '{' Up (the navigation keys, not the numpad's).
// '+' hold Shift, '?' release it, '>' the volume a step down and up.
// For KeyFish's own menu, which takes the focus: '_' a 60 ms pause, '}' Down, '$' Enter, '`' Esc — these go on while
// another window is in front. "full" makes the window borderless full screen. Options go in one argument, separated by
// ';': "title=…" sets the window title, "full", and "keys", which adds Pause and F1–F12 that reached the window to the
// text saved, as [Shift+F3]: to see whether a hotkey went on to the app or was kept. "pace=N" types a key every N ms
// instead of 60, "atonce=N" sends N keys in one go, as a fast typist's fingers do.
static class Typer
{
    [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();

    static void Key(byte vk) { keybd_event(vk, 0, 0, UIntPtr.Zero); keybd_event(vk, 0, 2, UIntPtr.Zero); }

    [STAThread]
    static void Main(string[] args)
    {
        string outPath = args[0], script = args[1];
        var f = new Form { Width = 900, Height = 300, TopMost = true, Text = "KeyFish test" };
        var tb = new TextBox { Multiline = true, Dock = DockStyle.Fill, Font = new System.Drawing.Font("Segoe UI", 14) };
        f.Controls.Add(tb);
        // A multi-line text box ignores Ctrl+A; the tests select everything with it, as in most apps
        tb.KeyDown += (o, e) => { if (e.Control && e.KeyCode == Keys.A) { tb.SelectAll(); e.SuppressKeyPress = true; } };
        var seen = new System.Text.StringBuilder();
        int pace = 60, atOnce = 1;
        foreach (string option in (args.Length > 2 ? args[2] : "").Split(';'))
        {
            if (option.StartsWith("title=")) f.Text = option.Substring(6);   // for the rules by window title
            if (option.StartsWith("pace=")) pace = int.Parse(option.Substring(5));
            if (option.StartsWith("atonce=")) atOnce = int.Parse(option.Substring(7));
            if (option == "full") { f.FormBorderStyle = FormBorderStyle.None; f.WindowState = FormWindowState.Maximized; }
            if (option == "enter")   // how Enter reached the window: [Enter] or [Shift+Enter]
                tb.KeyDown += (o, e) => { if (e.KeyCode == Keys.Enter) seen.Append(e.Shift ? "[Shift+Enter]" : "[Enter]"); };
            if (option == "keys")
                tb.KeyDown += (o, e) =>
                {
                    if (e.KeyCode == Keys.Pause || (e.KeyCode >= Keys.F1 && e.KeyCode <= Keys.F12))
                        seen.Append("[" + (e.Control ? "Ctrl+" : "") + (e.Shift ? "Shift+" : "") + (e.Alt ? "Alt+" : "") + e.KeyCode + "]");
                };
        }

        var steps = new Queue<Action>();
        var free = new HashSet<Action>();   // steps that run while KeyFish's menu has the focus
        bool shift = false, ctrl = false, alt = false;
        foreach (char c in script)
        {
            if (c == '^') { shift = true; continue; }
            if (c == '%') { ctrl = true; continue; }
            if (c == '*') { alt = true; continue; }
            if (c == '[') { steps.Enqueue(() => keybd_event(0x11, 0, 0, UIntPtr.Zero)); continue; }
            if (c == ']') { steps.Enqueue(() => keybd_event(0x11, 0, 2, UIntPtr.Zero)); continue; }
            if (c == '«') { steps.Enqueue(() => keybd_event(0xA3, 0x1D, 1, UIntPtr.Zero)); continue; }       // the right Ctrl: extended
            if (c == '»') { steps.Enqueue(() => keybd_event(0xA3, 0x1D, 1 | 2, UIntPtr.Zero)); continue; }
            if (c == '~') { steps.Enqueue(() => { }); continue; }
            if (c == '!') { steps.Enqueue(() => Key(0x10)); continue; }
            if (c == '+') { steps.Enqueue(() => keybd_event(0x10, 0, 0, UIntPtr.Zero)); continue; }
            if (c == '>') { steps.Enqueue(() => { Key(0xAE); Key(0xAF); }); continue; }
            if (c == '?') { steps.Enqueue(() => keybd_event(0x10, 0, 2, UIntPtr.Zero)); continue; }
            if (c == '_' || c == '}' || c == '$' || c == '`')
            {
                byte menuKey = c == '}' ? (byte)0x28 : c == '$' ? (byte)0x0D : c == '`' ? (byte)0x1B : (byte)0;
                Action a = () => { if (menuKey != 0) Key(menuKey); };
                free.Add(a);
                steps.Enqueue(a);
                continue;
            }
            bool s = shift, k = ctrl, m = alt;
            shift = ctrl = alt = false;
            byte vk = c == '<' ? (byte)0x08 : c == '#' ? (byte)0x14 : c == '|' ? (byte)0x13 : c == ' ' ? (byte)0x20 :
                      c == ';' ? (byte)0xBA : c == '.' ? (byte)0xBE : c == ',' ? (byte)0xBC : c == '-' ? (byte)0xBD : c == '=' ? (byte)0xBB : c == '@' ? (byte)0x71 : c == '&' ? (byte)0x72 : c == '/' ? (byte)0xBF :
                      c == '(' ? (byte)0x24 : c == ')' ? (byte)0x23 : c == '{' ? (byte)0x26 : (byte)char.ToUpper(c);
            uint ext = c == '(' || c == ')' || c == '{' ? 1u : 0u;
            steps.Enqueue(() =>
            {
                if (s) keybd_event(0x10, 0, 0, UIntPtr.Zero);
                if (k) keybd_event(0x11, 0, 0, UIntPtr.Zero);
                if (m) keybd_event(0x12, 0, 0, UIntPtr.Zero);
                keybd_event(vk, 0, ext, UIntPtr.Zero); keybd_event(vk, 0, ext | 2, UIntPtr.Zero);
                if (m) keybd_event(0x12, 0, 2, UIntPtr.Zero);
                if (k) keybd_event(0x11, 0, 2, UIntPtr.Zero);
                if (s) keybd_event(0x10, 0, 2, UIntPtr.Zero);
            });
        }

        f.Shown += (o, e) =>
        {
            InputLanguage.CurrentInputLanguage = InputLanguage.FromCulture(new CultureInfo("en-US"));
            tb.Focus();
            var t = new Timer { Interval = pace };
            int warm = 600 / pace, away = 0;
            t.Tick += (o2, e2) =>
            {
                if (warm-- > 0) return;
                if (GetForegroundWindow() != f.Handle && steps.Count > 0 && free.Contains(steps.Peek())) { steps.Dequeue()(); return; }
                if (GetForegroundWindow() != f.Handle)
                {
                    // Never type into someone else's window. A click elsewhere (a notification's button) may take the
                    // focus for a moment, and KeyFish gives it back: wait two seconds for that before asking for it
                    if (++away < 2000 / pace) return;
                    // Windows may refuse the focus to a window that wasn't just clicked; a tap of Alt is the usual way
                    // to be let through
                    SetForegroundWindow(f.Handle);
                    if (GetForegroundWindow() != f.Handle) { Key(0x12); SetForegroundWindow(f.Handle); }
                    if (GetForegroundWindow() != f.Handle) { t.Stop(); File.WriteAllText(outPath, "NOFOCUS"); f.Close(); return; }
                }
                away = 0;
                if (steps.Count > 0) { for (int i = 0; i < atOnce && steps.Count > 0; i++) steps.Dequeue()(); return; }
                if (warm-- > -900 / pace) return;
                t.Stop();
                string caps = "";
                if (Control.IsKeyLocked(Keys.CapsLock)) { caps = " [CAPS ON]"; Key(0x14); }
                File.WriteAllText(outPath, tb.Text + seen + caps, System.Text.Encoding.UTF8);
                f.Close();
            };
            t.Start();
        };
        Application.Run(f);
    }
}
