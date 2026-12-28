using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

// Watches typing and fixes words typed in the wrong layout or with wrong case
class KeyboardWatcher
{
    class Correction
    {
        public string Original, Replaced;
        public List<string> OriginalWords;
        public int LastWordLength;           // length of the last corrected word on screen
        public int Backspaced;               // how many Backspaces were pressed right after the correction
        public int TerminatorVk;
        public IntPtr OriginalLayout;        // the layout the user typed in, restored on undo
        public IntPtr Hwnd;
        public RecentFix Recent;             // its entry in the tray menu list, dropped on undo
        public string Promote;               // fixed because it was fixed by hand once: kept, it goes to Always correct
    }

    // Recent auto-fixes for the tray menu, newest first. Kept only in memory and only while the option is on
    public class RecentFix
    {
        public string From, To;
        public List<string> Words;           // what goes to "Never correct" if the user picks it
        internal List<Fixed> Lately;         // its words among those fixed lately: dropped with it if it isn't typed
    }

    public volatile bool KeepRecent = true;
    readonly List<RecentFix> recent = new List<RecentFix>();

    public List<RecentFix> Recent { get { lock (sync) return new List<RecentFix>(recent); } }

    public void ClearRecent() { lock (sync) { recent.Clear(); fixedLately.Clear(); } }

    // Why words were left alone, for "Why wasn't it corrected?" in the tray menu: the last five of the last
    // 15 minutes, in memory only. Ordinary words typed right aren't kept, and a word is kept only where it helps put
    // things right (it is in Never correct, or in another layout it reads as a real word); never in a password field
    public class Verdict { public DateTime At; public string App, Word, Reason; }
    readonly List<Verdict> verdicts = new List<Verdict>();
    public List<Verdict> Verdicts
    {
        get
        {
            lock (verdicts)
            {
                verdicts.RemoveAll(v => DateTime.Now - v.At > TimeSpan.FromMinutes(15));
                return new List<Verdict>(verdicts);
            }
        }
    }

    void Explain(IntPtr hwnd, string reason, string word = null)
    {
        string app = W.ProcessName(hwnd);
        lock (verdicts)
        {
            // Every word in an excluded app or a game has the same reason: one line for them, the time moving on
            var top = verdicts.Count > 0 ? verdicts[0] : null;
            if (top != null && top.App == app && top.Reason == reason && top.Word == word) { top.At = DateTime.Now; return; }
            verdicts.Insert(0, new Verdict { At = DateTime.Now, App = app, Word = word, Reason = reason });
            if (verdicts.Count > 5) verdicts.RemoveAt(5);
        }
    }

    // Everything KeyFish remembers about recent typing, gone at once (the session was locked)
    public void ClearMemory()
    {
        lock (sync) { ResetAll(); last = null; erasedKeys = null; eraseSnapshot = null; eraseRec = null; recent.Clear(); fixedLately.Clear(); DropHint(); }
        W.ForgetModifiers();
        ctrlHeld = ctrlLifted = undoOwed = false;
        lock (verdicts) verdicts.Clear();
    }

    // From "Why wasn't it corrected?": take a word out of Never correct, or teach KeyFish to correct it
    public void Unignore(string word) { lock (sync) ignored.Remove(word); }
    public void LearnWord(string word) { lock (sync) { learned.Add(word); learnedOnce.Remove(WordList.Normalize(word)); ignored.Remove(word); } }
    public void Unlearn(string word) { lock (sync) { learned.Remove(word.Trim()); learnedOnce.Remove(WordList.Normalize(word)); } }

    // Words fixed by hand once in this session (with Pause, or erased and typed again in the other layout): corrected
    // for the rest of it, and written to Always correct only when fixed by hand a second time or when the next
    // automatic fix of it is kept, so that one fix made by accident doesn't stay for good (as xneur does).
    // Kept as WordList.Normalize gives them; used under sync
    readonly HashSet<string> learnedOnce = new HashSet<string>();

    void LearnFromFix(string word)
    {
        string w = WordList.Normalize(word);
        if (w.Length == 0) return;
        ignored.Remove(word);
        if (learned.Contains(word)) return;
        if (learnedOnce.Remove(w)) learned.Add(word);
        else learnedOnce.Add(w);
    }

    bool IsLearned(string word) { return learned.Contains(word) || learnedOnce.Contains(WordList.Normalize(word)); }

    // The user picked a fix in the tray menu: its words are never corrected again
    public void NeverCorrect(RecentFix fix)
    {
        lock (sync)
        {
            foreach (string w in fix.Words) AddIgnored(w);
            recent.Remove(fix);
        }
    }

    // The fix is decided before the focus check may have answered: what it adds to the words fixed lately goes
    // with it, so a word typed into a password field isn't kept when the fix is withdrawn (Forget)
    RecentFix Remember(string from, string to, List<string> words)
    {
        var fix = new RecentFix { From = from, To = to, Words = new List<string>(words), Lately = new List<Fixed>() };
        var shown = to.Split(' ');
        if (shown.Length == words.Count)
            for (int i = 0; i < shown.Length; i++)
            {
                var f = new Fixed { Typed = words[i], Shown = shown[i], At = Environment.TickCount };
                fixedLately.Add(f);
                fix.Lately.Add(f);
            }
        if (fixedLately.Count > 20) fixedLately.RemoveRange(0, fixedLately.Count - 20);
        if (!KeepRecent) return fix;   // not listed in the tray, but still known as fixed lately
        recent.Insert(0, fix);
        if (recent.Count > 10) recent.RemoveAt(10);
        return fix;
    }

    // Words fixed lately, in memory only. The user erases such a word (a part of it is enough) or presses Ctrl+Z some
    // keys later, and types it as it was: the fix was wrong. The word stays this time and goes to Never correct, as
    // after an undo right away. Under sync
    internal class Fixed { public string Typed, Shown; public int At; public bool Doubted; }
    readonly List<Fixed> fixedLately = new List<Fixed>();
    const int DoubtMs = 60000;

    // shown: the word on screen the user went back to; null: any fixed in the last 10 seconds
    void Doubt(string shown)
    {
        int now = Environment.TickCount;
        foreach (var f in fixedLately)
            if (!f.Doubted && (shown == null ? now - f.At < 10000 : f.Shown == shown && now - f.At < DoubtMs)) { f.Doubted = true; f.At = now; }
    }

    // begins: typed is only the beginning of a word so far
    bool TypedAgain(string typed, bool begins = false)
    {
        string w = WordList.Normalize(typed);
        if (w.Length == 0) return false;
        foreach (var f in fixedLately)
        {
            if (!f.Doubted || Environment.TickCount - f.At > DoubtMs) continue;
            string was = WordList.Normalize(f.Typed);
            if (begins ? was.StartsWith(w, StringComparison.Ordinal) : was == w) return true;
        }
        return false;
    }

    static string LastWord(string text) { return text.Substring(text.LastIndexOf(' ') + 1); }

    // Double Shift or Caps Lock: the same as the first hotkey (undo a fresh fix, or switch the last word).
    // Raised on the hook thread, so the handler must only pass it on
    public event Action QuickFix;
    public volatile int QuickKey;        // 0 — off, 1 — double Shift, 2 — Caps Lock
    bool shiftClean, capsSwallowed;      // Shift is down with no other key yet; Caps Lock down was swallowed
    int shiftDownAt, lastShiftTap;

    // Watches the quick key; true means the keystroke is swallowed
    bool OnQuickKey(int vk, bool down)
    {
        int mode = QuickKey;
        bool shift = vk == 0x10 || vk == 0xA0 || vk == 0xA1;
        if (mode == 1)
        {
            int now = Environment.TickCount;
            // Shift with Alt, Ctrl or Win held is not a tap of Shift alone: Alt+Shift switches the layout
            bool others = Down(0x11) || Down(0x12) || Down(0x5B) || Down(0x5C);
            if (shift && down && others) { shiftClean = false; lastShiftTap = 0; }
            else if (shift && down) { if (!shiftClean) { shiftClean = true; shiftDownAt = now; } }
            else if (shift)
            {
                // A short tap of Shift alone; two of them in a row fire
                if (shiftClean && now - shiftDownAt < 300)
                {
                    if (lastShiftTap != 0 && now - lastShiftTap < 400) { lastShiftTap = 0; Fire(); }
                    else lastShiftTap = now;
                }
                shiftClean = false;
            }
            else if (down) { shiftClean = false; lastShiftTap = 0; }
        }
        else if (mode == 2 && vk == 0x14)
        {
            // Caps Lock fixes the word; Shift+Caps Lock still turns capitals on and off. In an app KeyFish is turned off
            // in, Caps Lock is Caps Lock
            if (down && !capsSwallowed && Down(0x10)) return false;
            if (down && !capsSwallowed && excluded.Mode(W.GetForegroundWindow()) == AppMode.Off) return false;
            if (down) { if (!capsSwallowed) { capsSwallowed = true; Fire(); } return true; }
            if (capsSwallowed) { capsSwallowed = false; return true; }
        }
        return false;
    }

    void Fire()
    {
        var handler = QuickFix;
        if (handler != null) handler();
    }

    // A recently typed word, kept so it can be corrected after the fact
    class WordRec
    {
        public List<KeyStroke> Keys;
        public string Shown;                 // how the word looks on screen now
        public LayoutTable Layout;           // the layout it was typed in
        public List<LayoutTable> Layouts;    // per key, when the layout was switched mid-word
        public bool Changed;                 // KeyFish has already changed it
        public int TerminatorVk;
        // Ended before a check of the focus came (short words typed quickly). Kept so a word fixed after it can take it
        // along ("jy f ghjuhfvvf" → "он а программа"): that fix waits for a check made after the later word began, which
        // vouches for these too. Nothing else is learned from it
        public bool Unchecked;
        public int FocusSeq;                 // the guard's count of focus changes in the window in front when it ended
    }

    class Job
    {
        public int Backspaces;
        public string Text;
        public int TerminatorVk;
        public bool ToggleCaps;
        public IntPtr Layout;                // not zero: switch the window to this layout afterwards
        public IntPtr Hwnd;
        public WordRec TypoRec;              // not null: check the word for a typo (the space is already typed)
        public LayoutTable TypoLayout;       // with TypoRec: the layout the word is in on screen, once its fix put it in another one
        public bool Explain;                 // with TypoRec: not a word KeyFish knows; if it stays, the menu says why
        public int Serial;                   // keySerial when the typo job was made
        public bool ReleaseCtrl;             // lift the held Ctrl while typing (undo via Ctrl+Z)
        public int CtrlComboVk;              // not 0: send Ctrl + this key (Ctrl is still held after an undo)
        public int VerifyFrom;               // not 0: typed only once a check of the focus made after this time finds no password field
        public bool Expansion;               // a replacement, not a fix: what is counted back if it isn't typed
        public bool Placeholders;            // a replacement with {date}, {time}, {clipboard} or {cursor}: filled in when typed
        public int CaretBack;                // Left presses after typing: the caret goes where {cursor} was
        public int Epoch;                    // focusEpoch when queued: a click since then stops a fix still waiting for a check
        public int FocusSeq = -1;            // a fix: the guard's count of focus changes when it was decided; changed by the time
                                             // it is typed, the focus moved within the window (a script, a touch) and it isn't typed
        public RecentFix Recent;             // the fix as listed in the tray, taken off the list if it isn't typed after all
        public HeldKey[] Replay;             // not null: replay these held keystrokes (batch Batch), nothing else
        public int Batch;
        public int Gen;                      // stuckGen when queued: a job the 3-second rule gave up on is never typed
        public bool Started;                 // under sync: its keys are being sent, too late to give its terminator back
        public int EndShift;                 // how the swallowed Enter or Tab was pressed: 1 — without Shift, 2 — with it; 0 — not known
        public bool OwnsTerminator;          // the key that ended the word was swallowed for this fix (not typed yet)
        public long QueuedAt;                // Stopwatch timestamp when queued: how long the user waited for it (diagnostics)
    }

    public volatile bool Enabled = true;
    public volatile bool UndoWithCtrlZ = true;
    volatile bool ctrlHeld;              // the physical Ctrl key is down
    volatile bool ctrlLifted;            // an undo lifted Ctrl logically while it is still physically held
    // Fixed mistakes (layout, case, typos) and expanded replacements, for statistics and the fish blink
    int correctionCount, expansionCount;
    public int CorrectionCount { get { return Volatile.Read(ref correctionCount); } }
    public int ExpansionCount { get { return Volatile.Read(ref expansionCount); } }
    // Of the corrections, typos fixed; and fixes taken back (Pause, Ctrl+Z): which sound to play
    public int TypoCount { get { return Volatile.Read(ref typoCount); } }
    public int UndoCount { get { return Volatile.Read(ref undoCount); } }
    int typoCount, undoCount;
    volatile bool fixTypos;
    SpellService spell;
    readonly object spellSync = new object();

    public bool FixTypos
    {
        get { return fixTypos; }
        set
        {
            fixTypos = value;
            // Load the dictionaries up front so the first word doesn't wait
            // Windows loads a spell checker on first use: do that now for each installed language, not on the first word
            if (value) ThreadPool.QueueUserWorkItem(_ =>
            {
                foreach (var t in Layouts.All)
                    try { CheckTypo(t.Lang == "ru" ? "превет" : "test", t.Lang); } catch { }
            });
        }
    }

    // Windows spell checker language for each language model
    static readonly Dictionary<string, string> SpellTags = new Dictionary<string, string>
    {
        { "en", "en-US" }, { "ru", "ru-RU" }, { "uk", "uk-UA" }, { "be", "be-BY" }, { "de", "de-DE" }, { "pl", "pl-PL" },
        { "sr-latn", "sr-Latn-RS" }, { "sr-cyrl", "sr-Cyrl-RS" }, { "fr", "fr-FR" }, { "es", "es-ES" }, { "it", "it-IT" }, { "pt", "pt-BR" },
        { "cs", "cs-CZ" }, { "tr", "tr-TR" }, { "bg", "bg-BG" }, { "mk", "mk-MK" }, { "el", "el-GR" }
    };

    TypoFixer typoFixer;

    // layout: the one it was typed in; null: any installed one of the language
    string CheckTypo(string word, string lang, LayoutTable layout = null)
    {
        string tag;
        if (lang == null || !SpellTags.TryGetValue(lang, out tag)) return null;
        if (layout == null) foreach (var t in Layouts.All) if (layout == null && t.Lang == lang) layout = t;
        lock (spellSync)
        {
            if (spell == null) { spell = new SpellService(); typoFixer = new TypoFixer(spell); }
            var model = Detector.Loaded(lang);
            if (TypoFixer.Knows(lang)) return typoFixer.Fix(word.ToLowerInvariant(), tag, model, layout);
            return spell.Fix(word, tag, w => model == null ? 0 : model.Count(w));
        }
    }

    // A click, an arrow, Home or End came after the last letter typed: the caret is where the user put it, maybe in the middle of a word
    public volatile bool ClickedLast;
    // Nothing can be selected: the last thing done was a letter typed, or Pause's own word put in. Ctrl+C then needn't be
    // tried first, and with nothing selected it takes the whole 0.6 s of its wait
    public volatile bool NoSelection;
    // A hotkey is at work: the keys it sends aren't the user's
    public volatile bool HotkeyKeys;

    // What the user may have meant by this word, the likeliest first, in its case. right: it is a right word as it is
    public List<string> Similar(string word, out bool right)
    {
        right = true;
        string script = LayoutTable.ScriptOf(word[0]), lower = word.ToLowerInvariant();
        foreach (var t in Layouts.All)
        {
            string tag;
            if (t.Script != script || !TypoFixer.Knows(t.Lang) || !SpellTags.TryGetValue(t.Lang, out tag)) continue;
            var model = Detector.Load(t.Lang);
            bool all = word.Length > 1 && word == word.ToUpperInvariant(), capital = char.IsUpper(word[0]);
            lock (spellSync)
            {
                if (spell == null) { spell = new SpellService(); typoFixer = new TypoFixer(spell); }
                right = IsIgnored(lower) || (spell.Has(tag) ? spell.IsRight(all ? lower : word, tag) : typoFixer.Right(lower, tag, model));   // without Windows' checker, the built-in lists (as WordChooser)
                return typoFixer.Variants(lower, tag, model, t, 3, true)
                    .ConvertAll(w => all ? w.ToUpperInvariant() : capital ? char.ToUpperInvariant(w[0]) + w.Substring(1) : w);
            }
        }
        return new List<string>();
    }

    // ---------- Word choices (ClickBar.cs) ----------

    WordChooser chooser;
    public Action<int, System.Drawing.Point, int> MouseSeen;   // the bar: every button and the wheel, on the hook thread
    public Action KeySeen;                  // the bar: a key the user pressed, on the hook thread

    public List<string> Choices(string word, bool evenRight)
    {
        bool right;
        return Choices(word, evenRight, out right);
    }

    // Up to three words the user may have meant, in its case; right: it is a right word as it is
    public List<string> Choices(string word, bool evenRight, out bool right)
    {
        lock (spellSync)
        {
            if (spell == null) { spell = new SpellService(); typoFixer = new TypoFixer(spell); }
            if (chooser == null) chooser = new WordChooser(spell, typoFixer, () => Layouts.All) { Ignored = IsIgnored };
            return chooser.For(word, evenRight, 3, out right);
        }
    }

    // Variants are offered where a hotkey may act: not in an app turned off, not in a password field, not while paused
    // or in a full-screen game
    public bool ChoicesAllowed(IntPtr hwnd)
    {
        if (!Enabled || hwnd == IntPtr.Zero || IsOwnWindow(hwnd) || W.HasMoreRights(hwnd)) return false;
        if (QuietFullscreen && IsFullscreen(hwnd)) return false;
        return HotkeyVerdict(hwnd) == HotkeyHere.Yes;
    }

    // What was typed before KeyFish fixed it into this word, in the last 10 minutes; null if it wasn't a fix
    public string TypedBefore(string shown)
    {
        lock (sync)
            for (int i = fixedLately.Count - 1; i >= 0; i--)
            {
                var f = fixedLately[i];
                if (Environment.TickCount - f.At < 600000 && f.Shown == shown && f.Typed != shown) return f.Typed;
            }
        return null;
    }

    // The user put back with the bar what was typed before a fix: the fix was wrong, as after an undo
    public void FixWasWrong(string typed, string shown)
    {
        lock (sync)
        {
            fixedLately.RemoveAll(f => f.Typed == typed && f.Shown == shown);
            IgnoreAfterUndo(typed);
            Interlocked.Increment(ref undoCount);
        }
    }

    // "Don't correct" in the bar: the word is right as it is
    public void NeverCorrectWord(string word) { lock (sync) AddIgnored(word.ToLowerInvariant()); }

    // Typos in a text, fixed the way they are while typing: a word that none of the word lists of its alphabet's
    // installed languages knows, and that the Windows spell checker of one of them fixes with confidence. The case kept
    public string FixTyposIn(string text)
    {
        return System.Text.RegularExpressions.Regex.Replace(text, @"\p{L}{3,}", m =>
        {
            string word = m.Value, lower = word.ToLowerInvariant();
            string script = LayoutTable.ScriptOf(word[0]);
            var langs = new List<string>();
            foreach (var t in Layouts.All)
                if (t.Script == script && t.Lang != null && !langs.Contains(t.Lang)) langs.Add(t.Lang);
            foreach (string lang in langs)
            {
                var model = Detector.Load(lang);
                if (model != null && model.Count(lower) > 0) return word;
            }
            foreach (string lang in langs)
            {
                string fix = CheckTypo(word, lang);
                if (fix == null || fix.Length == 0) continue;
                if (word.ToUpperInvariant() == word && word.Length > 1) return fix.ToUpperInvariant();
                return char.IsUpper(word[0]) ? char.ToUpperInvariant(fix[0]) + fix.Substring(1) : fix;
            }
            return word;
        });
    }

    // The installed keyboard layouts and what each key types in them
    public readonly LayoutSet Layouts = new LayoutSet();

    // Layouts the user typed in, most recent first: breaks ties such as Russian vs Ukrainian
    readonly List<IntPtr> recentLayouts = new List<IntPtr>();

    void UsedLayout(IntPtr hkl)
    {
        recentLayouts.Remove(hkl);
        recentLayouts.Insert(0, hkl);
        if (recentLayouts.Count > 8) recentLayouts.RemoveAt(8);
    }

    // Of these layouts, the one used most recently; -1 if none was used yet
    int MostRecent(IList<LayoutTable> layouts)
    {
        int best = -1, bestPos = int.MaxValue;
        for (int i = 0; i < layouts.Count; i++)
        {
            int pos = recentLayouts.IndexOf(layouts[i].Hkl);
            if (pos >= 0 && pos < bestPos) { bestPos = pos; best = i; }
        }
        return best;
    }

    readonly object sync = new object();
    readonly List<KeyStroke> word = new List<KeyStroke>();
    readonly List<LayoutTable> wordLayouts = new List<LayoutTable>();
    readonly HashSet<IntPtr> unknownLayouts = new HashSet<IntPtr>();   // diagnostics: written once each
    bool overflow;                       // the word had more than 40 keys: not all of them are in `word`   // the layout each key of the word was typed in

    // A word the user erased whole, kept for a while: typed again with the same keys in a layout of another alphabet,
    // it is a manual layout fix, and KeyFish learns it like a fix made with Pause
    List<KeyStroke> erasedKeys, eraseSnapshot;
    List<LayoutTable> erasedLayouts, eraseSnapshotLayouts;
    int erasedAt, eraseCount;
    WordRec eraseRec;
    bool partial;                        // the word didn't start at a word start (Backspace went into earlier text)
    readonly List<WordRec> history = new List<WordRec>();
    IntPtr wordHwnd;
    string context;                      // language of the previous word, or null if unknown
    Correction last;                     // the last correction; Pause can undo it
    readonly WordList ignored;           // words whose correction was undone or erased
    readonly WordList learned;           // words the user fixed manually with Pause
    bool pending;                        // a correction is still being typed
    int pendingSince;
    int keySerial;                       // counts keys typed: whether anything was typed since
    long lastKeyAt;                      // when the hook last saw a key (Stopwatch)

    void SetPending() { pending = true; pendingSince = Environment.TickCount; noJobs = false; }
    readonly List<HeldKey> heldDuringPending = new List<HeldKey>();
    // Held keys are replayed while pending stays on: a key pressed meanwhile would otherwise get in ahead of them
    // ("привте"). pending ends once the hook has seen the last of them; keys pressed meanwhile are held and replayed
    // next. All under sync
    int replayLeft;                      // replayed key presses the hook hasn't seen yet
    int replayInsertAt;                  // replayed keys held again (a correction came first) go here, before newer ones
    bool noJobs = true;                  // no correction is queued or being typed

