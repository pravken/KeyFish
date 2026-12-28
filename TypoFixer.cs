using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

// Typo fixes. What the user meant is a word up to two slips away, weighed by how frequent it is and how likely those slips
// are; whether to fix the word at all was learned from corrected typos: TypoModel for Russian, TypoRule for the other
// languages (tools\typos). Or all the letters are one key aside, because a hand rested there. Languages without either
// keep the older rule, SpellService.Fix. Not thread-safe: called under one lock
public class TypoFixer
{
    static readonly HashSet<string> Known = new HashSet<string> { "ru", "en", "uk", "be", "bg", "mk", "de", "fr", "es", "it", "pt", "pl", "cs", "tr", "el" };
    // How frequent (the logarithm) a word typed by a hand aside must be. Measured for these two languages only
    static readonly Dictionary<string, double> HandCount = new Dictionary<string, double> { { "ru", 5 }, { "en", 0 } };
    public const int Shortest = 3, HandShortest = 4;
    const int TwoSlips = 5;           // the shortest word two slips are looked for in

    public static bool Knows(string lang) { return lang != null && Known.Contains(lang); }

    // Words of computers and chats that no dictionary has and that are a slip away from one it has ("mysql", "myself")
    static readonly HashSet<string> Jargon = new HashSet<string>((
        "mysql nginx apache php ssd hdd usb gpu cpu wifi lan vpn ssh ssl tls dns http https url uri html css xml json yaml sql api sdk ide cli gui " +
        "git repo regex async await bool int str func init config configs stdin stdout stderr systemd cron sudo bash zsh grep awk sed xterm fsck " +
        "linux ubuntu debian macos ios docker podman kubernetes npm pip numpy pandas django postgres redis mongo kafka github gitlab bitbucket " +
        "inode inodes localhost hostname username filename timestamp wayland wireguard commandlet kvm qemu esxi plugin plugins widget refactor " +
        "lol lmao imho imo afaik btw omg wtf brb thx pls gonna wanna gotta dunno " +
        "udp tcp ftp sftp nfs smb dhcp nat uuid guid uid gid pid ppid tty pty arg args argv env dev prod src dst tmp lib libs bin cfg ini conf dconf plist enum tuple " +
        "bbox gpt llm cgroup cgroups cdrom timezone commandline xcopy iget shopt synaptics prerouting preshared muxing homelab speedtest zypper alg algo datas " +
        "гугл гугла гуглить загуглить гуглил ютуб яндекс телега вотсап вацап дискорд стим " +
        "админ админка админке админку админки логин логина логи логов лог юзер юзера юзеры юзать сервак серваки сайтик бот бота боты ботов " +
        "баг бага баги багов фикс фиксы фича фичи фичу релиз релизы релизить коммит коммиты коммитить коммита пуш пушить пулл мерж мержить ветка " +
        "прога прогу проги программа прогер прогеры кодить код скрипт скрипты парсер парсить парсинг спарсить хост хостинг домен кеш кеша кэш кэша хеш хеши " +
        "дебаг дебажить деплой деплоить докер нода ноды ноду апи айди айпи урл чат чатик мем мемы хайп лайк лайкать репост стрим стримить " +
        "клик кликать скрин скрины скринить скачать апдейт апгрейд геймер игрушка нейронка нейронку нейросеть промпт промпты " +
        "логировать логироваться логирование спавн спавнить заспавнить генерить генерит инлайн форк форки ассет ассеты платформер забутить забутился коммитить чекать чекнуть " +
        "прод проц дистанционка дистанционку повседневка повседневку лендинг лендинга лендинге лендингах паблик паблика пабликах тиндер тиндера промокод промокоды промокодов " +
        "кастомный кастомная кастомные кастомного сегфолт файрвол файрволом трейдер трейдерская трейдерскими скриншот скриншоты блогерский блогерских сигналка сигналку " +
        "кек кеки кекнул разг офиц англ итал манга манге аниме азерб").Split(' '));

    readonly SpellService spell;
    public TypoFixer(SpellService spell) { this.spell = spell; }

    // Windows has no spell checker for the language (a Windows component, often not installed on work computers): the
    // built-in word lists say which words are right. WithoutWindows: for the tests, as if there were none
    internal bool WithoutWindows = false;
    // The lists know fewer words than Windows, so a Russian fix must be surer, or rare right words would be spoilt: with this
    // about as many are as with Windows (under one in a thousand), and a third fewer typos are fixed
    const double ListsSurerRu = 1.25;
    LangModel lists;

