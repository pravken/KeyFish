using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Automation;
using System.Windows.Automation.Text;
using System.Windows.Forms;

// Variants of a word on a click, as phone keyboards show them: a click on a wrong word in a text field shows up to three
// words above it, a click on one puts it in place. Off unless the user turns it on. The word is read through UI Automation
// only after a click (or Pause) and only in memory; never in a password field, an app turned off or while KeyFish is paused.
// The diagnostic log gets apps and times, never words

// Finds the words to offer. Not thread-safe: KeyboardWatcher calls it under its spell-check lock
class WordChooser
{
    readonly SpellService spell;
    readonly TypoFixer fixer;
    readonly Func<IEnumerable<LayoutTable>> layouts;
    public Func<string, bool> Ignored = w => false;

    public WordChooser(SpellService spell, TypoFixer fixer, Func<IEnumerable<LayoutTable>> layouts)
    {
        this.spell = spell; this.fixer = fixer; this.layouts = layouts;
    }

    public static string LangOf(string word)
    {
        bool latin = true, russian = true;
        foreach (char c in word)
        {
            char l = char.ToLowerInvariant(c);
            if (l < 'a' || l > 'z') latin = false;
            if ((l < 'а' || l > 'я') && l != 'ё') russian = false;
        }
        return russian ? "ru" : latin ? "en" : null;
    }

    LayoutTable LayoutOf(string lang)
    {
        foreach (var l in layouts()) if (l.Lang == lang) return l;
        return null;
    }

    // The same keys in the other layout, if that is a word ("ghbdtn")
    string OtherLayout(string word, string lang)
    {
        var from = LayoutOf(lang);
        var to = LayoutOf(lang == "ru" ? "en" : "ru");
        if (from == null || to == null) return null;
        string s = KeyboardWatcher.Retype(word, from, to);
        foreach (char c in s) if (!char.IsLetter(c)) return null;
        var model = Detector.Load(to.Lang);
        return model != null && model.Count(s.ToLowerInvariant()) > 0 ? s : null;
    }

    // right: the word is right as it is. evenRight: it is, and the user says another was meant ("мечтают", "печатают")
    public List<string> For(string word, bool evenRight, int count, out bool right)
    {
        right = true;
        if (string.IsNullOrEmpty(word) || word.Length > 40) return new List<string>();
        string lang = LangOf(word);
        var layout = lang == null ? null : LayoutOf(lang);
        if (layout == null) return new List<string>();
        bool capital = char.IsUpper(word[0]), all = word.Length > 1 && word == word.ToUpperInvariant();
        string tag = lang == "ru" ? "ru-RU" : "en-US", lower = word.ToLowerInvariant();
        // An abbreviation, or a name Windows knows as it is written. A word the user said is right is
        right = Ignored(lower) || (spell.Has(tag) ? spell.IsRight(all ? lower : word, tag) : fixer.Right(lower, tag, Detector.Load(lang)));
        if (right && !evenRight) return new List<string>();
        string other = right ? null : OtherLayout(word, lang);
        if (all && word.Length < 5 && other == null) return new List<string>();
        var found = fixer.Variants(lower, tag, Detector.Load(lang), layout, count, evenRight);
        var list = found.ConvertAll(w => all ? w.ToUpperInvariant() : capital ? char.ToUpperInvariant(w[0]) + w.Substring(1) : w);
        if (other != null) { list.Insert(0, other); if (list.Count > count) list.RemoveAt(count); }
        return list;
    }
}

class CaretWord
{
    public AutomationElement Field;
    public TextPatternRange Range;
    public string Word;
    public Rectangle Bounds;
}