    // Replays what was held, or ends pending if nothing was
    // pending ends only once both are through: the hook has seen every replayed key, and the SendInput that sends them
    // has returned. Ended by the hook alone, a key pressed right then could reach the app ahead of the last replayed
    // one ("уапл" for "упал" when typing fast); the next batch, sent from another thread, could overtake this one
    bool replaying;                      // a batch is being sent: its SendInput hasn't returned yet
    int replayBatch;                     // the batch being sent; one given up as stuck no longer counts

    bool undoOwed;                       // Ctrl+Z came while the fix was being typed: undone first, before keys held after it

    void StartReplay()
    {
        if (replaying) return;           // the batch on its way starts the next one when it is through
        if (undoOwed)
        {
            undoOwed = false;
            bool was = pending;
            pending = false;
            if (StartUndo(true)) { if (ctrlHeld) ctrlLifted = true; return; }   // the keys held after it are replayed after the undo
            pending = was;
        }
        if (heldDuringPending.Count == 0) { pending = false; replayLeft = 0; return; }
        var keys = heldDuringPending.ToArray();
        heldDuringPending.Clear();
        pending = true;
        pendingSince = Environment.TickCount;
        replayLeft = keys.Length;
        replayInsertAt = 0;
        replaying = true;
        // Sent by the worker, the one thread that sends KeyFish's input: in order with the fixes, and not behind whatever
        // else the thread pool is busy with
        jobs.Add(new Job { Replay = keys, Batch = ++replayBatch, Gen = stuckGen });
    }

    void Replay(Job job)
    {
        lock (sync)
        {
            if (job.Started) return;   // given back already by the 3-second rule
            job.Started = true;
        }
        try { W.SendHeld(job.Replay); } catch { }
        lock (sync)
        {
            if (job.Batch != replayBatch) return;
            // SendInput returns once every low-level hook has had the keys. Some not counted off means another program's
            // hook ahead of KeyFish's took them (a remapping tool): waiting for them would hold all typing for 3 seconds
            if (replayLeft != 0)
            {
                if (diagnose) Diagnose(W.GetForegroundWindow(), replayLeft + " replayed keys never reached the hook");
                replayLeft = 0;
            }
            replaying = false;
            if (noJobs) StartReplay();
        }
    }

    // Raised by the 3-second rule: the jobs queued before it are dropped, not typed late over newer text
    int stuckGen;
    volatile Job running;                // the job the worker is on
    readonly BlockingCollection<Job> jobs = new BlockingCollection<Job>();