    bool IsRight(string word, string tag)
    {
        if (!WithoutWindows && spell.Has(tag)) return spell.IsRight(word, tag);
        if (lists == null) return true;
        if (word.IndexOf('-') > 0) return Hyphened.IsMatch(word);
        if (lists.Lang == "ru" && Hyphen.IsMatch(word)) return false;   // the lists have these misspellings, too
        if (lists.Count(word) > 0) return true;
        if (lists.Lang != "ru") return false;
        string plain = word.Replace('ё', 'е');
        return (plain != word && lists.Count(plain) > 0) || (learned != null && learned.Met(plain) > 0);
    }

    // For "Why wasn't it corrected?": a word left alone because it is right
    public bool Right(string word, string tag, LangModel model)
    {
        if (model == null || !Knows(model.Lang)) return false;
        UseLists(tag, model);
        return Jargon.Contains(word) || IsRight(word, tag);
    }

    void UseLists(string tag, LangModel model)
    {
        lists = !WithoutWindows && spell.Has(tag) ? null : model.Lang == "ru" ? Wide(model) : RuleFor(model).Right.Words;
    }

    static readonly Regex Hyphened = new Regex("^[а-яё]+-(то|нибудь|либо)$|^из-(за|под)$");

    List<string> Suggestions(string word, string tag)
    {
        return !WithoutWindows && spell.Has(tag) ? spell.Suggestions(word, tag) : new List<string>();
    }

    // word: lower case, letters only. null: right as it is, or nothing certain enough
    public string Fix(string word, string tag, LangModel model, LayoutTable layout)
    {
        if (model == null || layout == null || word.Length < Shortest || word.Length > 40 || !Knows(model.Lang) || !AllLetters(word)) return null;
        UseLists(tag, model);
        if (Jargon.Contains(word) || Drawn.IsMatch(word)) return null;
        string whole = model.Lang == "ru" ? null : Whole(word, tag, model);
        if (whole != null) return whole;
        if (IsRight(word, tag)) return null;
        UseLayout(layout);
        if (model.Lang != "ru") return ByRule(word, tag, model);
        var words = Wide(model);
        string hyphened = Hyphen.Replace(word, "$1$3-$2$4");
        if (hyphened != word && IsRight(hyphened, tag)) return hyphened;
        // "неможет": the space is missing. Before the prefixes, as "не" is one of them
        int space = learned.SpaceIn(word.Replace('ё', 'е'));
        if (space > 0 && IsRight(word.Substring(0, space), tag) && IsRight(word.Substring(space), tag) && !Capitals(word, Suggestions(word, tag))) return word.Substring(0, space) + " " + word.Substring(space);
        foreach (string p in Prefixes) if (word.Length >= p.Length + 4 && word.StartsWith(p, StringComparison.Ordinal) && words.Count(word.Substring(p.Length)) > 0) return null;
        return ByModel(word, tag, words, word.Length >= TwoSlips ? 2 : 1);
    }

    const int Apostrophe = 40;
    // Windows' first suggestion is the same word: so much less certainty will do
    const double First = 1;
    static readonly HashSet<string> Joined = new HashSet<string> { "en", "uk", "be", "fr", "it" };
    // "alot", "dont": a space or an apostrophe is missing. The number says where it goes, 40 more: an apostrophe. Our lists
    // have some of these as words, so only Windows is asked whether the word is right
    string Whole(string word, string tag, LangModel model)
    {
        var together = RuleFor(model).Together;
        int at = together == null ? 0 : (int)together.Words.Count(word);
        if (at == 0 || (!WithoutWindows && spell.Has(tag) && spell.IsRight(word, tag))) return null;
        bool apostrophe = at > Apostrophe;
        if (apostrophe) at -= Apostrophe;
        else if (Capitals(word, Suggestions(word, tag))) return null;
        string whole = word.Substring(0, at) + (apostrophe ? "'" : " ") + word.Substring(at);
        return model.Lang == "en" && whole.StartsWith("i'", StringComparison.Ordinal) ? "I" + whole.Substring(1) : whole;
    }

    // The other languages: the same with or without Windows' spell checker, which only tells more words to leave alone
    string ByRule(string word, string tag, LangModel model)
    {
        double sure;
        string best = Likeliest(word, model, out sure);
        if (best == null || sure <= -First || (model.Lang == "en" && British(word, best))) return null;
        var suggestions = Suggestions(word, tag);
        if (Capitals(word, suggestions)) return null;
        if (suggestions.Count > 0 && suggestions[0] == best) sure += First;
        return sure > 0 ? best : null;
    }