// The word at the caret, through UI Automation
static class TextAtCaret
{
    const int Around = 48;
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);

    // why: what came out, for the log; never the text. before: the word just before the caret, past a space or a mark
    // after it (Pause right after a word); otherwise the word the caret is in (a click)
    public static CaretWord Find(AutomationElement field, Point? click, out string why, bool before = false)
    {
        if (field == null) { why = "no field"; return null; }
        if ((bool)field.GetCurrentPropertyValue(AutomationElement.IsPasswordProperty)) { why = "password"; return null; }
        IntPtr box = new IntPtr(field.Current.NativeWindowHandle);
        if (box != IntPtr.Zero && field.Current.ClassName.IndexOf("edit", StringComparison.OrdinalIgnoreCase) >= 0 && ((long)GetWindowLongPtr(box, -16) & 0x20) != 0) { why = "password"; return null; }   // ES_PASSWORD
        object pattern;
        if (!field.TryGetCurrentPattern(TextPattern.Pattern, out pattern)) { why = "the app does not give its text"; return null; }
        var selection = ((TextPattern)pattern).GetSelection();
        if (selection.Length != 1) { why = "no caret"; return null; }
        var caret = selection[0];
        if (caret.GetText(1).Length > 0) { why = "selected text"; return null; }
        if (!Editable(field, caret)) { why = "not editable"; return null; }

        var left0 = caret.Clone();
        left0.MoveEndpointByUnit(TextPatternRangeEndpoint.Start, TextUnit.Character, -Around);
        var right0 = caret.Clone();
        right0.MoveEndpointByUnit(TextPatternRangeEndpoint.End, TextUnit.Character, Around);
        string left = left0.GetText(Around * 2), right = before ? "" : right0.GetText(Around * 2);
        int skip = 0, a = 0, b = 0;
        if (before) while (skip < 3 && skip < left.Length && !char.IsLetter(left[left.Length - 1 - skip]) && !char.IsDigit(left[left.Length - 1 - skip])) skip++;
        // A hyphen between letters is part of the word: "по-русски" is one word, not "русски" to be "fixed" alone
        while (a < left.Length - skip)
        {
            int i = left.Length - skip - 1 - a;
            if (char.IsLetter(left[i]) || (left[i] == '-' && i > 0 && char.IsLetter(left[i - 1]) && (a > 0 ? true : skip == 0 && right.Length > 0 && char.IsLetter(right[0])))) a++;
            else break;
        }
        while (b < right.Length && (char.IsLetter(right[b]) || (right[b] == '-' && (b > 0 || a > 0) && b + 1 < right.Length && char.IsLetter(right[b + 1])))) b++;
        if (a + b < TypoFixer.Shortest || a + b > 40) { why = "no word"; return null; }
        // A part of an address, a name in code, "don't"
        if (Joins(left, left.Length - skip - 1 - a, -1) || (!before && Joins(right, b, 1)) || (before && skip > 0 && Joins(left, left.Length - skip, 1))) { why = "not a plain word"; return null; }

        var range = caret.Clone();
        if (a + skip > 0) range.MoveEndpointByUnit(TextPatternRangeEndpoint.Start, TextUnit.Character, -(a + skip));
        if (skip > 0) range.MoveEndpointByUnit(TextPatternRangeEndpoint.End, TextUnit.Character, -skip);
        if (b > 0) range.MoveEndpointByUnit(TextPatternRangeEndpoint.End, TextUnit.Character, b);
        string word = left.Substring(left.Length - skip - a, a) + right.Substring(0, b);
        if (range.GetText(100) != word) { why = "the app counts letters its own way"; return null; }
        var bounds = Bounds(range);
        if (bounds.IsEmpty) { why = "no place on screen"; return null; }
        // A click past the end of the line puts the caret at the last word without pointing at it
        if (click != null && !Rectangle.Inflate(bounds, 6, 6).Contains(click.Value)) { why = "beside the word"; return null; }
        why = "word";
        return new CaretWord { Field = field, Range = range, Word = word, Bounds = bounds };
    }

    static bool Joins(string text, int at, int step)
    {
        if (at < 0 || at >= text.Length) return false;
        char c = text[at];
        if (char.IsDigit(c) || "@_/\\'’#$=".IndexOf(c) >= 0) return true;
        int next = at + step;
        return (c == '.' || c == ':') && next >= 0 && next < text.Length && char.IsLetterOrDigit(text[next]);
    }

    static bool Editable(AutomationElement field, TextPatternRange caret)
    {
        object value;
        if (field.TryGetCurrentPattern(ValuePattern.Pattern, out value) && ((ValuePattern)value).Current.IsReadOnly) return false;
        object readOnly = caret.GetAttributeValue(TextPattern.IsReadOnlyAttribute);
        if (readOnly is bool) return !(bool)readOnly;
        // The app doesn't say: a page is only for reading, a text box is for writing
        var type = field.Current.ControlType;
        return type == ControlType.Edit || type == ControlType.ComboBox || value != null;
    }

    static Rectangle Bounds(TextPatternRange range)
    {
        var all = Rectangle.Empty;
        foreach (var r in range.GetBoundingRectangles())
        {
            if (r.IsEmpty || r.Width < 1 || r.Height < 1) continue;
            var one = Rectangle.FromLTRB((int)r.Left, (int)r.Top, (int)Math.Ceiling(r.Right), (int)Math.Ceiling(r.Bottom));
            all = all.IsEmpty ? one : Rectangle.Union(all, one);
        }
        return all;
    }

    // Puts the word in place of the one found. Only if that one is still there and its field has the focus
    // stale: the user has typed or clicked since the choice, or it was made too long ago
    public static string Replace(CaretWord spot, string word, Func<bool> stale)
    {
        if (stale()) return "too late";
        var focused = AutomationElement.FocusedElement;
        if (focused == null || !Automation.Compare(focused, spot.Field)) return "the focus has moved";
        if (spot.Range.GetText(100) != spot.Word) return "the text has changed";
        spot.Range.Select();
        Thread.Sleep(40);
        object pattern;
        if (!spot.Field.TryGetCurrentPattern(TextPattern.Pattern, out pattern)) return "the app does not give its text";
        var now = ((TextPattern)pattern).GetSelection();
        if (now.Length != 1 || now[0].GetText(100) != spot.Word) return "the app did not select the word";
        var keys = new List<W.INPUT>();
        foreach (char c in word) W.AddUnicode(keys, c);
        if (stale()) return "too late, the word is left selected";
        if (!(W.NeedsPacing(W.GetForegroundWindow()) ? W.SendPaced(keys) : W.Send(keys))) return "Windows did not take the keys";
        // Read back: an app may complete words itself, or not let typing replace what is selected
        for (int i = 0; i < 4; i++)
        {
            Thread.Sleep(80);
            var after = ((TextPattern)pattern).GetSelection();
            if (after.Length != 1) continue;
            var back = after[0].Clone();
            back.MoveEndpointByUnit(TextPatternRangeEndpoint.Start, TextUnit.Character, -word.Length - 1);
            string text = back.GetText(100);
            if (text.EndsWith(word) && (text.Length == word.Length || !char.IsLetter(text[0]))) return "replaced";
        }
        return "typed, but the text reads otherwise";
    }
}