    // How many Backspaces erase this text: one per character, an emoji (two UTF-16 units) is one, and a line break that
    // KeyFish types as Shift+Enter is one
    internal static int Steps(string text)
    {
        int n = 0;
        for (int i = 0; i < text.Length; i++)
        {
            if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1])) i++;
            else if (text[i] == '\r') continue;
            n++;
        }
        return n;
    }

    // Under sync. The fix just made (last) goes with its job, to be taken off the tray's list if it isn't typed
    // fix: the job types the fix just made (last), and is to take it off the tray's list if it isn't typed after all.
    // Other jobs (a switch while typing, a typo check, a resent Ctrl combination) leave the earlier fix alone
    int endShift;   // how the key that ended the word was pressed (Job.EndShift); under sync

    void Queue(Job job, bool fix = false)
    {
        job.Epoch = focusEpoch;
        job.Gen = stuckGen;
        job.QueuedAt = Stopwatch.GetTimestamp();
        job.EndShift = fix && (job.TerminatorVk == 0x0D || job.TerminatorVk == 0x09) ? endShift : 0;   // a space or a switch within a word: never
        job.OwnsTerminator = fix;   // a fix of the word just ended holds its space or Enter; an undo or a typo comes after it
        if (fix && last != null) job.Recent = last.Recent;
        if (fix && guard != null) job.FocusSeq = guard.FocusChanges;
        jobs.Add(job);
    }

    // The files below are re-read on the file thread (see FileQueue), never in the keyboard hook
    readonly string replacementsPath;
    volatile Dictionary<string, string> replacements = new Dictionary<string, string>();
    DateTime replacementsStamp;

    readonly string exclusionsPath;
    volatile AppRules excluded = new AppRules();
    DateTime exclusionsStamp;
    readonly System.Threading.Timer reloadTimer;

    // Keep the delegates in fields, otherwise the GC collects them while the hook is still alive
    readonly W.HookProc keyboardProc, mouseProc;
    IntPtr keyboardHook, mouseHook;
    volatile int lastHookEvent = Environment.TickCount;   // when either hook was last called
    int lastReinstall;

    public KeyboardWatcher(string exclusionsFile, string ignoredFile, string replacementsFile, string learnedFile)
    {
        exclusionsPath = exclusionsFile;
        replacementsPath = replacementsFile;
        diagnosePath = Path.Combine(Path.GetDirectoryName(exclusionsFile), "debug-log.txt");
        noAutoPath = Path.Combine(Path.GetDirectoryName(exclusionsFile), "no-auto-layouts.txt");
        ignored = new WordList(ignoredFile);
        learned = new WordList(learnedFile);
        ReloadFiles();
        reloadTimer = new System.Threading.Timer(_ => FileQueue.Run(ReloadFiles), null, 2000, 2000);
        keyboardProc = KeyboardHook;
        mouseProc = MouseHook;

        try { guard = new PasswordGuardClient(); }
        catch (Exception ex) { CrashLog.Write("the password-field check couldn't start", ex); }   // nothing is corrected then, and the fish is grey
        // Above normal: while it waits its turn behind a busy computer's other work, the hook holds every key typed
        new Thread(Worker) { IsBackground = true, Priority = ThreadPriority.AboveNormal }.Start();
        // The spell check on a thread of its own: Windows loading a dictionary takes a while, and a fix of the layout
        // queued meanwhile doesn't wait for it
        new Thread(TypoWorker) { IsBackground = true }.Start();
        // Above the rest of KeyFish: Windows drops a low-level hook that answers too slowly, and a busy computer is
        // when that happens
        new Thread(() =>
        {
            InstallHooks();
            var watchdog = new System.Windows.Forms.Timer { Interval = 2000 };
            // An error must not leave this thread: WinForms would show its error window here, and the hooks would stop
            watchdog.Tick += (s, e) => { try { CheckHooks(); } catch (Exception ex) { CrashLog.Write("error", ex); } };
            watchdog.Start();
            Application.Run();
        }) { IsBackground = true, Priority = ThreadPriority.Highest }.Start();
    }

    void InstallHooks()
    {
        if (keyboardHook != IntPtr.Zero) W.UnhookWindowsHookEx(keyboardHook);
        if (mouseHook != IntPtr.Zero) W.UnhookWindowsHookEx(mouseHook);
        IntPtr mod = W.GetModuleHandle(null);
        keyboardHook = W.SetWindowsHookEx(W.WH_KEYBOARD_LL, keyboardProc, mod, 0);
        int keyboardError = Marshal.GetLastWin32Error();
        mouseHook = W.SetWindowsHookEx(W.WH_MOUSE_LL, mouseProc, mod, 0);
        int mouseError = Marshal.GetLastWin32Error();
        if (diagnose && (keyboardHook == IntPtr.Zero || mouseHook == IntPtr.Zero))
            WriteDiagnostics("hooks not installed: keyboard error " + (keyboardHook == IntPtr.Zero ? keyboardError : 0) +
                             ", mouse error " + (mouseHook == IntPtr.Zero ? mouseError : 0));
    }

    // Windows silently removes a low-level hook that once answered too slowly (LowLevelHooksTimeout), and KeyFish
    // would quietly stop working. Input the system registered that never reached the hooks means they are gone,
    // so they are installed again. A false alarm (touch input, say) only reinstalls hooks that still work
    void CheckHooks()
    {
        var info = new W.LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf(typeof(W.LASTINPUTINFO)) };
        if (!W.GetLastInputInfo(ref info)) return;
        int seen = (int)info.dwTime;
        if (diagnose) perf.Tick(this);
        // The password check replaced if it has grown (see PasswordGuardClient.RecycleIfGrown); off this thread, which
        // must stay free for the hooks
        var g = guard;
        if (g != null)
        {
            int idle = Environment.TickCount - seen;
            ThreadPool.QueueUserWorkItem(_ => { string line = g.RecycleIfGrown(idle); if (line != null && diagnose) WriteDiagnostics(line); });
        }
        bool missing =keyboardHook == IntPtr.Zero || mouseHook == IntPtr.Zero;
        bool lost = missing || probeFailed || seen - lastHookEvent > 1000;
        if (!lost || Environment.TickCount - lastReinstall < 10000) return;
        // Input that never reached the hooks may be touch or a pen, which they don't see. Before starting over (which
        // forgets the word and stops a fix on its way), a key of KeyFish's own is sent past the hook: seen, it works
        if (!missing && !probeFailed)
        {
            if (Interlocked.CompareExchange(ref probing, 1, 0) != 0) return;
            probeSeen = false;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    W.SendProbe();                         // seen, the hook has noted the time itself
                    if (!probeSeen) probeFailed = true;    // the next look reinstalls them
                }
                catch { probeFailed = true; }
                finally { Volatile.Write(ref probing, 0); }
            });
            return;
        }
        probeFailed = false;
        lastReinstall = Environment.TickCount;
        if (diagnose)
            WriteDiagnostics("hooks reinstalled: " + (missing ? "one wasn't installed" :
                             "Windows registered input " + (seen - lastHookEvent) + " ms after the hooks were last called, and a key sent past them didn't reach them"));
        lastHookEvent = seen;   // this input is accounted for: only newer missed input counts next time
        // Keys may have gone by unseen: what was being typed, and where, isn't known any more
        lock (sync) { ResetAll(); erasedKeys = null; last = null; focusEpoch++; }
        InstallHooks();
    }

    int probing;
    volatile bool probeSeen, probeFailed;

    // Called on the hook thread for every key and mouse click: KeyFish's tray icon wakes up to look at the layout
    // (it is switched with keys, or by clicking the taskbar). Must be quick and must not throw
    public Action Activity;

    void Notify()
    {
        var a = Activity;
        if (a != null) try { a(); } catch { }
    }

    // The last left-button press, for telling a selection (double click, drag, Shift+click) from a click that only moves the caret
    W.PT downAt;
    int downTime;

    IntPtr MouseHook(int code, IntPtr wParam, IntPtr lParam)
    {
        lastHookEvent = Environment.TickCount;
        // An error leaving a hook ends KeyFish at once: it is noted and the click goes on
        try { OnMouse(code, wParam, lParam); }
        catch (Exception ex) { Failed("the mouse hook", ex); }
        return W.CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
    }

    void OnMouse(int code, IntPtr wParam, IntPtr lParam)
    {
        int msg = wParam.ToInt32();
        var seen = MouseSeen;
        if (code >= 0 && msg != 0x0200 && seen != null)
            try { seen(msg, new System.Drawing.Point(Marshal.ReadInt32(lParam, 0), Marshal.ReadInt32(lParam, 4)), Marshal.ReadInt32(lParam, 16)); } catch { }
        if (code >= 0 && (msg == 0x0201 || msg == 0x0202))
        {
            var pt = new W.PT { X = Marshal.ReadInt32(lParam, 0), Y = Marshal.ReadInt32(lParam, 4) };
            int time = Marshal.ReadInt32(lParam, 16);
            var size = SystemInformation.DoubleClickSize;
            var drag = SystemInformation.DragSize;
            bool near = Math.Abs(pt.X - downAt.X) <= size.Width / 2 && Math.Abs(pt.Y - downAt.Y) <= size.Height / 2;
            bool selects = msg == 0x0201
                ? (Down(0x10) || (near && unchecked(time - downTime) <= SystemInformation.DoubleClickTime))
                : (Math.Abs(pt.X - downAt.X) > drag.Width || Math.Abs(pt.Y - downAt.Y) > drag.Height);
            if (msg == 0x0201) { downAt = pt; downTime = time; }
            lock (sync)
            {
                if (msg == 0x0201 || selects) { selectionSerial = selects ? keySerial : -1; selectedAll = false; }
            }
        }
        if (code >= 0 && (msg == 0x0201 || msg == 0x0204 || msg == 0x0207)) // L/R/M button down
        {
            Notify();
            lastShiftTap = 0;
            ClickedLast = msg == 0x0201;
            NoSelection = false;
            // A click may move the caret, so what is being typed starts over. A click in another window (the fix's
            // notification, the taskbar) leaves the caret where it was: the last fix can still be taken back there
            var at = new W.PT { X = Marshal.ReadInt32(lParam, 0), Y = Marshal.ReadInt32(lParam, 4) };
            IntPtr clicked = W.GetAncestor(W.WindowFromPoint(at), 2);   // GA_ROOT
            lock (sync)
            {
                Dropped(clicked, "mouse click");
                focusEpoch++;
                DropHint();
                ResetAll();
                erasedKeys = null;
                if (last != null && clicked == last.Hwnd) last = null;
            }
        }
    }

    IntPtr KeyboardHook(int code, IntPtr wParam, IntPtr lParam)
    {
        lastHookEvent = Environment.TickCount;
        if (code >= 0)
        {
            bool timed = diagnose;
            long started = timed ? Stopwatch.GetTimestamp() : 0;
            // How long the key waited before Windows handed it to the hook (the hook thread was busy or starved):
            // that wait counts towards the timeout after which Windows quietly removes the hook
            // Input KeyFish sends itself comes without a time (0): not late
            int pressed = timed ? Marshal.ReadInt32(lParam, 12) : 0;
            int late = pressed != 0 ? Environment.TickCount - pressed : 0;
            bool swallow = OnHookKey(wParam, lParam);
            if (timed)
            {
                long elapsed = Stopwatch.GetTimestamp() - started;
                perf.Hook(elapsed, late);
                double ms = elapsed * 1000.0 / Stopwatch.Frequency;
                if (ms >= 50 || late >= 200)
                    WriteDiagnostics(string.Format(CultureInfo.InvariantCulture, "{0}: the key reached the hook {1} ms after it was pressed and took {2:0.0} ms",
                                                   ms >= 50 ? "slow hook" : "late hook", late, ms));
            }
            if (swallow) return (IntPtr)1;
        }
        return W.CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
    }

    // True: the key is swallowed
    bool OnHookKey(IntPtr wParam, IntPtr lParam)
    {
        {
            Notify();
            // The fields are read in place: copying the structure would allocate on every key, down and up
            var k = new W.KBDLLHOOKSTRUCT
            {
                vkCode = (uint)Marshal.ReadInt32(lParam, 0),
                scanCode = (uint)Marshal.ReadInt32(lParam, 4),
                flags = (uint)Marshal.ReadInt32(lParam, 8),
                dwExtraInfo = IntPtr.Size == 8 ? new UIntPtr((ulong)Marshal.ReadInt64(lParam, 16)) : new UIntPtr((uint)Marshal.ReadInt32(lParam, 16))
            };
            int msg = wParam.ToInt32();
            bool down = msg == 0x0100 || msg == 0x0104; // WM_KEYDOWN, WM_SYSKEYDOWN
            // Track the physical Ctrl key: undo via Ctrl+Z releases it logically and must know whether to press it back
            // Scan code 0x21D is the fake left Ctrl Windows emits itself when the layout switches (as with AltGr);
            // it is not the user's key, so it must not count as releasing Ctrl
            if (k.dwExtraInfo != W.Marker && k.scanCode != 0x21D && (k.vkCode == 0x11 || k.vkCode == 0xA2 || k.vkCode == 0xA3))
            {
                ctrlHeld = down;
                if (!down) ctrlLifted = false;
            }
            // The modifiers the user holds, as only the hook can tell: a fix lifts them while it types, and the state
            // Windows keeps then says they are up
            if (k.dwExtraInfo != W.Marker && k.scanCode != 0x21D)
            {
                if (down && !pending && !ctrlLifted && running == null) W.SyncModifiers();
                W.NoteModifier((int)k.vkCode, down);
            }
            // KeyFish's own key that checks the hook is alive (CheckHooks): no app gets it
            if (k.dwExtraInfo == W.ProbeMarker) { probeSeen = true; return true; }
            if (k.dwExtraInfo != W.Marker && QuickKey != 0)
            {
                bool swallowQuick;
                try { swallowQuick = OnQuickKey((int)k.vkCode, down); }
                catch (Exception ex) { swallowQuick = false; Failed("the quick key", ex); }
                if (swallowQuick) return true;
            }
            if (down && k.dwExtraInfo != W.Marker)
            {
                if (diagnose) NoteSource(k, Marshal.ReadInt32(lParam, 12));
                bool swallow;
                try { swallow = OnKey((int)k.vkCode, (int)k.scanCode, (k.flags & 1) != 0, k.dwExtraInfo == W.ReplayMarker); }   // LLKHF_EXTENDED
                catch (Exception ex) { swallow = false; Failed("the keyboard hook", ex); }
                if (swallow) return true;
            }
        }
        return false;
    }

    // Diagnostics: where the keys of a word came from. Another program that takes keys and sends them again shows up here
    // as keys that come twice. Counts only, never which keys
    int sentKeys, twiceKeys, lastSourceVk, lastSourceAt;
    string senders = "";

    void NoteSource(W.KBDLLHOOKSTRUCT k, int time)
    {
        lock (sync)
        {
            if (IsModifier((int)k.vkCode) || IsMedia((int)k.vkCode)) return;
            if (word.Count == 0) { sentKeys = twiceKeys = 0; senders = ""; }
            int now = Environment.TickCount;
            if ((k.flags & 0x10) != 0)   // LLKHF_INJECTED: sent by a program
            {
                sentKeys++;
                string mark = (k.scanCode == 0 ? "no scan code" : "scan code") + " mark " + k.dwExtraInfo.ToUInt64().ToString("X") + (time == 0 ? " no time" : "");
                if (senders.IndexOf(mark, StringComparison.Ordinal) < 0 && senders.Length < 200) senders += (senders.Length > 0 ? ", " : "") + mark;
            }
            if (lastSourceVk == (int)k.vkCode && now - lastSourceAt < 45) twiceKeys++;
            lastSourceVk = (int)k.vkCode;
            lastSourceAt = now;
        }
    }

    // Volume and player keys: they type nothing and the caret stays, so the word goes on. Their scan codes are those of
    // letters (volume down is C's), and a word with the volume turned in the middle had letters nobody typed
    static bool IsMedia(int vk) { return vk >= 0xAD && vk <= 0xB3; }

    static bool IsModifier(int vk)
    {
        return (vk >= 0x10 && vk <= 0x12) || (vk >= 0xA0 && vk <= 0xA5) || vk == 0x5B || vk == 0x5C || vk == 0x14;
    }

    static bool Down(int vk) { return (W.GetAsyncKeyState(vk) & 0x8000) != 0; }

    // extended: an extended key (the arrows and Insert/Delete/Home/End beside the letters, not on the numpad)
    // replay: a key held back during a correction, replayed now
    bool OnKey(int vk, int scan, bool extended = false, bool replay = false)
    {
        lock (sync)
        {
            if (!replay || replayLeft == 0 || vk == 0x13 || IsModifier(vk) || IsMedia(vk)) return OnKeyCore(vk, scan, extended, false);
            replayLeft--;
            bool swallow;
            // Once a key of this batch was held again, the rest of it follows that key, not passes it
            if (noJobs && replayInsertAt == 0) swallow = OnKeyCore(vk, scan, extended, true);
            else
            {
                // A correction was queued after it was held (a replayed space ended a word): back in the queue, in its place
                keySerial++;
                // Its modifiers as replayed (sent along with it), not as the user holds them now: Held() would drop the
                // Shift of a replayed capital ("M" typed again as "m")
                heldDuringPending.Insert(Math.Min(replayInsertAt++, heldDuringPending.Count), new HeldKey { Vk = vk, Scan = scan, Extended = extended,
                    Shift = Down(0x10), Ctrl = Down(0x11), Alt = Down(0x12), Win = Down(0x5B) || Down(0x5C) });
                swallow = true;
            }
            if (replayLeft == 0 && noJobs && !replaying) StartReplay();
            return swallow;
        }
    }

    // A key a job swallowed, given back as typed: a space, Enter, Tab, or a letter that went with Ctrl
    static HeldKey Given(int vk, bool ctrl, bool shift = false)
    {
        return new HeldKey { Vk = vk, Scan = (int)W.MapVirtualKeyEx((uint)vk, 0, IntPtr.Zero), Ctrl = ctrl, Shift = shift };
    }

    // The modifiers as the user holds them, as the hook saw them: a key is held back while a fix types, and the fix lets
    // go of the user's Shift for its own keys, so Windows' state then says up ("ОМС" was replayed as "омс")
    HeldKey Held(int vk, int scan, bool extended)
    {
        // AltGr (right Alt in many layouts) is Ctrl+Alt to Windows, and its Ctrl is a fake key the hook leaves out: it
        // counts here, or a Polish ą replayed after AltGr was let go of would go as Alt+A
        bool altGr = W.HookHolds(0x20) && Down(0x11);
        return new HeldKey { Vk = vk, Scan = scan, Extended = extended, Shift = W.HookHolds(W.ShiftKeys),
                             Ctrl = W.HookHolds(W.CtrlKeys) || altGr, Alt = W.HookHolds(W.AltKeys), Win = W.HookHolds(W.WinKeys) };
    }

    bool OnKeyCore(int vk, int scan, bool extended, bool replayed)
    {
        lock (sync)
        {
            if (vk == 0x13 || IsModifier(vk) || IsMedia(vk)) return false; // Pause is undo; modifiers and the volume don't touch the word
            keySerial++;
            lastKeyAt = Stopwatch.GetTimestamp();
            DropHint();
            if (!HotkeyKeys)
            {
                ClickedLast = vk >= 0x21 && vk <= 0x28;
                NoSelection = (vk == 0x08 || vk == 0x20 || (vk >= 0x30 && vk <= 0x5A) || (vk >= 0xBA && vk <= 0xE2)) && !Down(0x11) && !Down(0x12) && !Down(0x5B) && !Down(0x5C);
                var key = KeySeen;
                if (key != null) try { key(); } catch { }
            }

            // A correction that hasn't finished in 3 seconds is stuck (its thread failed): stop holding keystrokes,
            // give back the ones held so far, rather than swallow all typing until KeyFish is closed
            if (pending && Environment.TickCount - pendingSince > 3000)
            {
                pending = undoOwed = false;
                replayLeft = 0;
                replaying = false;
                replayBatch++;   // a batch still on its way no longer counts
                noJobs = true;
                // The jobs queued so far are dropped (Execute checks stuckGen): typed late, their Backspaces would erase
                // what is typed from now on. What they swallowed goes back first, in the order it was typed: a word's
                // space or Enter, a key resent with Ctrl, keys still waiting to be replayed
                var stuck = new List<HeldKey>();
                var all = new List<Job>();
                var r = running;
                if (r != null) all.Add(r);
                all.AddRange(jobs.ToArray());
                foreach (var job in all)
                {
                    if (job.Gen != stuckGen || job.Started) continue;
                    job.Started = true;   // and never sent now
                    if (job.Replay != null) stuck.AddRange(job.Replay);
                    else if (job.CtrlComboVk != 0) stuck.Add(Given(job.CtrlComboVk, true));
                    else if (job.TerminatorVk != 0 && job.OwnsTerminator) stuck.Add(Given(job.TerminatorVk, false, job.EndShift == 2));   // Shift+Enter stays Shift+Enter
                }
                stuckGen++;
                stuck.AddRange(heldDuringPending);
                heldDuringPending.Clear();
                if (diagnose) Diagnose(W.GetForegroundWindow(), "correction stuck for " + (Environment.TickCount - pendingSince) + " ms: " + stuck.Count + " held keys given back");
                if (stuck.Count > 0) ThreadPool.QueueUserWorkItem(_ => { try { W.SendHeld(stuck); } catch { } });
            }

            // Undo via Ctrl+Z lifted Ctrl while the user still holds it: this key must arrive with Ctrl,
            // so it is swallowed and sent again together with Ctrl (holding Ctrl and pressing Z twice).
            // Jobs run in order, so even during the undo itself this lands right after it
            if (ctrlLifted && ctrlHeld)
            {
                ctrlLifted = false;
                SetPending();
                Queue(new Job { CtrlComboVk = vk });
                return true;
            }

            if (pending && !replayed)
            {
                // Ctrl+Z while the fix is still being typed (Notepad takes it a key at a time): the undo of that fix once
                // it is through. Replayed later as a plain Ctrl+Z, it would reach the app, whose own undo takes back
                // all the text typed
                if (vk == 0x5A && UndoWithCtrlZ && !undoOwed && heldDuringPending.Count == 0 && last != null && last.Backspaced == 0 &&
                    W.HookHolds(W.CtrlKeys) && !W.HookHolds(W.ShiftKeys | W.AltKeys | W.WinKeys))
                {
                    undoOwed = true;
                    return true;
                }
                // While a correction is being typed, hold keystrokes back and replay them afterwards,
                // with the modifiers held right now: by the replay the user may have let go of Shift
                heldDuringPending.Add(Held(vk, scan, extended));
                return true;
            }

            if (passwordFocused) RequestFocusCheck(); // re-check: focus may have left the password field
            if (!Enabled || passwordFocused)
            {
                // Each key starts the word over, so the word end is where it shows
                if (diagnose && (vk == 0x20 || vk == 0x0D || vk == 0x09))
                    Diagnose(W.GetForegroundWindow(), !Enabled ? "skipped: correction is off" : "skipped: a password field has the focus");
                ResetAll(); last = null; return false;
            }

            bool ctrl = Down(0x11);
            if (vk == 0x08 && last != null && last.TerminatorVk == 0x0D) last = null;
            if (vk == 0x08 && word.Count == 0 && last != null && !Down(0x12))
            {
                // The fresh correction is being erased: erasing the whole word means it shouldn't have been corrected
                last.Backspaced++;
                if (last.Backspaced == 2) Doubt(LastWord(last.Replaced));   // past the space, into the word
                if (ctrl || last.Backspaced >= last.LastWordLength + 1) Reject();
                history.Clear();
                partial = true;
                return false;
            }

            // The first Ctrl+Z right after an auto-fix undoes the fix (like Pause) and is swallowed;
            // any later Ctrl+Z reaches the app and undoes text as usual
            if (vk == 0x5A && ctrl && UndoWithCtrlZ && last != null && last.Backspaced == 0 &&
                !Down(0x10) && !Down(0x12) && !Down(0x5B) && !Down(0x5C) && StartUndo(true))
            {
                ctrlLifted = true;
                return true;
            }
            // Ctrl+Z some keys later is the app's own, but the fix may be what it takes back
            if (vk == 0x5A && ctrl && !Down(0x12)) Doubt(null);
            // Typing goes on after a fix: it is kept
            if (last != null && last.Promote != null) LearnFromFix(last.Promote);
            last = null;

            IntPtr hwnd = W.GetForegroundWindow();
            // VK_PACKET: a character sent as such (AutoHotkey's {Text}, some remote desktops), its code in place of the scan
            // code. No key of the layout: the word is no longer what the keys say
            if (vk == 0xE7) { Dropped(hwnd, "a character sent as text"); ResetAll(); return false; }
            IntPtr hkl = W.LayoutHkl(hwnd);
            var layout = Layouts.Get(hkl);
            // Input injected without a scan code (some tools, our tests): work it out from the virtual key
            if (scan == 0) scan = (int)W.MapVirtualKeyEx((uint)vk, 0, hkl);
            bool shift = Down(0x10), caps = (W.GetKeyState(0x14) & 1) != 0;
            // Diagnostics: Windows' Shift and the one the hook saw pressed disagree (a capital typed as a small letter once)
            if (diagnose && shift != W.HookShift && vk >= 0x41 && vk <= 0x5A)
                Diagnose(hwnd, "Shift: " + (shift ? "down" : "up") + " for Windows, " + (W.HookShift ? "down" : "up") + " for the hook" + (pending ? ", fix pending" : ""));

            // AltGr (right Alt, which Windows reports as Ctrl+Alt) types letters in many layouts: Polish ą, ł, ę…
            bool altGr = Down(0xA5) || (ctrl && Down(0x12));
            bool typesChar = layout != null && LayoutTable.IsTypingKey(scan) && !(vk >= 0xA6 && vk <= 0xB7) && vk != 0x6F &&   // browser and launch keys have letters' scan codes too; the numpad / has the scan code of "." in Russian
                             (layout.CharFor(scan, shift, caps, altGr) != '\0' || layout.DeadFor(scan, shift, caps, altGr) != '\0');
            // Win+Space switches the layout (Windows 10 and 11): the word goes on, like after Alt+Shift
            if (vk == 0x20 && (Down(0x5B) || Down(0x5C)) && !ctrl && !Down(0x12)) return false;
            if (!(altGr && typesChar) && (ctrl || Down(0x12) || Down(0x5B) || Down(0x5C)))
            {
                Dropped(hwnd, "Ctrl, Alt or Win held");
                // Ctrl+Backspace erases a word: the one being typed, then the one before it
                string before = vk != 0x08 ? null : history.Count > 0 ? history[history.Count - 1].Shown : wordBefore;
                if (before != null && word.Count == 0) { Doubt(before); before = null; }
                ResetAll();
                wordBefore = before;
                // Ctrl+A selects everything, Ctrl+Shift with an arrow, Home or End whole words or lines: a Backspace right
                // after it erases them, and the next word starts clean
                bool plainCtrl = ctrl && !Down(0x12) && !Down(0x5B) && !Down(0x5C);
                selectionSerial = plainCtrl && ((vk == 0x41 && !shift) || (shift && vk >= 0x21 && vk <= 0x28)) ? keySerial : -1;
                selectedAll = vk == 0x41;
                return false;
            }

            if (hwnd != wordHwnd) { Dropped(wordHwnd, "typing went on in another window"); ResetAll(); wordHwnd = hwnd; context = null; erasedKeys = null; }
            // A layout KeyFish has no table for: its letters are not seen as letters at all, so no word ever ends
            if (layout == null && diagnose && vk >= 0x41 && vk <= 0x5A && unknownLayouts.Add(hkl))
                Diagnose(hwnd, "layout not recognised: HKL " + hkl.ToInt64().ToString("X8"));

            if (vk == 0x08 && selectionSerial == keySerial - 1)
            {
                // A selection of whole words erased: the caret is at a word's start (with everything selected, nothing is
                // left before it at all)
                ResetAll();
                if (selectedAll) context = null;
                erasedKeys = null;
                return false;
            }
            if (vk == 0x08)
            {
                if (word.Count > 0)
                {
                    // The whole word may be on its way out: remember it as it was
                    if (eraseSnapshot == null) { eraseSnapshot = new List<KeyStroke>(word); eraseSnapshotLayouts = new List<LayoutTable>(wordLayouts); }
                    RemoveLastKey();
                    if (word.Count == 0 && switchedEarly) EarlyErased(hwnd);
                    else if (word.Count == 0) Erased(eraseSnapshot, eraseSnapshotLayouts);
                }
                else
                {
                    // Erasing back over finished words: where each of them began is known, so a Backspace that stops right
                    // there leaves the caret at a word's start, and the next word is checked as any other
                    if (eraseStops == null)
                    {
                        eraseStops = new List<int>();
                        eraseWords = new List<string>();
                        int sum = 0;
                        for (int i = history.Count - 1; i >= 0 && history[i].TerminatorVk == 0x20; i--)
                        {
                            sum += Steps(history[i].Shown) + 1;
                            eraseStops.Add(sum);
                            eraseWords.Add(history[i].Shown);
                        }
                        erasedChars = 0;
                    }
                    bool atWordStart = eraseStops.Contains(++erasedChars);
                    // The space and a letter before it: into that word
                    for (int i = 0; i < eraseStops.Count; i++) if (erasedChars == (i == 0 ? 0 : eraseStops[i - 1]) + 2) Doubt(eraseWords[i]);
                    // A finished word and the space after it, erased letter by letter
                    var rec = history.Count > 0 ? history[history.Count - 1] : null;
                    if (eraseRec == null && rec != null && !rec.Changed && !rec.Unchecked) { eraseRec = rec; eraseCount = 0; }
                    history.Clear();
                    if (eraseRec != null && ++eraseCount == eraseRec.Shown.Length + 1)
                    {
                        Erased(eraseRec.Keys, eraseRec.Layouts);
                        eraseRec = null;
                        partial = false;   // the caret is back where that word began
                        return false;
                    }
                    if (eraseRec == null || eraseCount > eraseRec.Shown.Length + 1) erasedKeys = null;
                    partial = !atWordStart;
                }
                return false;
            }

            if (typesChar)
            {
                eraseStops = null;
                if (word.Count == 0) { wordStartedAt = GuardClock.Now; wordFocusSeq = guard != null ? guard.FocusChanges : -1; }
                else eraseSnapshot = null;   // a letter in the middle of erasing: the word is being edited, not erased
                eraseRec = null;
                if (word.Count < 40) { word.Add(new KeyStroke(scan, shift, caps, altGr)); wordLayouts.Add(layout); }
                else overflow = true;
                RequestWordCheck();
                // From the 4th to the 6th letter: a beginning plainly in the wrong layout is fixed now. The key is
                // swallowed and typed with the rest, in the right order
                if (SwitchWhileTyping && !switchedEarly && word.Count >= 4 && word.Count <= (earlyWaited ? 8 : 6) && SwitchEarly(hwnd, layout)) return true;
                return false;
            }

            if (vk == 0x20 || vk == 0x0D || vk == 0x09) // Space, Enter, Tab
            {
                // No word before it: a second space, a new line, another field (Tab). The recent words are no longer
                // one space apart, so fixing them along with the next word would erase the wrong characters
                if (word.Count == 0) history.Clear();
                endShift = vk == 0x20 ? 0 : shift ? 2 : 1;
                bool swallow = OnWordEnd(vk, hwnd);
                ClearWord();
                erasedKeys = null;
                return swallow;
            }

            // The code only of keys that move the caret: a numpad digit or a letter of an unknown layout would be a typed character
            Dropped(hwnd, vk >= 0x21 && vk <= 0x2E ? "key 0x" + vk.ToString("X2") + " (the caret may have moved)" : "another key (the caret may have moved)");
            ResetAll(); // arrows, Delete, Home and so on: the caret position is unknown
            // Shift with Home, End, Up, Down, Page Up or Page Down selects whole lines (Shift with Left or Right only letters,
            // which may end inside a word)
            selectionSerial = shift && vk >= 0x21 && vk <= 0x28 && vk != 0x25 && vk != 0x27 ? keySerial : -1;
            selectedAll = false;
            return false;
        }
    }

    // A selection of whole words or lines was just made (keySerial then): a Backspace as the very next key erases it and
    // leaves the caret at a word's start. Ctrl+A, Ctrl+Shift or Shift with lines' keys, a double or triple click, a drag
    int selectionSerial = -1;
    bool selectedAll;   // that selection was Ctrl+A
    // Erasing back over finished words: Backspaces from the end of the last word to each word's start, and how many so far
    List<int> eraseStops;
    List<string> eraseWords;   // those words as shown
    string wordBefore;         // the finished word before one that Ctrl+Backspace erased
    int erasedChars;

    void ResetAll()
    {
        eraseStops = null;
        ClearWord();
        history.Clear();
        partial = false;
        eraseRec = null;
        // erasedKeys stays: switching the layout with Win+Space passes through here
    }

    void ClearWord()
    {
        word.Clear();
        overflow = false;
        wordLayouts.Clear();
        eraseSnapshot = null;
        switchedEarly = false;
        earlyWaited = false;
    }

    // Switching the layout while a word is typed (Settings → Correction): its beginning is retyped in the other layout,
    // which stays on for the rest of it. The word as a whole is checked when it ends, as any other: a beginning switched
    // by mistake is switched back then. Erased right away, it is switched back and not switched again this session
    public volatile bool SwitchWhileTyping = true;
    bool switchedEarly;   // done once per word
    LayoutTable earlyFrom;   // the layout the word was begun in
    int earlyLength;   // how many keys it was switched after
    bool earlyWaited;   // the password check hadn't answered yet: tried up to the 8th letter
    readonly List<string> rejectedEarly = new List<string>();   // beginnings switched and erased at once, lower case

    // true: the key just added is swallowed, the job types it
    bool SwitchEarly(IntPtr hwnd, LayoutTable current)
    {
        if (partial || overflow || current == null || Layouts.All.Count < 2) return false;
        foreach (var l in wordLayouts) if (l != current) return false;   // already switched by hand in this word
        var T = Detector.Loaded(current.Lang);
        if (T == null || guard == null) return false;
        bool password; int checkedAt;
        guard.Read(out password, out checkedAt);
        if (password) return false;
        if (!GuardClock.After(checkedAt, wordStartedAt)) { earlyWaited = true; return false; }
        // The focus moved since the word began (a page putting it into its password field): the check says nothing
        // about where the rest of the word goes. The word end decides, after a check made then (see OnWordEndCore)
        if (guard.FocusChanges != wordFocusSeq) return false;
        var lastKey = word[word.Count - 1];
        if (current.IsDead(lastKey)) return false;
        string typed = Shown(word, wordLayouts, current);
        if (Detector.LooksLikeCode(typed) || ignored.AnyStartsWith(typed) || TypedAgain(typed, true)) return false;   // a word in Never correct may be on its way
        foreach (char c in typed) if (char.IsDigit(c) || c == '@' || c == '_') return false;
        string lower = typed.ToLowerInvariant();
        foreach (string r in rejectedEarly) if (lower.StartsWith(r) || r.StartsWith(lower)) return false;
        // The model first: the window checks cost system calls, and most beginnings go no further
        var fits = new List<LayoutTable>();
        foreach (var t in Layouts.All)
        {
            if (t.Script == current.Script || t.IsDead(lastKey) || !AutoTarget(t)) continue;
            var A = Detector.Loaded(t.Lang);
            if (A != null && Detector.ShouldSwitchEarly(typed, Build(word, t), T, A, context)) fits.Add(t);
        }
        if (fits.Count == 0) return false;
        if (IsOwnWindow(hwnd) || IsExcluded(hwnd) || W.HasMoreRights(hwnd) || IsPasswordField(hwnd) || (QuietFullscreen && IsFullscreen(hwnd))) return false;
        // Russian or Ukrainian: the one used last, as at the end of a word
        var to = fits[Math.Max(0, MostRecent(fits))];
        string alt = Build(word, to);
        int onScreen = Shown(word.GetRange(0, word.Count - 1), wordLayouts.GetRange(0, word.Count - 1), current).Length;   // the swallowed key isn't there
        switchedEarly = true;
        earlyFrom = current;
        earlyLength = word.Count;
        for (int i = 0; i < wordLayouts.Count; i++) wordLayouts[i] = to;   // the screen now shows the word in it
        UsedLayout(to.Hkl);
        Diagnose(hwnd, "switched while typing");
        SetPending();
        Queue(new Job { Backspaces = onScreen, Text = alt, Layout = to.Hkl, Hwnd = hwnd });
        return true;
    }

    // A beginning switched while typing was erased at once: it was not meant. The layout goes back
    void EarlyErased(IntPtr hwnd)
    {
        switchedEarly = false;
        if (eraseSnapshot != null && earlyFrom != null)
        {
            string begun = Build(eraseSnapshot.GetRange(0, Math.Min(earlyLength, eraseSnapshot.Count)), earlyFrom).ToLowerInvariant();
            if (begun.Length >= 4 && !rejectedEarly.Contains(begun)) rejectedEarly.Add(begun);
            if (rejectedEarly.Count > 100) rejectedEarly.RemoveAt(0);
            Diagnose(hwnd, "switch while typing erased: switched back");
            SetPending();
            Queue(new Job { Text = "", Layout = earlyFrom.Hkl, Hwnd = hwnd });
        }
        eraseSnapshot = null;
    }

    void RemoveLastKey()
    {
        word.RemoveAt(word.Count - 1);
        wordLayouts.RemoveAt(wordLayouts.Count - 1);
        // An accented letter typed with a dead key is one character on screen: Backspace erases both keys
        if (word.Count > 0 && wordLayouts[word.Count - 1] != null && wordLayouts[word.Count - 1].IsDead(word[word.Count - 1])) RemoveLastKey();
    }

    void Erased(List<KeyStroke> keys, List<LayoutTable> layouts)
    {
        erasedKeys = new List<KeyStroke>(keys);
        erasedLayouts = layouts == null ? null : new List<LayoutTable>(layouts);
        erasedAt = Environment.TickCount;
        eraseSnapshot = null;
    }

    // The word as it is on screen: each key in the layout it was typed in
    static string Shown(List<KeyStroke> keys, List<LayoutTable> layouts, LayoutTable fallback)
    {
        var sb = new StringBuilder();
        int i = 0;
        while (i < keys.Count)
        {
            var t = (layouts != null && i < layouts.Count ? layouts[i] : null) ?? fallback;
            int j = i;
            while (j < keys.Count && ((layouts != null && j < layouts.Count ? layouts[j] : null) ?? fallback) == t) j++;
            sb.Append(t.Type(keys.GetRange(i, j - i)));
            i = j;
        }
        return sb.ToString();
    }

    static bool SameKeys(List<KeyStroke> a, List<KeyStroke> b)
    {
        if (a.Count != b.Count) return false;
        for (int i = 0; i < a.Count; i++) if (a[i].Scan != b[i].Scan) return false;
        return true;
    }

    bool IsIgnored(string s) { return ignored.Contains(s.ToLowerInvariant()); }

    // Settings were just saved: read the files again now, not on the next tick
    public void ReloadSoon() { FileQueue.Run(ReloadFiles); }

    // Re-reads the files that changed in Settings or in Notepad. Runs on the file thread: disk access in the
    // keyboard hook could hold it past the system's timeout
    void ReloadFiles()
    {
        try
        {
            var stamp = File.Exists(replacementsPath) ? File.GetLastWriteTimeUtc(replacementsPath) : DateTime.MinValue;
            if (stamp != replacementsStamp)
            {
                replacementsStamp = stamp;
                var map = new Dictionary<string, string>();
                if (File.Exists(replacementsPath))
                    foreach (var kv in ReplacementFile.Parse(File.ReadAllText(replacementsPath, Encoding.UTF8)))
                        map[kv.Key.ToLowerInvariant()] = kv.Value;
                replacements = map;
            }
        }
        catch { }

        try
        {
            var stamp = File.Exists(exclusionsPath) ? File.GetLastWriteTimeUtc(exclusionsPath) : DateTime.MinValue;
            if (stamp != exclusionsStamp)
            {
                exclusionsStamp = stamp;
                excluded = AppRules.Parse(File.Exists(exclusionsPath) ? File.ReadAllLines(exclusionsPath, Encoding.UTF8) : new string[0]);
            }
            stamp = File.Exists(noAutoPath) ? File.GetLastWriteTimeUtc(noAutoPath) : DateTime.MinValue;
            if (stamp != noAutoStamp)
            {
                noAutoStamp = stamp;
                var ids = new HashSet<long>();
                if (File.Exists(noAutoPath))
                    foreach (string line in File.ReadAllLines(noAutoPath, Encoding.UTF8))
                    {
                        long id;
                        if (long.TryParse(line.Trim(), NumberStyles.HexNumber, null, out id)) ids.Add(id);
                    }
                NoAutoLayouts = ids;
            }
        }
        catch { }

        diagnose = File.Exists(diagnosePath);
        ignored.ReloadIfChanged();
        learned.ReloadIfChanged();
    }

    public bool Typography;   // optional: a dash between words, an ellipsis, © ® ™

    // The typographic mark for a token typed on its own before a space, or null: "-" or "--" between words is a dash
    // (not at the start of a line, where it begins a list), (c) (r) (tm) are © ® ™
    string Typographic(string token, int terminatorVk)
    {
        if (!Typography || terminatorVk != 0x20) return null;
        if (token == "-" || token == "--")
            return history.Count > 0 && history[history.Count - 1].TerminatorVk == 0x20 ? "\u2014" : null;
        switch (token.ToLowerInvariant())
        {
            case "(c)": case "(с)": return "\u00A9";
            case "(r)": return "\u00AE";
            case "(tm)": return "\u2122";
        }
        return null;
    }

    string FindReplacement(string token)
    {
        string value;
        if (!replacements.TryGetValue(token.ToLowerInvariant(), out value)) return null;
        // "Thx" → "Thank you": a capital letter at the start carries over to the text
        if (char.IsUpper(token[0]) && char.IsLower(value[0])) value = char.ToUpper(value[0]) + value.Substring(1);
        return value;
    }

    // A fix erased or undone teaches its words, but not a word of one letter: "f" in Never correct would stop every phrase
    // begun with it ("f tckb" → "а если") for good, after one erasure that most often only meant to type the line again
    void IgnoreAfterUndo(string s)
    {
        int letters = 0;
        foreach (char ch in s) if (char.IsLetter(ch)) letters++;
        if (letters >= 2) AddIgnored(s);
    }

    void AddIgnored(string s)
    {
        ignored.Add(s);
        learned.Remove(s);
        learnedOnce.Remove(WordList.Normalize(s));
    }

    // Selected text retyped in a layout of another alphabet: the same keys, as if pressed there.
    // Among several such layouts, the one whose dictionary knows most of the words wins,
    // ties go to the one used last. Returns null if no installed layout fits
    public string ConvertText(string text, IntPtr hwnd, out LayoutTable target)
    {
        LayoutTable source;
        return ConvertText(text, hwnd, out target, out source);
    }

    // source: the layout the text was typed in, as KeyFish figured it out
    public string ConvertText(string text, IntPtr hwnd, out LayoutTable target, out LayoutTable source)
    {
        target = null;
        source = null;
        var counts = new Dictionary<string, int>();
        foreach (char ch in text)
        {
            string sc = LayoutTable.ScriptOf(ch);
            if (sc == null) continue;
            int n; counts.TryGetValue(sc, out n); counts[sc] = n + 1;
        }
        string script = null;
        int most = 0;
        foreach (var kv in counts) if (kv.Value > most) { most = kv.Value; script = kv.Key; }
        if (script == null) return null;

        var all = new List<LayoutTable>(Layouts.All);
        // The text was typed in the window's layout if that has the right alphabet, otherwise in the one used last
        source = Layouts.Get(W.LayoutHkl(hwnd));
        if (source == null || source.Script != script)
        {
            var same = all.FindAll(t => t.Script == script);
            int i;
            lock (sync) i = MostRecent(same);
            source = i >= 0 ? same[i] : same.Count > 0 ? same[0] : null;
        }
        if (source == null) return null;

        var others = all.FindAll(t => t.Script != script && t.Script != null);
        // Only layouts of one alphabet installed (English and German, Russian and Ukrainian): the others of that alphabet
        var from = source;
        if (others.Count == 0) others = all.FindAll(t => t != from && t.Script == script && t.Lang != from.Lang);
        int recent;
        lock (sync) recent = MostRecent(others);
        string best = null;
        double bestScore = double.MinValue;
        for (int i = 0; i < others.Count; i++)
        {
            var t = others[i];
            string s = Retype(text, source, t);
            double score = i == recent ? 0.5 : 0;
            var model = Detector.Loaded(t.Lang);
            if (model != null)
                foreach (string w in s.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    string core = Detector.Core(w, t.Lang);
                    if (!string.IsNullOrEmpty(core) && model.Count(core) > 0) score++;
                }
            if (score > bestScore) { bestScore = score; best = s; target = t; }
        }
        if (target != null) lock (sync) UsedLayout(target.Hkl);
        return best;
    }

    // The text as the same keys type it in another layout; characters that layout can't make stay as they are
    public static string Retype(string text, LayoutTable from, LayoutTable to)
    {
        var sb = new StringBuilder(text.Length);
        // The keys go to the other layout in runs, not one by one: a dead key there puts its accent on the letter after
        // it ("kalhm;era" is "καλημέρα", not "καλημ΄ερα"; "жхужу" is "même")
        var run = new List<KeyStroke>();
        foreach (char ch in text)
        {
            var keys = from.Keys(ch.ToString());
            bool typable = keys != null;
            if (typable)
                foreach (var k in keys)
                    if (to.CharFor(k.Scan, k.Shift, k.Caps, k.AltGr) == '\0' && to.DeadFor(k.Scan, k.Shift, k.Caps, k.AltGr) == '\0') typable = false;
            if (typable) { run.AddRange(keys); continue; }
            sb.Append(to.Type(run)).Append(ch);
            run.Clear();
        }
        return sb.Append(to.Type(run)).ToString();
    }

    public List<LayoutTable> AllLayouts { get { return new List<LayoutTable>(Layouts.All); } }

    // The user fixed a word with Pause, so it gets corrected automatically next time
    public void Learn(string typed, string result, string resultLang)
    {
        string w = typed.Trim();
        if (w.Length == 0 || w.IndexOfAny(new[] { ' ', '\t', '\r', '\n' }) >= 0 || w.Length > 40) return;
        // Learn only when the result is a real word: converting a correct word by accident teaches nothing
        string core = Detector.Core(result.Trim(), resultLang);
        var model = Detector.Loaded(resultLang);
        if (string.IsNullOrEmpty(core) || model == null || model.Count(core) == 0) return;
        lock (sync) LearnFromFix(w);
    }

    // The user erased a correction: remember the words and switch the layout back. Erasing only the last word rejects
    // only that one: short words fixed before it along with it ("а" in "а можно") stay on screen and aren't learned
    void Reject()
    {
        var c = last;
        last = null;
        bool all = c.Backspaced >= c.Replaced.Length + 1;
        for (int i = all ? 0 : Math.Max(0, c.OriginalWords.Count - 1); i < c.OriginalWords.Count; i++) IgnoreAfterUndo(c.OriginalWords[i]);
        recent.Remove(c.Recent);
        W.SwitchLayout(c.Hwnd, c.OriginalLayout);
        var original = Layouts.Get(c.OriginalLayout);
        context = original == null ? null : original.Lang;
    }

    // ---- Hints (Settings → Correction, off unless chosen) ----
    // A word KeyFish doesn't know as typed, while another layout makes a dictionary word of it, isn't fixed: it isn't sure
    // enough. With hints on, that word is shown at the caret ("etc, — Pause"), and the next press of Pause (or double
    // Shift) fixes it, as long as nothing was typed after it. Only after a check of the focus found no password field
    public volatile bool Hints;
    public Action<string> HintShown;     // the word as it would be; called on the hook thread, must be quick
    public Action HintGone;
    public const int HintMs = 5000;      // how long a hint stays at the caret and can be taken
    int hintFocusSeq;
    WordRec hintRec;
    string hintTyped, hintAlt;
    LayoutTable hintLayout;
    int hintSerial, hintAt;
    IntPtr hintHwnd;

    void OfferHint(WordRec rec, string typed, List<LayoutTable> others, List<string> alts, List<LangModel> altModels, int preferred, IntPtr hwnd)
    {
        int pick = -1;
        for (int i = 0; i < alts.Count; i++)
        {
            string core = Detector.Core(alts[i], others[i].Lang);
            if (string.IsNullOrEmpty(core) || altModels[i].Count(core) == 0) continue;
            if (pick < 0 || i == preferred) pick = i;
        }
        if (pick < 0) return;
        hintRec = rec;
        hintTyped = typed;
        hintAlt = alts[pick];
        hintLayout = others[pick];
        hintSerial = keySerial;
        hintAt = Environment.TickCount;
        hintHwnd = hwnd;
        hintFocusSeq = guard != null ? guard.FocusChanges : -1;
        Diagnose(hwnd, "hint shown");
        var shown = HintShown;
        if (shown != null) try { shown(hintAlt); } catch { }
    }

    // Under sync, on every key and click: a hint holds only until something else happens
    void DropHint()
    {
        if (hintRec == null) return;
        hintRec = null;
        hintTyped = hintAlt = null;
        var gone = HintGone;
        if (gone != null) try { gone(); } catch { }
    }

    // Pause (or double Shift) right after a hint: the word is fixed as a correction would have been, and learned like a
    // fix made with Pause. False if there is no hint to take
    // A hint is at the caret (the hotkey then checks the focus afresh before AcceptHint)
    public bool HasHint { get { return hintRec != null; } }

    public bool AcceptHint()
    {
        string typed, alt, lang;
        lock (sync)
        {
            var rec = hintRec;
            // The word must still be on screen as it was, typed in the same field: a typo fix may have changed it, and a
            // script or a touch may have moved the focus (to a password field, even) without a key or a click
            if (rec == null || pending || keySerial != hintSerial || Environment.TickCount - hintAt > HintMs + 1000 ||
                rec.Changed || rec.Shown != hintTyped || guard == null || guard.Password || guard.FocusChanges != hintFocusSeq ||
                W.GetForegroundWindow() != hintHwnd || history.Count == 0 || history[history.Count - 1] != rec)
            { DropHint(); return false; }
            typed = hintTyped; alt = hintAlt; lang = hintLayout.Lang;
            DropHint();
            Diagnose(hintHwnd, "hint taken");
            rec.Shown = alt;
            rec.Changed = true;
            context = hintLayout.Lang;
            UsedLayout(hintLayout.Hkl);
            var words = new List<string> { typed };
            last = new Correction
            {
                Original = typed, Replaced = alt, OriginalWords = words, LastWordLength = alt.Length, TerminatorVk = 0x20,
                OriginalLayout = rec.Layout != null ? rec.Layout.Hkl : IntPtr.Zero, Hwnd = hintHwnd, Recent = Remember(typed, alt, words)
            };
            SetPending();
            Interlocked.Increment(ref correctionCount);
            var job = new Job { Backspaces = typed.Length + 1, Text = alt, TerminatorVk = 0x20, Layout = hintLayout.Hkl, Hwnd = hintHwnd };
            Queue(job, true);
            job.OwnsTerminator = false;   // the space after the word is typed already: erased and typed again
        }
        Learn(typed, alt, lang);
        return true;
    }

    // A word confidently fixed takes the words before it along, the whole phrase typed in the same wrong layout ("f tckb"
    // → "а если", "f z f jy f vs vjcrdf" → "а я а он а мы москва"): as long as the layout wasn't switched between them,
    // nothing but spaces came between them, and each reads as a word in the other layout and not plainly as typed.
    // Three were too few for a phrase begun with short words
    const int RetroWords = 8;

    void PushHistory(WordRec rec)
    {
        history.Add(rec);
        if (history.Count > RetroWords + 2) history.RemoveAt(0);
    }

    // A confidently corrected word: long enough and in the dictionary
    static bool IsStrong(string text, LangModel model)
    {
        string core = Detector.Core(text, model == null ? null : model.Lang);
        return core != null && core.Length >= 3 && model != null && model.Count(core) > 0;
    }

    // The word's time when the focus hasn't been checked since it began: its fix waits for the check (Job.VerifyFrom)
    int verifyFrom;

    bool OnWordEnd(int terminatorVk, IntPtr hwnd)
    {
        bool swallow = OnWordEndCore(terminatorVk, hwnd);
        // Left as typed before the check came: it stays among the recent words marked unchecked (WordRec.Unchecked).
        // Clearing them all here lost the short words before a long one whenever they were typed fast
        verifyFrom = 0;
        return swallow;
    }

    bool OnWordEndCore(int terminatorVk, IntPtr hwnd)
    {
        bool wasPartial = partial;
        partial = false;
        if (word.Count == 0) return false;
        // The verdict and its time come in one read; a check counts only if it read the focus after this word began
        bool password = false, verified = false;
        if (guard != null)
        {
            int checkedAt;
            guard.Read(out password, out checkedAt);
            verified = GuardClock.After(checkedAt, wordStartedAt);
        }
        // The focus moved within the window while the word was typed (a script, a page putting it into its password
        // field): a check made before that says nothing about where the word ends. Its fix waits for a check made now
        bool movedInWord = verified && guard.FocusChanges != wordFocusSeq;
        if (movedInWord) verified = false;
        string skip = wasPartial ? "edited mid-word" : word.Count >= 40 || overflow ? "too long" : password ? "password field" :
                      !verified && (guard == null || !guard.Answering) ? "focus not checked yet" : IsOwnWindow(hwnd) ? "KeyFish window" : IsExcluded(hwnd) ? "excluded app" :
                      W.HasMoreRights(hwnd) ? "app run as administrator" :
                      IsPasswordField(hwnd) ? "password field (Win32)" : QuietFullscreen && IsFullscreen(hwnd) ? "full screen" : null;
        if (skip != null)
        {
            Diagnose(hwnd, skip);
            // Editing in the middle of a word or a very long one isn't a question anyone asks; the rest are kept, wordless
            if (!wasPartial && skip != "too long" && skip != "KeyFish window")
                Explain(hwnd, password || skip.StartsWith("password") ? "password" : skip == "focus not checked yet" ? "not-checked" :
                              skip == "excluded app" ? "excluded" : skip == "app run as administrator" ? "admin" : "fullscreen");
            history.Clear();
            return false;
        }
        // Not checked yet (under a heavy load a check can take a second): the word is decided now, and a fix of it is
        // held, with the keys typed after it, until the check comes. Without a fix nothing waits
        verifyFrom = verified ? 0 : movedInWord ? GuardClock.Stamp() : wordStartedAt == 0 ? 1 : wordStartedAt;

        var current = Layouts.Get(W.LayoutHkl(hwnd));
        var T = current == null ? null : Detector.Loaded(current.Lang);
        if (T == null) { Diagnose(hwnd, "no language model for the layout"); Explain(hwnd, "no-model"); history.Clear(); return false; }

        string typed = Build(word, current);
        if (TypedAgain(typed))
        {
            IgnoreAfterUndo(typed);
            fixedLately.RemoveAll(f => WordList.Normalize(f.Typed) == WordList.Normalize(typed));
            Diagnose(hwnd, "typed again after its fix was erased: to Never correct");
        }

        // The layout was switched in the middle of the word ("ghиветик"): the keys were meant for the layout now on
        bool mixed = false;
        foreach (var t in wordLayouts) if (t != null && t.Script != current.Script) mixed = true;
        // Switched while typing, but the app kept the old layout: the rest came out in it. The whole word goes to the
        // layout it was switched to
        if (mixed && switchedEarly && current == earlyFrom && wordLayouts[0] != null)
        {
            var to = wordLayouts[0];
            string shown = Shown(word, wordLayouts, current), meant = Build(word, to);
            Diagnose(hwnd, "corrected: layout, the switch while typing didn't take");
            PushHistory(new WordRec { Keys = new List<KeyStroke>(word), Layouts = word.ConvertAll(k => to), Shown = meant, Layout = to, Changed = true, TerminatorVk = terminatorVk });
            string begun = Build(word, earlyFrom);
            var begunWords = new List<string> { begun };
            last = new Correction
            {
                Original = begun, Replaced = meant, OriginalWords = begunWords, LastWordLength = meant.Length, TerminatorVk = terminatorVk,
                OriginalLayout = earlyFrom.Hkl, Hwnd = hwnd, Recent = Remember(begun, meant, begunWords)
            };
            SetPending();
            Interlocked.Increment(ref correctionCount);
            Queue(new Job { Backspaces = shown.Length, Text = meant, TerminatorVk = terminatorVk, Layout = to.Hkl, Hwnd = hwnd, VerifyFrom = verifyFrom }, true);
            return true;
        }
        if (mixed)
        {
            string shown = Shown(word, wordLayouts, current);
            string fixedCore = Detector.Core(typed, current.Lang);
            if (IsIgnored(shown) || string.IsNullOrEmpty(fixedCore) || T.Count(fixedCore) == 0)
            {
                Diagnose(hwnd, "layout switched mid-word, the result isn't a known word");
                history.Clear();
                return false;
            }
            Diagnose(hwnd, "corrected: layout switched mid-word");
            PushHistory(new WordRec { Keys = new List<KeyStroke>(word), Layouts = new List<LayoutTable>(wordLayouts), Shown = typed, Layout = current, Changed = true, TerminatorVk = terminatorVk });
            var shownWords = new List<string> { shown };
            last = new Correction
            {
                Original = shown, Replaced = typed, OriginalWords = shownWords, LastWordLength = typed.Length, TerminatorVk = terminatorVk,
                OriginalLayout = current.Hkl, Hwnd = hwnd, Recent = Remember(shown, typed, shownWords)
            };
            SetPending();
            Interlocked.Increment(ref correctionCount);
            Queue(new Job { Backspaces = shown.Length, Text = typed, TerminatorVk = terminatorVk, Hwnd = hwnd, VerifyFrom = verifyFrom }, true);
            return true;
        }

        // The user erased a word KeyFish had left alone, switched to a layout of another alphabet and typed the same keys:
        // a fix by hand. Next time KeyFish makes it by itself, as after a fix with Pause
        if (verifyFrom == 0 && erasedKeys != null && Environment.TickCount - erasedAt < 30000 && word.Count >= 2 && SameKeys(erasedKeys, word) &&
            erasedLayouts != null && erasedLayouts.Count > 0 && erasedLayouts[0] != null && erasedLayouts[0].Script != current.Script &&
            erasedLayouts.TrueForAll(t => t == erasedLayouts[0]))
        {
            var before = erasedLayouts[0];
            string wrong = Build(erasedKeys, before), right = Detector.Core(typed, current.Lang), wrongCore = Detector.Core(wrong, before.Lang);
            var beforeModel = Detector.Loaded(before.Lang);
            bool wrongIsWord = !string.IsNullOrEmpty(wrongCore) && beforeModel != null && beforeModel.Count(wrongCore) > 0;
            if (!wrongIsWord && !string.IsNullOrEmpty(right) && T.Count(right) > 0 && wrong.Length <= 40)
            {
                LearnFromFix(wrong);
                Diagnose(hwnd, "learned from a word typed again in another layout");
            }
        }
        erasedKeys = null;

        // The same keys in every installed layout of another alphabet
        var others = new List<LayoutTable>();
        var alts = new List<string>();
        var altModels = new List<LangModel>();
        foreach (var t in Layouts.All)
        {
            if (t.Script == current.Script) continue;
            var m = Detector.Loaded(t.Lang);
            if (m == null) continue;
            others.Add(t);
            alts.Add(Build(word, t));
            altModels.Add(m);
        }
        int preferred = MostRecent(others);

        var rec = new WordRec { Keys = new List<KeyStroke>(word), Layouts = new List<LayoutTable>(wordLayouts), Shown = typed, Layout = current, TerminatorVk = terminatorVk };

        // Replacement: an abbreviation from replacements.txt, typed in any layout
        LayoutTable via = null;
        string expansion = FindReplacement(typed) ?? Typographic(typed, terminatorVk);
        for (int i = 0; expansion == null && i < others.Count; i++)
        {
            expansion = FindReplacement(alts[i]);
            if (expansion != null) via = others[i];
        }
        if (expansion != null)
        {
            rec.Shown = expansion;
            rec.Changed = true;
            PushHistory(rec);
            if (via != null) { context = via.Lang; UsedLayout(via.Hkl); }
            last = new Correction
            {
                Original = typed, Replaced = expansion, OriginalWords = new List<string>(),
                LastWordLength = Steps(expansion), TerminatorVk = terminatorVk, OriginalLayout = current.Hkl, Hwnd = hwnd
            };
            SetPending();
            Interlocked.Increment(ref expansionCount);
            Queue(new Job
            {
                Backspaces = typed.Length, Text = expansion, TerminatorVk = terminatorVk,
                Layout = via != null ? via.Hkl : IntPtr.Zero, Hwnd = hwnd, VerifyFrom = verifyFrom, Expansion = true,
                Placeholders = Placeholder.Has(expansion)
            }, true);
            return true;
        }

        // Which layout did the user mean? A word they taught KeyFish goes to their usual other layout
        int chosen = -1;
        // A layout KeyFish doesn't switch to by itself takes no part in the choice
        var choiceModels = new List<LangModel>(altModels);
        for (int i = 0; i < others.Count; i++) if (!AutoTarget(others[i])) choiceModels[i] = null;
        // Numbers, e-mails, identifiers, links and code aren't words to fix (an abbreviation like "addr1" was expanded
        // above). The exception: a layout that reads the same keys as a word of its dictionary, its letters being on the
        // keys of those digits and symbols ("2е2" is "été"); only such layouts take part in the choice then
        bool notText = Detector.Skipped(typed, null, null, null);
        if (notText)
            for (int i = 0; i < others.Count; i++) if (Detector.Skipped(typed, alts[i], T, altModels[i])) choiceModels[i] = null;
        int autoPreferred = preferred >= 0 && choiceModels[preferred] != null ? preferred : -1;
        if (!IsIgnored(typed) && others.Count > 0)
            chosen = IsLearned(typed) ? (autoPreferred >= 0 ? autoPreferred : choiceModels.FindIndex(m => m != null))
                                             : Detector.Choose(typed, T, alts, choiceModels, context, autoPreferred);
        if (chosen >= 0 && Detector.NeedsDictionary(typed))
        {
            if (!Detector.IsKnown(alts[chosen], altModels[chosen])) { Diagnose(hwnd, "may be code, and the other layout gives no known word"); chosen = -1; }
        }
        // Nothing in another alphabet: a layout of the same one (German typed on the English layout, Ukrainian on the
        // Russian one), on the dictionaries alone
        bool sameScript = false;
        // (numbers and words with digits: ShouldConvertSameScript lets through only those Skipped would)
        if (chosen < 0 && !IsIgnored(typed) && !IsLearned(typed))
        {
            double best = double.MinValue;
            foreach (var t in Layouts.All)
            {
                if (t == current || t.Script != current.Script || !AutoTarget(t)) continue;
                var m = Detector.Loaded(t.Lang);
                if (m == null || t.Lang == current.Lang) continue;
                string alt = Build(word, t);
                if (alt == typed || alt.IndexOf('�') >= 0 || !Detector.ShouldConvertSameScript(typed, alt, T, m, context)) continue;
                double score = m.Count(Detector.Core(alt, t.Lang));
                if (score <= best) continue;
                best = score;
                others.Add(t); alts.Add(alt); altModels.Add(m);
                chosen = others.Count - 1;
                sameScript = true;
            }
        }
        if (notText && chosen < 0)
        {
            bool symbols = false;
            foreach (char c in typed) if (char.IsDigit(c) || c == '@' || c == '_') symbols = true;
            Diagnose(hwnd, symbols ? "digits or symbols" : "link, path or code");
            Explain(hwnd, symbols ? "symbols" : "code");
            history.Clear();
            return false;
        }
        bool convert = chosen >= 0;
        string promote = convert && !learned.Contains(typed) && learnedOnce.Contains(WordList.Normalize(typed)) ? typed : null;
        var target = convert ? others[chosen] : current;
        var targetModel = convert ? altModels[chosen] : T;
        string result = convert ? alts[chosen] : typed;
        if (convert) result = Detector.KeepPunctuation(result, targetModel, target.Lang, typed[typed.Length - 1]);

        bool capsMistake;
        string fixedCase = FixCase(result, out capsMistake, target.Lang);
        // A word typed in its own layout may have a case of its own. Inverted capitals are a Caps Lock mistake only with
        // Caps Lock on (кОВАЛЕВ → Ковалев, a name too); with it off they were meant: eSIM, mRNA, iOS. Two capitals at the
        // start (ПРивет) are fixed only in a known word: OAuth, МБайт, DBeaver stay
        if (!convert && fixedCase != result && !(capsMistake ? (W.GetKeyState(0x14) & 1) != 0 : Detector.IsKnown(fixedCase, targetModel)))
        {
            fixedCase = result;
            capsMistake = false;
        }
        if (!convert && IsIgnored(fixedCase)) fixedCase = result;
        // Three dots at the end of the word become an ellipsis; alone that's typography, not a caught mistake
        bool onlyTypography = false;
        if (Typography && terminatorVk == 0x20 && fixedCase.EndsWith("...", StringComparison.Ordinal) && !fixedCase.EndsWith("....", StringComparison.Ordinal) && fixedCase.Length > 3)
        {
            onlyTypography = !convert && fixedCase == result;
            fixedCase = fixedCase.Substring(0, fixedCase.Length - 3) + "\u2026";
        }

        string core = Detector.Core(result, target.Lang);
        if (convert || (!string.IsNullOrEmpty(core) && targetModel.Count(core) > 0))
        {
            context = target.Lang;
            UsedLayout(target.Hkl);
        }

        // A word was confidently corrected, so check the short words before it: "f vj;yj" → "а можно". Unchecked ones
        // (WordRec.Unchecked) too: the fix is typed only after a check made since this word began, and between them and
        // this word there was nothing but spaces in the same window (a click, a Tab, another window clear the list)
        var retro = new List<WordRec>();
        if (convert && !sameScript && IsStrong(result, targetModel))
        {
            for (int i = history.Count - 1; i >= 0 && retro.Count < RetroWords; i--)
            {
                var p = history[i];
                string stop = RetroStop(p, current);
                if (stop == null && !Detector.ShouldConvert(p.Shown, Build(p.Keys, target), T, targetModel, target.Lang)) stop = "looks right as typed";
                if (stop != null)
                {
                    // Only the first word back that could have gone with it: one that ended otherwise than with a space isn't news
                    if (p.TerminatorVk == 0x20 && !p.Changed) Diagnose(hwnd, "word before it kept: " + stop);
                    break;
                }
                retro.Insert(0, p);
            }
        }

        if (!convert && fixedCase == result && switchedEarly && earlyFrom != null)
        {
            // Switched while typing, and right as a whole: undone like any fix (Pause, Ctrl+Z, erasing it), which also
            // puts it in Never correct. Short words before it typed in the old layout are fixed now, as after any fix
            string begun = Build(word, earlyFrom);
            string final = Detector.KeepPunctuation(typed, T, current.Lang, begun[begun.Length - 1]);
            var fromModel = Detector.Loaded(earlyFrom.Lang);
            var earlier = new List<WordRec>();
            if (fromModel != null && IsStrong(final, T))
                for (int i = history.Count - 1; i >= 0 && earlier.Count < RetroWords; i--)
                {
                    var p = history[i];
                    string stop = RetroStop(p, earlyFrom);
                    if (stop == null && !Detector.ShouldConvert(p.Shown, Build(p.Keys, current), fromModel, T, current.Lang)) stop = "looks right as typed";
                    if (stop != null)
                    {
                        if (p.TerminatorVk == 0x20 && !p.Changed) Diagnose(hwnd, "word before it kept: " + stop);
                        break;
                    }
                    earlier.Insert(0, p);
                }
            var from = new StringBuilder();
            var to = new StringBuilder();
            var words = new List<string>();
            int erase = 0;
            foreach (var p in earlier)
            {
                string pAlt = Build(p.Keys, current);
                from.Append(p.Shown).Append(' ');
                to.Append(pAlt).Append(' ');
                words.Add(p.Shown);
                erase += p.Shown.Length + 1;
                p.Shown = pAlt;
                p.Changed = true;
            }
            from.Append(begun);
            to.Append(final);
            words.Add(begun);
            rec.Shown = final;
            rec.Changed = true;
            bool sentence = earlier.Count == 0 && StartsSentence();
            PushHistory(rec);
            context = current.Lang;
            Diagnose(hwnd, "corrected: layout, while typing");
            last = new Correction
            {
                Original = from.ToString(), Replaced = to.ToString(), OriginalWords = words, LastWordLength = final.Length, TerminatorVk = terminatorVk,
                OriginalLayout = earlyFrom.Hkl, Hwnd = hwnd, Recent = Remember(from.ToString(), to.ToString(), words)
            };
            Interlocked.Increment(ref correctionCount);
            if (earlier.Count == 0 && final == typed) { CheckTypoAfter(rec, current, terminatorVk, hwnd, verifyFrom, sentence); return false; }
            SetPending();
            // The word itself is on screen already; the words before it (or its last character) are retyped with it
            Queue(new Job { Backspaces = erase + typed.Length, Text = to.ToString(), TerminatorVk = terminatorVk, Hwnd = hwnd, VerifyFrom = verifyFrom }, true);
            CheckTypoAfter(rec, current, terminatorVk, hwnd, verifyFrom, sentence);
            return true;
        }

        if (!convert && fixedCase == result)
        {
            Diagnose(hwnd, IsIgnored(typed) ? "in Never correct" : "looks right as typed");
            string typedCore = Detector.Core(typed, current.Lang);
            // Another layout makes a word of these keys: more likely that than a typo, and the hint offers it
            bool elsewhere = false, explainTypo = false, sentenceStart = StartsSentence();
            for (int i = 0; i < alts.Count && fixTypos && !elsewhere; i++)
            {
                string altCore = Detector.Core(alts[i], others[i].Lang);
                elsewhere = !string.IsNullOrEmpty(altCore) && altModels[i].Count(altCore) > 0;
            }
            if (verifyFrom != 0) { }   // not checked yet: no word goes into the explanations
            else if (IsIgnored(typed)) Explain(hwnd, "ignored", typed);
            else if (!string.IsNullOrEmpty(typedCore) && T.Count(typedCore) == 0 && others.Count > 0)
            {
                // Not a word KeyFish knows. The word itself is kept only when another layout makes a real word of it:
                // otherwise it may as well be a password typed where KeyFish can't tell
                bool readsAsWord = false;
                for (int i = 0; i < alts.Count && !readsAsWord; i++)
                {
                    string altCore = Detector.Core(alts[i], others[i].Lang);
                    readsAsWord = !string.IsNullOrEmpty(altCore) && altModels[i].Count(altCore) > 0;
                }
                if (readsAsWord) Explain(hwnd, "unsure", typed);
                else if (!fixTypos) Explain(hwnd, "unknown");
                else if (terminatorVk == 0x20 && TypoCandidate(typed, current.Lang, sentenceStart)) explainTypo = true;   // the typo check knows more
                else if (TypoCandidate(typed, current.Lang, sentenceStart)) Explain(hwnd, "typo-enter");
                else Explain(hwnd, TypoCandidate(typed.ToLowerInvariant(), current.Lang, sentenceStart) ? "typo-capital" : "unknown");
                if (readsAsWord && Hints && terminatorVk == 0x20) OfferHint(rec, typed, others, alts, altModels, preferred, hwnd);
            }
            rec.Unchecked = verifyFrom != 0;
            rec.FocusSeq = guard != null ? guard.FocusChanges : -1;
            PushHistory(rec);
            // Typos are checked after the space without holding it; Enter may already have sent a message
            // The spell check can take a while (Windows loads the dictionary on first use), so typing isn't held
            // for it; what was typed meanwhile is typed again with the fix
            if (fixTypos && terminatorVk == 0x20 && !elsewhere && TypoCandidate(typed, current.Lang, sentenceStart))
                typoJobs.Add(new Job { Explain = explainTypo, TypoRec = rec, TypoLayout = current, TerminatorVk = terminatorVk, Hwnd = hwnd, Serial = keySerial, Epoch = focusEpoch, VerifyFrom = verifyFrom });
            return false;
        }

        var original = new StringBuilder();
        var replaced = new StringBuilder();
        var originalWords = new List<string>();
        int backspaces = typed.Length;   // characters on screen: a dead key and its letter are one
        foreach (var p in retro)
        {
            string pAlt = Build(p.Keys, target);
            original.Append(p.Shown).Append(' ');
            replaced.Append(pAlt).Append(' ');
            originalWords.Add(p.Shown);
            backspaces += p.Shown.Length + 1;
            p.Shown = pAlt;
            p.Changed = true;
        }
        original.Append(typed);
        replaced.Append(fixedCase);
        originalWords.Add(typed);
        rec.Shown = fixedCase;
        rec.Changed = true;
        bool starts = retro.Count == 0 && StartsSentence();
        PushHistory(rec);

        Diagnose(hwnd, convert ? "corrected: layout" : onlyTypography ? "typography" : "corrected: case");
        last = new Correction
        {
            // Undoing an ellipsis doesn't teach KeyFish to leave the word alone
            Original = original.ToString(), Replaced = replaced.ToString(), OriginalWords = onlyTypography ? new List<string>() : originalWords,
            LastWordLength = fixedCase.Length, TerminatorVk = terminatorVk, OriginalLayout = current.Hkl, Hwnd = hwnd,
            Recent = onlyTypography ? null : Remember(original.ToString(), replaced.ToString(), originalWords), Promote = promote
        };
        SetPending();
        if (onlyTypography) Interlocked.Increment(ref expansionCount);
        else Interlocked.Increment(ref correctionCount);
        Queue(new Job
        {
            Backspaces = backspaces,
            Text = replaced.ToString(),
            TerminatorVk = terminatorVk,
            ToggleCaps = capsMistake && (W.GetKeyState(0x14) & 1) != 0,
            Layout = convert ? target.Hkl : IntPtr.Zero,
            Hwnd = hwnd,
            VerifyFrom = verifyFrom,
            Expansion = onlyTypography
        }, true);
        if (convert) CheckTypoAfter(rec, target, terminatorVk, hwnd, verifyFrom, starts);
        return true;
    }

    // Undo the last correction (Pause right after it). false means there is nothing to undo
    // A fix that is still being typed (double Shift right after the space) is waited for, up to half a second
    public bool Undo()
    {
        using (W.Precise())
        {
            var clock = Stopwatch.StartNew();
            while (clock.ElapsedMilliseconds < 500 && pending && last != null) Thread.Sleep(1);
        }
        return StartUndo(false);
    }

    // releaseCtrl: the undo comes from Ctrl+Z, so Ctrl is held and must be lifted while the text is retyped
    bool StartUndo(bool releaseCtrl)
    {
        Correction c;
        lock (sync)
        {
            c = last;
            if (c == null || pending || W.GetForegroundWindow() != c.Hwnd) return false;
            last = null;
            Interlocked.Increment(ref undoCount);
            foreach (string w in c.OriginalWords) IgnoreAfterUndo(w);
            recent.Remove(c.Recent);
            history.Clear();
            context = null;
            SetPending();
            // Added under the lock: a typo check finishing in between would otherwise see no job queued and end pending
            Queue(new Job
            {
                Backspaces = Steps(c.Replaced) + 1,
                Text = c.Original,
                // After Enter the message may be sent already: the original is put back in the input box, not sent again
                TerminatorVk = c.TerminatorVk == 0x0D ? 0 : c.TerminatorVk,
                Layout = c.OriginalLayout,
                Hwnd = c.Hwnd,
                ReleaseCtrl = releaseCtrl
            });
        }
        return true;
    }

    // Under sync. A word just put in its layout may have a typo too ("ghbdn" → "привт" → "привет"): a fix of its own, made
    // once the first one is typed. In the languages of the older rule the word is left as it is
    void CheckTypoAfter(WordRec rec, LayoutTable layout, int terminatorVk, IntPtr hwnd, int verifyFrom, bool sentenceStart)
    {
        if (!fixTypos || terminatorVk != 0x20 || !TypoFixer.Knows(layout.Lang) || !TypoCandidate(rec.Shown, layout.Lang, sentenceStart)) return;
        rec.FocusSeq = guard != null ? guard.FocusChanges : -1;
        typoJobs.Add(new Job { TypoRec = rec, TypoLayout = layout, TerminatorVk = terminatorVk, Hwnd = hwnd, Serial = keySerial, Epoch = focusEpoch, VerifyFrom = verifyFrom });
    }

    // Only lowercase words, and the first word of a sentence: names, abbreviations and very short words are left alone.
    // Marks between the letters may come from a hand resting a key aside, in the languages TypoFixer knows
    bool TypoCandidate(string typed, string lang, bool sentenceStart)
    {
        if (IsIgnored(typed)) return false;
        string core = Detector.Core(typed, lang);
        bool known = TypoFixer.Knows(lang);
        if (core == null ? !known : core.Length < (known ? TypoFixer.Shortest : 4) || core.IndexOf('-') >= 0) return false;
        for (int i = 0; i < typed.Length; i++) if (char.IsUpper(typed[i]) && !(i == 0 && known && sentenceStart)) return false;
        return true;
    }

    // The word before ended a sentence or a line. Without one it isn't known: the caret may be in the middle of a text
    bool StartsSentence()
    {
        if (history.Count == 0) return false;
        var p = history[history.Count - 1];
        return p.TerminatorVk == 0x0D || p.Shown.EndsWith(".") || p.Shown.EndsWith("!") || p.Shown.EndsWith("?");
    }

    // The word with its typo fixed, the marks around it and its capital kept; null: nothing to fix
    string TypoFixed(WordRec rec, LayoutTable layout)
    {
        string typed = rec.Shown, lang = layout.Lang, core = Detector.Core(typed, lang), tag;
        string text = null;
        int start = 0;
        while (start < typed.Length && !char.IsLetter(typed[start])) start++;
        if (!string.IsNullOrEmpty(core) && start + core.Length <= typed.Length)
        {
            string right = CheckTypo(core, lang, layout);
            if (right != null && right != core) text = typed.Substring(0, start) + right + typed.Substring(start + core.Length);
        }
        if (text == null && TypoFixer.Knows(lang) && SpellTags.TryGetValue(lang, out tag) && rec.Layouts.TrueForAll(t => t == layout))
            lock (spellSync) if (typoFixer != null) { text = typoFixer.HandAside(rec.Keys, typed, tag, Detector.Loaded(lang), layout); start = 0; }
        if (text == null) return null;
        if (char.IsUpper(typed[0])) text = text.Substring(0, start) + char.ToUpperInvariant(text[start]) + text.Substring(start + 1);
        return text == typed ? null : text;
    }

    // Under sync: what was typed after this word, spaces and all, as it is on screen; null if that isn't certain, or so
    // much that retyping it would show
    string TypedAfter(WordRec rec)
    {
        int at = history.IndexOf(rec);
        if (at < 0 || history.Count - at > 3 || partial || overflow || eraseSnapshot != null || (word.Count == 0 && erasedKeys != null)) return null;
        var sb = new StringBuilder();
        for (int i = at; i < history.Count; i++)
        {
            if (history[i].TerminatorVk != 0x20) return null;
            if (i > at && history[i].Shown != null && history[i].Shown.IndexOfAny(new[] { '{', '\r', '\n' }) >= 0) return null;   // a replacement with a {placeholder} or lines: not typed again as it is
            if (i > at) sb.Append(history[i].Shown);
            sb.Append(' ');
        }
        if (word.Count > 0)
        {
            var t = wordLayouts[word.Count - 1];
            if (t == null || t.IsDead(word[word.Count - 1])) return null;   // an accent waiting for its letter isn't on screen
            sb.Append(Shown(word, wordLayouts, t));
        }
        return sb.Length > 40 ? null : sb.ToString();
    }

    void ProcessTypo(Job job)
    {
        var rec = job.TypoRec;
        string typed = rec.Shown;
        bool changed = rec.Changed;   // by the fix of its layout
        string text = TypoFixed(rec, job.TypoLayout);
        if (text == null) { if (job.Explain) ExplainTypo(job, typed); return; }
        // Not checked yet when the word ended (typed fast): it may have gone into a password field
        if (job.VerifyFrom != 0 && !AwaitCheck(job.VerifyFrom, job.Epoch)) { Diagnose(job.Hwnd, "typo left: the focus wasn't checked in time"); return; }
        var clock = Stopwatch.StartNew();
        using (W.Precise())
            while (clock.ElapsedMilliseconds < 1000)
            {
                lock (sync)
                {
                    // A click since (focusEpoch) or a focus moved by the app: the caret may be elsewhere
                    if (W.GetForegroundWindow() != job.Hwnd || job.Epoch != focusEpoch || rec.Changed != changed || rec.Shown != typed || (changed && !history.Contains(rec)) || passwordFocused) { Diagnose(job.Hwnd, "typo left: a click, another window or the word changed"); if (job.Explain && !passwordFocused) Explain(job.Hwnd, "typo-moved"); return; }
                    if (guard != null && rec.FocusSeq != -1 && guard.FocusChanges != rec.FocusSeq) { Diagnose(job.Hwnd, "typo left: the focus moved"); if (job.Explain) Explain(job.Hwnd, "typo-moved"); return; }
                    // Another fix is being typed, or the last key may still be on its way to the app
                    if (!pending && Stopwatch.GetTimestamp() - lastKeyAt > Stopwatch.Frequency / 125)
                    {
                        FixTypo(job, rec, typed, text);
                        return;
                    }
                }
                Thread.Sleep(2);
            }
        Diagnose(job.Hwnd, "typo left: no pause to type the fix in");
        if (job.Explain) Explain(job.Hwnd, "typo-typing");
    }

    // Nothing to fix the word with: is it right for all that, is there nothing to check it by, or no certain fix
    void ExplainTypo(Job job, string typed)
    {
        string lang = job.TypoLayout.Lang, core = Detector.Core(typed, lang), tag;
        if (string.IsNullOrEmpty(core) || !SpellTags.TryGetValue(lang, out tag)) { Explain(job.Hwnd, "unknown"); return; }
        string reason;
        lock (spellSync)
        {
            if (spell == null) return;
            if (TypoFixer.Knows(lang)) reason = typoFixer.Right(core.ToLowerInvariant(), tag, Detector.Loaded(lang)) ? null : "typo-unsure";
            else reason = !spell.Has(tag) ? "no-speller" : spell.IsRight(core, tag) ? null : "typo-unsure";
        }
        Diagnose(job.Hwnd, "typo left: " + (reason == null ? "a right word" : reason == "no-speller" ? "Windows has no spell checker for the language" : "no certain fix"));
        if (reason != null) Explain(job.Hwnd, reason);
    }

    // The languages of these layouts that typos can be fixed in and Windows has no spell checker for
    public static List<LayoutTable> WithoutSpeller(IEnumerable<LayoutTable> layouts)
    {
        var list = new List<LayoutTable>();
        string tag;
        try
        {
            var speller = new SpellService();
            foreach (var t in layouts) if (t.Lang != null && SpellTags.TryGetValue(t.Lang, out tag) && !speller.Has(tag) && !list.Exists(o => o.Lang == t.Lang)) list.Add(t);
        }
        catch { }   // no spell checking in this Windows at all: nothing to advise
        return list;
    }

    // Under sync
    void FixTypo(Job job, WordRec rec, string typed, string text)
    {
        // Typing went on: what came after the word is erased and typed again with it
        bool typedOn = keySerial != job.Serial;
        // The older rule picks a wrong word more often, so it fixes only the word just ended, as it always did
        if (typedOn && !TypoFixer.Knows(job.TypoLayout.Lang)) { Diagnose(job.Hwnd, "typo left: typing went on"); if (job.Explain) Explain(job.Hwnd, "typo-typing"); return; }
        string after = typedOn ? TypedAfter(rec) : " ";
        if (after == null) { Diagnose(job.Hwnd, "typo left: the text after it isn't known"); if (job.Explain) Explain(job.Hwnd, "typo-typing"); return; }
        SetPending();   // hold what's typed from now on, while the fix is being typed
        var fix = Remember(typed, text, new List<string> { typed });
        // Once typing went on there is no undo by Pause or Ctrl+Z, as after any other fix
        if (!typedOn)
            last = new Correction
            {
                Original = typed, Replaced = text, OriginalWords = new List<string> { typed },
                LastWordLength = text.Length, TerminatorVk = job.TerminatorVk, OriginalLayout = job.TypoLayout.Hkl, Hwnd = job.Hwnd, Recent = fix
            };
        rec.Shown = text;
        rec.Changed = true;
        DropHint();   // the word on screen isn't the one the hint was for any more
        Interlocked.Increment(ref typoCount);
        Interlocked.Increment(ref correctionCount);
        Diagnose(job.Hwnd, "corrected: typo" + (typedOn ? ", " + after.Length + " characters after it typed again" : ""));
        // Typed by the worker, in turn with the other fixes; the space after the word is typed already, so it is
        // erased and typed again with the fix
        Queue(new Job
        {
            Backspaces = Steps(typed) + Steps(after), Text = typedOn ? text + after : text, TerminatorVk = typedOn ? 0 : job.TerminatorVk,
            Hwnd = job.Hwnd, Recent = fix, FocusSeq = guard != null ? guard.FocusChanges : -1
        });
    }

    readonly BlockingCollection<Job> typoJobs = new BlockingCollection<Job>();

    void TypoWorker()
    {
        foreach (var job in typoJobs.GetConsumingEnumerable())
        {
            try { ProcessTypo(job); }
            catch (Exception ex) { Failed("a typo check", ex); }
        }
    }

    // Under sync: a fix is queued (not only held keys waiting to be replayed)
    bool FixQueued()
    {
        foreach (var j in jobs.ToArray()) if (j.Replay == null) return true;
        return false;
    }

    void Worker()
    {
        foreach (var job in jobs.GetConsumingEnumerable())
        {
            running = job;
            // Waits here are counted in milliseconds, not in the 15.6 ms steps the timer of Windows takes otherwise
            using (W.Precise())
            {
                if (job.Replay != null)
                {
                    try { Replay(job); }
                    catch (Exception ex) { Failed("a replay", ex); }
                    running = null;
                    continue;
                }
                try
                {
                    if (job.VerifyFrom != 0 && !AwaitCheck(job.VerifyFrom, job.Epoch)) Withdraw(job);
                    else if (job.FocusSeq != -1 && guard != null && guard.FocusChanges != job.FocusSeq) Withdraw(job, "the focus moved before it was typed");
                    // A click in the same field since: the caret is elsewhere, and the Backspaces would erase other text
                    else if (job.FocusSeq != -1 && job.Epoch != focusEpoch) Withdraw(job);
                    // Any other job that erases (a switch while typing, an undo, a typo): not at a caret a click has moved
                    else if (job.Backspaces > 0 && job.Epoch != focusEpoch) { Diagnose(job.Hwnd, "not typed: a click moved the caret first"); NotTyped(job); }
                    else
                    {
                        if (job.Placeholders) FillPlaceholders(job);
                        Execute(job);
                        if (diagnose) Latency.Fix(job.QueuedAt);
                    }
                }
                catch (Exception ex) { Failed("a correction", ex); }
            }
            running = null;
            lock (sync)
            {
                // More fixes queued: keep holding keystrokes so they replay after those jobs, in typing order
                if (FixQueued()) continue;
                noJobs = true;
                // Replay the keystrokes held back during typing, now as normal input; if some replayed ones are still on
                // their way, the last of them starts it
                if (replayLeft == 0 && !replaying) StartReplay();
            }
        }
    }

    // {date} and the rest are filled in on this thread, not on the hook's: the clipboard can take a while to answer.
    // The fix as remembered for undo becomes what is typed; with {cursor} the caret moves back, so there is no undo
    void FillPlaceholders(Job job)
    {
        int back;
        string text = Placeholder.Fill(job.Text, out back);
        lock (sync)
        {
            if (last != null && last.Replaced == job.Text) { last.Replaced = text; last.LastWordLength = Steps(text); }
            if (history.Count > 0 && history[history.Count - 1].Shown == job.Text) history[history.Count - 1].Shown = text;
            if (back > 0) { last = null; history.Clear(); }
        }
        job.Text = text;
        job.CaretBack = back;
    }

    // An unchecked word, and the focus has moved in the window in front since it ended (a script moved it, a touch, a
    // page that put the focus into its password field): it may have been typed elsewhere, so it isn't fixed later
    // Why a word before a fixed one doesn't go with it, or null if it may
    string RetroStop(WordRec p, LayoutTable layout)
    {
        if (p.TerminatorVk != 0x20) return "not followed by a space";
        if (p.Changed) return "changed already";
        if (p.Layout != layout) return "another layout";
        if (IsIgnored(p.Shown)) return "in Never correct";
        if (MovedSince(p)) return "the focus moved since";
        return null;
    }

    bool MovedSince(WordRec p)
    {
        return p.Unchecked && (guard == null || p.FocusSeq == -1 || p.FocusSeq != guard.FocusChanges);
    }

    // A click since the fix was queued: where the focus is now says nothing about where the word was typed
    volatile int focusEpoch;

    // Waits up to 1.5 seconds for a check of the focus made after the given time; true if it found no password field
    bool AwaitCheck(int from, int epoch)
    {
        if (guard == null) return false;
        var clock = Stopwatch.StartNew();
        long asked = -1000;
        while (clock.ElapsedMilliseconds < 1500)
        {
            if (epoch != focusEpoch) return false;
            bool password; int at;
            guard.Read(out password, out at);
            if (GuardClock.After(at, from)) return !password;
            // Urgent: a fix and the keys typed after it wait for this answer
            if (clock.ElapsedMilliseconds - asked >= 200) { guard.RequestCheck(true); asked = clock.ElapsedMilliseconds; }
            Thread.Sleep(1);
        }
        return false;
    }

    // A fix that waited for the check of the focus and didn't get a clear answer: not typed, and nothing of the word is
    // kept. Only the key that ended it, held back for the fix, goes to the app
    void Withdraw(Job job, string why = "the focus wasn't checked in time")
    {
        lock (sync)
        {
            history.Clear();
            Forget(job.Recent);
            if (last != null) { Forget(last.Recent); last = null; }
            if (job.Expansion) Interlocked.Decrement(ref expansionCount);
            else Interlocked.Decrement(ref correctionCount);
        }
        // A click since: the caret is elsewhere now. The space or Enter that ended the word would land there (an Enter
        // could send a chat message half-written), so it stays untyped, and the reason isn't the focus check
        bool clicked = job.Epoch != focusEpoch;
        Diagnose(job.Hwnd, "fix withdrawn: " + (clicked ? "a click moved the caret before it was typed" : why));
        if (clicked) return;
        Explain(job.Hwnd, "not-checked");
        // A fix whose space or Enter is on screen already (an accepted hint, a typo fix): nothing to type back
        if (!job.OwnsTerminator) return;
        Execute(new Job { Text = "", TerminatorVk = job.TerminatorVk, EndShift = job.EndShift, Hwnd = job.Hwnd, Gen = job.Gen });
    }

    // A fix not typed after all, under sync: off the tray list and out of the words fixed lately
    void Forget(RecentFix fix)
    {
        if (fix == null) return;
        recent.Remove(fix);
        if (fix.Lately != null) fixedLately.RemoveAll(f => fix.Lately.Contains(f));
    }

    // A fix that isn't typed after all: it isn't listed among the fixes, and Pause has nothing to take back
    void NotTyped(Job job)
    {
        lock (sync)
        {
            Forget(job.Recent);
            if (last != null && last.Hwnd == job.Hwnd) last = null;
            history.Clear();
        }
    }

    void Execute(Job job)
    {
        lock (sync)
        {
            // Given up by the 3-second rule, which gave its keys back: typed now, it would erase newer text
            if (job.Gen != stuckGen) { Diagnose(job.Hwnd, "fix dropped: it was given up as stuck"); NotTyped(job); return; }
            // On its way: too late for the 3-second rule to give its terminator back (the job the worker is on too, when
            // this one types what that one swallowed)
            job.Started = true;
            var r = running;
            if (r != null) r.Started = true;
        }
        var inputs = new List<W.INPUT>();
        if (job.CtrlComboVk != 0)
        {
            // Ctrl was down when this was queued; the side the user holds is taken from the hook, since the undo before
            // this let go of both sides and GetAsyncKeyState no longer tells them apart
            int side = W.HoldsRightCtrl ? 0xA3 : 0xA2;
            inputs.Add(W.Key((ushort)side, 0, W.ExtendedFlag(side)));
            W.AddKey(inputs, job.CtrlComboVk);
            W.Send(inputs);
            // Let go of meanwhile (a slow undo in Notepad takes a moment): its physical release came before this press
            // and won't lift it, so it is lifted here. Checked after sending, so a release just now isn't missed
            if (!W.HoldsCtrl) W.Send(new List<W.INPUT> { W.Key((ushort)side, 0, W.ExtendedFlag(side) | 2) });
            return;
        }
        // The user switched windows in the meantime: typing there would erase and write into the wrong text
        if (job.Hwnd != IntPtr.Zero && W.GetForegroundWindow() != job.Hwnd)
        {
            if (diagnose) WriteDiagnostics(W.ProcessName(job.Hwnd) + "  fix not typed: " + W.ProcessName(W.GetForegroundWindow()) + " came to the front first");
            NotTyped(job);
            return;
        }
        // With Ctrl held, Backspace would erase whole words: lift Ctrl first
        if (job.ReleaseCtrl) { W.AddKeyUp(inputs, 0xA2); W.AddKeyUp(inputs, 0xA3); W.AddKeyUp(inputs, 0x11); }
        if (job.ToggleCaps) W.AddKey(inputs, 0x14);
        for (int i = 0; i < job.Backspaces; i++) W.AddKey(inputs, 0x08);
        foreach (char c in job.Text)
        {
            // A line break as Shift+Enter: a new line in chats too, where a plain Enter would send the message half-written
            if (c == '\n') { W.AddKeyDown(inputs, 0xA0); W.AddKey(inputs, 0x0D); W.AddKeyUp(inputs, 0xA0); }
            else if (c == '\t') W.AddKey(inputs, 0x09);
            else if (c != '\r') W.AddUnicode(inputs, c);
        }
        // Enter or Tab typed as it was pressed: Shift+Enter whose Shift is let go of by now is Shift+Enter still
        bool addShift = job.EndShift == 2 && !W.HoldsShift;
        if (addShift) W.AddKeyDown(inputs, 0xA0);
        if (job.TerminatorVk != 0) W.AddKey(inputs, job.TerminatorVk);
        if (addShift) W.AddKeyUp(inputs, 0xA0);
        for (int i = 0; i < job.CaretBack + (job.CaretBack > 0 && job.TerminatorVk != 0 ? 1 : 0); i++) W.AddKey(inputs, 0x25, true);   // Left
        bool paced = W.NeedsPacing(job.Hwnd);
        if (inputs.Count > 0)
        {
            // Modifiers the user holds right now (pressed after the word ended, for the next shortcut) are let go of
            // while the fix types and pressed back after it: with Ctrl, Backspace erases whole words; with Alt it is
            // Undo. Ctrl that an undo by Ctrl+Z lifted stays up, and Shift matters to the arrows after
            // {cursor} and to an Enter or Tab pressed without it: held for the next capital letter, it would make them
            // Shift+Enter (a chat message not sent) and Shift+Tab
            int mods = W.AltKeys | W.WinKeys | (job.ReleaseCtrl ? 0 : W.CtrlKeys) |
                       ((job.CaretBack > 0 || job.EndShift == 1) && job.Text.IndexOf('\n') < 0 ? W.ShiftKeys : 0);
            // A long text typed slowly isn't a stuck correction: the 3-second rule counts from when it will be through
            if (paced) lock (sync) pendingSince = Environment.TickCount + inputs.Count * 6;
            if (!W.SendFix(inputs, mods, paced))
            {
                // Windows didn't take them all (a window with more rights came up, the secure desktop): what is on
                // screen isn't known, so nothing is remembered about it
                Diagnose(job.Hwnd, "fix not typed in full: Windows didn't take all the keys");
                NotTyped(job);
                return;
            }
            // (not with {cursor}: the text after the caret isn't read, so it would never be found in place)
            if (diagnose && job.Text.Length > 0 && job.CaretBack == 0) CheckFix(job);
        }
        if (job.Layout != IntPtr.Zero)
        {
            W.SwitchLayout(job.Hwnd, job.Layout);
            // Keys held meanwhile replay after this: in the old layout they would type the wrong letters. The switch
            // usually lands within a few milliseconds; the fallback in SwitchLayout comes after 100
            var clock = Stopwatch.StartNew();
            while (clock.ElapsedMilliseconds < 200 && W.LayoutHkl(job.Hwnd) != job.Layout) Thread.Sleep(1);
        }
        // Notepad works on the text when a word ends (its own autocorrection) and when the layout changes, and a key
        // arriving right then is lost: "паспорт" came out "ааспорт", "dog" "og". A typist's next key comes this much
        // later; the keys held meanwhile wait for it too
        if (paced && (job.TerminatorVk != 0 || job.Layout != IntPtr.Zero)) Thread.Sleep(80);
    }

    // The word these keys type in the given layout
    static string Build(List<KeyStroke> keys, LayoutTable t) { return t.Type(keys); }

    // пРИВЕТ → Привет (accidental CapsLock), ПРивет → Привет (Shift held too long).
    // lang: the word's language where the case of a letter depends on it — Turkish i is İ and I is ı, a Greek Σ at
    // the end of a word is ς
    static string FixCase(string w, out bool capsMistake, string lang = null)
    {
        capsMistake = false;
        var culture = lang == "tr" ? TurkishCulture : System.Globalization.CultureInfo.InvariantCulture;
        var idx = new List<int>();
        for (int i = 0; i < w.Length; i++) if (char.IsLetter(w[i])) idx.Add(i);
        if (idx.Count < 3) return w;

        var chars = w.ToCharArray();
        bool restUpper = true, restLower = true;
        for (int j = 1; j < idx.Count; j++)
        {
            if (!char.IsUpper(chars[idx[j]])) restUpper = false;
            if (j >= 2 && !char.IsLower(chars[idx[j]])) restLower = false;
        }

        if (char.IsLower(chars[idx[0]]) && restUpper)
        {
            foreach (int i in idx) chars[i] = char.IsUpper(chars[i]) ? char.ToLower(chars[i], culture) : char.ToUpper(chars[i], culture);
            int end = idx[idx.Count - 1];
            if (lang == "el" && chars[end] == 'σ') chars[end] = 'ς';
            capsMistake = true;
            return new string(chars);
        }
        if (idx.Count >= 4 && char.IsUpper(chars[idx[0]]) && char.IsUpper(chars[idx[1]]) && restLower)
        {
            chars[idx[1]] = char.ToLower(chars[idx[1]], culture);
            return new string(chars);
        }
        return w;
    }

    static readonly System.Globalization.CultureInfo TurkishCulture = new System.Globalization.CultureInfo("tr-TR");

    public volatile bool QuietFullscreen = true;

    // Layouts KeyFish never switches to by itself (no-auto-layouts.txt): a rarely used third layout that took ordinary
    // words for its own. A fix by hand (Pause, hotkeys) still goes there
    volatile HashSet<long> NoAutoLayouts = new HashSet<long>();
    readonly string noAutoPath;
    DateTime noAutoStamp;
    bool AutoTarget(LayoutTable t) { return !NoAutoLayouts.Contains(t.Hkl.ToInt64()); }

    // Focus is in a password field (any app, browsers included): then nothing is corrected or remembered.
    // The check itself runs in a separate guard process, see PasswordGuard.cs
    PasswordGuardClient guard;
    bool passwordFocused { get { return guard != null && guard.Password; } }
    volatile int wordStartedAt;
    int wordFocusSeq = -1;               // the guard's count of focus changes when the word began

    // Focus was checked after this word started; otherwise we can't know it isn't a password
    // The password guard answers checks; while it doesn't, nothing is corrected (shown by the tray icon)
    public bool GuardAnswering { get { return guard != null && guard.Answering; } }   // no check at all is never "answering"
    // Not answering because the guard hasn't answered once since it started (or there is none), not because of a slow app
    public bool GuardStarting { get { return guard == null || !guard.Started; } }

    void RequestFocusCheck() { if (guard != null) guard.RequestCheck(); }

    int lastWordCheck;

    // A letter asks for a check of the focus until one made after the word began has found the text field itself;
    // after that only every 300 ms. Asked for on every letter, the checks queued behind each other, ten a second, and
    // under load the last letter's check ended long after the word did
    void RequestWordCheck()
    {
        if (guard == null) return;
        bool password, definite; int at;
        guard.Read(out password, out at, out definite);
        int now = Environment.TickCount;
        bool fresh = GuardClock.After(at, wordStartedAt);
        if (definite && fresh && now - lastWordCheck < 300) return;
        lastWordCheck = now;
        // Urgent while nothing vouches for this word yet: its fix would wait for the answer
        guard.RequestCheck(!fresh);
    }

    // A full-screen game, presentation or video: typing there isn't text, so don't correct
    static bool IsFullscreen(IntPtr hwnd)
    {
        int state;
        // 2 — full-screen app, 3 — Direct3D game, 4 — presentation mode
        if (W.SHQueryUserNotificationState(out state) == 0 && (state == 2 || state == 3 || state == 4)) return true;

        string cls = W.ClassName(hwnd);
        if (cls == "Progman" || cls == "WorkerW" || cls == "Shell_TrayWnd") return false;
        // A maximized window is an ordinary one, even where it covers the whole monitor (an auto-hidden taskbar,
        // a second monitor without one); games and videos go full screen without being maximized
        if (W.IsZoomed(W.GetAncestor(hwnd, 2))) return false;   // GA_ROOT
        W.RECT r;
        var mi = new W.MONITORINFO { cbSize = Marshal.SizeOf(typeof(W.MONITORINFO)) };
        if (!W.GetWindowRect(hwnd, out r) || !W.GetMonitorInfo(W.MonitorFromWindow(hwnd, 2), ref mi)) return false;
        // A normal maximized window stops at the taskbar; a full-screen one covers the whole monitor
        return r.left <= mi.rcMonitor.left && r.top <= mi.rcMonitor.top &&
               r.right >= mi.rcMonitor.right && r.bottom >= mi.rcMonitor.bottom;
    }

    static readonly uint ownPid = (uint)Process.GetCurrentProcess().Id;

    // Nothing is corrected in KeyFish's own settings window
    internal static bool IsOwnWindow(IntPtr hwnd)
    {
        uint pid;
        W.GetWindowThreadProcessId(hwnd, out pid);
        return pid == ownPid;
    }

    // Diagnostics, off unless debug-log.txt exists next to the settings files: one line per word with the app, what KeyFish
    // decided and why, the word's length and how fresh the password check was. Never the word itself
    readonly string diagnosePath;
    volatile bool diagnose;

    void Diagnose(IntPtr hwnd, string what)
    {
        if (!diagnose) return;
        string check = "not running";
        if (guard != null)
        {
            bool p; int at;
            guard.Read(out p, out at);
            check = at == 0 ? "not answered yet" : (at - wordStartedAt) + " ms after the word began";
        }
        // Not even its length for a word in a password field
        string keys = what.IndexOf("password", StringComparison.Ordinal) >= 0 ? "" : word.Count + " keys, " + (sentKeys > 0 ? sentKeys + " sent by a program (" + senders + "), " : "") + (twiceKeys > 0 ? twiceKeys + " came twice, " : "");
        string line = DateTime.Now.ToString("HH:mm:ss.fff") + "  " + W.ProcessName(hwnd) + "  " + what + "  (" + keys + "password check " + check + ")\r\n";
        FileQueue.Run(() => File.AppendAllText(diagnosePath, line, Encoding.UTF8));
    }

    // Diagnostics too: every half minute while keys come, one line on how long the keyboard hook took per key (each
    // millisecond there is added to every key in every app), the memory KeyFish holds and its processor time
    readonly HookPerf perf = new HookPerf();
    public static DateTime ReadyAt;   // the tray icon is up

    // Diagnostics: a moment after a fix is typed, the guard reads the text before the caret and says whether the fix is
    // there as typed. Finds the apps that mangle typed input (Notepad of Windows 11 did) without anyone noticing. Only the
    // verdict goes into the log, never the text
    void CheckFix(Job job)
    {
        var g = guard;
        if (g == null || job.Text.Length > GuardNames.VerifyChars - 1) return;
        string expected = job.Text.Replace("\r\n", "\n") + (job.TerminatorVk == 0x20 ? " " : "");
        string app = W.ProcessName(job.Hwnd);
        // One at a time: a check waits up to a second and a half, and fixes in a row would tie up the thread pool that
        // replays held keys. A fix made meanwhile goes unchecked
        if (Interlocked.CompareExchange(ref checkingFix, 1, 0) != 0) return;
        ThreadPool.QueueUserWorkItem(_ =>
        {
            try
            {
                Thread.Sleep(150);   // the app takes the keys in first
                int r = g.Verify(expected, 1500);
                WriteDiagnostics(app + "  fix check: " + (r == 1 ? "in place" : r == 2 ? "in place, the app changed its case" :
                                                          r == 3 ? "NOT IN PLACE: the app changed or lost the typed text" : "the text can't be read here"));
            }
            catch (Exception ex) { Failed("the check of a fix", ex); }   // an error on the thread pool would end KeyFish
            finally { Volatile.Write(ref checkingFix, 0); }
        });
    }
    int checkingFix;

    // Diagnostics from elsewhere in KeyFish (the hotkeys): what happened, never any text
    public void Note(IntPtr hwnd, string what)
    {
        if (diagnose) WriteDiagnostics(W.ProcessName(hwnd) + "  " + what);
    }

    // The same, about KeyFish itself
    public void Note(string what)
    {
        if (diagnose) WriteDiagnostics("KeyFish  " + what);
    }

    public bool Diagnosing { get { return diagnose; } }

    // An error swallowed so typing goes on: its type and where, never its message (it may quote text)
    void Failed(string where, Exception ex)
    {
        if (!diagnose) return;
        var site = ex.TargetSite;
        WriteDiagnostics("error in " + where + ": " + ex.GetType().Name + (site != null ? " in " + (site.DeclaringType != null ? site.DeclaringType.Name + "." : "") + site.Name : ""));
    }

    // A word being typed is forgotten before it ended: nothing is decided about it, and before this line nothing showed it
    void Dropped(IntPtr hwnd, string why)
    {
        if (diagnose && word.Count > 0) Diagnose(hwnd, "word dropped: " + why);
    }

    void WriteDiagnostics(string line)
    {
        line = DateTime.Now.ToString("HH:mm:ss.fff") + "  " + line + "\r\n";
        FileQueue.Run(() => File.AppendAllText(diagnosePath, line, Encoding.UTF8));
    }

    // Used on the hook thread alone (the hook and the watchdog timer): no locks
    class HookPerf
    {
        static readonly double TicksPerMs = Stopwatch.Frequency / 1000.0;
        static readonly double[] Limits = { 0.1, 0.5, 1, 2, 5, 20 };
        readonly int[] counts = new int[Limits.Length + 1];
        int keys, ticks, maxLate, lateKeys;
        double totalMs, maxMs;
        bool startWritten;

        public void Hook(long elapsed, int late)
        {
            if (late > maxLate && late < 60000) maxLate = late;   // a key replayed long after it was pressed isn't late
            if (late >= 100 && late < 60000) lateKeys++;
            double ms = elapsed / TicksPerMs;
            int i = 0;
            while (i < Limits.Length && ms >= Limits[i]) i++;
            counts[i]++;
            keys++;
            totalMs += ms;
            if (ms > maxMs) maxMs = ms;
        }

        // Every 2 seconds
        public void Tick(KeyboardWatcher w)
        {
            if (!startWritten && ReadyAt != DateTime.MinValue && LayoutSet.ModelsLoaded != DateTime.MinValue)
            {
                startWritten = true;
                FileQueue.Run(() =>
                {
                    DateTime launched = Process.GetCurrentProcess().StartTime;
                    w.WriteDiagnostics("start: tray icon " + (int)(ReadyAt - launched).TotalMilliseconds + " ms after launch, language models (" +
                                       LayoutSet.ModelsLoadedLangs + ") " + (int)(LayoutSet.ModelsLoaded - launched).TotalMilliseconds + " ms");
                });
            }
            if (++ticks < 15) return;
            ticks = 0;
            if (keys == 0) return;
            var line = new StringBuilder();
            line.AppendFormat(CultureInfo.InvariantCulture, "perf: {0} keys, hook {1:0.000} ms on average, {2:0.0} ms at most;", keys, totalMs / keys, maxMs);
            for (int i = 0; i < counts.Length; i++)
                line.AppendFormat(CultureInfo.InvariantCulture, " {0}{1} ms: {2};", i == counts.Length - 1 ? "over " : "under ",
                                  i == counts.Length - 1 ? Limits[i - 1] : Limits[i], counts[i]);
            line.AppendFormat(CultureInfo.InvariantCulture, " waited for the hook up to {0} ms, {1} keys over 100 ms;", maxLate, lateKeys);
            // Process figures take a snapshot of all processes in Windows, milliseconds the hook thread can't spare
            FileQueue.Run(() =>
            {
                var p = Process.GetCurrentProcess();
                line.AppendFormat(CultureInfo.InvariantCulture, " managed {0:0.0} MB, private {1:0.0} MB, processor {2:0.0} s",
                                  GC.GetTotalMemory(false) / 1048576.0, p.PrivateMemorySize64 / 1048576.0, p.TotalProcessorTime.TotalSeconds);
                if (w.guard != null) line.Append("; password check: " + w.guard.Usage());
                line.Append(Latency.Take());
                w.WriteDiagnostics(line.ToString());
            });
            Array.Clear(counts, 0, counts.Length);
            keys = maxLate = lateKeys = 0;
            totalMs = maxMs = 0;
        }
    }

    // No automatic fixes here: the app is off or set to hotkeys only
    bool IsExcluded(IntPtr hwnd) { return excluded.Mode(hwnd) != AppMode.Full; }

    // The app is turned off by its name. No title is read: this is asked as windows change, not when a hotkey is pressed
    public bool TurnedOffHere(IntPtr hwnd) { return hwnd != IntPtr.Zero && excluded.Mode(W.ProcessName(hwnd), null) == AppMode.Off; }

    // Hotkeys on text work through Ctrl+C and Ctrl+V. Not in an excluded app (in a terminal Ctrl+C stops the running
    // command) and never in a password field: a fresh check of the focus is asked for and waited for, up to 1.2 seconds
    public bool HotkeyAllowed(IntPtr hwnd) { return HotkeyVerdict(hwnd) == HotkeyHere.Yes; }

    // Yes: a hotkey may act here. No: surely not (an app turned off, a password field): its keys go on to the app.
    // Unknown: no answer in time, or KeyFish's own window: the keys are kept, as an app would get them a second late
    public enum HotkeyHere { Yes, No, Unknown }

    public HotkeyHere HotkeyVerdict(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || IsOwnWindow(hwnd)) return HotkeyHere.Unknown;
        if (excluded.Mode(hwnd) == AppMode.Off || IsPasswordField(hwnd)) return HotkeyHere.No;
        if (guard == null) return HotkeyHere.Unknown;
        int asked = GuardClock.Now;
        using (W.Precise())
        {
            var clock = Stopwatch.StartNew();
            long last = -1000;
            // Asked again until the answer is clear: for 0.7 s after the focus moves a browser or Teams gives none, and a
            // remote session leaves the computer less time
            while (clock.ElapsedMilliseconds < 1200)
            {
                if (clock.ElapsedMilliseconds - last >= 100) { guard.RequestCheck(true); last = clock.ElapsedMilliseconds; }
                bool password; int at;
                guard.Read(out password, out at);
                if (GuardClock.After(at, asked)) return password ? HotkeyHere.No : HotkeyHere.Yes;
                Thread.Sleep(1);
            }
        }
        return HotkeyHere.Unknown;
    }

    // A Win32 password box (ES_PASSWORD), as a second look besides the guard's. Any edit control: the system's "Edit",
    // WinForms' "WindowsForms10.EDIT…", RichEdit, Delphi's "TEdit". The focus of the window in front's input thread,
    // which may be a child window of another thread than the top window's
    static bool IsPasswordField(IntPtr hwnd)
    {
        var info = new W.GUITHREADINFO();
        info.cbSize = Marshal.SizeOf(info);
        if (!W.GetGUIThreadInfo(0, ref info) || info.hwndFocus == IntPtr.Zero)
        {
            uint pid;
            if (!W.GetGUIThreadInfo(W.GetWindowThreadProcessId(hwnd, out pid), ref info) || info.hwndFocus == IntPtr.Zero) return false;
        }
        return (W.GetWindowLong(info.hwndFocus, -16) & 0x20) != 0 && W.ClassName(info.hwndFocus).IndexOf("edit", StringComparison.OrdinalIgnoreCase) >= 0;
    }
}