    internal string Likeliest(string word, LangModel model, out double sure)
    {
        sure = -99;
        var r = RuleFor(model);
        // Greek without its accents is written on purpose; a letter of another language isn't a slip
        if (r.Right.Has(word) || (model.Lang == "el" && model.Count(word) > 0) || !r.Knows(word)) return null;
        var found = Ranked(word, model, r, word.Length >= TwoSlips ? 2 : 1);
        if (found.Count == 0) return null;
        var best = found[0];
        double worst, worstMeant, letters = r.Letters.Of(word, out worst), met = r.Right.Met(best.Word);
        var x = new double[TypoRule.Count];
        x[TypoRule.Score] = best.Score;
        x[TypoRule.Lead] = found.Count == 1 ? 12 : Math.Min(12, best.Score - found[1].Score);
        x[TypoRule.Length] = word.Length;
        x[TypoRule.Frequency] = best.Frequency;
        x[TypoRule.Own] = Math.Log(Listed(model, word) * r.Scale + 1);
        x[TypoRule.Keyed] = best.Keyed;
        x[TypoRule.Letters] = letters - r.Letters.Of(best.Word, out worstMeant);
        x[TypoRule.WorstLetter] = worst;
        x[TypoRule.PerLetter] = letters / (word.Length + 1);
        TypoRule.Slip(best.Word, word, Near, x);
        x[TypoRule.CorpusRatio] = -Math.Log(met + 1);
        x[TypoRule.Plural] = word.EndsWith("s", StringComparison.Ordinal) && Listed(model, word.Substring(0, word.Length - 1)) > 0 ? 1 : 0;
        x[TypoRule.OnlyS] = best.Word == word + "s" || word == best.Word + "s" ? 1 : 0;
        x[TypoRule.Corpus] = best.Frequency - Math.Log(met + 1);
        sure = r.Rule.Decide(x, model.Lang);
        return best.Word;
    }

    // The built-in list only: the extended dictionary has misspellings too
    static long Listed(LangModel model, string word)
    {
        long n = model.Count(word);
        return n < model.Rare ? 0 : model.HasFrequencies ? n : Math.Min(n, 1);   // a list without frequencies: every word alike
    }

    // The right words the typed one may stand for, the likeliest first
    List<Candidate> Ranked(string word, LangModel model, LangRule r, int far)
    {
        var found = new List<Candidate>();
        foreach (string w in r.Right.Words.WithinSlips(word, far))
        {
            if (!AllLetters(w)) continue;
            double frequency = Math.Log(Listed(model, w) * r.Scale / 3 + 1), byKeys = r.Rule.Price(w, word, false, Near), byLetters = r.Rule.Learned ? r.Rule.Price(w, word, true, Near) : 0;
            found.Add(new Candidate { Word = w, Frequency = frequency, Learned = byLetters, Keyed = byKeys, Score = r.Rule.Weigh(frequency, Math.Log(r.Right.Met(w) + 1), byLetters, byKeys, w, word) });
        }
        found.Sort((a, b) => b.Score.CompareTo(a.Score));
        return found;
    }

    // What the fixes in one language need. Read with its first unknown word
    class LangRule
    {
        public TypoRule Rule;
        public TypoWords Right, Together;   // Together: what lost a space or an apostrophe, for some languages
        public LetterRuns Letters;
        public double Scale = 1;   // the lists were counted over texts of different size: this brings them to one, as the rule knows them
        public HashSet<char> Alphabet;

        public bool Knows(string word)
        {
            foreach (char c in word) if (!Alphabet.Contains(c)) return false;
            return true;
        }
    }
    readonly Dictionary<string, LangRule> rules = new Dictionary<string, LangRule>();
    TypoRule shared;   // of all the languages but English

    LangRule RuleFor(LangModel model)
    {
        LangRule r;
        if (rules.TryGetValue(model.Lang, out r)) return r;
        r = new LangRule { Right = new TypoWords(model.Lang, Detector.TypoWordLines(model.Lang)), Letters = new LetterRuns(model) };
        r.Alphabet = new HashSet<char>(r.Right.Words.Letters);
        r.Rule = model.Lang == "en" ? new TypoRule(Detector.TypoRuleLines("en")) : shared ?? (shared = new TypoRule(Detector.TypoRuleLines("any")));
        if (Joined.Contains(model.Lang)) r.Together = new TypoWords("together", Detector.TypoWordLines(model.Lang + "-together"));
        if (model.Lang != "en" && model.HasFrequencies)
        {
            double sum = 0;
            foreach (string w in model.Words()) sum += Listed(model, w);
            r.Scale = 2e8 / sum;
        }
        rules[model.Lang] = r;
        Detector.ReturnMemory();
        return r;
    }

