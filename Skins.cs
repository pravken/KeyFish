using System;
using System.Drawing;

// A look of KeyFish: the window colors (light and dark), the accent, the fish's disc, the tray colors and what a theme
// may add (a witch's hat, bats, the night aquarium, its own sound). Theme.Skin is the one in use. A new theme is one
// more entry in All, with a Number of its own that never changes (the registry and saved settings keep the number)
class Skin
{
    public int Number;
    public string NameRu, NameEn;
    public Func<DateTime, bool> Season;   // a holiday's theme: the days it comes by itself; null for the others
    public string SeasonRu, SeasonEn;     // those days in words, for Settings
    public string ShortRu, ShortEn;       // and shorter, under its picture in the gallery
    public Palette Light, Dark;
    public Color Accent = Color.Empty;    // empty: the accent color of Windows
    public Color DiscCenter, DiscEdge;    // the disc behind the fish (the logo, About, the gallery)
    public Color Latin, Other;            // the letters icon in the tray: a Latin layout and another alphabet
    public bool TintTray;                 // the tray fish takes those colors too, instead of its blue and orange
    public bool Hat, Bats, Night;         // a witch's hat on the fish, bats instead of bubbles, the night aquarium
    public bool Santa, Snow;              // a Santa hat on the fish; snowflakes instead of bubbles and falling over the windows
    public string Sound = "bloop";        // its correction sound (Sounds.Builtin)

    public string Name { get { return L.T(NameRu, NameEn); } }
    public string SeasonText { get { return Season == null ? null : L.T(SeasonRu, SeasonEn); } }
    public string SeasonShort { get { return Season == null ? null : L.T(ShortRu, ShortEn); } }

    static readonly Palette ClassicDark = new Palette(Color.FromArgb(32, 32, 32), Color.FromArgb(43, 43, 43), Color.FromArgb(29, 29, 29),
        Color.FromArgb(45, 45, 45), Color.FromArgb(70, 70, 70), Color.FromArgb(55, 55, 55), Color.FromArgb(60, 60, 60));
    static readonly Palette ClassicLight = new Palette(Color.FromArgb(243, 243, 243), Color.FromArgb(251, 251, 251), Color.FromArgb(229, 229, 229),
        Color.White, Color.FromArgb(214, 214, 214), Color.FromArgb(233, 233, 233), Color.FromArgb(228, 228, 228));

    public static readonly Skin Classic = new Skin
    {
        Number = 0, NameRu = "Windows 11", NameEn = "Windows 11",
        Light = ClassicLight,
        Dark = ClassicDark,
        DiscCenter = Color.FromArgb(78, 146, 240), DiscEdge = Color.FromArgb(28, 88, 196),
        Latin = Color.FromArgb(40, 110, 220), Other = Color.FromArgb(232, 112, 30),
    };

    // Pumpkin colors, the dark theme leans to night purple
    public static readonly Skin Halloween = new Skin
    {
        Number = 1, NameRu = "Хэллоуин", NameEn = "Halloween",
        Season = day => (day.Month == 10 && day.Day >= 24) || (day.Month == 11 && day.Day <= 2),
        SeasonRu = "24 октября — 2 ноября", SeasonEn = "October 24 to November 2", ShortRu = "24.10 — 2.11", ShortEn = "Oct 24 – Nov 2",
        Light = ClassicLight,
        Dark = new Palette(Color.FromArgb(31, 26, 38), Color.FromArgb(43, 36, 52), Color.FromArgb(27, 22, 34),
            Color.FromArgb(46, 39, 56), Color.FromArgb(76, 64, 92), Color.FromArgb(58, 49, 70), Color.FromArgb(64, 54, 78)),
        Accent = Color.FromArgb(232, 110, 20),
        DiscCenter = Color.FromArgb(255, 170, 70), DiscEdge = Color.FromArgb(214, 88, 18),
        Latin = Color.FromArgb(124, 70, 200), Other = Color.FromArgb(240, 120, 20),
        TintTray = true, Hat = true, Bats = true, Night = true, Sound = "ghost",
    };

    // A winter night: fir green and gold, a red hat and snow
    public static readonly Skin NewYear = new Skin
    {
        Number = 3, NameRu = "Новый год", NameEn = "New Year",
        Season = day => (day.Month == 12 && day.Day >= 15) || (day.Month == 1 && day.Day <= 14),
        SeasonRu = "15 декабря — 14 января", SeasonEn = "December 15 to January 14", ShortRu = "15.12 — 14.01", ShortEn = "Dec 15 – Jan 14",
        Light = new Palette(Color.FromArgb(236, 242, 249), Color.FromArgb(250, 252, 255), Color.FromArgb(219, 228, 238),
            Color.White, Color.FromArgb(204, 215, 228), Color.FromArgb(225, 234, 244), Color.FromArgb(217, 228, 241)),
        Dark = new Palette(Color.FromArgb(22, 29, 42), Color.FromArgb(32, 41, 57), Color.FromArgb(17, 23, 34),
            Color.FromArgb(35, 45, 62), Color.FromArgb(62, 78, 104), Color.FromArgb(44, 56, 77), Color.FromArgb(50, 63, 86)),
        Accent = Color.FromArgb(18, 122, 78),
        DiscCenter = Color.FromArgb(92, 148, 214), DiscEdge = Color.FromArgb(20, 48, 106),
        Latin = Color.FromArgb(22, 132, 84), Other = Color.FromArgb(222, 146, 24),
        TintTray = true, Santa = true, Snow = true, Sound = "chime",
    };