// A keystroke held back while a correction was typed, with the modifiers that were down
// A key held back while a correction is typed, replayed as it came: with its scan code and extended flag, so an arrow
// stays an arrow for apps that read those (games, remote desktops), not a numpad key
struct HeldKey { public int Vk, Scan; public bool Extended, Shift, Ctrl, Alt, Win; }

public enum AppMode { Full, HotkeysOnly, Off }

// Values filled into a replacement when it is typed: {date}, {time}, {clipboard} (its text, up to 2000 characters), and
// {cursor}, where the caret is left
static class Placeholder
{
    static readonly string[] Names = { "{date}", "{time}", "{clipboard}", "{cursor}" };

    public static bool Has(string text)
    {
        foreach (string n in Names) if (text.IndexOf(n, StringComparison.OrdinalIgnoreCase) >= 0) return true;
        return false;
    }

    // back: how many characters after {cursor} (the first one; the others are dropped)
    public static string Fill(string text, out int back)
    {
        // Split at {cursor} first: the clipboard may hold "{cursor}" too, and that one is just text
        string before = text, after = null;
        int at = text.IndexOf("{cursor}", StringComparison.OrdinalIgnoreCase);
        if (at >= 0) { before = text.Substring(0, at); after = Replace(text.Substring(at + 8), "{cursor}", () => ""); }
        string clip = null;
        Func<string> clipboard = () => clip ?? (clip = ClipboardText() ?? "");
        string head = Fill(before, clipboard), tail = after == null ? "" : Fill(after, clipboard);
        // Characters after the caret, as typed: a line break is one (Shift+Enter), "\r" is never typed
        back = after == null ? 0 : KeyboardWatcher.Steps(tail);   // Left goes by characters: an emoji is one
        return head + tail;
    }

