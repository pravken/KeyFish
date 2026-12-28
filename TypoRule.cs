using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

// Which words of a language are right, and how often each is met in its Wikipedia (typos\<lang>-words.txt.gz)
public class TypoWords
{
    public readonly LangModel Words;   // the counts in it are steps: 1 never met, then a quarter of a power of two each

    public TypoWords(string lang, IEnumerable<string> lines) { Words = new LangModel(Read(lines), 40) { Lang = "typos-" + lang }; }

    // A line: how many letters the word shares with the one before ("A" none), and the rest of it. After an empty line,
    // the steps of all the words, a character each
    static IEnumerable<string> Read(IEnumerable<string> lines)
    {
        var words = new List<string>();
        string last = "";
        bool steps = false;
        foreach (string line in lines)
        {
            if (line.Length == 0) { steps = true; continue; }
            if (steps)
            {
                if (line.Length != words.Count) throw new FormatException("typo words: incomplete");
                for (int i = 0; i < words.Count; i++) yield return words[i] + " " + (line[i] - '!').ToString(CultureInfo.InvariantCulture);
                yield break;
            }
            if (line[0] == '#') continue;
            last = last.Substring(0, line[0] - 'A') + line.Substring(1);
            words.Add(last);
        }
        throw new FormatException("typo words: incomplete");
    }

    public bool Has(string word) { return Words.Count(word) > 0; }

    public double Met(string word)
    {
        long step = Words.Count(word);
        return step < 2 ? 0 : Math.Pow(2, (step - 2) / 4.0);
    }
}

// How much a run of letters looks like the language: the likelihood of each letter after the three before it, over the
// built-in word list. As LetterModel, but for any alphabet
public class LetterRuns
{
    readonly long[] runs;   // up to four letters, 16 bits each
    readonly int[] counts;

    public LetterRuns(LangModel words)
    {
        var all = new List<long>();
        foreach (string word in words.Words())
        {
            if (words.Count(word) < words.Rare) continue;
            string w = "^^^" + word + "$";
            // A run and its beginning are counted apart: the beginning only where a letter follows it
            for (int i = 3; i < w.Length; i++)
                for (int n = 1; n <= 3; n++) { all.Add(Pack(w, i - n, n + 1, 0)); all.Add(Pack(w, i - n, n, 1)); }
        }
        var sorted = all.ToArray();
        Array.Sort(sorted);
        var r = new List<long>(); var c = new List<int>();
        for (int i = 0; i < sorted.Length; i++)
            if (i > 0 && sorted[i] == sorted[i - 1]) c[c.Count - 1]++; else { r.Add(sorted[i]); c.Add(1); }
        runs = r.ToArray(); counts = c.ToArray();
    }

    // Letters are 11 bits: Latin, Greek and Cyrillic are all below 2048. Then the length and which of the two it is
    static long Pack(string s, int start, int length, int kind)
    {
        long key = length * 2 + kind;
        for (int i = start; i < start + length; i++) key = (key << 11) | (uint)(s[i] & 0x7FF);
        return key;
    }

    double Count(long key)
    {
        int i = Array.BinarySearch(runs, key);
        return i < 0 ? 0 : counts[i];
    }

    public double Of(string word, out double worst)
    {
        string w = "^^^" + word + "$";
        double sum = 0;
        worst = 0;
        for (int i = 3; i < w.Length; i++)
        {
            double p = 1.0 / 30;
            for (int n = 1; n <= 3; n++) p = (Count(Pack(w, i - n, n + 1, 0)) + 5 * p) / (Count(Pack(w, i - n, n, 1)) + 5);
            double l = Math.Log(p);
            sum += l;
            worst = Math.Min(worst, l);
        }
        return sum;
    }
}

