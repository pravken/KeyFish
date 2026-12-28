using System;
using System.Collections.Generic;
using System.Globalization;

// What TypoFixer learned about Russian typos (typos\ru-model.txt.gz, see tools\typos): which of the likely words was
// meant, whether to fix or to leave the word, how often words are met in Russian Wikipedia, and the pairs of words that
// may have lost the space between them. Nothing here changes while KeyFish runs
public class TypoModel
{
    // The features in the order the trees know them
    public const int Score = 0, Lead = 1, Length = 2, Frequency = 3, Own = 4, Learned = 5, Keyed = 6, Letters = 7, WorstLetter = 8, PerLetter = 9,
        Rank = 10, Suggested = 11, First = 12, Only = 13, Vowel = 14, Voiced = 15, Soft = 16, Twin = 17, Near = 18, Far = 19, Swap = 20, Missed = 21,
        Extra = 22, Multi = 23, AtStart = 24, AtEnd = 25, Tsya = 26, Corpus = 27, CorpusRatio = 28, Count = 29;
    public const int NotSuggested = 12;

    const string Names = "score lead length lf own lc kc cl cmin cper rank nsug sug1 only vow voiced soft dbl nears far swap miss extra multi first last tsya corp corpr";

    readonly double threshold, total;
    readonly double[] rank;
    readonly TypoTrees trees = new TypoTrees();
    readonly Table words, together;

    public TypoModel(IEnumerable<string> lines)
    {
        Table table = null;
        foreach (string line in lines)
        {
            if (line.Length == 0 || line[0] == '#') continue;
            int space = line.IndexOf(' ');
            string head = line.Substring(0, space), rest = line.Substring(space + 1);
            // The tables come last, and their words are Russian
            if (table != null && head[0] > 'z') { table.Add(head, byte.Parse(rest, CultureInfo.InvariantCulture)); continue; }
            switch (head)
            {
                case "features": if (rest != Names) throw new FormatException("typo model: other features"); break;
                case "threshold": threshold = Number(rest); break;
                case "start": trees.Start = Number(rest); break;
                case "total": total = Number(rest); break;
                case "rank": rank = Array.ConvertAll(rest.Split(' '), Number); break;
                case "words": table = words = new Table(int.Parse(rest, CultureInfo.InvariantCulture)); break;
                case "together": table = together = new Table(int.Parse(rest, CultureInfo.InvariantCulture)); break;
                case "tree": trees.Add(rest); break;
            }
        }
        if (rank == null || rank.Length != 10 || words == null || together == null || trees.Empty) throw new FormatException("typo model: incomplete");
    }

    static double Number(string s) { return TypoTrees.Number(s); }

    // How often Wikipedia has the word; 0: hardly ever
    public double Met(string word)
    {
        int v = words.Find(word);
        return v < 0 ? 0 : Math.Pow(2, v / 4.0);
    }

    // Where the space is missing in a word that is really two ("неможет": 2), or 0
    public int SpaceIn(string word) { return Math.Max(0, together.Find(word)); }

    // How good a candidate is: the higher, the likelier it was meant. suggested: its place among Windows' suggestions
    public double Weigh(double frequency, double learned, double keyed, int suggested, string word)
    {
        double met = Met(word);
        return rank[0] * frequency - rank[1] * learned - rank[2] * keyed + (suggested == 0 ? rank[3] : 0) + (suggested == 1 ? rank[4] : 0) +
            (suggested >= 2 && suggested < 5 ? rank[5] : 0) + (suggested == NotSuggested ? rank[6] : 0) + (met == 0 ? rank[7] : 0) +
            rank[8] * Math.Log((met + 0.3) / total * 1e8) + rank[9];
    }

    // To fix the word, or to leave it as it is. Above 0: fix
    public double Decide(double[] x) { return trees.Sum(x) - threshold; }

    // Sorted words of Russian letters, a byte a letter, each with a number. A dictionary would take five times the memory
    class Table
    {
        readonly int[] starts;
        readonly byte[] values;
        byte[] letters;
        int n;

        public Table(int count)
        {
            starts = new int[count + 1];
            values = new byte[count];
            letters = new byte[count * 10];
        }

        public void Add(string word, byte value)
        {
            int at = starts[n];
            if (at + word.Length > letters.Length) Array.Resize(ref letters, letters.Length * 5 / 4 + word.Length);
            for (int i = 0; i < word.Length; i++) letters[at + i] = (byte)(word[i] - 'а');
            values[n++] = value;
            starts[n] = at + word.Length;
        }