    // The user's own: an accent color (switches, buttons, the selection and the fish) and a color the windows lean to (Paint)
    public static readonly Color DefaultAccent = Color.FromArgb(0, 128, 120), DefaultWindow = Color.FromArgb(0, 128, 120);
    public Color Window;                  // the custom look's window color
    static Skin custom;
    public static Skin Custom { get { return custom ?? (custom = Make(DefaultAccent, DefaultWindow)); } }

    static Skin[] all;
    public static Skin[] All { get { return all ?? (all = new[] { Classic, Halloween, NewYear, Custom }); } }

    // A custom skin with these colors: for Settings to show one before it is saved
    public static Skin Make(Color accent, Color window)
    {
        var s = new Skin { Number = 2, NameRu = "Своя тема", NameEn = "Custom theme", TintTray = true, Other = Color.FromArgb(232, 112, 30) };
        Paint(s, accent, window);
        return s;
    }

    // The colors of the custom skin in use, from the settings
    public static void SetCustom(Color accent, Color window) { Paint(Custom, accent, window); }

    static void Paint(Skin s, Color accent, Color window)
    {
        if (accent.IsEmpty || accent.A == 0) accent = DefaultAccent;
        if (window.IsEmpty || window.A == 0) window = DefaultWindow;
        accent = Color.FromArgb(255, accent);
        window = Color.FromArgb(255, window);
        s.Accent = accent;
        s.Window = window;
        // The fish in the accent too: the logo's disc and the tray icon
        s.DiscCenter = Mix(accent, Color.White, 0.3);
        s.DiscEdge = Mix(accent, Color.Black, 0.3);
        s.Latin = accent;
        // The classic colors leaning to the window color: enough to be seen, not so much that text reads worse;
        // more in the dark theme, where a color shows less
        var l = ClassicLight; var d = ClassicDark;
        s.Light = new Palette(Mix(l.Back, window, 0.12), Mix(l.Card, window, 0.06), Mix(l.CardBorder, window, 0.12), l.Input,
                              Mix(l.InputBorder, window, 0.15), Mix(l.Hover, window, 0.14), Mix(l.Selected, window, 0.2));
        s.Dark = new Palette(Mix(d.Back, window, 0.16), Mix(d.Card, window, 0.14), Mix(d.CardBorder, window, 0.1), Mix(d.Input, window, 0.12),
                             Mix(d.InputBorder, window, 0.25), Mix(d.Hover, window, 0.2), Mix(d.Selected, window, 0.26));
    }

    static Color Mix(Color a, Color b, double t)
    {
        return Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
    }

    public static Skin Find(int number)
    {
        foreach (var s in All) if (s.Number == number) return s;
        return Classic;
    }

    // The one to use: none in high contrast (the windows take the system's colors), a holiday's own theme on its days
    // unless that is switched off or another look was chosen on one of those days (declined), otherwise the chosen one
    public static Skin For(int chosen, bool holidays, DateTime day, bool contrast, DateTime declined = default(DateTime))
    {
        if (contrast) return Classic;
        var holiday = Holiday(day);
        if (holidays && holiday != null && !SameDays(holiday, declined, day)) return holiday;
        return Find(chosen);
    }

    // A look chosen in Settings on this day: if it isn't the holiday's own one, the holiday is declined for its days
    public static DateTime Declines(int chosen, DateTime day)
    {
        var holiday = Holiday(day);
        return holiday != null && holiday.Number != chosen ? day.Date : DateTime.MinValue;
    }

    // A look picked in Settings: what is chosen and declined from now on. A holiday's own look picked on its days is
    // only let back, the look chosen for the rest of the year stays
    public static void Pick(int number, bool holidays, DateTime day, ref int chosen, ref DateTime declined)
    {
        var holiday = Holiday(day);
        if (holidays && holiday != null && holiday.Number == number) { declined = DateTime.MinValue; return; }
        chosen = number;
        declined = Declines(number, day);
    }

    // The holiday whose days these are, or null
    public static Skin Holiday(DateTime day)
    {
        foreach (var s in All) if (s.Season != null && s.Season(day)) return s;
        return null;
    }

    // Both days fall within one run of the holiday's days: this year's, not last year's
    static bool SameDays(Skin holiday, DateTime from, DateTime to)
    {
        if (from > to || (to - from).TotalDays > 60) return false;
        for (var d = from.Date; d <= to; d = d.AddDays(1)) if (!holiday.Season(d)) return false;
        return true;
    }
}

// The window colors of a skin, in the light or the dark theme
class Palette
{
    public readonly Color Back, Card, CardBorder, Input, InputBorder, Hover, Selected;

    public Palette(Color back, Color card, Color cardBorder, Color input, Color inputBorder, Color hover, Color selected)
    {
        Back = back; Card = card; CardBorder = cardBorder; Input = input; InputBorder = inputBorder; Hover = hover; Selected = selected;
    }
}