// What was learned about the typos of a language that has no model of its own like Russian (typos\en-rule.txt.gz: English,
// typos\any-rule.txt.gz: the others together): which of the likely words was meant, and whether to fix the word or leave it
public class TypoRule
{
    public const int Score = 0, Lead = 1, Length = 2, Frequency = 3, Own = 4, Keyed = 5, Letters = 6, WorstLetter = 7, PerLetter = 8, Vowel = 9, Near = 10,
        Far = 11, Missed = 12, Extra = 13, Twin = 14, Swap = 15, Multi = 16, AtStart = 17, AtEnd = 18, Longer = 19, CorpusRatio = 20, Plural = 21, OnlyS = 22,
        Corpus = 23, Count = 24;
    const string Names = "score lead length lf own kc cl cmin cper vowel near far miss extra twin swap multi first last dlen corpr plural s wiki";
    const string Alphabet = "abcdefghijklmnopqrstuvwxyz";

    readonly Dictionary<string, double> thresholds = new Dictionary<string, double>();
    readonly double[] rank;
    readonly TypoTrees trees = new TypoTrees();
    // English: how often its letters are really missed, added and mixed up
    readonly double[] missed, missedTwin, extra;
    readonly List<double[]> changed = new List<double[]>();
    readonly double swapped;

    public TypoRule(IEnumerable<string> lines)
    {
        foreach (string line in lines)
        {
            if (line.Length == 0 || line[0] == '#') continue;
            int space = line.IndexOf(' ');
            string head = line.Substring(0, space), rest = line.Substring(space + 1);
            switch (head)
            {
                case "features": if (rest != Names) throw new FormatException("typo rule: other features"); break;
                case "threshold": string[] p = rest.Split(' '); thresholds[p[0]] = TypoTrees.Number(p[1]); break;
                case "start": trees.Start = TypoTrees.Number(rest); break;
                case "tree": trees.Add(rest); break;
                case "rank": rank = Numbers(rest); break;
                case "missed": missed = Numbers(rest); break;
                case "missedtwin": missedTwin = Numbers(rest); break;
                case "extra": extra = Numbers(rest); break;
                case "swapped": swapped = TypoTrees.Number(rest); break;
                case "changed": changed.Add(Numbers(rest)); break;
            }
        }
        if (trees.Empty || rank == null || rank.Length != (Learned ? 9 : 7) || (Learned && changed.Count != Alphabet.Length)) throw new FormatException("typo rule: incomplete");
    }

    static double[] Numbers(string s) { return Array.ConvertAll(s.Split(' '), TypoTrees.Number); }

    public bool Learned { get { return missed != null; } }

    // Above 0: fix
    public double Decide(double[] x, string lang) { return trees.Sum(x) - thresholds[lang]; }

    // How good a candidate is: the higher, the likelier it was meant. frequency: in our list, met: in Wikipedia, both
    // logarithms; keyed: the price of the slips by the keyboard, learned: by the letters
    public double Weigh(double frequency, double met, double learned, double keyed, string word, string typed)
    {
        int i = 0;
        double sum = rank[i++] * frequency + rank[i++] * met;
        if (Learned) sum += rank[i++] * learned;
        sum += rank[i++] * keyed;
        if (Learned) sum += rank[i++] * (typed.Length < 6 ? learned : 0);
        return sum + (word.Length > typed.Length ? rank[i] : 0) + (word.Length < typed.Length ? rank[i + 1] : 0) + rank[i + 2] * Math.Min(frequency, met) + rank[i + 3];
    }

    static double Of(double[] table, char c)
    {
        int i = Alphabet.IndexOf(c);
        return i < 0 ? 6 : table[i];
    }

    // A letter without its accent, and letters of one sound ("ss" aside): mixed up oftener than keys far apart
    static readonly string[] Alike = { "иі", "ії", "гґ", "еє", "ßs" };

    static bool Same(char a, char b)
    {
        return Bare(a) == Bare(b) || Array.Exists(Alike, p => (p[0] == a && p[1] == b) || (p[0] == b && p[1] == a));
    }

    static char Bare(char c) { return c < 128 ? c : c.ToString().Normalize(NormalizationForm.FormD)[0]; }