        public int Find(string word)
        {
            int lo = 0, hi = n - 1;
            while (lo <= hi)
            {
                int mid = (lo + hi) >> 1, at = starts[mid], length = starts[mid + 1] - at, c = 0;
                for (int i = 0; c == 0 && i < length && i < word.Length; i++) c = word[i] - 'а' - letters[at + i];
                if (c == 0) c = word.Length - length;
                if (c == 0) return values[mid];
                if (c > 0) lo = mid + 1; else hi = mid - 1;
            }
            return -1;
        }
    }
}

// Many small decision trees, their answers added up
public class TypoTrees
{
    // One after another. feature -1: a leaf, its value is in limit
    readonly List<int> roots = new List<int>();
    readonly List<sbyte> feature = new List<sbyte>();
    readonly List<double> limit = new List<double>();
    readonly List<short> left = new List<short>(), right = new List<short>();
    public double Start;

    public bool Empty { get { return roots.Count == 0; } }

    public static double Number(string s) { return double.Parse(s, CultureInfo.InvariantCulture); }

    public void Add(string tree)
    {
        roots.Add(feature.Count);
        foreach (string node in tree.Split(' '))
        {
            bool leaf = node[0] == '=';
            string[] p = leaf ? null : node.Split(',');
            feature.Add(leaf ? (sbyte)-1 : sbyte.Parse(p[0], CultureInfo.InvariantCulture));
            limit.Add(Number(leaf ? node.Substring(1) : p[1]));
            left.Add(leaf ? (short)0 : short.Parse(p[2], CultureInfo.InvariantCulture));
            right.Add(leaf ? (short)0 : short.Parse(p[3], CultureInfo.InvariantCulture));
        }
    }

    public double Sum(double[] x)
    {
        double sum = Start;
        foreach (int root in roots)
        {
            int i = root;
            while (feature[i] >= 0) i = root + (x[feature[i]] <= limit[i] ? left[i] : right[i]);
            sum += limit[i];
        }
        return sum;
    }
}

// How Russian a run of letters looks: the likelihood of each letter after the three before it, counted over the word list
public class LetterModel
{
    const int Size = 34;   // а-я, the start of a word, its end
    readonly int[] one = new int[Size], two = new int[Size * Size], three = new int[Size * Size * Size];
    readonly int[] afterOne = new int[Size * Size], afterTwo = new int[Size * Size * Size];
    readonly ushort[] afterThree = new ushort[Size * Size * Size * Size];

    static int Index(char c) { return c == 'ё' ? 'е' - 'а' : c >= 'а' && c <= 'я' ? c - 'а' : -1; }

    public LetterModel(LangModel words)
    {
        foreach (string w in words.Words())
        {
            bool russian = true;
            foreach (char c in w) if (Index(c) < 0) russian = false;
            if (!russian) continue;
            int x = 32, y = 32, z = 32;
            for (int i = 0; i <= w.Length; i++)
            {
                int c = i < w.Length ? Index(w[i]) : 33, yz = y * Size + z, xyz = x * Size * Size + yz;
                one[z]++; two[yz]++; three[xyz]++;
                afterOne[z * Size + c]++; afterTwo[yz * Size + c]++;
                if (afterThree[xyz * Size + c] < ushort.MaxValue) afterThree[xyz * Size + c]++;
                x = y; y = z; z = c;
            }
        }
    }

    // The logarithm of the likelihood of the whole word, and of its least likely letter
    public double Of(string word, out double worst)
    {
        double sum = 0;
        worst = 0;
        int x = 32, y = 32, z = 32;
        for (int i = 0; i <= word.Length; i++)
        {
            int c = i < word.Length ? Math.Max(0, Index(word[i])) : 33, yz = y * Size + z, xyz = x * Size * Size + yz;
            double p = 1.0 / Size;
            p = (afterOne[z * Size + c] + 5 * p) / (one[z] + 5);
            p = (afterTwo[yz * Size + c] + 5 * p) / (two[yz] + 5);
            p = (afterThree[xyz * Size + c] + 5 * p) / (three[xyz] + 5);
            double l = Math.Log(p);
            sum += l;
            worst = Math.Min(worst, l);
            x = y; y = z; z = c;
        }
        return sum;
    }
}