// The colors under the word, so that the bar suits a white page, a dark editor and a colored chat bubble alike
static class PageColor
{
    public static Color Under(Rectangle word)
    {
        var area = Rectangle.Intersect(Rectangle.Inflate(word, 10, 3), Screen.FromRectangle(word).Bounds);
        if (area.Width < 2 || area.Height < 2) return Color.White;
        using (var bmp = new Bitmap(area.Width, area.Height))
        {
            using (var g = Graphics.FromImage(bmp)) g.CopyFromScreen(area.Location, Point.Empty, area.Size);
            return Commonest(bmp);
        }
    }

    // The background is what most of the pixels are: letters take fewer, even in bold
    public static Color Commonest(Bitmap bmp)
    {
        var sums = new Dictionary<int, int[]>();
        int[] most = null;
        for (int y = 0; y < bmp.Height; y++)
            for (int x = 0; x < bmp.Width; x++)
            {
                Color c = bmp.GetPixel(x, y);
                int key = (c.R >> 4) << 8 | (c.G >> 4) << 4 | c.B >> 4;
                int[] s;
                if (!sums.TryGetValue(key, out s)) sums[key] = s = new int[4];
                s[0]++; s[1] += c.R; s[2] += c.G; s[3] += c.B;
                if (most == null || s[0] > most[0]) most = s;
            }
        return Color.FromArgb(most[1] / most[0], most[2] / most[0], most[3] / most[0]);
    }
}