    static string Fill(string s, Func<string> clipboard)
    {
        var now = DateTime.Now;
        s = Replace(s, "{date}", () => now.ToString("d", CultureInfo.CurrentCulture));
        s = Replace(s, "{time}", () => now.ToString("t", CultureInfo.CurrentCulture));
        return Replace(s, "{clipboard}", clipboard);
    }

    static string Replace(string s, string name, Func<string> value)
    {
        int at = s.IndexOf(name, StringComparison.OrdinalIgnoreCase);
        if (at < 0) return s;
        string v = value() ?? "";
        var sb = new StringBuilder();
        int from = 0;
        for (; at >= 0; at = s.IndexOf(name, from, StringComparison.OrdinalIgnoreCase))
        {
            sb.Append(s, from, at - from).Append(v);
            from = at + name.Length;
        }
        return sb.Append(s, from, s.Length - from).ToString();
    }

    // The clipboard is read on a thread of its own (it must be single-threaded) and given half a second: an app that
    // holds the clipboard open can't hold the typing up
    static string ClipboardText()
    {
        // Through Windows' clipboard functions, as Clip does elsewhere: OLE's Clipboard.GetText could take KeyFish down
        // over a broken object another app had put there
        string text = null;
        var t = new Thread(() => { try { text = Clip.Text(true); } catch { } }) { IsBackground = true };
        t.Start();
        if (!t.Join(500)) return "";
        if (text != null && text.Length > 2000) text = text.Substring(0, 2000);
        return text;
    }
}