    static readonly double[] KeyExtra = { 5.5, 3.5, 3, 3 };   // far key, near key, a letter twice, the same of a near key

    // The price of the slips that turn the meant word into the typed one, in logarithms: the likelier, the cheaper
    public double Price(string meant, string typed, bool learned, Func<char, char, bool> near)
    {
        int n = meant.Length, m = typed.Length;
        var added = learned ? extra : KeyExtra;
        var d = new double[n + 1, m + 1];
        for (int j = 1; j <= m; j++)
        {
            char t = typed[j - 1];
            bool twin = (j > 1 && t == typed[j - 2]) || t == meant[0];
            d[0, j] = d[0, j - 1] + added[(twin ? 2 : 0) + (near(t, meant[0]) ? 1 : 0)] + (j == 1 ? 1 : 0);
        }
        for (int i = 1; i <= n; i++)
        {
            char a = meant[i - 1], next = i < n ? meant[i] : '\0';
            bool again = a == next || (i > 1 && a == meant[i - 2]);
            double drop = (learned ? Of(again ? missedTwin : missed, a) : again ? 3 : 4.5) + (i == 1 ? 2 : 0);
            int row = learned ? Alphabet.IndexOf(a) : -1;
            d[i, 0] = d[i - 1, 0] + drop;
            for (int j = 1; j <= m; j++)
            {
                char t = typed[j - 1];
                double change = 0;
                if (a != t)
                {
                    int column = row < 0 ? -1 : Alphabet.IndexOf(t);
                    change = (learned ? (column < 0 ? 8 : changed[row][column]) : Same(a, t) ? 2.5 : near(a, t) ? 3.5 : 6) + (i == 1 ? 1 : 0);
                }
                bool twin = t == a || t == next || (j > 1 && t == typed[j - 2]);
                double best = Math.Min(d[i - 1, j - 1] + change, Math.Min(d[i - 1, j] + drop, d[i, j - 1] + added[(twin ? 2 : 0) + (near(t, a) || near(t, next) ? 1 : 0)]));
                if (i > 1 && j > 1 && a == typed[j - 2] && meant[i - 2] == t && a != t) best = Math.Min(best, d[i - 2, j - 2] + (learned ? swapped : 3));
                d[i, j] = best;
            }
        }
        return d[n, m];
    }

    const string Vowels = "aeiouyàáâãäåæèéêëìíîïòóôõöøùúûüœаеиіоуєїюя";

    // What kind of a slip it is
    public static void Slip(string meant, string typed, Func<char, char, bool> near, double[] x)
    {
        int i = 0, k = 0, shorter = Math.Min(meant.Length, typed.Length);
        while (i < shorter && meant[i] == typed[i]) i++;
        while (k < shorter - i && meant[meant.Length - 1 - k] == typed[typed.Length - 1 - k]) k++;
        string a = meant.Substring(i, meant.Length - k - i), b = typed.Substring(i, typed.Length - k - i);
        x[AtStart] = i == 0 ? 1 : 0;
        x[AtEnd] = k == 0 ? 1 : 0;
        x[Longer] = meant.Length - typed.Length;
        if (a.Length == 1 && b.Length == 1)
        {
            if (Vowels.IndexOf(a[0]) >= 0 && Vowels.IndexOf(b[0]) >= 0) x[Vowel] = 1;
            x[near(a[0], b[0]) ? Near : Far] = 1;
        }
        else if (a.Length + b.Length == 1)
        {
            x[a.Length == 1 ? Missed : Extra] = 1;
            string longer = a.Length == 1 ? meant : typed;
            if ((i > 0 && longer[i - 1] == longer[i]) || (i + 1 < longer.Length && longer[i + 1] == longer[i])) x[Twin] = 1;
        }
        else if (a.Length == 2 && b.Length == 2 && a[0] == b[1] && a[1] == b[0]) x[Swap] = 1;
        else x[Multi] = 1;
    }
}
