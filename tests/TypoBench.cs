using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;

// How many typos the typo fix repairs and how many right words it spoils: today's careful rule (SpellService.Fix) next to
// several variants of a new one, which weighs a word's frequency against how likely the slips are on a keyboard.
//   clean  - every word of real texts: any change is a false fix (some are the author's own typos: look at the list);
//   typos  - words of the same texts spoilt on purpose: one slip (a neighbouring key, two letters swapped, one missed, one
//            too many), two, three, or a hand resting one key aside, so that all its letters come out shifted.
// Each variant gets its own limits on the old texts (dev), so that all of them spoil equally few right words there, and is
// measured on the fresh ones (test).
// Texts: <dir>\<lang>-<name>.txt to choose the limits, <lang>!<name>.txt to measure; a sentence, article or post per line.
// They aren't in the repository.
// Usage: TypoBench.exe <data dir> <texts dir> <report file> [max false fixes per 1000 words] [builtin: only the rule in KeyFish]
static class TypoBench
{
    enum CorrectiveAction { None = 0, GetSuggestions = 1, Replace = 2, Delete = 3 }
    [ComImport, Guid("8E018A9D-2415-4677-BF08-794EA61F94BB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IFactory
    {
        IEnumString SupportedLanguages { get; }
        void IsSupported([MarshalAs(UnmanagedType.LPWStr)] string tag, out int value);
        IChecker CreateSpellChecker([MarshalAs(UnmanagedType.LPWStr)] string tag);
    }
    [ComImport, Guid("B6FD0B71-E2BC-4653-8D05-F197E412770B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IChecker
    {
        string LanguageTag { [return: MarshalAs(UnmanagedType.LPWStr)] get; }
        IErrors Check([MarshalAs(UnmanagedType.LPWStr)] string text);
        IEnumString Suggest([MarshalAs(UnmanagedType.LPWStr)] string word);
    }
    [ComImport, Guid("803E3BD4-2828-4410-8290-418D1D73C762"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IErrors { [PreserveSig] int Next(out IError value); }
    [ComImport, Guid("B7C82D61-FBE8-4B47-9B27-6C0D2E0DE0A3"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IError
    {
        uint StartIndex { get; }
        uint Length { get; }
        CorrectiveAction CorrectiveAction { get; }
        string Replacement { [return: MarshalAs(UnmanagedType.LPWStr)] get; }
    }

    static readonly string[] Rows = { "qwertyuiop[]", "asdfghjkl;'", "zxcvbnm,.", "йцукенгшщзхъ", "фывапролджэ", "ячсмитьбю" };
    static readonly Dictionary<char, double[]> Place = new Dictionary<char, double[]>();
    static readonly Dictionary<char, int[]> Key = new Dictionary<char, int[]>();   // row, column

    static bool Near(char a, char b)
    {
        double[] p, q;
        return a != b && Place.TryGetValue(a, out p) && Place.TryGetValue(b, out q) && Math.Abs(p[0] - q[0]) <= 1 && Math.Abs(p[1] - q[1]) <= 1.01;
    }

    class Candidate { public string Word; public int Edits; public double Score; public bool Listed; }

    class Lang
    {
        public string Name, Tag, Letters;
        public LangModel Model;
        public IChecker Checker, Other;   // Other: British English, its spellings are right too
        public string[] Words;
        public int[] Masks;
        public Dictionary<string, long> Counts = new Dictionary<string, long>();
        public Dictionary<string, List<Candidate>> Cache = new Dictionary<string, List<Candidate>>();
        public Dictionary<string, bool> Right = new Dictionary<string, bool>();
    }

    class Token { public string Core; public bool Lower, Start; public string Source; }
    class Case { public Token Word; public string Typed; public int Kind; }

    // Two: the shortest word two slips are allowed in, Three: three; Suggest: ask Windows for words missing in our list;
    // Hand: undo a hand resting aside. The rest are the limits, chosen on dev
    class Variant
    {
        public string Name;
        public int Two = 99, Three = 99, HandLength = 99;
        public bool Suggest = true, Hand;
        public double Floor = 999, PerLetter, Lead, Alone, More, HandFloor;
    }

    struct Pick { public string Word; public double Score, Lead; public int Edits, Length; }

    static int Mask(string w) { int m = 0; foreach (char c in w) m |= 1 << (c & 31); return m; }
    static int Bits(int x) { int n = 0; while (x != 0) { x &= x - 1; n++; } return n; }

    static readonly int[,] D = new int[64, 64];
    static int Distance(string a, string b, int max)
    {
        int n = a.Length, m = b.Length;
        if (n > 60 || m > 60 || Math.Abs(n - m) > max) return 99;
        for (int j = 0; j <= m; j++) D[0, j] = j;
        for (int i = 1; i <= n; i++)
        {
            D[i, 0] = i;
            int low = i;
            for (int j = 1; j <= m; j++)
            {
                int v = D[i - 1, j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1);
                if (D[i - 1, j] + 1 < v) v = D[i - 1, j] + 1;
                if (D[i, j - 1] + 1 < v) v = D[i, j - 1] + 1;
                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1] && D[i - 2, j - 2] + 1 < v) v = D[i - 2, j - 2] + 1;
                D[i, j] = v;
                if (v < low) low = v;
            }
            if (low > max + 1) return 99;
        }
        return D[n, m];
    }

    // The price of the slips that turn the meant word into the typed one, in logarithms: the likelier, the cheaper
    static double Cost(string meant, string typed)
    {
        int n = meant.Length, m = typed.Length;
        var d = new double[n + 1, m + 1];
        for (int i = 0; i <= n; i++)
            for (int j = 0; j <= m; j++)
            {
                if (i == 0 && j == 0) continue;
                double best = 1e9;
                if (i > 0) best = Math.Min(best, d[i - 1, j] + (i > 1 && meant[i - 1] == meant[i - 2] ? 3 : 4.5) + (i == 1 ? 2 : 0));
                if (j > 0)
                {
                    bool twin = j > 1 && typed[j - 1] == typed[j - 2];
                    bool near = (i > 0 && Near(typed[j - 1], meant[i - 1])) || (i < n && Near(typed[j - 1], meant[i]));
                    best = Math.Min(best, d[i, j - 1] + (twin ? 3 : near ? 3.5 : 5.5) + (j == 1 ? 1 : 0));
                }
                if (i > 0 && j > 0)
                    best = Math.Min(best, d[i - 1, j - 1] + (meant[i - 1] == typed[j - 1] ? 0 : (Near(meant[i - 1], typed[j - 1]) ? 3.5 : 6) + (i == 1 ? 1 : 0)));
                if (i > 1 && j > 1 && meant[i - 1] == typed[j - 2] && meant[i - 2] == typed[j - 1] && meant[i - 1] != meant[i - 2])
                    best = Math.Min(best, d[i - 2, j - 2] + 3);
                d[i, j] = best;
            }
        return d[n, m];
    }

    static bool AskRight(Lang l, string word)
    {
        if (!word.All(char.IsLetter)) return false;
        IError e;
        return l.Checker.Check(word).Next(out e) != 0 || e == null || (l.Other != null && (l.Other.Check(word).Next(out e) != 0 || e == null));
    }

    static bool IsRight(Lang l, string word)
    {
        bool r;
        return l.Right.TryGetValue(word, out r) ? r : l.Right[word] = AskRight(l, word);
    }

    static double Score(Lang l, string word, string typed)
    {
        long n, own;
        l.Counts.TryGetValue(word, out n);
        l.Counts.TryGetValue(typed, out own);
        return Math.Log((n + 3.0) / (own + 3.0)) - Cost(word, typed);
    }

    // The words of our list within `far` slips: the two best right ones for each number of slips
    static List<Candidate> Scan(Lang l, string w, int far, Func<string, bool> right)
    {
        var found = new List<Candidate>();
        int mask = Mask(w);
        for (int i = 0; i < l.Words.Length; i++)
        {
            string c = l.Words[i];
            if (Math.Abs(c.Length - w.Length) > far || Bits(mask ^ l.Masks[i]) > 2 * far) continue;
            int d = Distance(w, c, far);
            if (d >= 1 && d <= far) found.Add(new Candidate { Word = c, Edits = d, Score = Score(l, c, w), Listed = true });
        }
        var best = new List<Candidate>();
        foreach (var g in found.GroupBy(c => c.Edits))
        {
            int n = 0;
            foreach (var c in g.OrderByDescending(x => x.Score)) if (right(c.Word)) { best.Add(c); if (++n == 2) break; }
        }
        return best;
    }

    static List<string> Suggestions(Lang l, string w)
    {
        var list = new List<string>();
        var buf = new string[1];
        IEnumString s = l.Checker.Suggest(w);
        for (int i = 0; i < 10 && s.Next(1, buf, IntPtr.Zero) == 0; i++) list.Add(buf[0].ToLowerInvariant());
        return list;
    }

    // null: a right word
    static List<Candidate> Candidates(Lang l, string w)
    {
        List<Candidate> all;
        if (l.Cache.TryGetValue(w, out all)) return all;
        if (w.All(char.IsLetter) && !IsRight(l, w))
        {
            int far = w.Length >= 8 ? 3 : w.Length >= 5 ? 2 : 1;
            all = Scan(l, w, far, c => IsRight(l, c));
            foreach (string c in Suggestions(l, w))
            {
                int d = Distance(w, c, far);
                if (d < 1 || d > far || all.Any(x => x.Word == c) || !IsRight(l, c)) continue;   // a name isn't right in lower case
                all.Add(new Candidate { Word = c, Edits = d, Score = Score(l, c, w), Listed = l.Counts.ContainsKey(c) });
            }
        }
        return l.Cache[w] = all;
    }

    static bool Fits(Token t, string word) { return word.Length >= 3 && (t.Lower || t.Start); }

    static Pick Choose(Lang l, Variant v, string word)
    {
        var p = new Pick { Score = -99, Length = word.Length };
        var all = Candidates(l, word);
        if (all == null) return p;
        double second = -99;
        int reach = word.Length >= v.Three ? 3 : word.Length >= v.Two ? 2 : 1;
        foreach (var c in all)
        {
            if (c.Edits > reach || !(c.Listed || v.Suggest)) continue;
            if (c.Score > p.Score) { second = p.Score; p.Score = c.Score; p.Word = c.Word; p.Edits = c.Edits; }
            else if (c.Score > second) second = c.Score;
        }
        p.Lead = p.Score - second;
        return p;
    }

    static bool Pass(Pick p, double floor, double perLetter, double lead, double alone, double more)
    {
        return p.Word != null && p.Lead >= lead && p.Score + alone * Math.Min(p.Lead, 8) >= floor + more * (p.Edits - 1) - perLetter * Math.Min(p.Length, 12);
    }

    // hands: 1 left, 2 right, 3 both
    static int HandOf(int column) { return column < 5 ? 1 : 2; }

    // A word typed with the hands resting `by` keys aside; null when a key types nothing there (Tab, Caps Lock, Enter)
    static string Aside(string w, int hands, int by, out int moved)
    {
        var sb = new StringBuilder();
        moved = 0;
        foreach (char c in w)
        {
            int[] k;
            if (!Key.TryGetValue(c, out k)) return null;
            if ((hands & HandOf(k[1])) == 0) { sb.Append(c); continue; }
            int to = k[1] + by;
            if (to < 0 || to >= Rows[k[0]].Length) return null;
            sb.Append(Rows[k[0]][to]);
            moved++;
        }
        return sb.ToString();
    }

    // All the words Aside could have made this from. A key by the middle may be of either hand, hence several
    static List<string> Back(string typed, int hands, int by)
    {
        var all = new List<string> { "" };
        int moved = 0;
        foreach (char c in typed)
        {
            int[] k;
            if (!Key.TryGetValue(c, out k)) return new List<string>();
            string options = "";
            int from = k[1] - by;
            if (from >= 0 && from < Rows[k[0]].Length && (hands & HandOf(from)) != 0) { options += Rows[k[0]][from]; moved++; }
            if ((hands & HandOf(k[1])) == 0) options += c;
            var next = new List<string>();
            foreach (string a in all) foreach (char o in options) if (next.Count < 64) next.Add(a + o);
            all = next;
        }
        return moved < 2 ? new List<string>() : all;
    }

    // The word a hand aside was typing, and how common it is
    static string Unshift(Lang l, string typed, out double sure)
    {
        string best = null;
        sure = -99;
        if (IsRight(l, typed)) return null;
        for (int hands = 1; hands <= 3; hands++)
            for (int by = -1; by <= 1; by += 2)
                foreach (string c in Back(typed, hands, by))
                {
                    long n;
                    if (!l.Counts.TryGetValue(c, out n) || Math.Log(n + 1.0) <= sure || !IsRight(l, c)) continue;
                    sure = Math.Log(n + 1.0);
                    best = c;
                }
        return best;
    }

    static string Fix(Lang l, Variant v, Token t, string word)
    {
        if (!Fits(t, word)) return null;
        var p = Choose(l, v, word);
        if (Pass(p, v.Floor, v.PerLetter, v.Lead, v.Alone, v.More)) return p.Word;
        double sure;
        string hand = v.Hand && word.Length >= v.HandLength ? Unshift(l, word, out sure) : Nothing(out sure);
        return sure >= v.HandFloor ? hand : null;
    }
    static string Nothing(out double sure) { sure = -99; return null; }

    static readonly Dictionary<string, string> todays = new Dictionary<string, string>();

    static string Today(SpellService spell, Lang l, Token t, string word)
    {
        if (word.Length < 4 || !t.Lower || !word.All(char.IsLetter)) return null;
        string key = l.Name + word, r;
        if (!todays.TryGetValue(key, out r)) todays[key] = r = spell.Fix(word, l.Tag, w => l.Model.Count(w));
        return r == word ? null : r;
    }

    static List<Token> Read(Lang l, string line, string source)
    {
        var list = new List<Token>();
        bool start = true;
        foreach (string raw in line.Split(new[] { ' ', '\t', ' ' }, StringSplitOptions.RemoveEmptyEntries))
        {
            string core = raw.Any(char.IsDigit) ? null : Detector.Core(raw);
            if (!string.IsNullOrEmpty(core) && core.All(c => l.Letters.IndexOf(c) >= 0))
            {
                var letters = raw.Where(char.IsLetter).ToArray();
                list.Add(new Token { Core = core, Lower = !letters.Any(char.IsUpper), Start = start && !letters.Skip(1).Any(char.IsUpper), Source = source });
            }
            start = raw.EndsWith(".") || raw.EndsWith("!") || raw.EndsWith("?");
        }
        return list;
    }

    static string Slip(Random rnd, Lang l, string w)
    {
        int at = rnd.Next(w.Length), k = rnd.Next(100);
        var near = l.Letters.Where(c => Near(c, w[at])).ToArray();
        if (k < 40) return near.Length == 0 ? w : w.Substring(0, at) + near[rnd.Next(near.Length)] + w.Substring(at + 1);
        if (k < 60)
        {
            if (at == w.Length - 1) at--;
            return w.Substring(0, at) + w[at + 1] + w[at] + w.Substring(at + 2);
        }
        if (k < 80) return w.Remove(at, 1);
        return w.Insert(at + 1, (rnd.Next(2) == 0 || near.Length == 0 ? w[at] : near[rnd.Next(near.Length)]).ToString());
    }

    static readonly string[] Kinds = { "1 slip", "2 in 5-7", "2 in 8+", "3 in 8+", "both hands", "one hand" };
    static readonly int[] Slips = { 1, 2, 2, 3, 0, 0 }, Least = { 3, 5, 8, 8, 4, 4 }, Most = { 99, 7, 99, 99, 99, 99 }, Cases = { 2500, 1000, 1000, 1000, 1000, 1000 };
    static readonly double[] Weights = { 0.80, 0.08, 0.08, 0.04, 0, 0 };   // how much each kind counts when the limits are chosen

    static List<Case> Spoil(Lang l, List<Token> words, int seed)
    {
        var rnd = new Random(seed);
        var pool = words.Where(t => Fits(t, t.Core) && IsRight(l, t.Core)).ToList();
        var list = new List<Case>();
        for (int k = 0; k < Kinds.Length; k++)
        {
            var some = pool.Where(t => t.Core.Length >= Least[k] && t.Core.Length <= Most[k]).ToList();
            for (int n = 0; n < Cases[k];)
            {
                var t = some[rnd.Next(some.Count)];
                string typed = t.Core;
                int moved = 0;
                for (int i = 0; i < Slips[k]; i++) typed = Slip(rnd, l, typed);
                if (k >= 4) typed = Aside(typed, k == 4 ? 3 : 1 + rnd.Next(2), rnd.Next(2) * 2 - 1, out moved);
                if (typed == null || typed == t.Core || (k < 4 && Distance(typed, t.Core, 3) != Slips[k]) || (k >= 4 && moved < 2)) continue;
                list.Add(new Case { Word = t, Typed = typed, Kind = k });
                n++;
            }
        }
        return list;
    }

    static StreamWriter report;
    static void Say(string f, params object[] a)
    {
        string s = a.Length == 0 ? f : string.Format(CultureInfo.InvariantCulture, f, a);
        Console.WriteLine(s);
        report.WriteLine(s);
    }

    static void Show(string name, List<Token> clean, List<Case> typos, Func<Token, string, string> fix, bool list)
    {
        var falses = new Dictionary<string, int>();
        foreach (var t in clean)
        {
            string r = fix(t, t.Core);
            if (r == null) continue;
            string k = t.Source + ": " + t.Core + " -> " + r;
            int n; falses.TryGetValue(k, out n); falses[k] = n + 1;
        }
        var good = new int[Kinds.Length];
        var wrong = new int[Kinds.Length];
        foreach (var c in typos)
        {
            string r = fix(c.Word, c.Typed);
            if (r == c.Word.Core) good[c.Kind]++; else if (r != null) wrong[c.Kind]++;
        }
        Say("  {0,-26}|{1,5:0.00} |{2}", name, 1000.0 * falses.Values.Sum() / clean.Count,
            string.Join("|", Kinds.Select((k, i) => string.Format(CultureInfo.InvariantCulture, "{0,5:0.0}/{1,-4:0.0}", 100.0 * good[i] / Cases[i], 100.0 * wrong[i] / Cases[i]))));
        if (list) foreach (var p in falses.OrderByDescending(p => p.Value)) report.WriteLine("            " + p.Key + (p.Value > 1 ? "  x" + p.Value : ""));
    }

    static void Tune(Lang l, Variant v, List<Token> clean, List<Case> typos, double limit)
    {
        var picks = clean.Where(t => Fits(t, t.Core)).Select(t => Choose(l, v, t.Core)).Where(p => p.Word != null).ToArray();
        var spoilt = new List<Pick>();
        var worth = new List<double>();
        foreach (var c in typos)
        {
            if (Weights[c.Kind] == 0 || !Fits(c.Word, c.Typed)) continue;
            var p = Choose(l, v, c.Typed);
            if (p.Word == null) continue;
            spoilt.Add(p);
            worth.Add((p.Word == c.Word.Core ? 1 : -1) * Weights[c.Kind] / Cases[c.Kind]);   // a wrong word is as bad as a right one is good
        }
        double top = -1, most = limit * clean.Count / 1000;
        foreach (double more in v.Two > 50 ? new[] { 0.0 } : new[] { 0.0, 2, 4, 6 })
            for (double f = -4; f <= 14; f++)
                for (double p = 0; p <= 1.01; p += 0.25)
                    for (double d = 0; d <= 4; d++)
                        for (double a = 0; a <= 0.76; a += 0.25)
                        {
                            double gain = 0;
                            for (int i = 0; i < spoilt.Count; i++) if (Pass(spoilt[i], f, p, d, a, more)) gain += worth[i];
                            if (gain <= top || picks.Count(x => Pass(x, f, p, d, a, more)) > most) continue;
                            top = gain; v.Floor = f; v.PerLetter = p; v.Lead = d; v.Alone = a; v.More = more;
                        }
    }

    // The shortest word and the rarest one a hand aside is undone for: at most one right word in 10000 spoilt on dev
    static void TuneHand(Lang l, Variant v, List<Token> clean, List<Case> typos)
    {
        Func<Token, string, double[]> ask = (t, w) =>
        {
            double s;
            if (!Fits(t, w)) return null;
            string r = Unshift(l, w, out s);
            return r == null ? null : new[] { w.Length, s, r == t.Core ? 1.0 : -1 };
        };
        var falses = clean.Select(t => ask(t, t.Core)).Where(x => x != null).ToArray();
        var hits = typos.Where(c => c.Kind >= 4).Select(c => ask(c.Word, c.Typed)).Where(x => x != null).ToArray();
        double top = -1;
        for (int n = 3; n <= 8; n++)
            for (double f = 0; f <= 14; f++)
            {
                double gain = hits.Sum(x => x[0] >= n && x[1] >= f ? x[2] : 0);
                if (gain <= top || falses.Count(x => x[0] >= n && x[1] >= f) > clean.Count / 10000.0) continue;
                top = gain; v.HandLength = n; v.HandFloor = f;
            }
    }

    static void Time(string name, List<string> words, Action<string> work)
    {
        work(words[0]);
        var ms = new List<double>();
        foreach (string w in words) { var t = Stopwatch.StartNew(); work(w); ms.Add(t.Elapsed.TotalMilliseconds); }
        ms.Sort();
        Say("  {0,-26} median {1:0.0} ms, 95% under {2:0.0} ms, longest {3:0.0} ms", name, ms[ms.Count / 2], ms[ms.Count * 95 / 100], ms[ms.Count - 1]);
    }

    static IEnumerable<string> Unpack(string path)
    {
        using (var r = new StreamReader(new System.IO.Compression.GZipStream(File.OpenRead(path), System.IO.Compression.CompressionMode.Decompress), Encoding.UTF8))
            for (string line; (line = r.ReadLine()) != null; ) yield return line;
    }

    [STAThread]
    static void Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        for (int i = 0; i < Rows.Length; i++)
            for (int j = 0; j < Rows[i].Length; j++)
            {
                Place[Rows[i][j]] = new[] { i % 3 + (i >= 3 ? 10.0 : 0), j + (i % 3) * 0.4 };
                Key[Rows[i][j]] = new[] { i, j };
            }
        Detector.Source = lang => File.ReadLines(Path.Combine(args[0], lang + ".txt"), Encoding.UTF8);
        Detector.Wide = lang => Detector.Source(lang).Concat(Unpack(Path.Combine(args[0], "..", "typos", lang + "-more.txt.gz")));
        Detector.TypoLines = lang => Unpack(Path.Combine(args[0], "..", "typos", lang + "-model.txt.gz"));
        double limit = args.Length > 3 ? double.Parse(args[3], CultureInfo.InvariantCulture) : 1.0;
        var factory = (IFactory)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("7AB36653-1796-484B-BDFA-E74F1DB7C1DC")));
        var spell = new SpellService();
        using (report = new StreamWriter(args[2], false, new UTF8Encoding(true)))
            foreach (var l in new[] { new Lang { Name = "ru", Tag = "ru-RU", Letters = "абвгдеёжзийклмнопрстуфхцчшщъыьэюя" }, new Lang { Name = "en", Tag = "en-US", Letters = "abcdefghijklmnopqrstuvwxyz" } })
            {
                if (!spell.IsSupported(l.Tag)) { Say(l.Name + ": Windows has no spell checker for it, skipped"); continue; }
                l.Checker = factory.CreateSpellChecker(l.Tag);
                if (l.Name == "en" && spell.IsSupported("en-GB")) l.Other = factory.CreateSpellChecker("en-GB");
                l.Model = Detector.Load(l.Name);
                foreach (string line in File.ReadLines(Path.Combine(args[0], l.Name + ".txt"), Encoding.UTF8))
                {
                    var p = line.Split(' ');
                    long n;
                    if (p.Length > 1 && long.TryParse(p[1], out n) && p[0].All(char.IsLetter)) l.Counts[p[0]] = n;
                }
                l.Words = l.Counts.Keys.Where(w => w.Length >= 2).ToArray();
                l.Masks = l.Words.Select(Mask).ToArray();

                var clean = new[] { new List<Token>(), new List<Token>() };
                for (int i = 0; i < 2; i++)
                    foreach (string file in Directory.GetFiles(args[1], l.Name + (i == 0 ? "-" : "!") + "*.txt"))
                        foreach (string line in File.ReadLines(file, Encoding.UTF8)) clean[i].AddRange(Read(l, line, Path.GetFileNameWithoutExtension(file)));
                var typos = new[] { Spoil(l, clean[0], 20261216), Spoil(l, clean[1], 20261217) };

                Say("== {0} ==  dev {1} words, test {2} words, up to {3} false fixes per 1000 on dev", l.Name, clean[0].Count, clean[1].Count, limit);
                Say("  gave another real word: " + string.Join(", ", Kinds.Select((k, i) => k + " " + (100 * typos[1].Count(c => c.Kind == i && IsRight(l, c.Typed)) / Cases[i]) + "%")));
                var variants = new[]
                {
                    new Variant { Name = "1 slip" },
                    new Variant { Name = "2 from 8 letters", Two = 8 },
                    new Variant { Name = "2 from 6", Two = 6 },
                    new Variant { Name = "2 from 5", Two = 5 },
                    new Variant { Name = "2 from 6, 3 from 10", Two = 6, Three = 10 },
                    new Variant { Name = "2 from 5, 3 from 8", Two = 5, Three = 8 },
                    new Variant { Name = "2 from 6, no Suggest", Two = 6, Suggest = false },
                    new Variant { Name = "2 from 5, 3 from 8, no S.", Two = 5, Three = 8, Suggest = false },
                    new Variant { Name = "2 from 5 + hand", Two = 5, Hand = true },
                    new Variant { Name = "2 from 6 + hand", Two = 6, Hand = true },
                    new Variant { Name = "2 from 5, 3 from 8 + hand", Two = 5, Three = 8, Hand = true },
                };
                if (args.Length > 4) variants = new Variant[0];   // the built-in rule alone
                foreach (var v in variants)
                {
                    Tune(l, v, clean[0], typos[0], limit);
                    if (v.Hand) TuneHand(l, v, clean[0], typos[0]);
                    Say("  {0,-26} floor {1}, per letter {2}, lead {3}, alone {4}, more {5}{6}", v.Name, v.Floor, v.PerLetter, v.Lead, v.Alone, v.More, v.Hand ? ", hand from " + v.HandLength + " letters, log count " + v.HandFloor : "");
                }
                for (int i = 0; i < 2; i++)
                {
                    Say(i == 0 ? " dev: false fixes per 1000, then fixed % / changed into a wrong word %" : " test:");
                    Say("  {0,-26}|false |{1}", "", string.Join("|", Kinds.Select(k => k.PadRight(10))));
                    Show("today", clean[i], typos[i], (t, w) => Today(spell, l, t, w), false);
                    foreach (var v in variants) Show(v.Name, clean[i], typos[i], (t, w) => Fix(l, v, t, w), i == 1);
                }

                // The rule as it is in KeyFish (TypoFixer), on the same words; tokens with marks inside as well
                var layouts = new Dictionary<string, LayoutTable>();
                foreach (string n in new[] { "ru", "en" }) layouts[n] = LayoutTable.FromKlc(Path.Combine(args[0], "..", "tests", "layouts", n == "ru" ? "kbdru.klc" : "kbdus.klc"), n);
                var layout = layouts[l.Name];
                var other = layouts[l.Name == "ru" ? "en" : "ru"];
                var otherModel = Detector.Load(other.Lang);
                var fixer = new TypoFixer(spell);
                var hands = new Dictionary<string, string>();
                Func<string, string> builtIn = w =>
                {
                    string r;
                    if (hands.TryGetValue(w, out r)) return r;
                    r = fixer.Fix(w, l.Tag, l.Model, layout);
                    var keys = r == null ? layout.Keys(w) : null;
                    if (keys != null) r = fixer.HandAside(keys, w, l.Tag, l.Model, layout);
                    return hands[w] = r == w ? null : r;
                };
                Say(" built into KeyFish, test:");
                Show("TypoFixer", clean[1], typos[1], (t, w) => Fits(t, w) ? builtIn(w) : null, true);
                // A word typed by a hand aside is gibberish: the layout fix, which comes first, may take it for the other layout
                Func<string, bool> switched = w =>
                {
                    var keys = layout.Keys(w);
                    if (keys == null) return false;
                    return Detector.Choose(w, l.Model, new List<string> { other.Type(keys) }, new List<LangModel> { otherModel }, l.Name, 0) >= 0;
                };
                Say("  taken for the other layout first: " + string.Join(", ", Kinds.Select((k, i) => k + " " + (100.0 * typos[1].Count(c => c.Kind == i && switched(c.Typed)) / Cases[i]).ToString("0.0", CultureInfo.InvariantCulture) + "%")));
                var marked = new List<string>();
                foreach (string file in Directory.GetFiles(args[1], l.Name + "*.txt"))
                    foreach (string line in File.ReadLines(file, Encoding.UTF8))
                        foreach (string raw in line.Split(new[] { ' ', '\t', '\u00a0' }, StringSplitOptions.RemoveEmptyEntries))
                            if (raw.Length >= 4 && raw == raw.ToLowerInvariant() && !raw.Any(char.IsDigit) && Detector.Core(raw) == null && !Detector.LooksLikeCode(raw) && raw.Any(c => l.Letters.IndexOf(c) >= 0)) marked.Add(raw);
                var spoiled = marked.Select(w => { var keys = layout.Keys(w); return new { w, r = keys == null ? null : fixer.HandAside(keys, w, l.Tag, l.Model, layout) }; }).Where(x => x.r != null).ToList();
                Say("  words with marks inside: {0} of {1} changed{2}", spoiled.Count, marked.Count, string.Concat(spoiled.Distinct().Take(15).Select(x => "; " + x.w + " -> " + x.r)));

                Say(" speed, a word that isn't right, nothing cached:");
                Func<int, List<string>> sample = least => typos[1].Where(c => c.Kind < 4 && c.Typed.Length >= least && !IsRight(l, c.Typed)).Select(c => c.Typed).Distinct().Where((w, i) => i % 11 == 0).Take(200).ToList();
                var some = sample(5);
                Time("today's rule", some, w => spell.Fix(w, l.Tag, x => l.Model.Count(x)));
                Time("Windows: is it right", some, w => AskRight(l, w));
                Time("Windows: suggestions", some, w => Suggestions(l, w));
                Time("our list, 1 slip", some, w => Scan(l, w, 1, c => AskRight(l, c)));
                Time("our list, 2 slips", some, w => Scan(l, w, 2, c => AskRight(l, c)));
                Time("our list, 3 slips, 8+", sample(8), w => Scan(l, w, 3, c => AskRight(l, c)));
                l.Right.Clear();
                Time("TypoFixer, all of it", some, w => { string r = fixer.Fix(w, l.Tag, l.Model, layout) ?? fixer.HandAside(layout.Keys(w), w, l.Tag, l.Model, layout); });
                Time("a hand aside", some, w => { double s; Unshift(l, w, out s); });
            }
    }
}