// The bar's look: drawn apart from the window, so that it can be drawn into a picture too. extra: a last cell of
// another kind ("Don't correct"), drawn smaller and greyer
class BarLook
{
    public Bitmap Picture;
    public Rectangle[] Cells;
    public int Shadow;

    static double Light(Color c)
    {
        Func<int, double> f = v => Math.Pow(v / 255.0, 2.2);
        return 0.2126 * f(c.R) + 0.7152 * f(c.G) + 0.0722 * f(c.B);
    }

    public static BarLook Draw(IList<string> words, string extra, int hover, Color page, float scale)
    {
        bool dark = Light(page) < 0.22;
        if (SystemInformation.HighContrast) { page = SystemColors.Window; dark = Light(page) < 0.22; }
        Color ink = SystemInformation.HighContrast ? SystemColors.WindowText : dark ? Color.White : Color.FromArgb(27, 27, 27);
        Color card = SystemInformation.HighContrast ? SystemColors.Window : Theme.Blend(page, Color.White, dark ? 0.13 : 0.72);
        Color edge = SystemInformation.HighContrast ? SystemColors.WindowText : Theme.Blend(card, ink, dark ? 0.20 : 0.16);
        Color over = SystemInformation.HighContrast ? SystemColors.Highlight : Theme.Blend(card, ink, dark ? 0.14 : 0.08);
        int n = words.Count + (extra != null ? 1 : 0);
        int height = (int)(34 * scale), pad = (int)(14 * scale), least = (int)(56 * scale), shadow = (int)(8 * scale);
        using (var bold = new Font("Segoe UI Semibold", 14.5f * scale, GraphicsUnit.Pixel))
        using (var plain = new Font("Segoe UI", 14.5f * scale, GraphicsUnit.Pixel))
        using (var small = new Font("Segoe UI", 12f * scale, GraphicsUnit.Pixel))
        using (var format = new StringFormat(StringFormat.GenericTypographic) { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap })
        {
            Func<int, Font> fontOf = i => i >= words.Count ? small : i == 0 ? bold : plain;
            Func<int, string> textOf = i => i >= words.Count ? extra : words[i];
            var look = new BarLook { Cells = new Rectangle[n], Shadow = shadow };
            int x = shadow;
            using (var probe = new Bitmap(1, 1))
            using (var g = Graphics.FromImage(probe))
                for (int i = 0; i < n; i++)
                {
                    int w = Math.Max(i >= words.Count ? 0 : least, (int)Math.Ceiling(g.MeasureString(textOf(i), fontOf(i), 10000, format).Width) + 2 * pad);
                    look.Cells[i] = new Rectangle(x, shadow, w, height);
                    x += w;
                }
            var card0 = new RectangleF(shadow + 0.5f, shadow + 0.5f, x - shadow - 1, height - 1);
            look.Picture = new Bitmap(x + shadow, height + 2 * shadow, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(look.Picture))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                for (int i = shadow; i > 0; i--)
                    using (var path = Theme.Rounded(RectangleF.Inflate(new RectangleF(card0.X, card0.Y + scale, card0.Width, card0.Height), i - 1, i - 1), 8 * scale + i))
                    using (var b = new SolidBrush(Color.FromArgb(dark ? 7 : 2, Color.Black))) g.FillPath(b, path);
                using (var path = Theme.Rounded(card0, 8 * scale))
                {
                    using (var b = new SolidBrush(card)) g.FillPath(b, path);
                    if (hover >= 0 && hover < n)
                    {
                        g.SetClip(path);
                        using (var b = new SolidBrush(over)) g.FillRectangle(b, look.Cells[hover]);
                        g.ResetClip();
                    }
                    using (var p = new Pen(edge, Math.Max(1, (int)scale))) g.DrawPath(p, path);
                }
                for (int i = 0; i < n; i++)
                {
                    var c = look.Cells[i];
                    if (i > 0)
                        using (var p = new Pen(edge)) g.DrawLine(p, c.X, c.Y + (int)(9 * scale), c.X, c.Bottom - (int)(9 * scale));
                    Color text = SystemInformation.HighContrast && i == hover ? SystemColors.HighlightText
                        : i == 0 ? ink : Theme.Blend(ink, card, i >= words.Count ? 0.38 : 0.12);
                    using (var b = new SolidBrush(text))
                        g.DrawString(textOf(i), fontOf(i), b, new RectangleF(c.X, c.Y, c.Width, c.Height - scale), format);
                }
            }
            return look;
        }
    }

    // Above the word, its left edge over the word's; below when there is no room
    public Point Place(Rectangle word, Rectangle area, float scale)
    {
        int gap = (int)(4 * scale), h = Picture.Height - 2 * Shadow, w = Picture.Width - 2 * Shadow;
        int y = word.Top - gap - h;
        if (y < area.Top) y = word.Bottom + gap;
        int x = Math.Max(area.Left, Math.Min(word.Left - (int)(8 * scale), area.Right - w));
        return new Point(x - Shadow, y - Shadow);
    }
}