    // Windows knows the word with capitals: a name or a term (mysql, MySQL), not a typo
    static bool Capitals(string word, List<string> suggestions)
    {
        return suggestions.Exists(s => string.Equals(s, word, StringComparison.OrdinalIgnoreCase));
    }

    // Russian words the typed one may stand for, the likeliest first; lower: Windows' suggestions in lower case
    List<Candidate> Ranked(string word, List<string> lower, LangModel words, int far, out HashSet<string> names)
    {
        names = new HashSet<string>();
        foreach (string w in words.WithinSlips(word, far)) if (w != word && AllLetters(w)) names.Add(w);
        foreach (string w in lower)
        {
            int d = SpellService.Distance(word, w);
            if (d >= 1 && d <= far && AllLetters(w)) names.Add(w);
        }
        var found = new List<Candidate>();
        foreach (string w in names)
        {
            int at = lower.IndexOf(w);
            double frequency = Math.Log(Frequency(words, w, true) / 3 + 1), byLetters = LearnedCost(w, word), byKeys = Cost(w, word);
            found.Add(new Candidate
            {
                Word = w, Frequency = frequency, Learned = byLetters, Keyed = byKeys, Rank = at < 0 ? TypoModel.NotSuggested : at,
                Score = learned.Weigh(frequency, byLetters, byKeys, at < 0 ? TypoModel.NotSuggested : at, w.Replace('ё', 'е'))
            });
        }
        found.Sort((a, b) => b.Score.CompareTo(a.Score));
        return found;
    }

    // The words to choose from for a wrong one the user points at, the likeliest first. Empty: the word is right, or
    // nothing is close. Nothing is replaced without the user's choice, so they needn't be certain
    public List<string> Variants(string word, string tag, LangModel model, LayoutTable layout, int count, bool evenRight = false)
    {
        var list = new List<string>();
        if (model == null || layout == null || word.Length < Shortest || word.Length > 40 || !Knows(model.Lang) || !AllLetters(word)) return list;
        UseLists(tag, model);
        // evenRight: the user says it isn't the word they meant, so right words like it are looked for ("мечтают", "печатают")
        bool right = Jargon.Contains(word) || IsRight(word, tag);
        if (right && !evenRight) return list;
        UseLayout(layout);
        string certain = Fix(word, tag, model, layout);   // a missed space or hyphen, too
        if (certain != null) list.Add(certain);
        var suggestions = Suggestions(word, tag);
        var lower = suggestions.ConvertAll(s => s.ToLowerInvariant());
        int far = !right && word.Length >= 11 ? 4 : !right && word.Length >= 8 ? 3 : word.Length >= TwoSlips ? 2 : 1;   // further than a fix goes: the user decides
        HashSet<string> names;
        var found = model.Lang == "ru" ? Ranked(word, lower, Wide(model), far, out names) : Ranked(word, model, RuleFor(model), far);
        foreach (var c in found)
        {
            if (list.Count >= count) break;
            if (!list.Contains(c.Word) && IsRight(c.Word, tag)) list.Add(c.Word);
        }
        // Windows' own suggestions fill what is left
        foreach (string s in suggestions)
            if (list.Count < count && s != word && !list.Contains(s) && !list.Contains(s.ToLowerInvariant())) list.Add(s);
        return list;
    }

    // Russian, where there were corrected typos enough to learn from: the best candidate and whether to take it are both
    // up to the model (tools\typos). On typos it hadn't seen it mends more than the rule above and spoils fewer right words
    string ByModel(string word, string tag, LangModel words, int far)
    {
        double sure;
        string best = Likeliest(word, tag, words, far, out sure);
        double needed = lists == null ? 0 : ListsSurerRu;
        // One slip away from a common word, and seen nowhere as a word itself: less certainty will do. That mends 4 to 8 more
        // slips of the finger in a hundred and spoils about two more right words in ten thousand
        if (best != null && sure <= needed && sure > needed - 1 && words.Count(best) >= (lists == null ? 300 : 3000) && words.Count(word) == 0 &&
            learned.Met(word.Replace('\u0451', '\u0435')) == 0 && SpellService.Distance(word, best) == 1) return best;
        return sure > needed ? best : null;
    }