// exclusions.txt: what KeyFish does in an app. One rule a line:
//   code                    off: no automatic fixes, no hotkeys on text (in a terminal Ctrl+C stops the running command)
//   code = hotkeys          hotkeys only: nothing is fixed by itself, the hotkeys work
//   title: KeePass          by the window title: the title contains the text; * stands for any characters
//   title: * - ssh = hotkeys
// A title is read only to be matched, when a word ends or a hotkey is pressed, and is kept nowhere
public class AppRules
{
    public const string TitlePrefix = "title:";
    readonly Dictionary<string, AppMode> apps = new Dictionary<string, AppMode>(StringComparer.OrdinalIgnoreCase);
    // Title rules as patterns for Fits: text alone is "*text*"
    readonly List<KeyValuePair<string, AppMode>> titles = new List<KeyValuePair<string, AppMode>>();

    // "name = hotkeys" → name, true; "name" → name, false
    public static string Split(string line, out bool hotkeysOnly)
    {
        string s = line.Trim();
        hotkeysOnly = false;
        int eq = s.LastIndexOf('=');
        if (eq > 0 && s.Substring(eq + 1).Trim().Equals("hotkeys", StringComparison.OrdinalIgnoreCase))
        {
            hotkeysOnly = true;
            s = s.Substring(0, eq).Trim();
        }
        return s;
    }