// The bar on screen. Never takes the focus, or the app would lose its caret
class ChoiceBar : Form
{
    IList<string> words;
    string extra;
    Color page;
    float scale;
    int hover = -1;
    BarLook look;
    Point at;
    public Action<int> Chosen;   // the index of the cell; words.Count: the extra one

    public ChoiceBar()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        Cursor = Cursors.Hand;
        Text = "KeyFish word variants";   // never shown; tells the bar apart from KeyFish's other small windows (tests\ClickCheck)
    }

    protected override bool ShowWithoutActivation { get { return true; } }

    protected override CreateParams CreateParams
    {
        get { var cp = base.CreateParams; cp.ExStyle |= 0x80000 | 0x80 | 0x8 | 0x08000000; return cp; }   // layered, no taskbar button, topmost, never activated
    }

    Stopwatch shownAt = Stopwatch.StartNew();
    volatile bool visible;
    volatile int left, top, right, bottom;   // read by the mouse hook's thread
    public bool Up { get { return visible; } }
    public bool Has(Point p) { return visible && p.X >= left && p.X < right && p.Y >= top && p.Y < bottom; }

    public void Offer(IList<string> list, string extraCell, Rectangle word, Color color)
    {
        words = list; extra = extraCell; page = color; hover = -1;
        scale = ScaleAt(word);
        Redraw();
        at = look.Place(word, Screen.FromRectangle(word).WorkingArea, scale);
        left = at.X + look.Shadow; top = at.Y + look.Shadow; right = at.X + look.Picture.Width - look.Shadow; bottom = at.Y + look.Picture.Height - look.Shadow;
        Push();
        Native.ShowWindow(Handle, 4);   // SW_SHOWNOACTIVATE
        Native.SetWindowPos(Handle, new IntPtr(-1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);
        visible = true;
        pressed = -1;
        shownAt = Stopwatch.StartNew();
    }

    public void Away()
    {
        if (!visible) return;
        visible = false;
        Native.ShowWindow(Handle, 0);
    }

    [DllImport("user32.dll")] static extern IntPtr MonitorFromRect(ref RECT r, uint flags);
    [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint x, out uint y);
    struct RECT { public int L, T, R, B; }

    static float ScaleAt(Rectangle word)
    {
        try
        {
            var r = new RECT { L = word.Left, T = word.Top, R = word.Right, B = word.Bottom };
            uint x, y;
            if (GetDpiForMonitor(MonitorFromRect(ref r, 2), 0, out x, out y) == 0) return x / 96f;
        }
        catch { }
        return 1;
    }

    void Redraw()
    {
        if (look != null) look.Picture.Dispose();
        look = BarLook.Draw(words, extra, hover, page, scale);
    }

    int CellAt(Point p)
    {
        for (int i = 0; i < look.Cells.Length; i++) if (look.Cells[i].Contains(p)) return i;
        return -1;
    }

    void Hover(int i) { if (i == hover || !visible) return; hover = i; Redraw(); Push(); }
    protected override void OnMouseMove(MouseEventArgs e) { Hover(CellAt(e.Location)); }
    protected override void OnMouseLeave(EventArgs e) { Hover(-1); }

    // Pressed and let go on the same word, and not at once: a click on its way to the text when the bar came up isn't a choice
    int pressed = -1;
    protected override void OnMouseDown(MouseEventArgs e) { pressed = e.Button == MouseButtons.Left && shownAt.ElapsedMilliseconds >= 300 ? CellAt(e.Location) : -1; }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        int i = CellAt(e.Location);
        if (e.Button != MouseButtons.Left || i < 0 || i != pressed) return;
        pressed = -1;
        Away();
        Chosen(i);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x21) { m.Result = new IntPtr(3); return; }   // WM_MOUSEACTIVATE: MA_NOACTIVATE
        base.WndProc(ref m);
    }

    void Push()
    {
        IntPtr screen = Native.GetDC(IntPtr.Zero), mem = Native.CreateCompatibleDC(screen);
        IntPtr bitmap = look.Picture.GetHbitmap(Color.FromArgb(0)), old = Native.SelectObject(mem, bitmap);
        try
        {
            var size = new Native.SIZE { cx = look.Picture.Width, cy = look.Picture.Height };
            var pos = new Native.POINT { x = at.X, y = at.Y };
            var src = new Native.POINT();
            var blend = new Native.BLENDFUNCTION { BlendOp = 0, SourceConstantAlpha = 255, AlphaFormat = 1 };
            Native.UpdateLayeredWindow(Handle, screen, ref pos, ref size, mem, ref src, 0, ref blend, 2);
        }
        finally { Native.SelectObject(mem, old); Native.DeleteObject(bitmap); Native.DeleteDC(mem); Native.ReleaseDC(IntPtr.Zero, screen); }
    }
}