    internal string Likeliest(string word, string tag, LangModel words, int far, out double sure)
    {
        sure = -99;
        var suggestions = Suggestions(word, tag);
        if (Capitals(word, suggestions)) return null;
        var lower = suggestions.ConvertAll(s => s.ToLowerInvariant());
        HashSet<string> names;
        var found = Ranked(word, lower, words, far, out names);
        Candidate best = null;
        double lead = 50;
        foreach (var c in found)
        {
            if (!IsRight(c.Word, tag)) continue;
            if (best == null) { best = c; continue; }
            lead = best.Score - c.Score;
            break;
        }
        if (best == null) return null;
        string meant = best.Word.Replace('ё', 'е'), typed = word.Replace('ё', 'е');
        double worst, worstMeant, letters = byLetter.Of(typed, out worst);
        var x = new double[TypoModel.Count];
        x[TypoModel.Score] = best.Score;
        x[TypoModel.Lead] = Math.Min(lead, 12);
        x[TypoModel.Length] = word.Length;
        x[TypoModel.Frequency] = best.Frequency;
        x[TypoModel.Own] = Math.Log(words.Count(word) + 1.0);
        x[TypoModel.Learned] = best.Learned;
        x[TypoModel.Keyed] = best.Keyed;
        x[TypoModel.Letters] = letters - byLetter.Of(meant, out worstMeant);
        x[TypoModel.WorstLetter] = worst;
        x[TypoModel.PerLetter] = letters / (word.Length + 1);
        x[TypoModel.Rank] = best.Rank;
        x[TypoModel.Suggested] = suggestions.Count;
        x[TypoModel.First] = suggestions.Count == 0 ? 9 : Math.Abs(word.Length - lower[0].Length) + (word[0] == lower[0][0] ? 0 : 1);
        string only = suggestions.Count == 1 && word.Length >= TwoSlips ? suggestions[0] : null;
        x[TypoModel.Only] = only != null && AllLetters(only) && only == lower[0] && words.Count(only) > 0 && names.Contains(only) ? 1 : 0;
        Slip(meant, typed, x);
        double met = learned.Met(typed);
        x[TypoModel.Corpus] = Math.Log(met + 1);
        x[TypoModel.CorpusRatio] = Math.Log((met + 1) / (learned.Met(meant) + 1));
        sure = learned.Decide(x);
        return best.Word;
    }

    // What kind of a slip it is: a vowel for another, a voiced consonant for a voiceless one, a neighbouring key...
    const string Vowels = "аоуыэяеию";
    static readonly string[] Voiced = { "бп", "вф", "гк", "дт", "жш", "зс", "шщ", "цс", "чщ", "ъь" };

    void Slip(string meant, string typed, double[] x)
    {
        int i = 0, k = 0, shorter = Math.Min(meant.Length, typed.Length);
        while (i < shorter && meant[i] == typed[i]) i++;
        while (k < shorter - i && meant[meant.Length - 1 - k] == typed[typed.Length - 1 - k]) k++;
        string a = meant.Substring(i, meant.Length - k - i), b = typed.Substring(i, typed.Length - k - i);
        x[TypoModel.AtStart] = i == 0 ? 1 : 0;
        x[TypoModel.AtEnd] = k == 0 ? 1 : 0;
        if ((meant.EndsWith("ться") && typed.EndsWith("тся")) || (meant.EndsWith("тся") && typed.EndsWith("ться"))) x[TypoModel.Tsya] = 1;
        if (a.Length == 1 && b.Length == 1)
        {
            bool vowels = Vowels.IndexOf(a[0]) >= 0 && Vowels.IndexOf(b[0]) >= 0, voiced = !vowels && Array.Exists(Voiced, p => p == a + b || p == b + a);
            if (vowels) x[TypoModel.Vowel] = 1;
            if (voiced) x[TypoModel.Voiced] = 1;
            if (Near(a[0], b[0])) x[TypoModel.Near] = 1;
            else if (!vowels && !voiced) x[TypoModel.Far] = 1;
        }
        else if (a.Length + b.Length == 1)
        {
            x[a.Length == 1 ? TypoModel.Missed : TypoModel.Extra] = 1;
            string longer = a.Length == 1 ? meant : typed;
            char c = longer[i];
            if (c == 'ь' || c == 'ъ') x[TypoModel.Soft] = 1;
            if ((i > 0 && longer[i - 1] == c) || (i + 1 < longer.Length && longer[i + 1] == c)) x[TypoModel.Twin] = 1;
        }
        else if (a.Length == 2 && b.Length == 2 && a[0] == b[1] && a[1] == b[0]) x[TypoModel.Swap] = 1;
        else x[TypoModel.Multi] = 1;
    }