    // "title: …", also with a space before the colon, as a hand-edited file or French habit may have it ("title : …")
    public static bool IsTitleRule(string rule)
    {
        const string word = "title";
        return rule.StartsWith(word, StringComparison.OrdinalIgnoreCase) && rule.Substring(word.Length).TrimStart(' ', ' ').StartsWith(":", StringComparison.Ordinal);
    }

    public static AppRules Parse(IEnumerable<string> lines)
    {
        var r = new AppRules();
        foreach (string line in lines)
        {
            if (line.Trim().Length == 0 || line.TrimStart().StartsWith("#")) continue;
            bool hotkeys;
            string s = Split(line, out hotkeys);
            var mode = hotkeys ? AppMode.HotkeysOnly : AppMode.Off;
            if (IsTitleRule(s))
            {
                string pattern = s.Substring(s.IndexOf(':') + 1).Trim();
                if (pattern.Trim('*').Length == 0) continue;   // "*" alone would turn KeyFish off everywhere
                bool whole = pattern.IndexOf('*') >= 0 || pattern.IndexOf('?') >= 0;
                r.titles.Add(new KeyValuePair<string, AppMode>(whole ? pattern : "*" + pattern + "*", mode));
                continue;
            }
            if (s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) s = s.Substring(0, s.Length - 4);
            AppMode was;
            if (s.Length > 0 && (!r.apps.TryGetValue(s, out was) || was < mode)) r.apps[s] = mode;
        }
        return r;
    }

    // The strictest rule that fits the window: off over hotkeys only over full
    public AppMode Mode(IntPtr hwnd)
    {
        AppMode mode = ForApp(W.ProcessName(hwnd));
        if (mode == AppMode.Off || titles.Count == 0) return mode;
        return ForTitle(mode, W.WindowTitle(hwnd));
    }

    // The same for a process name and a window title already read
    public AppMode Mode(string process, string title) { return ForTitle(ForApp(process), title); }

    AppMode ForApp(string process)
    {
        AppMode mode;
        return apps.TryGetValue(process ?? "", out mode) ? mode : AppMode.Full;
    }

    AppMode ForTitle(AppMode mode, string title)
    {
        if (mode == AppMode.Off || string.IsNullOrEmpty(title)) return mode;
        foreach (var t in titles)
            if (t.Value > mode && Fits(t.Key, title)) mode = t.Value;
        return mode;
    }

    // The whole text fits the pattern: * is any run of characters, ? any one, a letter is itself in either case.
    // One pass with a single place to go back to, the last *. A regular expression made of the pattern went back to
    // every * in turn: "*a*a*a*a*a*a*b" took 12 seconds on a title of sixty letters "a", in the keyboard hook
    public static bool Fits(string pattern, string text)
    {
        int p = 0, t = 0, star = -1, mark = 0;
        while (t < text.Length)
        {
            if (p < pattern.Length && pattern[p] == '*') { star = p++; mark = t; }
            else if (p < pattern.Length && (pattern[p] == '?' || char.ToLowerInvariant(pattern[p]) == char.ToLowerInvariant(text[t]))) { p++; t++; }
            else if (star >= 0) { p = star + 1; t = ++mark; }
            else return false;
        }
        while (p < pattern.Length && pattern[p] == '*') p++;
        return p == pattern.Length;
    }
}

static class W
{
    public static readonly UIntPtr Marker = (UIntPtr)0x4C464958; // marks our own input so the hook skips it
    public static readonly UIntPtr ReplayMarker = (UIntPtr)0x4C465250; // a held key replayed: the hook handles it as typed
    public static readonly UIntPtr ProbeMarker = (UIntPtr)0x4C465042;  // checks the hook is alive: the hook swallows it
    public const int WH_KEYBOARD_LL = 13, WH_MOUSE_LL = 14;

    public delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    public struct KBDLLHOOKSTRUCT { public uint vkCode, scanCode, flags, time; public UIntPtr dwExtraInfo; }