// The bar's work: clicks and keys from KeyboardWatcher's hooks, the reading and the choosing on a thread of its own,
// the bar on the window thread
class WordChoices
{
    readonly KeyboardWatcher watcher;
    readonly SynchronizationContext ui;
    readonly ChoiceBar bar = new ChoiceBar();
    readonly BlockingCollection<Action> work = new BlockingCollection<Action>();
    readonly System.Windows.Forms.Timer watch = new System.Windows.Forms.Timer { Interval = 200 };
    volatile bool on;
    volatile int turn;      // grows with every click, key and turn of the wheel: an answer to an older one is dropped
    Point downAt;
    int downTime;
    bool twice;
    // On the worker only
    string lastWord;
    Rectangle lastBounds;
    Stopwatch lastLook = Stopwatch.StartNew();
    readonly Dictionary<string, string> changed = new Dictionary<string, string>();   // put in place -> what was there: a click on it offers that back. In memory only
    // On the window thread
    CaretWord spot;
    List<string> offered;
    string offeredFrom;     // not null: the first variant is what was there before (KeyFish's fix or a pick in the bar)
    bool offeredFix;        // and it is KeyFish's fix that put the word there: picking the old one is an undo of it
    bool offeredExtra;
    IntPtr window;

    public WordChoices(KeyboardWatcher watcher, SynchronizationContext ui)
    {
        this.watcher = watcher;
        this.ui = ui;
        var handle = bar.Handle;   // made on this thread
        bar.Chosen = Choose;
        watch.Tick += (s, e) => { if (bar.Up && W.GetForegroundWindow() != window) Dismiss(); };
        var worker = new Thread(() =>
        {
            foreach (var job in work.GetConsumingEnumerable())
                try { job(); } catch (Exception ex) { watcher.Note("word choices: " + ex.GetType().Name); }
        }) { IsBackground = true, Name = "word choices" };
        worker.SetApartmentState(ApartmentState.MTA);
        worker.Start();
    }