    // "чтото", "когданибудь", "изза": a hyphen is missing
    static readonly Regex Hyphen = new Regex("^(кто|кого|кому|кем|что|чего|чему|чем|как|где|куда|откуда|когда|почему|зачем|сколько|чей|как(?:ой|ая|ое|ие|ую|ого|ому|им|их|ими))(то|нибудь|либо)$|^(из)(за|под)$");

    // A vowel drawn out on purpose ("ооочень", "sooo") isn't a slip
    static readonly Regex Drawn = new Regex("([аоуыэяеёюиaeiouy])\\1\\1");
    // New words are made with these all the time, and no dictionary has them ("нецитируемый")
    static readonly string[] Prefixes = { "не", "недо", "супер", "мега", "мини", "нано", "моно", "анти", "псевдо", "видео", "авто", "кибер", "нейро", "электро", "микро", "макро" };

    // Russian words have a dozen forms each, and the built-in list lacks the rarer ones. Typos are looked up in the list
    // with the extended dictionary added; the layout fix keeps its own list. Loaded with the first unknown word
    LangModel wide;
    TypoModel learned;
    LetterModel byLetter;
    bool modelRead;

    internal LangModel Wide(LangModel model)
    {
        bool made = false;
        if (model.Rare > 0) wide = null;   // the user has installed the extended dictionary
        else if (wide == null)
        {
            wide = new LangModel(Detector.Wide(model.Lang), 33) { Lang = model.Lang };
            made = true;
        }
        if (!modelRead)
        {
            modelRead = made = true;
            var read = new TypoModel(Detector.TypoLines(model.Lang));
            byLetter = new LetterModel(wide ?? model);
            learned = read;
        }
        if (made) Detector.ReturnMemory();
        return wide ?? model;
    }

    // A rare form of a frequent word is likelier than its own count says: the words with the same beginning add a tenth
    static double Frequency(LangModel words, string word, bool forms)
    {
        long n = words.Count(word);
        return forms && word.Length >= 7 ? n + 0.1 * Math.Max(0, words.CountStarting(word.Substring(0, word.Length - 2)) - n) : n;
    }

    // colour, realised, travelling, metres: right, though a checker that has only the American dictionary says no
    static readonly Regex BritishIze = new Regex("([iy])s(e|ed|es|er|ers|ing|ation|ations|able)$"), BritishL = new Regex("ll(ed|ing|er|ers|or|ors)$"), BritishRe = new Regex("re(s?)$");

    static bool British(string word, string american)
    {
        string w = BritishRe.Replace(BritishL.Replace(BritishIze.Replace(word.Replace("our", "or"), "$1z$2"), "l$1"), "er$1");
        return w != word && w == american;
    }

    static bool AllLetters(string s)
    {
        foreach (char c in s) if (!char.IsLetter(c)) return false;
        return true;
    }

    class Candidate { public string Word; public double Score, Frequency, Learned, Keyed; public int Rank; }

    // Where each letter is in the layout the word was typed in
    LayoutTable placed;
    readonly Dictionary<char, double[]> places = new Dictionary<char, double[]>();

    internal void UseLayout(LayoutTable layout)
    {
        if (placed == layout) return;
        places.Clear();
        for (int scan = 0x10; scan <= 0x35; scan++)
        {
            int row, column;
            char c = layout.CharFor(scan, false, false, false);
            if (char.IsLetter(c) && Key(scan, out row, out column)) places[c] = new[] { row, column + row * 0.4 };   // each row is a bit to the right
        }
        placed = layout;
    }

    bool Near(char a, char b)
    {
        double[] p, q;
        return a != b && places.TryGetValue(a, out p) && places.TryGetValue(b, out q) && Math.Abs(p[0] - q[0]) <= 1 && Math.Abs(p[1] - q[1]) <= 1.01;
    }