    [StructLayout(LayoutKind.Sequential)]
    public struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public UIntPtr dwExtraInfo; }

    [StructLayout(LayoutKind.Sequential)]
    public struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public UIntPtr dwExtraInfo; }

    [StructLayout(LayoutKind.Explicit)]
    public struct InputUnion { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }

    [StructLayout(LayoutKind.Sequential)]
    public struct INPUT { public uint type; public InputUnion u; }

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int left, top, right, bottom; }

    [StructLayout(LayoutKind.Sequential)]
    public struct MONITORINFO { public int cbSize; public RECT rcMonitor, rcWork; public uint dwFlags; }

    [DllImport("shell32.dll")] public static extern int SHQueryUserNotificationState(out int state);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);
    [DllImport("user32.dll")] public static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")] public static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);

    [StructLayout(LayoutKind.Sequential)]
    public struct GUITHREADINFO
    {
        public int cbSize, flags;
        public IntPtr hwndActive, hwndFocus, hwndCapture, hwndMenuOwner, hwndMoveSize, hwndCaret;
        public RECT rcCaret;
    }

    [DllImport("user32.dll", SetLastError = true)] public static extern IntPtr SetWindowsHookEx(int idHook, HookProc fn, IntPtr hMod, uint threadId);
    [DllImport("user32.dll")] public static extern bool UnhookWindowsHookEx(IntPtr hhk);
    [DllImport("user32.dll")] public static extern bool GetLastInputInfo(ref LASTINPUTINFO info);
    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder name, ref int size);

    [StructLayout(LayoutKind.Sequential)]
    public struct LASTINPUTINFO { public uint cbSize, dwTime; }

    // The window's process name as Task Manager shows it, without .exe; "" if unknown. Asked each time instead of
    // cached by process id: ids are reused, and a stale name could treat a terminal as some excluded app or back
    // The last answer is kept for the same window of the same process (each word end asks again): a window belongs to one
    // process for its whole life, and a reused process id comes with other windows
    public static string ProcessName(IntPtr hwnd)
    {
        uint pid;
        GetWindowThreadProcessId(hwnd, out pid);
        var known = lastName;
        if (pid != 0 && known != null && known.Hwnd == hwnd && known.Pid == pid) return known.Name;
        string name = ImageName(hwnd);
        // Store apps (Mail, Calculator, WhatsApp…) live inside a frame window owned by ApplicationFrameHost;
        // the app itself is the process of the CoreWindow in that frame. Not kept: the frame gets its app a moment late
        if (string.Equals(name, "ApplicationFrameHost", StringComparison.OrdinalIgnoreCase))
        {
            IntPtr core = FindWindowEx(hwnd, IntPtr.Zero, "Windows.UI.Core.CoreWindow", null);
            if (core != IntPtr.Zero) name = ImageName(core);
        }
        else if (pid != 0 && name.Length > 0) lastName = new KnownWindow { Hwnd = hwnd, Pid = pid, Name = name };
        return name;
    }

    sealed class KnownWindow { public IntPtr Hwnd; public uint Pid; public string Name; public bool MoreRights; }
    static volatile KnownWindow lastName, lastRights;

    // Top-level windows of a class, e.g. every Store app frame ("ApplicationFrameWindow")
    public static List<IntPtr> TopWindows(string cls)
    {
        var list = new List<IntPtr>();
        for (IntPtr h = FindWindowEx(IntPtr.Zero, IntPtr.Zero, cls, null); h != IntPtr.Zero && list.Count < 256; h = FindWindowEx(IntPtr.Zero, h, cls, null))
            list.Add(h);
        return list;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string title);
    [DllImport("user32.dll")] public static extern bool IsZoomed(IntPtr hwnd);
    [DllImport("user32.dll")] public static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
    [StructLayout(LayoutKind.Sequential)] public struct PT { public int X, Y; }
    [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(PT point);

    [DllImport("advapi32.dll", SetLastError = true)] static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);
    [DllImport("advapi32.dll", SetLastError = true)] static extern bool GetTokenInformation(IntPtr token, int cls, IntPtr info, int length, out int returned);
    [DllImport("advapi32.dll")] static extern IntPtr GetSidSubAuthorityCount(IntPtr sid);
    [DllImport("advapi32.dll")] static extern IntPtr GetSidSubAuthority(IntPtr sid, uint index);
    [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();

    static int ownIntegrity = -1;

    // The window belongs to an app with more rights than KeyFish (run as administrator, or a system window such as
    // Task Manager): Windows doesn't let a program with fewer rights see the keys typed there or type into it.
    // True also when the app's rights can't be read at all — that happens to exactly such apps
    public static bool HasMoreRights(IntPtr hwnd)
    {
        if (ownIntegrity < 0) ownIntegrity = Math.Max(0, Integrity(GetCurrentProcess()));
        uint pid;
        GetWindowThreadProcessId(hwnd, out pid);
        if (pid == 0) return false;
        // A process's rights don't change while it runs: kept for the same window, as ProcessName is
        var known = lastRights;
        if (known != null && known.Hwnd == hwnd && known.Pid == pid) return known.MoreRights;
        IntPtr h = OpenProcess(0x1000, false, pid);   // PROCESS_QUERY_LIMITED_INFORMATION
        if (h == IntPtr.Zero) return true;
        try
        {
            int level = Integrity(h);
            bool more = level < 0 || level > ownIntegrity;
            if (level >= 0) lastRights = new KnownWindow { Hwnd = hwnd, Pid = pid, MoreRights = more };
            return more;
        }
        finally { CloseHandle(h); }
    }

    // The process's integrity level (0x2000 a normal app, 0x3000 run as administrator, 0x4000 system); -1 if unreadable
    static int Integrity(IntPtr process)
    {
        IntPtr token;
        if (!OpenProcessToken(process, 0x0008, out token)) return -1;   // TOKEN_QUERY
        IntPtr buffer = IntPtr.Zero;
        try
        {
            int size;
            GetTokenInformation(token, 25, IntPtr.Zero, 0, out size);   // TokenIntegrityLevel
            if (size <= 0) return -1;
            buffer = Marshal.AllocHGlobal(size);
            if (!GetTokenInformation(token, 25, buffer, size, out size)) return -1;
            IntPtr sid = Marshal.ReadIntPtr(buffer);   // TOKEN_MANDATORY_LABEL.Label.Sid
            int count = Marshal.ReadByte(GetSidSubAuthorityCount(sid));
            return count == 0 ? -1 : Marshal.ReadInt32(GetSidSubAuthority(sid, (uint)(count - 1)));
        }
        finally
        {
            if (buffer != IntPtr.Zero) Marshal.FreeHGlobal(buffer);
            CloseHandle(token);
        }
    }

    static string ImageName(IntPtr hwnd)
    {
        uint pid;
        GetWindowThreadProcessId(hwnd, out pid);
        IntPtr h = OpenProcess(0x1000, false, pid);   // PROCESS_QUERY_LIMITED_INFORMATION
        if (h == IntPtr.Zero) return "";
        try
        {
            var sb = new StringBuilder(1024);
            int size = sb.Capacity;
            return QueryFullProcessImageName(h, 0, sb, ref size) ? Path.GetFileNameWithoutExtension(sb.ToString()) : "";
        }
        finally { CloseHandle(h); }
    }
    [DllImport("user32.dll")] public static extern IntPtr CallNextHookEx(IntPtr hhk, int code, IntPtr wParam, IntPtr lParam);
    [DllImport("kernel32.dll")] public static extern IntPtr GetModuleHandle(string name);
    [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int vk);
    [DllImport("user32.dll")] public static extern short GetKeyState(int vk);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll")] static extern IntPtr GetKeyboardLayout(uint threadId);
    [DllImport("user32.dll")] public static extern bool GetGUIThreadInfo(uint threadId, ref GUITHREADINFO info);
    [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr hwnd, int index);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr hwnd, StringBuilder sb, int max);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int InternalGetWindowText(IntPtr hwnd, StringBuilder sb, int max);

    // The title of the window's top-level window. Read from Windows' own copy: no message goes to the app, so a hung
    // app can't hold KeyFish up
    public static string WindowTitle(IntPtr hwnd)
    {
        IntPtr top = GetAncestor(hwnd, 2);   // GA_ROOT
        var sb = new StringBuilder(512);
        InternalGetWindowText(top != IntPtr.Zero ? top : hwnd, sb, sb.Capacity);
        return sb.ToString();
    }
    [DllImport("user32.dll")] static extern uint SendInput(uint n, INPUT[] inputs, int size);
    [DllImport("user32.dll")] public static extern uint MapVirtualKeyEx(uint code, uint mapType, IntPtr hkl);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("imm32.dll")] static extern IntPtr ImmGetDefaultIMEWnd(IntPtr hwnd);

    // The window with the keyboard focus in this window's thread: a control in a dialog, the app's own window inside a
    // Store app's frame (its input is joined to the frame's); the window itself when none has it
    public static IntPtr FocusOf(IntPtr hwnd)
    {
        uint pid;
        var info = new GUITHREADINFO { cbSize = Marshal.SizeOf(typeof(GUITHREADINFO)) };
        return GetGUIThreadInfo(GetWindowThreadProcessId(hwnd, out pid), ref info) && info.hwndFocus != IntPtr.Zero ? info.hwndFocus : hwnd;
    }

    // The keyboard layout (HKL) typing goes to in this window: that of the thread whose window has the focus
    public static IntPtr LayoutHkl(IntPtr hwnd)
    {
        uint pid;
        return GetKeyboardLayout(GetWindowThreadProcessId(FocusOf(hwnd), out pid));
    }


    public static string ClassName(IntPtr hwnd)
    {
        var sb = new StringBuilder(64);
        GetClassName(hwnd, sb, sb.Capacity);
        return sb.ToString();
    }

    public static INPUT Key(ushort vk, ushort scan, uint flags)
    {
        var i = new INPUT { type = 1 };
        i.u.ki = new KEYBDINPUT { wVk = vk, wScan = scan, dwFlags = flags, dwExtraInfo = Marker };
        return i;
    }

    public static void AddKeyDown(List<INPUT> list, int vk) { list.Add(Key((ushort)vk, 0, ExtendedFlag(vk))); }
    // The right Ctrl, Alt and Win need the extended flag: without it Windows lets go of the left one instead
    public static void AddKeyUp(List<INPUT> list, int vk) { list.Add(Key((ushort)vk, 0, 2 | ExtendedFlag(vk))); }

    public static void AddKey(List<INPUT> list, int vk)
    {
        list.Add(Key((ushort)vk, 0, 0));
        list.Add(Key((ushort)vk, 0, 2));
    }

    // An arrow or another key beside the letters: marked extended, or with Num Lock on it would be the numpad key
    public static void AddKey(List<INPUT> list, int vk, bool extended)
    {
        uint e = extended ? 1u : 0u;
        list.Add(Key((ushort)vk, 0, e));
        list.Add(Key((ushort)vk, 0, e | 2));
    }

    public static void AddUnicode(List<INPUT> list, char c)
    {
        list.Add(Key(0, c, 4));     // KEYEVENTF_UNICODE
        list.Add(Key(0, c, 4 | 2));
    }

    // False when Windows took fewer keys than sent: something blocks input (a window with more rights, the secure desktop)
    public static bool Send(List<INPUT> list)
    {
        var arr = list.ToArray();
        return SendInput((uint)arr.Length, arr, Marshal.SizeOf(typeof(INPUT))) == arr.Length;
    }

    // Windows' timer takes steps of 15.6 ms: a Sleep(1) or a wait of 5 ms lasts that long. Fine while this is in use
    // (for this process only), around KeyFish's short waits
    public static IDisposable Precise() { return new FineTimer(); }

    sealed class FineTimer : IDisposable
    {
        int done;
        public FineTimer() { timeBeginPeriod(1); }
        public void Dispose() { if (Interlocked.Exchange(ref done, 1) == 0) timeEndPeriod(1); }
    }

    // The modifiers the user holds, as the keyboard hook saw them, one bit per key: left and right Shift, Ctrl, Alt, Win.
    // Only the hook thread writes it
    static volatile int heldMods;
    public const int ShiftKeys = 0x03, CtrlKeys = 0x0C, AltKeys = 0x30, WinKeys = 0xC0;
    static readonly int[] ModVks = { 0xA0, 0xA1, 0xA2, 0xA3, 0xA4, 0xA5, 0x5B, 0x5C };

    static int ModBit(int vk)
    {
        switch (vk)
        {
            case 0x10: case 0xA0: return 0x01;
            case 0xA1: return 0x02;
            case 0x11: case 0xA2: return 0x04;
            case 0xA3: return 0x08;
            case 0x12: case 0xA4: return 0x10;
            case 0xA5: return 0x20;
            case 0x5B: return 0x40;
            case 0x5C: return 0x80;
        }
        return 0;
    }

    public static void NoteModifier(int vk, bool down)
    {
        int bit = ModBit(vk);
        if (bit != 0) heldMods = down ? heldMods | bit : heldMods & ~bit;
    }

    // A release the hook never saw (Win+L, Ctrl+Alt+Del, a UAC prompt: the keys went up on the secure desktop) would
    // leave a modifier "held" for good: a key held back during a fix would be typed back with it (Win+D, Win+L) and the
    // modifier pressed back after. Called on the user's key while KeyFish lifts nothing, when Windows' state is the truth
    public static void SyncModifiers()
    {
        int held = heldMods;
        if (held == 0) return;
        int now = HeldNow(0xFF);
        if (now != held) heldMods = now;
    }

    // The session was locked: whatever was held went up out of sight
    public static void ForgetModifiers() { heldMods = 0; }

    public static bool HoldsShift { get { return HeldNow(ShiftKeys) != 0; } }
    public static bool HookShift { get { return (heldMods & ShiftKeys) != 0; } }
    public static bool HookHolds(int mask) { return (heldMods & mask) != 0; }

    // Of these modifiers, the ones held and down right now: seen pressed by the hook, and down as Windows has it. A key
    // whose release the hook missed (behind the secure desktop) counts as up; one KeyFish let go of counts as up too
    static int HeldNow(int mask)
    {
        int held = heldMods & mask, now = 0;
        for (int b = 0; b < 8; b++)
            if ((held & (1 << b)) != 0 && (GetAsyncKeyState(ModVks[b]) & 0x8000) != 0) now |= 1 << b;
        return now;
    }

    static uint ModFlags(int b) { return b == 3 || b == 5 || b >= 6 ? 1u : 0u; }   // right Ctrl and Alt, Win: extended

    // Lets go of these modifiers. Alt or Win let go of alone would open the menu or Start: an unassigned key (0xE8)
    // goes first, as if pressed together with them
    static void Lift(List<INPUT> list, int mods)
    {
        if ((mods & (AltKeys | WinKeys)) != 0) AddKey(list, 0xE8);
        for (int b = 0; b < 8; b++) if ((mods & (1 << b)) != 0) list.Add(Key((ushort)ModVks[b], 0, ModFlags(b) | 2));
    }

    // Presses back those let go of that the user still holds
    static void Restore(List<INPUT> list, int lifted)
    {
        int still = lifted & heldMods;
        for (int b = 0; b < 8; b++) if ((still & (1 << b)) != 0) list.Add(Key((ushort)ModVks[b], 0, ModFlags(b)));
    }

    static bool IsModifierKey(int vk) { return ModBit(vk) != 0 || vk == 0x14; }

    // Types a fix. The modifiers of mods that the user holds are let go of while it types and pressed back after.
    // False if Windows didn't take all the keys
    public static bool SendFix(List<INPUT> keys, int mods, bool paced)
    {
        if (paced) return SendPaced(keys, mods);
        int lifted = HeldNow(mods);
        if (lifted == 0) return Send(keys);
        var list = new List<INPUT>(keys.Count + 12);
        Lift(list, lifted);
        list.AddRange(keys);
        Restore(list, lifted);
        return Send(list);
    }

    // Notepad of Windows 11 (its RichEditD2DPT text box) takes Unicode characters that come quickly one after another as
    // copies of the last of them: "добавь" came out "ьььььь", most often right after keys were typed. Measured: 4 ms
    // between characters still failed now and then, 8 ms never did. There each key goes on its own, 10 ms apart.
    // Other apps on the same WinUI 3 input (their focus is an InputSiteWindowClass window) are paced the same way.
    // Classic Notepad of Windows 10 (an "Edit" box) takes keys at full speed
    public static bool NeedsPacing(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return false;
        string focus = ClassName(FocusOf(hwnd));
        return focus == "RichEditD2DPT" || focus == "InputSiteWindowClass" ||
               (focus != "Edit" && string.Equals(ProcessName(hwnd), "Notepad", StringComparison.OrdinalIgnoreCase));
    }

    // mods: modifiers the user may press while the keys go one by one (a fix there takes a tenth of a second and more):
    // let go of before each key, pressed back at the end
    public static bool SendPaced(List<INPUT> list, int mods = 0)
    {
        timeBeginPeriod(1);   // otherwise a sleep lasts 15.6 ms
        int lifted = 0, size = Marshal.SizeOf(typeof(INPUT));
        bool all = true;
        try
        {
            var one = new INPUT[1];
            var clock = Stopwatch.StartNew();
            double next = 0;
            foreach (var input in list)
            {
                if (mods != 0 && (input.u.ki.dwFlags & 2) == 0 && !IsModifierKey(input.u.ki.wVk))
                {
                    int now = HeldNow(mods);
                    if (now != 0)
                    {
                        var up = new List<INPUT>();
                        Lift(up, now);
                        SendInput((uint)up.Count, up.ToArray(), size);
                        lifted |= now;
                    }
                }
                one[0] = input;
                if (SendInput(1, one, size) != 1) all = false;
                if ((input.u.ki.dwFlags & 2) == 0) continue;   // a key goes down and up together; the pause comes after it
                next += 10;
                for (double left = next - clock.Elapsed.TotalMilliseconds; left > 0; left = next - clock.Elapsed.TotalMilliseconds)
                    Thread.Sleep(left > 2 ? (int)left - 1 : 0);
            }
        }
        finally
        {
            if (lifted != 0)
            {
                var back = new List<INPUT>();
                Restore(back, lifted);
                if (back.Count > 0) Send(back);
            }
            timeEndPeriod(1);
        }
        return all;
    }
    [DllImport("winmm.dll")] static extern uint timeBeginPeriod(uint ms);
    [DllImport("winmm.dll")] static extern uint timeEndPeriod(uint ms);

    // A key-up of an unassigned key, marked so the keyboard hook knows it and swallows it: no app ever gets it.
    // SendInput returns once every low-level hook has had it
    public static void SendProbe()
    {
        var i = Key(0xE8, 0, 2);
        i.u.ki.dwExtraInfo = ProbeMarker;
        SendInput(1, new[] { i }, Marshal.SizeOf(typeof(INPUT)));
    }

    // Held-back keystrokes are sent with ReplayMarker, not Marker: the hook handles them as typed, and counts them off.
    // Each goes with the Shift, Ctrl and Alt it was pressed with: where the keyboard differs now, those modifiers
    // are pressed or released around the key (with the marker, so the hook doesn't count them) and put back after
    public static void SendHeld(IList<HeldKey> keys)
    {
        // Notepad of Windows 11 loses keys that come in a burst too ("новосибирск" came out "нирск"). There each key's
        // modifiers are matched to the keyboard as it is when that key goes, not as it was when the batch began
        if (NeedsPacing(GetForegroundWindow()))
        {
            foreach (var k in keys)
            {
                var one = new List<INPUT>();
                int state = ModState(), changed;
                AddHeld(one, k, ref state, out changed);
                SendPaced(one);
                // Put back only after the key has gone: each goes on its own here, and the user may have pressed or let
                // go of a modifier meanwhile
                var back = new List<INPUT>();
                PutBack(back, ref state, changed);
                if (back.Count > 0) Send(back);
            }
            return;
        }
        var list = new List<INPUT>();
        int now = ModState();   // as Windows will have it when each key of the batch goes (one SendInput: nothing comes between)
        foreach (var k in keys)
        {
            int changed;
            AddHeld(list, k, ref now, out changed);
            PutBack(list, ref now, changed);
        }
        Send(list);
    }

    // The modifiers down as Windows has them, one bit per key as in heldMods
    static int ModState()
    {
        int state = 0;
        for (int b = 0; b < 8; b++) if ((GetAsyncKeyState(ModVks[b]) & 0x8000) != 0) state |= 1 << b;
        return state;
    }

    // A held key with the modifiers it was pressed with. state: the modifiers down as Windows will have them, kept up to
    // date; changed: those pressed or let go of for this key
    static void AddHeld(List<INPUT> list, HeldKey k, ref int state, out int changed)
    {
        int before = state;
        Modifier(list, ref state, k.Shift, 0xA0, 0xA1);
        Modifier(list, ref state, k.Ctrl, 0xA2, 0xA3);
        Modifier(list, ref state, k.Alt, 0xA4, 0xA5);
        Modifier(list, ref state, k.Win, 0x5B, 0x5C);
        changed = before ^ state;
        uint ext = k.Extended ? 1u : 0;   // KEYEVENTF_EXTENDEDKEY
        var down = Key((ushort)k.Vk, (ushort)k.Scan, ext);
        var up = Key((ushort)k.Vk, (ushort)k.Scan, ext | 2);
        down.u.ki.dwExtraInfo = up.u.ki.dwExtraInfo = ReplayMarker;
        list.Add(down);
        list.Add(up);
    }

    // After a held key: the modifiers changed for it go back to what the user holds now, as the hook saw it, not to
    // how they were before the key. In Notepad, where held keys go one by one, Shift let go of in between was pressed
    // back and stayed down ("теСТИРОВАНИЕ"), and Shift pressed in between was let go of ("ОМС" came out "омс")
    static void PutBack(List<INPUT> list, ref int state, int changed)
    {
        int user = heldMods;
        for (int b = 0; b < 8; b++)
        {
            int bit = 1 << b;
            if ((changed & bit) == 0) continue;
            bool down = (state & bit) != 0, held = (user & bit) != 0;
            if (down == held) continue;
            list.Add(Key((ushort)ModVks[b], 0, ModFlags(b) | (held ? 0u : 2u)));
            state ^= bit;
        }
    }

    // Makes a modifier (its left and right keys) match what a held key needs, keeping state up to date
    // Right Ctrl and Alt and both Win keys go with KEYEVENTF_EXTENDEDKEY, as the keyboard sends them (see ModFlags).
    // Alt or Win let go of alone would open the menu or Start: the unassigned key 0xE8 goes first, as in Lift
    static void Modifier(List<INPUT> list, ref int state, bool want, int left, int right)
    {
        int lb = ModBit(left), rb = ModBit(right);
        bool l = (state & lb) != 0, r = (state & rb) != 0;
        if (want == (l || r)) return;
        if (want) { list.Add(Key((ushort)left, 0, ExtendedFlag(left))); state |= lb; return; }
        if (left == 0xA4 || left == 0x5B) AddKey(list, 0xE8);
        if (l) { list.Add(Key((ushort)left, 0, ExtendedFlag(left) | 2)); state &= ~lb; }
        if (r) { list.Add(Key((ushort)right, 0, ExtendedFlag(right) | 2)); state &= ~rb; }
    }

    public static uint ExtendedFlag(int vk) { return vk == 0xA3 || vk == 0xA5 || vk == 0x5B || vk == 0x5C ? 1u : 0u; }

    // The user holds right Ctrl, as the hook saw it (keys KeyFish sends don't change this, unlike GetAsyncKeyState)
    public static bool HoldsRightCtrl { get { return (heldMods & 0x08) != 0; } }
    public static bool HoldsCtrl { get { return (heldMods & CtrlKeys) != 0; } }

    // Asks the app to switch the layout (WM_INPUTLANGCHANGEREQUEST), through the IME window of the focused control's
    // thread: it takes the request in dialogs, consoles and Store apps alike, where the top window may ignore it. If the
    // layout hasn't changed a tenth of a second later, the window itself is asked as well. The check waits on the thread
    // pool: callers, the keyboard hook among them, never wait
    // The second request is only made for the latest switch, in the same window, and while nobody else changed the layout
    static int switchSerial;

    public static void SwitchLayout(IntPtr hwnd, IntPtr hkl)
    {
        if (hkl == IntPtr.Zero) return;
        IntPtr before = LayoutHkl(hwnd);
        if (before == hkl) return;
        int my = Interlocked.Increment(ref switchSerial);
        IntPtr ime = ImmGetDefaultIMEWnd(FocusOf(hwnd));
        if (ime == IntPtr.Zero || !PostMessage(ime, 0x0050, IntPtr.Zero, hkl))
        {
            PostMessage(hwnd, 0x0050, IntPtr.Zero, hkl);
            return;
        }
        ThreadPool.QueueUserWorkItem(_ =>
        {
            using (Precise())
            {
                var clock = Stopwatch.StartNew();
                while (clock.ElapsedMilliseconds < 100)
                {
                    Thread.Sleep(5);
                    IntPtr now = LayoutHkl(hwnd);
                    if (now == hkl) return;
                    if (now != before) return;   // the user switched to another one meanwhile
                }
            }
            if (switchSerial != my || GetForegroundWindow() != hwnd) return;
            PostMessage(hwnd, 0x0050, IntPtr.Zero, hkl);
        });
    }
}

// A word list in a text file next to the app: one word per line, case-insensitive, without the punctuation around it
// ("солвере," and "солвере" are one word).
// The file is re-read when it changes in Settings or in Notepad. The keyboard hook only touches the set in memory;
// the file is written on the file thread
class WordList
{
    readonly string path;
    readonly object gate = new object();
    HashSet<string> words = new HashSet<string>();
    DateTime stamp;

    public WordList(string path)
    {
        this.path = path;
        ReloadIfChanged();
    }

    // The word as the list keeps it: lower case, without punctuation, quotes or brackets at its ends; "" if nothing is left
    public static string Normalize(string word)
    {
        string w = (word ?? "").Trim();
        int start = 0, end = w.Length;
        while (start < end && !char.IsLetterOrDigit(w[start])) start++;
        while (end > start && !char.IsLetterOrDigit(w[end - 1])) end--;
        return w.Substring(start, end - start).ToLowerInvariant();
    }

    public bool Contains(string word) { string w = Normalize(word); lock (gate) return w.Length > 0 && words.Contains(w); }

    // A word of the list begins with these letters (the beginning of a word still being typed)
    public bool AnyStartsWith(string prefix)
    {
        string p = Normalize(prefix);
        if (p.Length == 0) return false;
        lock (gate) foreach (string w in words) if (w.StartsWith(p, StringComparison.Ordinal)) return true;
        return false;
    }

    public void Add(string word)
    {
        string w = Normalize(word);
        if (w.Length == 0) return;
        lock (gate) if (!words.Add(w)) return;
        FileQueue.Run(() =>
        {
            bool inSync = InSync();
            // A list saved by hand without a line break at the end: the word goes on a line of its own, not after the last one
            File.AppendAllText(path, (EndsWithoutBreak(path) ? "\r\n" : "") + w + "\r\n", Encoding.UTF8);
            Written(inSync);
        });
    }

    static bool EndsWithoutBreak(string path)
    {
        try
        {
            using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                if (f.Length == 0) return false;
                // Only the byte order mark: an emptied list, no line to end
                if (f.Length == 3 && f.ReadByte() == 0xEF && f.ReadByte() == 0xBB && f.ReadByte() == 0xBF) return false;
                f.Seek(-1, SeekOrigin.End);
                return f.ReadByte() != '\n';
            }
        }
        catch { return false; }
    }

    public void Remove(string word)
    {
        string w = Normalize(word);
        lock (gate) if (!words.Remove(w)) return;
        FileQueue.Run(() =>
        {
            if (!File.Exists(path)) return;
            var kept = new List<string>();
            foreach (string line in File.ReadAllLines(path, Encoding.UTF8))
                if (Normalize(line) != w) kept.Add(line);
            bool inSync = InSync();
            File.WriteAllLines(path, kept, Encoding.UTF8);
            Written(inSync);
        });
    }

    // The file is as KeyFish last read or wrote it; if Settings or Notepad changed it meanwhile, it isn't
    bool InSync()
    {
        // The disk is asked outside the lock: the keyboard hook takes the same lock to look a word up, and a slow disk
        // must not hold it
        try { var t = File.Exists(path) ? File.GetLastWriteTimeUtc(path) : DateTime.MinValue; lock (gate) return t == stamp; }
        catch { return false; }
    }

    // After KeyFish's own write: remember the new time only if nothing else changed the file before it. Otherwise the
    // other change (words deleted in Settings, say) would look already read, and the next reload would skip it
    void Written(bool inSync)
    {
        if (inSync) { var t = File.GetLastWriteTimeUtc(path); lock (gate) stamp = t; }
    }

    // Called on the file thread (and once at start)
    public void ReloadIfChanged()
    {
        try
        {
            var current = File.Exists(path) ? File.GetLastWriteTimeUtc(path) : DateTime.MinValue;
            lock (gate) if (current == stamp) return;
            var set = new HashSet<string>();
            if (File.Exists(path))
                foreach (string line in File.ReadAllLines(path, Encoding.UTF8))
                {
                    if (line.Trim().StartsWith("#")) continue;
                    string s = Normalize(line);
                    if (s.Length > 0) set.Add(s);
                }
            lock (gate) { words = set; stamp = current; }
        }
        catch { }
    }
}

// One background thread for writing and re-reading KeyFish's text files, in order. Disk access can take a while
// (an antivirus scanning the file, a sleeping disk), and the keyboard hook must answer within the system's timeout
static class FileQueue
{
    static readonly BlockingCollection<Action> queue = new BlockingCollection<Action>();

    static FileQueue()
    {
        new Thread(() =>
        {
            foreach (var action in queue.GetConsumingEnumerable())
                try { action(); } catch { }
        }) { IsBackground = true, Name = "KeyFish files" }.Start();
    }

    public static void Run(Action action) { queue.Add(action); }

    // Waits until everything queued so far is written: before Settings reads the files and before exit
    public static void Flush(int timeoutMs)
    {
        using (var done = new ManualResetEvent(false))
        {
            queue.Add(() => done.Set());
            done.WaitOne(timeoutMs);
        }
    }
}

// replacements.txt: "abbreviation = text" per line, # starts a comment. Inside the text \n is a line break,
// \t a tab and \\ a backslash, so a path like C:\new survives saving and reading back
static class ReplacementFile
{
    public static List<KeyValuePair<string, string>> Parse(string text)
    {
        var list = new List<KeyValuePair<string, string>>();
        foreach (string raw in (text ?? "").Split('\n'))
        {
            string s = raw.Trim();
            int eq = s.IndexOf('=');
            if (s.StartsWith("#") || eq <= 0) continue;
            string key = s.Substring(0, eq).Trim(), value = Unescape(s.Substring(eq + 1).Trim());
            if (key.Length > 0 && key.IndexOf(' ') < 0 && value.Length > 0) list.Add(new KeyValuePair<string, string>(key, value));
        }
        return list;
    }

    public static string Escape(string value)
    {
        return value.Replace("\\", "\\\\").Replace("\t", "\\t").Replace("\n", "\\n");
    }

    static string Unescape(string value)
    {
        var sb = new StringBuilder(value.Length);
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            if (c == '\\' && i + 1 < value.Length)
            {
                char next = value[i + 1];
                if (next == 'n') { sb.Append('\n'); i++; continue; }
                if (next == 't') { sb.Append('\t'); i++; continue; }
                if (next == '\\') { sb.Append('\\'); i++; continue; }
            }
            sb.Append(c);
        }
        return sb.ToString();
    }
}

// Diagnostics: how long the user waits. A fix from the key that ended the word until it is typed (the password check
// included), a hotkey from its press until it is done. Shown in the perf line as median, 95th percentile and the longest
static class Latency
{
    static readonly object gate = new object();
    static readonly List<int> fixes = new List<int>(), hotkeys = new List<int>();

    public static void Fix(long queuedAt) { Add(fixes, queuedAt); }
    public static void Hotkey(long startedAt) { Add(hotkeys, startedAt); }

    static void Add(List<int> to, long from)
    {
        long ms = (Stopwatch.GetTimestamp() - from) * 1000 / Stopwatch.Frequency;
        lock (gate) if (to.Count < 10000) to.Add((int)Math.Min(ms, int.MaxValue));
    }

    // The figures since the last call, as "; fixes typed in: ..." (empty when there were none)
    public static string Take()
    {
        lock (gate)
        {
            string s = Line("fixes typed in", fixes) + Line("hotkeys done in", hotkeys);
            fixes.Clear();
            hotkeys.Clear();
            return s;
        }
    }

    static string Line(string what, List<int> ms)
    {
        if (ms.Count == 0) return "";
        var sorted = ms.ToArray();
        Array.Sort(sorted);
        return string.Format(CultureInfo.InvariantCulture, "; {0}: {1} times, median {2} ms, 95% {3} ms, longest {4} ms", what, sorted.Length,
                             sorted[sorted.Length / 2], sorted[Math.Min(sorted.Length - 1, (int)Math.Ceiling(sorted.Length * 0.95) - 1)], sorted[sorted.Length - 1]);
    }
}

// Diagnostics: the thread of the windows and the hotkeys is asked to answer four times a second. When it doesn't for
// half a second (a wait that doesn't let messages through, a slow app holding the clipboard), the log says for how
// long and what it was busy with: the hotkeys and the tray then don't respond, and nothing else shows it
static class UiWatch
{
    public static volatile string Doing;   // what the thread is at, for the log; null when nothing in particular
    static volatile bool waiting;

    public static void Start(KeyboardWatcher watcher)
    {
        var target = new Control();
        target.CreateControl();   // its window belongs to this thread
        var clock = Stopwatch.StartNew();
        var thread = new Thread(() =>
        {
            long sentAt = 0, worst = 0;
            string doing = null;
            while (true)
            {
                Thread.Sleep(250);
                if (!watcher.Diagnosing) { worst = 0; continue; }
                if (!waiting)
                {
                    if (worst > 0) watcher.Note("the windows' thread answers again after " + worst + " ms" + (doing != null ? " (" + doing + ")" : ""));
                    worst = 0;
                    waiting = true;
                    sentAt = clock.ElapsedMilliseconds;
                    try { target.BeginInvoke((Action)(() => waiting = false)); }
                    catch { return; }   // KeyFish is closing
                    continue;
                }
                long busy = clock.ElapsedMilliseconds - sentAt;
                if (busy < 500) continue;
                if (worst == 0) { doing = Doing; watcher.Note("the windows' thread hasn't answered for 500 ms" + (doing != null ? " (" + doing + ")" : "")); }
                worst = busy;
            }
        }) { IsBackground = true, Name = "UI watch" };
        thread.Start();
    }
}