    public bool On
    {
        get { return on; }
        set
        {
            if (on == value) return;
            on = value;
            if (value) work.Add(() => watcher.Choices("превет", false));   // the word lists load before the first click, not on it
            else ui.Post(_ => Dismiss(), null);
        }
    }

    // Everything remembered about recent words, gone (the session was locked)
    public void Clear() { work.Add(() => { changed.Clear(); lastWord = null; }); ui.Post(_ => { Dismiss(); spot = null; offered = null; offeredFrom = null; offeredFix = false; }, null); }

    void Dismiss() { turn++; watch.Stop(); bar.Away(); }

    // From the keyboard hook: any key the user pressed. Must be quick
    // Also while a click is still being looked at: typing at once after it means no bar for it
    public void Key()
    {
        turn++;
        if (bar.Up) ui.Post(_ => Dismiss(), null);
    }

    // From the mouse hook, every button and the wheel, not moves. Must be quick
    public void Mouse(int msg, Point p, int time)
    {
        if (bar.Has(p)) return;
        if (msg == 0x0201)
        {
            var d = SystemInformation.DoubleClickSize;
            twice = Math.Abs(p.X - downAt.X) <= d.Width && Math.Abs(p.Y - downAt.Y) <= d.Height && unchecked(time - downTime) <= SystemInformation.DoubleClickTime;
            downAt = p; downTime = time;
            turn++;
            if (bar.Up) ui.Post(_ => Dismiss(), null);
        }
        else if (msg == 0x0202)
        {
            var d = SystemInformation.DragSize;
            bool dragged = Math.Abs(p.X - downAt.X) > d.Width || Math.Abs(p.Y - downAt.Y) > d.Height;
            if (on && !twice && !dragged && !Shift()) { int mine = turn; work.Add(() => Look(p, mine, null)); }
        }
        else { turn++; if (bar.Up) ui.Post(_ => Dismiss(), null); }   // another button, the wheel
    }

    static bool Shift() { return (W.GetAsyncKeyState(0x10) & 0x8000) != 0; }

    // After Pause put a variant in place of the word before the caret: the other variants, to pick another with a click
    // failed: called on the window thread when the bar can't be shown there
    public void AfterPause(List<string> others, Action failed)
    {
        if (!on || others.Count == 0) { failed(); return; }
        int mine = turn;
        work.Add(() => { if (!Look(null, mine, others)) ui.Post(_ => failed(), null); });
    }