    // How often Russian letters are really mixed up, missed and added: spelling ("о" and "а", "ь" missed, "нн") as well as
    // the keyboard. Counted over some 2,700 corrected typos of ai-forever/spellcheck_benchmark (MIT); minus the logarithm of the
    // probability, six steps to a unit, from "(" up
    const string RussianLetters = "абвгдежзийклмнопрстуфхцчшщъыьэюя";
    static readonly string[] Swapped =   // a row: the letter meant, a column: the letter typed
    {
        @"(oJooDooJobQbU<KoToToooooooLo``H", @"e(KWGeWWeWWTWWKWWWWeWWWWWWWeJeEe", @"FP(\\k\\k\P\J\kP\PP^D\\Y\\\L\kkk", @"JVF(VdVVdVFVVSXVSVVdVVVVSVVdVddd",
        @"iN[[(iFXO[[B[[O[N[Ci[[J[[X[iNi]i", @"KooUo(oo<oKUUKGUoUoMooooUooToFaI", @"cTTH>c(QcTTTHTcTTTTcTQTHDDTcTHVc", @"fWWWUfC(fWWWWWfWK?WfWGKWWCWfWfff",
        @"Mnnnn9nn(JnnOTHbbTS_nnnnnTnDTSSS", @"dUUUIdUU>(UUUUdUUUUdRUHUUUUJUddd", @"][XA[N[[i[([J[iN[[[K[J[[[[[i[iii", @"QZ]]DQ]]k]](]PMPPP]k]]]]ZZ]kZkkk",
        @"NZZZNhZZEZZZ(JhEZMZhZZZZZZZhZhhh", @"m__R_K__KOSSM(m\\_Om___S___S_mmm", @";ppdREppLppLpp(pGVRQppppdppKUbUb", @"PJP\\^\\^\PPYYj(O\Pj\\\\\\\j\jjj",
        @"l^^[^l^^`^^^^QJL(^Nl^^^^^^^l^lll", @"a_R__n_DT___O_T__(On__JFO__n_nnn", @"TS__Mn__O__K_MSSO_(n____S__nKnnn", @"Gh[hhIhhIh[hhhIhhhh(hhIhhhhVhYIY",
        @"_QAQQ_QQ_NQQQQEQQQQ_(QNQQQQSQ__S", @"aRFRRaFFaRRRRRaRRRRaR(RRRRFaRUaa", @"`RRRF`RR`ORRRR`RRFRTOR(FRRRTR```", @"eWTWWeWWeWWWWKeWWJWeWWK(@BWYWeeY",
        @"cUUHUcAUcUURUUWUUUUcUUUU(:UcUccc", @"aRRROaROaRRORRaRRRRaRRR>3(RaRaaa", @"^OOOO^OODOOOOO^OOOO^OLOOOO(^2Q^^", @"AfHffXffDfffffXffffBZfLZfff(fXXG",
        @"NIZZMhZZGZZWZZJZZZEhZZZZZZDh(hhN", @"O]]]]6Q]O]]]]]O]]]]O]Q]]]]QO](OO", @"THccVTVcTcccccTccccDcccccccTcT(B", @"AhhhhAhhGJhhhhMhhhhY\hhIhhhMNYE(",
    };
    const string Missed = @"<?:<=<===8>=A<;@?=:?A=B>E>8?5?:?", MissedTwin = @"63413523523/0+533,43222322233223";
    static readonly double[] Extra = { 7.86, 6.5, 5.13, 6.06 };   // far key, near key, a letter twice, the same of a near key
    const double TwoSwapped = 4.81;

    static double Price(string table, char c)
    {
        int i = RussianLetters.IndexOf(c);
        return i < 0 ? 8 : (table[i] - '(') / 6.0;
    }

    double LearnedCost(string meant, string typed)
    {
        meant = meant.Replace('ё', 'е'); typed = typed.Replace('ё', 'е');
        int n = meant.Length, m = typed.Length;
        var d = new double[n + 1, m + 1];
        for (int i = 0; i <= n; i++)
            for (int j = 0; j <= m; j++)
            {
                if (i == 0 && j == 0) continue;
                double best = 1e9;
                char a = i > 0 ? meant[i - 1] : '\0', next = i < n ? meant[i] : '\0', b = j > 0 ? typed[j - 1] : '\0';
                if (i > 0) best = d[i - 1, j] + Price(a == next || (i > 1 && a == meant[i - 2]) ? MissedTwin : Missed, a) + (i == 1 ? 2 : 0);
                if (j > 0)
                {
                    bool twin = b == a || b == next || (j > 1 && b == typed[j - 2]);
                    best = Math.Min(best, d[i, j - 1] + Extra[(twin ? 2 : 0) + (Near(b, a) || Near(b, next) ? 1 : 0)] + (j == 1 ? 1 : 0));
                }
                if (i > 0 && j > 0)
                {
                    int row = RussianLetters.IndexOf(a);
                    best = Math.Min(best, d[i - 1, j - 1] + (a == b ? 0 : (row < 0 ? 8 : Price(Swapped[row], b)) + (i == 1 ? 1 : 0)));
                }
                if (i > 1 && j > 1 && a == typed[j - 2] && meant[i - 2] == b && a != b) best = Math.Min(best, d[i - 2, j - 2] + TwoSwapped);
                d[i, j] = best;
            }
        return d[n, m];
    }

    // The price of the slips that turn the meant word into the typed one, in logarithms: the likelier, the cheaper. The
    // first letter is seldom wrong
    double Cost(string meant, string typed)
    {
        int n = meant.Length, m = typed.Length;
        var d = new double[n + 1, m + 1];
        for (int i = 0; i <= n; i++)
            for (int j = 0; j <= m; j++)
            {
                if (i == 0 && j == 0) continue;
                double best = 1e9;
                if (i > 0) best = d[i - 1, j] + (i > 1 && meant[i - 1] == meant[i - 2] ? 3 : 4.5) + (i == 1 ? 2 : 0);   // missed
                if (j > 0)   // one too many
                {
                    bool twin = j > 1 && typed[j - 1] == typed[j - 2];
                    bool near = (i > 0 && Near(typed[j - 1], meant[i - 1])) || (i < n && Near(typed[j - 1], meant[i]));
                    best = Math.Min(best, d[i, j - 1] + (twin ? 3 : near ? 3.5 : 5.5) + (j == 1 ? 1 : 0));
                }
                if (i > 0 && j > 0)   // the same letter, or another one
                    best = Math.Min(best, d[i - 1, j - 1] + (meant[i - 1] == typed[j - 1] ? 0 : (Near(meant[i - 1], typed[j - 1]) ? 3.5 : 6) + (i == 1 ? 1 : 0)));
                if (i > 1 && j > 1 && meant[i - 1] == typed[j - 2] && meant[i - 2] == typed[j - 1] && meant[i - 1] != meant[i - 2])
                    best = Math.Min(best, d[i - 2, j - 2] + 3);   // swapped
                d[i, j] = best;
            }
        return d[n, m];
    }

    // The three letter rows; the keys of a row have scan codes in a row too
    static readonly int[] RowStart = { 0x10, 0x1E, 0x2C }, RowLength = { 12, 11, 10 };

    static bool Key(int scan, out int row, out int column)
    {
        for (row = 0; row < 3; row++)
        {
            column = scan - RowStart[row];
            if (column >= 0 && column < RowLength[row]) return true;
        }
        column = 0;
        return false;
    }

    static int HandOf(int column) { return column < 5 ? 1 : 2; }   // 1 left, 2 right

    // What these keys were meant to type if one hand or both rested a key aside; null if nothing certain. Marks typed
    // after the word stay: "ротань," is "привет,"
    public string HandAside(List<KeyStroke> keys, string typed, string tag, LangModel model, LayoutTable layout)
    {
        double enough;
        if (model == null || keys.Count != typed.Length || keys.Count < HandShortest || keys.Count > 40 || !HandCount.TryGetValue(model.Lang, out enough)) return null;
        UseLists(tag, model);
        string best = null;
        double sure = -1;
        for (int marks = 0; marks <= 2 && keys.Count - marks >= HandShortest; marks++)
        {
            if (marks > 0 && char.IsLetter(typed[typed.Length - marks])) break;
            string body = typed.Substring(0, typed.Length - marks);
            if (IsRight(body.ToLowerInvariant(), tag)) return null;
            for (int hands = 1; hands <= 3; hands++)
                for (int by = -1; by <= 1; by += 2)
                    foreach (string word in Back(keys, body.Length, hands, by, layout))
                    {
                        long n = model.Count(word);
                        double s = Math.Log(n + 1.0);
                        if (n == 0 || s <= sure || s < enough || !IsRight(word, tag)) continue;
                        sure = s;
                        best = word + typed.Substring(body.Length);
                    }
        }
        return best;
    }

    // The words that come out as these keys when the hands rest `by` keys aside. A key by the middle may be of either
    // hand, hence several
    static List<string> Back(List<KeyStroke> keys, int count, int hands, int by, LayoutTable layout)
    {
        var all = new List<string> { "" };
        int moved = 0;
        for (int i = 0; i < count; i++)
        {
            int row, column;
            if (keys[i].AltGr || !Key(keys[i].Scan, out row, out column)) return new List<string>();
            int from = column - by;
            char aside = from >= 0 && from < RowLength[row] && (hands & HandOf(from)) != 0 ? layout.CharFor(RowStart[row] + from, false, false, false) : '\0';
            char same = (hands & HandOf(column)) == 0 ? layout.CharFor(keys[i].Scan, false, false, false) : '\0';
            if (aside != '\0') moved++;
            var next = new List<string>();
            foreach (string a in all)
            {
                if (next.Count >= 64) break;
                if (char.IsLetter(aside)) next.Add(a + aside);
                if (char.IsLetter(same)) next.Add(a + same);
            }
            if (next.Count == 0) return next;
            all = next;
        }
        if (moved < 2) all.Clear();
        return all;
    }
}