    // On the worker. others: what Pause had to offer (the word before the caret); null: a click, the word at the caret
    // False: no bar (no word read, nothing to offer)
    bool Look(Point? click, int mine, List<string> others)
    {
        IntPtr hwnd = W.GetForegroundWindow();
        if (!watcher.ChoicesAllowed(hwnd)) { watcher.Note(hwnd, "word choices: not here"); return true; }
        string why = null;
        CaretWord found = null;
        long asked = 0;
        // The app moves its caret a moment after the click, a browser later than others
        for (int attempt = 0; attempt < 3 && found == null; attempt++)
        {
            Thread.Sleep(others != null ? 60 : attempt == 0 ? 120 : 100);
            if (turn != mine || W.GetForegroundWindow() != hwnd) return true;   // another window in front by now: not read
            var clock = Stopwatch.StartNew();
            try { found = TextAtCaret.Find(AutomationElement.FocusedElement, click, out why, others != null); }
            catch (Exception ex) { why = "error " + ex.GetType().Name; }
            asked = clock.ElapsedMilliseconds;
            if (why == "password") break;
        }
        List<string> list = null;
        string from = null;
        bool again = false, right = true, fromFix = false;
        var choosing = Stopwatch.StartNew();
        if (found != null)
        {
            string was;
            if (others != null) list = others.ConvertAll(s => s.Trim()).FindAll(s => s.Length > 0 && s != found.Word);
            else if (changed.TryGetValue(found.Word, out was)) { list = new List<string> { was }; from = was; }
            else if ((from = watcher.TypedBefore(found.Word)) != null) { list = new List<string> { from }; fromFix = true; }
            else
            {
                // A second unhurried click on the same word: it is right, but not the one meant
                again = found.Word == lastWord && found.Bounds == lastBounds && lastLook.ElapsedMilliseconds < 5000;
                list = watcher.Choices(found.Word, again, out right);
            }
            lastWord = found.Word; lastBounds = found.Bounds; lastLook = Stopwatch.StartNew();
            if (list.Count > 3) list.RemoveRange(3, list.Count - 3);
        }
        else lastWord = null;
        watcher.Note(hwnd, "word choices: " + why + (others != null ? ", after Pause" : again ? ", again" : from != null ? ", the fix's word" : "") +
                           (list == null ? "" : ", " + list.Count + " variants in " + choosing.ElapsedMilliseconds + " ms") + ", read in " + asked + " ms");
        if (turn != mine) return true;
        if (list == null || list.Count == 0) return false;
        // Not for a word typed that way on purpose: the one that was there before a fix, or one Pause already went past
        bool extra = others == null && from == null && !right;
        Color page = PageColor.Under(found.Bounds);
        ui.Post(_ =>
        {
            if (turn != mine) return;
            spot = found; offered = list; offeredFrom = from; offeredFix = fromFix; offeredExtra = extra; window = hwnd;
            bar.Offer(list, extra ? L.T("Не исправлять", "Don't correct") : null, found.Bounds, page);
            watch.Start();
        }, null);
        return true;
    }

    void Choose(int i)
    {
        watch.Stop();
        var s = spot; IntPtr hwnd = window;
        if (s == null || offered == null) return;
        int mine = turn;
        if (i >= offered.Count)
        {
            // The word is right as typed: KeyFish leaves it alone from now on, and offers nothing for it
            if (offeredExtra) { watcher.NeverCorrectWord(s.Word); watcher.Note(hwnd, "word choices: put in Never correct"); }
            return;
        }
        string word = offered[i], from = offeredFix ? offeredFrom : null;
        var since = Stopwatch.StartNew();
        work.Add(() =>
        {
            string result = TextAtCaret.Replace(s, word, () => turn != mine || since.ElapsedMilliseconds > 1500 || W.GetForegroundWindow() != hwnd);
            if (result == "replaced")
            {
                changed[word] = s.Word;
                if (changed.Count > 50) changed.Clear();
                // What was typed before KeyFish's fix put back: the fix was wrong, as after an undo. Not so for the
                // user's own earlier pick in the bar taken back
                if (from != null && word == from) watcher.FixWasWrong(from, s.Word);
            }
            watcher.Note(hwnd, "word choices: " + result + ", variant " + (i + 1) + ", " + since.ElapsedMilliseconds + " ms");
        });
    }

    // For tests and pictures: the bar drawn for these words over this page
    public static BarLook Picture(IList<string> words, bool extra, Color page, float scale)
    {
        return BarLook.Draw(words, extra ? L.T("Не исправлять", "Don't correct") : null, -1, page, scale);
    }
}
