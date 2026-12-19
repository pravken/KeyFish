using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

// Windows 11 look for plain WinForms: colors that follow the system light/dark theme and accent color,
// and a few self-drawn controls (switch, card, rounded button, sidebar). No extra libraries.
static class Theme
{
    // High contrast is on in Windows: the windows take its colors instead of KeyFish's own (read before Dark)
    public static bool Contrast = ReadContrast();
    public static bool Dark = ReadDark();
    // The look in use (Skins.cs), picked by Refresh from the settings: Chosen — the one chosen in Settings,
    // Holidays — a holiday's own look comes by itself on its days (read before Accent)
    public static Skin Skin = Skin.Classic;
    public static int Chosen;
    public static bool Holidays = true;
    // The day another look was chosen on a holiday's days: the holiday's own one then stays away until they end
    public static DateTime Declined;
    // The skin also changes the fish (the logo, the tray fish, the aquarium) and the correction sound; either can be
    // switched off in Settings, and those keep the classic ones
    public static bool SkinLogo = true, SkinSound = true;
    public static bool Snow = true;   // the snow over the windows in a look that has it; it can be switched off too
    public static Skin LogoSkin { get { return SkinLogo ? Skin : Skin.Classic; } }
    public static Skin SoundSkin { get { return SkinSound ? Skin : Skin.Classic; } }
    public static Color Accent = ReadAccent();
    public static int Mode;   // the theme chosen in Settings: 0 — as in Windows, 1 — light, 2 — dark

    // Windows switched to the dark or light theme, the accent color changed, another theme or look was chosen in
    // Settings, or a holiday came: read them again. True if anything changed
    public static bool Refresh()
    {
        bool contrast = ReadContrast();
        var skin = Skin.For(Chosen, Holidays, DateTime.Today, contrast, Declined);
        bool changed = contrast != Contrast || skin != Skin;
        Contrast = contrast;
        Skin = skin;
        bool dark = ReadDark();
        Color accent = ReadAccent();
        systemAccent = Color.Empty;
        if (!changed && dark == Dark && accent == Accent) return false;
        Dark = dark;
        Accent = accent;
        return true;
    }

    // The skin's colors for the light or dark theme. In high contrast: the system's own colors, with clear borders
    static Palette Pal { get { return Dark ? Skin.Dark : Skin.Light; } }
    public static Color Back { get { return Contrast ? SystemColors.Window : Pal.Back; } }
    public static Color Card { get { return Contrast ? SystemColors.Window : Pal.Card; } }
    public static Color CardBorder { get { return Contrast ? SystemColors.WindowText : Pal.CardBorder; } }
    public static Color Text { get { return Contrast ? SystemColors.WindowText : Dark ? Color.White : Color.FromArgb(27, 27, 27); } }
    public static Color SubText { get { return Contrast ? SystemColors.WindowText : Dark ? Color.FromArgb(200, 200, 200) : Color.FromArgb(96, 96, 96); } }
    // The text of a control that can't be used now: clearly dimmer than any other text, in both themes
    public static Color DisabledText { get { return Contrast ? SystemColors.GrayText : Dark ? Color.FromArgb(120, 120, 120) : Color.FromArgb(160, 160, 160); } }
    public static Color Input { get { return Contrast ? SystemColors.Window : Pal.Input; } }
    public static Color InputBorder { get { return Contrast ? SystemColors.WindowText : Pal.InputBorder; } }
    public static Color Hover { get { return Contrast ? SystemColors.Window : Pal.Hover; } }
    public static Color Selected { get { return Contrast ? SystemColors.Highlight : Pal.Selected; } }
    public static Color Danger { get { return Contrast ? SystemColors.WindowText : Dark ? Color.FromArgb(255, 153, 164) : Color.FromArgb(196, 43, 28); } }
    // On a dark background Windows 11 uses a lighter shade of the accent color
    public static Color AccentFill { get { return Contrast ? SystemColors.Highlight : Dark ? Blend(Accent, Color.White, 0.45) : Accent; } }
    public static Color OnAccent { get { return Contrast ? SystemColors.HighlightText : Dark ? Color.Black : Color.White; } }
    // Text on a selected item (Selected, SelectionBack): in high contrast the system's highlight text color
    public static Color OnSelected { get { return Contrast ? SystemColors.HighlightText : Text; } }
    public static Color SelectionBack { get { return Contrast ? SystemColors.Highlight : Blend(AccentFill, Card, Dark ? 0.7 : 0.82); } }

    // The screen's scale (125 % → 1.25). Windows are laid out in 96-DPI pixels and scaled by this once, when built
    // (ScaleWindow); fonts are in points and grow with the screen by themselves.
    // KEYFISH_UI_SCALE=1.5 shows the windows as on a 150 % screen, to check layouts on a 100 % one (fonts grow too).
    // The Interface size setting (Settings → Appearance, UiScale in percent) does the same for the user. Windows
    // already open keep their size: a changed size applies to those opened after it (SetScale)
    public static float Scale = ReadScale();
    public static float FontBoost = Scale / ScreenScale();

    // The Interface size chosen in Settings, in percent (0: as Windows has it): new fonts, and the windows opened
    // from now on are laid out at it
    public static void SetScale(int percent)
    {
        Scale = percent >= 100 && percent <= 200 ? percent / 100f : ScreenScale();
        FontBoost = Scale / ScreenScale();
        MakeFonts();
        iconFonts.Clear();
        Pictures.ResetFonts();
    }

    static void MakeFonts()
    {
        Body = new Font(Regular, 10.5f * FontBoost);
        Small = new Font(Regular, 9f * FontBoost);
        Strong = new Font(Semibold, 10.5f * FontBoost);
        Title = new Font(Semibold, 20f * FontBoost);
        Section = new Font(Semibold, 11f * FontBoost);
    }

    static float ScreenScale()
    {
        try { using (var g = Graphics.FromHwnd(IntPtr.Zero)) return g.DpiX / 96f; }
        catch { return 1f; }
    }

    static float ReadScale()
    {
        float forced;
        string env = Environment.GetEnvironmentVariable("KEYFISH_UI_SCALE");
        if (env != null && float.TryParse(env, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out forced) && forced >= 1 && forced <= 3)
            return forced;
        try
        {
            using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\KeyFish"))
            {
                object v = k == null ? null : k.GetValue("UiScale");
                if (v is int && (int)v >= 100 && (int)v <= 200) return (int)v / 100f;
            }
        }
        catch { }
        return ScreenScale();
    }

    // A size in 96-DPI pixels on this screen, for what is set after a window is scaled or drawn in pixels
    public static int S(int px) { return (int)Math.Round(px * Scale); }

    // Scales a window built in 96-DPI pixels to the screen, once. Text-sized parts (see Wrapped) are already right
    public static void ScaleWindow(Form f)
    {
        f.AutoScaleMode = AutoScaleMode.None;
        if (Math.Abs(Scale - 1) > 0.01f) f.Scale(new SizeF(Scale, Scale));
    }

    // Windows 11's own font, Segoe UI Variable, at the sizes of Windows Settings; Segoe UI where it isn't installed (Windows 10)
    static readonly bool Variable = HasFont("Segoe UI Variable Text") && HasFont("Segoe UI Variable Text Semibold");
    static readonly string Regular = Variable ? "Segoe UI Variable Text" : "Segoe UI";
    static readonly string Semibold = Variable ? "Segoe UI Variable Text Semibold" : "Segoe UI Semibold";
    // Made again when the interface size changes (SetScale); the old ones stay with the windows that use them
    public static Font Body = new Font(Regular, 10.5f * FontBoost);
    public static Font Small = new Font(Regular, 9f * FontBoost);
    public static Font Strong = new Font(Semibold, 10.5f * FontBoost);
    public static Font Title = new Font(Semibold, 20f * FontBoost);
    public static Font Section = new Font(Semibold, 11f * FontBoost);
    public static readonly string IconFontName = HasFont("Segoe Fluent Icons") ? "Segoe Fluent Icons" : "Segoe MDL2 Assets";

    // The icon font at a size, made once and kept for the life of KeyFish (a few sizes in all). It grows with the
    // interface scale like the text fonts above
    static readonly System.Collections.Generic.Dictionary<float, Font> iconFonts = new System.Collections.Generic.Dictionary<float, Font>();
    public static Font IconFont(float size)
    {
        Font f;
        if (!iconFonts.TryGetValue(size, out f)) iconFonts[size] = f = new Font(IconFontName, size * FontBoost);
        return f;
    }

    static bool ReadDark()
    {
        // High contrast: dark when its window background is
        if (Contrast) { var w = SystemColors.Window; return (w.R * 30 + w.G * 59 + w.B * 11) / 100 < 128; }
        if (Mode == 1) return false;
        if (Mode == 2) return true;
        return WindowsDark();
    }

    // The theme Windows uses for apps
    public static bool WindowsDark()
    {
        try
        {
            using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                return k != null && k.GetValue("AppsUseLightTheme") is int && (int)k.GetValue("AppsUseLightTheme") == 0;
        }
        catch { return false; }
    }

    static Color ReadAccent()
    {
        return Skin.Accent.IsEmpty ? SystemAccent() : Skin.Accent;   // the skin's own (Halloween: pumpkin)
    }

    // Paints as if another skin, light or dark, and the skin's fish or not were in use: the pictures of the looks in
    // Settings. Only for painting, on the window's thread; everything is put back after
    public static void As(Skin skin, bool dark, bool logo, Action paint)
    {
        Skin s0 = Skin; bool d0 = Dark, c0 = Contrast, l0 = SkinLogo; Color a0 = Accent;
        Skin = skin; Dark = dark; Contrast = false; SkinLogo = logo;
        if (systemAccent.IsEmpty) systemAccent = SystemAccent();
        Accent = skin.Accent.IsEmpty ? systemAccent : skin.Accent;
        try { paint(); }
        finally { Skin = s0; Dark = d0; Contrast = c0; SkinLogo = l0; Accent = a0; }
    }

    static Color systemAccent;   // Windows' accent for As, read again with the other colors in Refresh

    static Color SystemAccent()
    {
        try
        {
            using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\DWM"))
            {
                object v = k == null ? null : k.GetValue("AccentColor");
                if (v is int) { int abgr = (int)v; return Color.FromArgb(abgr & 0xFF, (abgr >> 8) & 0xFF, (abgr >> 16) & 0xFF); }
            }
        }
        catch { }
        return Color.FromArgb(0, 103, 192);
    }

    static bool HasFont(string name)
    {
        using (var f = new Font(name, 10f)) return f.Name == name;
    }

    public static Color Blend(Color a, Color b, double t)
    {
        return Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
    }

    public static GraphicsPath Rounded(RectangleF r, float radius)
    {
        var p = new GraphicsPath();
        float d = radius * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    public static readonly Icon AppIcon = LoadIcon();

    static Icon LoadIcon()
    {
        try { using (var s = typeof(Theme).Assembly.GetManifestResourceStream("fish.ico")) return s == null ? null : new Icon(s); }
        catch { return null; }
    }

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
    [StructLayout(LayoutKind.Sequential)] struct HighContrastInfo { public int Size; public int Flags; public IntPtr Scheme; }
    [DllImport("user32.dll")] static extern bool SystemParametersInfo(int action, int param, ref HighContrastInfo info, int winIni);

    // Windows' "Animation effects" (Accessibility → Visual effects): off, the pictures in Settings stay still
    [DllImport("user32.dll", EntryPoint = "SystemParametersInfo")] static extern bool SystemParametersInfoInt(int action, int param, ref int value, int winIni);
    public static bool Animations
    {
        get
        {
            int on = 1;
            try { SystemParametersInfoInt(0x1042, 0, ref on, 0); } catch { }   // SPI_GETCLIENTAREAANIMATION
            return on != 0;
        }
    }

    // Asked of Windows directly, without SystemInformation and the SystemEvents it starts
    public static bool ReadContrast()
    {
        var hc = new HighContrastInfo { Size = Marshal.SizeOf(typeof(HighContrastInfo)) };
        return SystemParametersInfo(0x42, hc.Size, ref hc, 0) && (hc.Flags & 1) != 0;   // SPI_GETHIGHCONTRAST, HCF_HIGHCONTRASTON
    }
    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] static extern int SetWindowTheme(IntPtr hwnd, string app, string idList);

    // Dark title bar and the Mica backdrop behind it (Windows 11; older versions just ignore the attributes)
    public static void Apply(Form f)
    {
        // Every KeyFish window carries the fish in its title bar, not the default WinForms icon
        if (AppIcon != null) f.Icon = AppIcon;
        f.BackColor = Back;
        f.ForeColor = Text;
        f.Font = Body;
        f.HandleCreated += (s, e) => TitleBar(f);
    }

    // A window already open, in the theme and look just chosen (its controls are built again by the window itself)
    public static void Recolor(Form f)
    {
        f.BackColor = Back;
        f.ForeColor = Text;
        if (f.IsHandleCreated) TitleBar(f);
    }

    static void TitleBar(Form f)
    {
        int dark = Dark ? 1 : 0, mica = 2;
        try
        {
            DwmSetWindowAttribute(f.Handle, 20, ref dark, 4);   // DWMWA_USE_IMMERSIVE_DARK_MODE
            DwmSetWindowAttribute(f.Handle, 38, ref mica, 4);   // DWMWA_SYSTEMBACKDROP_TYPE: Mica
        }
        catch { }
    }

    // Scrollbars of lists and panels follow the dark theme
    public static void DarkScrollbars(Control c)
    {
        if (!Dark) return;
        c.HandleCreated += (s, e) => { try { SetWindowTheme(c.Handle, "DarkMode_Explorer", null); } catch { } };
        // A table's scrollbars are separate child controls: they get the dark theme too
        foreach (Control child in c.Controls) if (child is ScrollBar) DarkScrollbars(child);
        c.ControlAdded += (s, e) => { if (e.Control is ScrollBar) DarkScrollbars(e.Control); };
    }

    public static Label Label(string text, Font font = null, Color? color = null)
    {
        return new SmoothLabel { Text = text, Font = font ?? Body, ForeColor = color ?? Text, AutoSize = true, BackColor = Color.Transparent };
    }

    // Text is drawn twice, the second time this fraction of a pixel to the right: a touch heavier than the font's regular
    // weight, closer to how Windows 11 apps look on a dark background
    public const float Heavier = 0.4f;

    // Light text on a dark background needs fuller strokes (contrast 0) to look like Windows 11 apps;
    // dark text on a light one looks right with the usual setting and gets blotchy with the full one
    public static int TextContrastFor(Color text) { return text.GetBrightness() > 0.5f ? 0 : 4; }

    // One line of text with soft grayscale smoothing, like SmoothLabel: centered vertically, cut with "…" if too long
    public static void SmoothText(Graphics g, string text, Font font, RectangleF r, Color color, bool center, bool heavier = true)
    {
        if (HasEmoji(text))
        {
            // The smooth drawing can't take an emoji from another font and leaves an empty square; Windows' own can
            var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding |
                        (center ? TextFormatFlags.HorizontalCenter : TextFormatFlags.Left);
            TextRenderer.DrawText(g, text, font, Rectangle.Round(r), color, flags);
            return;
        }
        var hint = g.TextRenderingHint;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
        g.TextContrast = TextContrastFor(color);
        using (var b = new SolidBrush(color))
        using (var sf = new StringFormat(StringFormatFlags.NoWrap)
        {
            Alignment = center ? StringAlignment.Center : StringAlignment.Near, LineAlignment = StringAlignment.Center,
            Trimming = StringTrimming.EllipsisCharacter
        })
        {
            g.DrawString(text, font, b, r, sf);
            if (heavier) g.DrawString(text, font, b, new RectangleF(r.X + Heavier, r.Y, r.Width, r.Height), sf);
        }
        g.TextRenderingHint = hint;
    }

    // Emoji and other characters beyond the basic plane (🐟) come as two UTF-16 halves
    public static bool HasEmoji(string text)
    {
        if (text != null) foreach (char c in text) if (char.IsSurrogate(c)) return true;
        return false;
    }

    // Labels are made transparent to sit on cards, but Windows smooths text (ClearType) only over a solid color it knows:
    // on a transparent background the letters come out rough. Once the window is built, each label gets the solid color
    // of what it sits on, which looks the same and gives smooth text
    public static void SolidLabels(Control root)
    {
        foreach (Control c in root.Controls)
        {
            if (c is Label && c.BackColor.A < 255)
            {
                Color under = Color.Empty;
                for (Control p = c.Parent; p != null && under.IsEmpty; p = p.Parent)
                    if (p is Card) under = Card;
                    else if (p.BackColor.A == 255) under = p.BackColor;
                if (!under.IsEmpty) c.BackColor = under;
            }
            SolidLabels(c);
        }
    }

    // A label that wraps within the given width
    public static Label Wrapped(string text, int width, Font font = null, Color? color = null)
    {
        var l = new SmoothLabel { Text = text, Font = font ?? Body, ForeColor = color ?? Text, AutoSize = false, BackColor = Color.Transparent };
        // The text is measured at its real width on this screen, and the height kept in 96-DPI pixels like the rest
        // of the layout, so scaling the window doesn't enlarge it a second time
        int real = l.GetPreferredSize(new Size(S(width), 0)).Height;
        l.Size = new Size(width, (int)Math.Ceiling(real / Scale) + 2);
        return l;
    }

    public static DataGridView Grid()
    {
        var g = new DataGridView
        {
            BackgroundColor = Card, BorderStyle = BorderStyle.None, CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal,
            GridColor = CardBorder, RowHeadersVisible = false, AllowUserToResizeRows = false, AllowUserToAddRows = false,
            AllowUserToDeleteRows = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect, MultiSelect = true,
            EnableHeadersVisualStyles = false, ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None,
            ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing, ColumnHeadersHeight = S(34),
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, Font = Body, EditMode = DataGridViewEditMode.EditOnEnter
        };
        // Only a thin line between rows, no vertical lines
        g.AdvancedCellBorderStyle.Left = g.AdvancedCellBorderStyle.Right = g.AdvancedCellBorderStyle.Top = DataGridViewAdvancedCellBorderStyle.None;
        g.AdvancedCellBorderStyle.Bottom = DataGridViewAdvancedCellBorderStyle.Single;
        g.RowTemplate.Height = S(34);   // the grid doesn't scale its rows with the window
        g.DefaultCellStyle.BackColor = Card;
        g.DefaultCellStyle.ForeColor = Text;
        g.DefaultCellStyle.SelectionBackColor = SelectionBack;
        g.DefaultCellStyle.SelectionForeColor = Text;
        g.DefaultCellStyle.Padding = new Padding(8, 0, 8, 0);
        g.ColumnHeadersDefaultCellStyle.BackColor = Card;
        g.ColumnHeadersDefaultCellStyle.ForeColor = SubText;
        g.ColumnHeadersDefaultCellStyle.SelectionBackColor = Card;
        g.ColumnHeadersDefaultCellStyle.Font = Small;
        g.ColumnHeadersDefaultCellStyle.Padding = new Padding(8, 0, 8, 0);
        DarkScrollbars(g);
        // Nothing is selected when a table appears: a selected row would look like a choice already made
        g.VisibleChanged += (s, e) => { if (g.Visible) { g.ClearSelection(); g.CurrentCell = null; } };
        g.CellPainting += PaintCheckBox;
        // The grid leaves a one-pixel seam between cells of a row: fill the row first so the seam has the row's color
        g.RowPrePaint += (s, e) =>
        {
            bool sel = (e.State & DataGridViewElementStates.Selected) != 0;
            using (var b = new SolidBrush(sel ? SelectionBack : Card))
                e.Graphics.FillRectangle(b, e.RowBounds.X, e.RowBounds.Y, e.RowBounds.Width, e.RowBounds.Height - 1);
            e.PaintParts &= ~DataGridViewPaintParts.Background;
        };
        // ...and cover the frame line the grid draws on the left edge of each row after the first
        g.RowPostPaint += (s, e) =>
        {
            bool sel = (e.State & DataGridViewElementStates.Selected) != 0;
            using (var p = new Pen(sel ? SelectionBack : Card)) e.Graphics.DrawLine(p, 0, e.RowBounds.Y, 0, e.RowBounds.Bottom - 2);
            using (var p = new Pen(CardBorder)) e.Graphics.DrawLine(p, e.RowBounds.X, e.RowBounds.Bottom - 1, e.RowBounds.Right, e.RowBounds.Bottom - 1);
        };
        return g;
    }

    static void PaintCellBack(DataGridViewCellPaintingEventArgs e)
    {
        bool sel = (e.State & DataGridViewElementStates.Selected) != 0;
        using (var b = new SolidBrush(sel ? e.CellStyle.SelectionBackColor : e.CellStyle.BackColor))
            e.Graphics.FillRectangle(b, e.CellBounds.X, e.CellBounds.Y, e.CellBounds.Width, e.CellBounds.Height - 1);
    }

    // Check boxes in tables drawn like Windows 11 ones: a rounded square, filled with the accent color when checked
    static void PaintCheckBox(object sender, DataGridViewCellPaintingEventArgs e)
    {
        var grid = (DataGridView)sender;
        if (e.RowIndex < 0 || e.ColumnIndex < 0) return;
        var g = e.Graphics;
        // Cells draw no borders of their own; the row draws one line under itself (RowPostPaint)
        if (!(grid.Columns[e.ColumnIndex] is DataGridViewComboBoxColumn) && !(grid.Columns[e.ColumnIndex] is DataGridViewCheckBoxColumn))
        {
            var cell = new Rectangle(e.CellBounds.X, e.CellBounds.Y, e.CellBounds.Width, e.CellBounds.Height - 1);
            g.SetClip(cell);
            // The background from the grid, the text smoothed like everywhere else in the window
            e.Paint(cell, e.PaintParts & ~DataGridViewPaintParts.Border & ~DataGridViewPaintParts.ContentForeground);
            bool selected = (e.State & DataGridViewElementStates.Selected) != 0;
            var style = e.CellStyle;
            SmoothText(g, Convert.ToString(e.FormattedValue), style.Font ?? grid.Font,
                new RectangleF(cell.X + style.Padding.Left + 2, cell.Y, cell.Width - style.Padding.Horizontal - 4, cell.Height),
                selected ? style.SelectionForeColor : style.ForeColor, false);
            g.ResetClip();
            e.Handled = true;
            return;
        }
        // Drop-down cells: the value and a small chevron, without the classic combo box frame
        if (grid.Columns[e.ColumnIndex] is DataGridViewComboBoxColumn && !(grid.IsCurrentCellInEditMode && grid.CurrentCell == grid[e.ColumnIndex, e.RowIndex]))
        {
            PaintCellBack(e);
            var box = new Rectangle(e.CellBounds.X + 8, e.CellBounds.Y, e.CellBounds.Width - 36, e.CellBounds.Height);
            SmoothText(g, Convert.ToString(e.FormattedValue), e.CellStyle.Font, box, Text, false);
            var icons = IconFont(8f);
                SmoothText(g, "\uE70D", icons, new Rectangle(e.CellBounds.Right - 30, e.CellBounds.Y + 1, 22, e.CellBounds.Height), SubText, true, false);
            e.Handled = true;
            return;
        }
        if (!(grid.Columns[e.ColumnIndex] is DataGridViewCheckBoxColumn)) return;
        PaintCellBack(e);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int size = (int)(18 * g.DpiX / 96f);
        var r = new RectangleF(e.CellBounds.X + (e.CellBounds.Width - size) / 2f, e.CellBounds.Y + (e.CellBounds.Height - size) / 2f, size, size);
        bool on = e.Value is bool && (bool)e.Value;
        using (var path = Rounded(r, size / 4.5f))
        {
            if (on) using (var b = new SolidBrush(AccentFill)) g.FillPath(b, path);
            else
            {
                using (var b = new SolidBrush(Input)) g.FillPath(b, path);
                using (var p = new Pen(SubText)) g.DrawPath(p, path);
            }
        }
        if (on)
            using (var p = new Pen(OnAccent, size / 9f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                g.DrawLines(p, new[] { new PointF(r.X + r.Width * 0.25f, r.Y + r.Height * 0.52f), new PointF(r.X + r.Width * 0.43f, r.Y + r.Height * 0.7f), new PointF(r.X + r.Width * 0.76f, r.Y + r.Height * 0.32f) });
        e.Handled = true;
    }

    public static TextBox TextField(string placeholder = null)
    {
        var t = new TextBox { BorderStyle = BorderStyle.None, BackColor = Input, ForeColor = Text, Font = Body };
        if (placeholder != null) t.HandleCreated += (s, e) => SetPlaceholder(t, placeholder);
        return t;
    }

    // A text field in a rounded frame, placed and sized like a button (the frame is what goes on the page)
    public static FieldFrame Framed(TextBox field, int x, int y, int width, int height)
    {
        return new FieldFrame(field) { Location = new Point(x, y), Size = new Size(width, height) };
    }

    // Gray hint text shown while a field is empty
    public static void SetPlaceholder(TextBox t, string text)
    {
        SendMessage(t.Handle, 0x1501, (IntPtr)1, text);   // EM_SETCUEBANNER
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr wParam, string lParam);
}

// On/off switch, like in Windows 11 Settings
class ToggleSwitch : Control
{
    bool on, hover;
    public event EventHandler CheckedChanged;

    public ToggleSwitch()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint |
                 ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor | ControlStyles.Selectable, true);
        Size = new Size(44, 22);
        BackColor = Color.Transparent;
        Cursor = Cursors.Hand;
        TabStop = true;
        AccessibleRole = AccessibleRole.CheckButton;
    }

    // Narrator reads it as a check box with its title (AccessibleName, set by the settings row) and "checked" or not
    protected override AccessibleObject CreateAccessibilityInstance() { return new Accessible(this); }

    class Accessible : ControlAccessibleObject
    {
        readonly ToggleSwitch owner;
        public Accessible(ToggleSwitch owner) : base(owner) { this.owner = owner; }
        public override AccessibleRole Role { get { return AccessibleRole.CheckButton; } }
        public override AccessibleStates State { get { return base.State | (owner.Checked ? AccessibleStates.Checked : AccessibleStates.None); } }
        public override string DefaultAction { get { return owner.Checked ? L.T("Выключить", "Turn off") : L.T("Включить", "Turn on"); } }
        public override void DoDefaultAction() { owner.Checked = !owner.Checked; }
    }

    public bool Checked
    {
        get { return on; }
        set
        {
            if (on == value) return;
            on = value;
            Invalidate();
            AccessibilityNotifyClients(AccessibleEvents.StateChange, -1);
            if (CheckedChanged != null) CheckedChanged(this, EventArgs.Empty);
        }
    }

    protected override void OnClick(EventArgs e) { Focus(); Checked = !Checked; base.OnClick(e); }
    protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode == Keys.Space) Checked = !Checked; base.OnKeyDown(e); }
    protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float h = Height - 2, w = Width - 2;
        var r = new RectangleF(1, 1, w - 1, h - 1);
        // Switched off for now (Enabled = false): grey whether on or off, so it doesn't look clickable
        Color dim = Theme.Contrast ? SystemColors.GrayText : Theme.Blend(Theme.SubText, Theme.Card, 0.55);
        using (var path = Theme.Rounded(r, h / 2 - 0.5f))
        {
            if (!Enabled)
            {
                if (on) using (var b = new SolidBrush(dim)) g.FillPath(b, path);
                else using (var p = new Pen(dim, 1f)) g.DrawPath(p, path);
            }
            else if (on)
                using (var b = new SolidBrush(hover ? Theme.Blend(Theme.AccentFill, Theme.Back, 0.12) : Theme.AccentFill)) g.FillPath(b, path);
            else
            {
                using (var b = new SolidBrush(hover ? Theme.Hover : Theme.Input)) g.FillPath(b, path);
                using (var p = new Pen(Theme.SubText, 1f)) g.DrawPath(p, path);
            }
        }
        float knob = h * (hover && Enabled ? 0.62f : 0.54f);
        float x = on ? r.Right - h / 2 - knob / 2 : r.X + h / 2 - knob / 2;
        using (var b = new SolidBrush(!Enabled ? (on ? Theme.Card : dim) : on ? Theme.OnAccent : Theme.SubText))
            g.FillEllipse(b, x, r.Y + (r.Height - knob) / 2, knob, knob);
        if (Focused && ShowFocusCues)
            using (var p = new Pen(Theme.Text, 1f) { DashStyle = DashStyle.Dot })
                g.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
    }
}

// A rounded card that groups settings
class Card : Panel
{
    public Card()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        BackColor = Theme.Back;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var path = Theme.Rounded(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), 6))
        {
            using (var b = new SolidBrush(Theme.Card)) g.FillPath(b, path);
            using (var p = new Pen(Theme.CardBorder)) g.DrawPath(p, path);
        }
    }

    // Child controls sit on the card color, not on the window background
    protected override void OnControlAdded(ControlEventArgs e)
    {
        if (!(e.Control is DataGridView) && !(e.Control is TextBoxBase) && !(e.Control is ComboBox))
            try { e.Control.BackColor = Color.Transparent; } catch (ArgumentException) { e.Control.BackColor = Theme.Card; }
        base.OnControlAdded(e);
    }
}

// A rounded frame around a borderless text box, drawn like the drop-downs: the box's own color inside,
// an accent line at the bottom while it has the focus. A click anywhere in the frame goes to the box
class FieldFrame : Control
{
    public readonly TextBox Field;

    public FieldFrame(TextBox field)
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint |
                 ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
        Field = field;
        field.BorderStyle = BorderStyle.None;
        Size = new Size(170, 32);
        Cursor = Cursors.IBeam;
        Controls.Add(field);
        EventHandler redraw = (s, e) => Invalidate();
        field.GotFocus += redraw;
        field.LostFocus += redraw;
        field.BackColorChanged += redraw;
        field.EnabledChanged += redraw;
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        int padX = Theme.S(8), padY = Theme.S(6);
        if (Field.Multiline) Field.SetBounds(padX, padY, Width - padX - Theme.S(3), Height - padY * 2);
        else Field.SetBounds(padX, (Height - Field.Height) / 2, Width - padX * 2, Field.Height);   // a one-line box keeps its own height
    }

    protected override void OnMouseDown(MouseEventArgs e) { Field.Focus(); base.OnMouseDown(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var path = Theme.Rounded(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), 4))
        {
            using (var b = new SolidBrush(Field.BackColor)) g.FillPath(b, path);
            using (var p = new Pen(Theme.InputBorder)) g.DrawPath(p, path);
        }
        if (Field.Focused)
            using (var p = new Pen(Theme.AccentFill, 2f)) g.DrawLine(p, 4, Height - 1.5f, Width - 4, Height - 1.5f);
    }
}

// Rounded button: the accent one is for the main action
class RoundButton : Control
{
    bool hover, down;
    public bool AccentStyle;
    public string Glyph;                 // an icon from the system icon font before the text, e.g. a heart
    public Color? GlyphColor;

    public RoundButton()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint |
                 ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor | ControlStyles.Selectable, true);
        BackColor = Color.Transparent;
        Font = Theme.Body;
        Size = new Size(120, 32);
        Cursor = Cursors.Hand;
        TabStop = true;
        AccessibleRole = AccessibleRole.PushButton;
    }

    protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hover = down = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { down = true; Invalidate(); base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { down = false; Invalidate(); base.OnMouseUp(e); }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
    protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
    protected override void OnTextChanged(EventArgs e) { Invalidate(); base.OnTextChanged(e); }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) OnClick(EventArgs.Empty);
        base.OnKeyDown(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        // A main button that can't be pressed now is grey like any other, as in Windows 11
        bool accent = AccentStyle && Enabled;
        Color fill = accent ? Theme.AccentFill : Theme.Input;
        if (!Enabled) fill = Theme.Blend(fill, Theme.Back, 0.5);
        else if (down) fill = Theme.Blend(fill, Theme.Back, 0.25);
        else if (hover) fill = accent ? Theme.Blend(fill, Theme.Back, 0.12) : Theme.Hover;
        using (var path = Theme.Rounded(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), 4))
        {
            using (var b = new SolidBrush(fill)) g.FillPath(b, path);
            if (!accent) using (var p = new Pen(Theme.InputBorder)) g.DrawPath(p, path);
            if (Focused && ShowFocusCues) using (var p = new Pen(Theme.Text, 1.5f)) g.DrawPath(p, path);
        }
        Color fore = accent ? Theme.OnAccent : Theme.Text;
        if (!Enabled) fore = Theme.DisabledText;
        // Dark text on the accent color: semibold and drawn once is cleaner than the regular weight drawn twice,
        // which smears the edges of dark letters on a bright fill
        Font font = AccentStyle ? Theme.Strong : Font;
        bool heavier = !accent;
        if (string.IsNullOrEmpty(Glyph))
        {
            Theme.SmoothText(g, Text, font, ClientRectangle, fore, true, heavier);
            return;
        }
        {
            var icon = Theme.IconFont(Font.SizeInPoints / Theme.FontBoost);   // the button's font has grown already
            // The icon is smoothed the same way as the text, not with ClearType's colored edges
            SizeF iconSize = g.MeasureString(Glyph, icon);
            SizeF textSize = g.MeasureString(Text, font);
            float gap = 2, x = (Width - iconSize.Width - gap - textSize.Width) / 2;
            Theme.SmoothText(g, Glyph, icon, new RectangleF(x, 1, iconSize.Width, Height), GlyphColor ?? fore, true, false);
            Theme.SmoothText(g, Text, font, new RectangleF(x + iconSize.Width + gap, 0, textSize.Width + 4, Height), fore, false, heavier);
        }
    }
}

// The sidebar with sections, each with an icon from the system icon font
class NavList : Control
{
    public readonly System.Collections.Generic.List<Tuple<string, string>> Items = new System.Collections.Generic.List<Tuple<string, string>>();
    int selected, hover = -1;
    public event EventHandler SelectedChanged;
    readonly Font icons = Theme.IconFont(12f);
    public int ItemHeight = Theme.S(40);

    public NavList()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint |
                 ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        BackColor = Theme.Back;
        Font = Theme.Body;
        TabStop = true;
        AccessibleRole = AccessibleRole.PageTabList;
    }

    public int Selected
    {
        get { return selected; }
        set
        {
            if (selected == value) return;
            selected = value;
            Invalidate();
            AccessibilityNotifyClients(AccessibleEvents.Selection, selected);
            AccessibilityNotifyClients(AccessibleEvents.Focus, selected);
            if (SelectedChanged != null) SelectedChanged(this, EventArgs.Empty);
        }
    }

    // Narrator reads the sections as tabs, with their names and which one is open
    protected override AccessibleObject CreateAccessibilityInstance() { return new Accessible(this); }

    class Accessible : ControlAccessibleObject
    {
        readonly NavList owner;
        public Accessible(NavList owner) : base(owner) { this.owner = owner; }
        public override AccessibleRole Role { get { return AccessibleRole.PageTabList; } }
        public override int GetChildCount() { return owner.Items.Count; }
        public override AccessibleObject GetChild(int index) { return index >= 0 && index < owner.Items.Count ? new Item(this, owner, index) : null; }
        public override AccessibleObject GetFocused() { return owner.Focused ? GetChild(owner.selected) : null; }
        public override AccessibleObject GetSelected() { return GetChild(owner.selected); }
    }

    class Item : AccessibleObject
    {
        readonly AccessibleObject parent;
        readonly NavList owner;
        readonly int index;
        public Item(AccessibleObject parent, NavList owner, int index) { this.parent = parent; this.owner = owner; this.index = index; }
        public override AccessibleObject Parent { get { return parent; } }
        public override string Name { get { return owner.Items[index].Item2; } }
        public override AccessibleRole Role { get { return AccessibleRole.PageTab; } }
        public override AccessibleStates State
        {
            get
            {
                var s = AccessibleStates.Selectable | AccessibleStates.Focusable;
                if (index == owner.selected) s |= AccessibleStates.Selected | (owner.Focused ? AccessibleStates.Focused : 0);
                return s;
            }
        }
        public override Rectangle Bounds { get { return owner.RectangleToScreen(new Rectangle(0, index * owner.ItemHeight, owner.Width, owner.ItemHeight)); } }
        public override void DoDefaultAction() { owner.Selected = index; }
        public override string DefaultAction { get { return L.T("Открыть", "Open"); } }
    }

    int At(Point p) { int i = p.Y / ItemHeight; return i >= 0 && i < Items.Count ? i : -1; }
    protected override void OnMouseMove(MouseEventArgs e) { int i = At(e.Location); if (i != hover) { hover = i; Invalidate(); } Cursor = i >= 0 ? Cursors.Hand : Cursors.Default; base.OnMouseMove(e); }
    protected override void OnMouseLeave(EventArgs e) { hover = -1; Invalidate(); base.OnMouseLeave(e); }
    // The dotted frame of the keyboard focus comes and goes with it
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
    protected override void OnMouseDown(MouseEventArgs e) { int i = At(e.Location); if (i >= 0) { Focus(); Selected = i; } base.OnMouseDown(e); }
    protected override bool IsInputKey(Keys k) { return k == Keys.Up || k == Keys.Down || base.IsInputKey(k); }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Down && selected < Items.Count - 1) Selected = selected + 1;
        if (e.KeyCode == Keys.Up && selected > 0) Selected = selected - 1;
        base.OnKeyDown(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(BackColor);
        for (int i = 0; i < Items.Count; i++)
        {
            var r = new Rectangle(Theme.S(4), i * ItemHeight + Theme.S(2), Width - Theme.S(8), ItemHeight - Theme.S(4));
            if (i == selected || i == hover)
                using (var path = Theme.Rounded(r, 4))
                using (var b = new SolidBrush(i == selected ? Theme.Selected : Theme.Hover)) g.FillPath(b, path);
            // The marker inside the highlight, clear of its rounded corner, as in Windows 11
            if (i == selected)
                using (var path = Theme.Rounded(new RectangleF(r.X + Theme.S(3), r.Y + r.Height / 2 - Theme.S(8), Theme.S(3), Theme.S(16)), Theme.S(3) / 2f))
                using (var b = new SolidBrush(Theme.AccentFill)) g.FillPath(b, path);
            Color under = i == selected ? Theme.Selected : i == hover ? Theme.Hover : BackColor;
            Color ink = i == selected ? Theme.OnSelected : Theme.Text;
            Theme.SmoothText(g, Items[i].Item1, icons, new Rectangle(r.X + Theme.S(10), r.Y + 1, Theme.S(28), r.Height), ink, true, false);
            Theme.SmoothText(g, Items[i].Item2, Font, new Rectangle(r.X + Theme.S(44), r.Y, r.Width - Theme.S(48), r.Height), ink, false);
            if (Focused && ShowFocusCues && i == selected)
                using (var p = new Pen(Theme.Text) { DashStyle = DashStyle.Dot }) g.DrawRectangle(p, r);
        }
    }
}

// Menus in the theme colors with rounded corners (Windows 11 rounds popup windows on request)
class ThemedMenuRenderer : ToolStripProfessionalRenderer
{
    public ThemedMenuRenderer() : base(new ThemedColors()) { RoundedEdges = false; }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        // Smoothed like the rest of KeyFish's text, not with ClearType's thinner colored letters
        var menuItem = e.Item as ToolStripMenuItem;
        if (menuItem != null && !string.IsNullOrEmpty(menuItem.ShortcutKeyDisplayString) && e.Text == menuItem.ShortcutKeyDisplayString)
        {
            // The hotkey that does the same, to the right and quieter, as in Windows' own menus
            var r = e.TextRectangle;
            // Measured as it is drawn: the menu makes room by Windows' own measure, a little narrower than smooth text
            float w = e.Graphics.MeasureString(e.Text, e.TextFont).Width + 4;
            Theme.SmoothText(e.Graphics, e.Text, e.TextFont, new RectangleF(r.Right - w, r.Top, w, r.Height), e.Item.Enabled ? Theme.SubText : Theme.DisabledText, false, false);
            return;
        }
        string text = (e.Text ?? "").Replace("&&", "\u0001").Replace("&", "").Replace("\u0001", "&");
        Theme.SmoothText(e.Graphics, text, e.TextFont, e.TextRectangle, e.Item.Enabled ? Theme.Text : Theme.DisabledText, false);
    }

    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        if (!e.Item.Selected || !e.Item.Enabled) return;
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var path = Theme.Rounded(new RectangleF(4, 1, e.Item.Width - 8, e.Item.Height - 2), 4))
        using (var b = new SolidBrush(Theme.Hover)) g.FillPath(b, path);
    }

    protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var r = e.ImageRectangle;
        using (var p = new Pen(Theme.AccentFill, 2f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            g.DrawLines(p, new[] { new PointF(r.X + r.Width * 0.2f, r.Y + r.Height * 0.52f), new PointF(r.X + r.Width * 0.42f, r.Y + r.Height * 0.74f), new PointF(r.X + r.Width * 0.82f, r.Y + r.Height * 0.3f) });
    }

    protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
    {
        e.ArrowColor = Theme.SubText;
        base.OnRenderArrow(e);
    }

    class ThemedColors : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground { get { return Theme.Card; } }
        public override Color ImageMarginGradientBegin { get { return Theme.Card; } }
        public override Color ImageMarginGradientMiddle { get { return Theme.Card; } }
        public override Color ImageMarginGradientEnd { get { return Theme.Card; } }
        public override Color MenuBorder { get { return Theme.InputBorder; } }
        public override Color MenuItemBorder { get { return Color.Transparent; } }
        public override Color MenuItemSelected { get { return Theme.Hover; } }
        public override Color SeparatorDark { get { return Theme.CardBorder; } }
        public override Color SeparatorLight { get { return Theme.CardBorder; } }
    }

    [System.Runtime.InteropServices.DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    // Apply to a menu: colors, padding, rounded corners
    public static void Apply(ToolStripDropDown menu)
    {
        menu.Renderer = new ThemedMenuRenderer();
        menu.Font = Theme.Body;
        menu.BackColor = Theme.Card;
        menu.ForeColor = Theme.Text;
        menu.Padding = new Padding(0, 4, 0, 4);
        menu.Opening += (s, e) => { try { int round = 2; DwmSetWindowAttribute(menu.Handle, 33, ref round, 4); } catch { } };   // DWMWA_WINDOW_CORNER_PREFERENCE
        menu.ItemAdded += (s, e) => { e.Item.Padding = new Padding(4, 5, 4, 5); e.Item.ForeColor = Theme.Text; };
    }
}

// Drop-down list like in Windows 11: a rounded field with a chevron and a themed menu.
// Editable: the field is a text box, and the menu offers suggestions
class DropDown : Control
{
    public readonly System.Collections.Generic.List<string> Items = new System.Collections.Generic.List<string>();
    readonly TextBox edit;
    bool hover, open;
    int selected = -1;
    public event EventHandler SelectedIndexChanged;
    readonly Font chevron = Theme.IconFont(8f);

    public DropDown(bool editable = false, string placeholder = null)
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint |
                 ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor | ControlStyles.Selectable, true);
        BackColor = Color.Transparent;
        Font = Theme.Body;
        Size = new Size(200, 32);
        TabStop = !editable;
        Cursor = Cursors.Hand;
        AccessibleRole = AccessibleRole.ComboBox;
        if (editable)
        {
            edit = new TextBox { BorderStyle = BorderStyle.None, BackColor = Theme.Input, ForeColor = Theme.Text, Font = Theme.Body };
            if (placeholder != null) edit.HandleCreated += (s, e) => Theme.SetPlaceholder(edit, placeholder);
            edit.TextChanged += (s, e) => OnTextChanged(e);
            edit.KeyDown += (s, e) => { if (e.KeyCode == Keys.Down) { ShowMenu(); e.Handled = true; } };
            edit.Cursor = Cursors.IBeam;
            Controls.Add(edit);
        }
    }

    // Narrator reads the field's title (AccessibleName, set by the settings row) and the chosen value
    protected override AccessibleObject CreateAccessibilityInstance() { return new Accessible(this); }

    class Accessible : ControlAccessibleObject
    {
        readonly DropDown owner;
        public Accessible(DropDown owner) : base(owner) { this.owner = owner; }
        public override AccessibleRole Role { get { return AccessibleRole.ComboBox; } }
        public override string Value { get { return owner.Text; } }
    }

    public override string Text
    {
        get { return edit != null ? edit.Text : (selected >= 0 && selected < Items.Count ? Items[selected] : ""); }
        set { if (edit != null) edit.Text = value; else SelectedIndex = Items.IndexOf(value); }
    }

    public int SelectedIndex
    {
        get { return selected; }
        set
        {
            if (selected == value) return;
            selected = value;
            if (edit != null && value >= 0) edit.Text = Items[value];
            Invalidate();
            AccessibilityNotifyClients(AccessibleEvents.ValueChange, -1);
            if (SelectedIndexChanged != null) SelectedIndexChanged(this, EventArgs.Empty);
        }
    }

    public string SelectedItem { get { return selected >= 0 && selected < Items.Count ? Items[selected] : null; } }

    protected override void OnLayout(LayoutEventArgs e)
    {
        if (edit != null)
        {
            int pad = (int)(10 * DeviceDpi / 96f);
            edit.Bounds = new Rectangle(pad, (Height - edit.PreferredHeight) / 2, Width - pad - Height, edit.PreferredHeight);
        }
        base.OnLayout(e);
    }

    protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnGotFocus(EventArgs e) { if (edit != null) edit.Focus(); Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
    protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) ShowMenu(); base.OnMouseDown(e); }
    protected override bool IsInputKey(Keys k) { return k == Keys.Up || k == Keys.Down || base.IsInputKey(k); }

    // The last choice was made with the arrow keys, going through the list, not picked in the menu
    public bool ByKeyboard { get; private set; }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Down && e.Alt || e.KeyCode == Keys.Space || e.KeyCode == Keys.F4) ShowMenu();
        else if (e.KeyCode == Keys.Down && selected < Items.Count - 1) { ByKeyboard = true; SelectedIndex = selected + 1; }
        else if (e.KeyCode == Keys.Up && selected > 0) { ByKeyboard = true; SelectedIndex = selected - 1; }
        base.OnKeyDown(e);
    }

    void ShowMenu()
    {
        if (Items.Count == 0) return;
        var menu = new ContextMenuStrip { ShowImageMargin = false, ShowCheckMargin = true, MaximumSize = new Size(Width + 200, 420) };
        ThemedMenuRenderer.Apply(menu);
        for (int i = 0; i < Items.Count; i++)
        {
            int index = i;
            var item = new ToolStripMenuItem(Items[i]) { Checked = edit == null && i == selected };
            item.Click += (s, e) => { ByKeyboard = false; SelectedIndex = index; if (edit != null) { edit.Text = Items[index]; edit.SelectAll(); edit.Focus(); } };
            menu.Items.Add(item);
        }
        menu.MinimumSize = new Size(Width, 0);
        menu.Closed += (s, e) => { open = false; Invalidate(); BeginInvoke(new Action(menu.Dispose)); };
        open = true;
        Invalidate();
        menu.Show(this, new Point(0, Height + 2));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        bool focused = Focused || (edit != null && edit.Focused);
        Color fill = hover && edit == null ? Theme.Hover : Theme.Input;
        if (!Enabled) fill = Theme.Blend(fill, Theme.Back, 0.5);   // grey, like a disabled button
        using (var path = Theme.Rounded(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), 4))
        {
            using (var b = new SolidBrush(fill)) g.FillPath(b, path);
            using (var p = new Pen(Theme.InputBorder)) g.DrawPath(p, path);
        }
        // An accent line at the bottom while active, like Windows 11 fields
        if (focused || open)
            using (var p = new Pen(Theme.AccentFill, 2f)) g.DrawLine(p, 4, Height - 1.5f, Width - 4, Height - 1.5f);
        if (edit == null)
            Theme.SmoothText(g, Text, Font, new Rectangle(8, 0, Width - 8 - Height, Height), Enabled ? Theme.Text : Theme.DisabledText, false);
        Theme.SmoothText(g, "\uE70D", chevron, new Rectangle(Width - Height, 1, Height - 4, Height), Theme.SubText, true, false);
    }

    protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
    }
}
// The layout next to the text caret (or the mouse pointer, where an app has no caret Windows can see):
// a small "EN" / "RU" tag that shows for a moment when the layout changes. It never takes focus and lets
// clicks through. Drawn into a per-pixel transparent window, so the rounded edges are smooth
class LayoutBadge : Form
{
    readonly Timer timer = new Timer { Interval = 30 };
    int shownAt;
    Bitmap picture;
    Point where;

    public LayoutBadge()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        timer.Tick += (s, e) => Step();
    }

    protected override bool ShowWithoutActivation { get { return true; } }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            // layered, click-through, no taskbar button, topmost, never activated
            cp.ExStyle |= 0x80000 | 0x20 | 0x80 | 0x8 | 0x08000000;
            return cp;
        }
    }

    int visibleMs = 1000;

    public void Flash(string text, Color fill) { Flash(text, fill, 1000); }

    // ms: how long it stays before it fades
    public void Flash(string text, Color fill, int ms)
    {
        visibleMs = ms;
        if (picture != null) picture.Dispose();
        picture = Render(text, fill);
        where = Place(picture.Size);
        shownAt = Environment.TickCount;
        Draw(255);
        Native.ShowWindow(Handle, 4);   // SW_SHOWNOACTIVATE
        Native.SetWindowPos(Handle, new IntPtr(-1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);   // topmost, no move/size/activate
        timer.Start();
    }

    // Gone at once (a hint the user typed past)
    public void HideNow()
    {
        if (!IsHandleCreated) return;
        timer.Stop();
        Native.ShowWindow(Handle, 0);
    }

    // Visible for a second (or as long as asked), then fades out
    void Step()
    {
        int t = Environment.TickCount - shownAt;
        if (t < visibleMs) return;
        if (t >= visibleMs + 300) { timer.Stop(); Native.ShowWindow(Handle, 0); return; }
        Draw((byte)(255 * (visibleMs + 300 - t) / 300));
    }

    static Bitmap Render(string text, Color fill)
    {
        float scale;
        using (var screen = Graphics.FromHwnd(IntPtr.Zero)) scale = screen.DpiX / 96f;
        using (var font = new Font("Segoe UI Semibold", 12f * scale, GraphicsUnit.Pixel))
        {
            Size measured = TextRenderer.MeasureText(text, font);
            int w = measured.Width + (int)(4 * scale), h = (int)(18 * scale);
            var bmp = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                using (var path = Theme.Rounded(new RectangleF(0.5f, 0.5f, w - 1, h - 1), 4 * scale))
                using (var b = new SolidBrush(fill))
                    g.FillPath(b, path);
                using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                using (var ink = new SolidBrush(LetterIcon.InkOn(fill)))
                    g.DrawString(text, font, ink, new RectangleF(0, 0, w, h + 1), sf);
            }
            return bmp;
        }
    }

    static Point Place(Size size) { return Fit(CaretOrMouse(), size); }

    // Just under the caret if the focused app shows one, otherwise next to the mouse pointer
    public static Point CaretOrMouse()
    {
        IntPtr fg = W.GetForegroundWindow();
        uint pid;
        var info = new W.GUITHREADINFO();
        info.cbSize = Marshal.SizeOf(info);
        if (fg != IntPtr.Zero && W.GetGUIThreadInfo(W.GetWindowThreadProcessId(fg, out pid), ref info) && info.hwndCaret != IntPtr.Zero)
        {
            var p = new Native.POINT { x = info.rcCaret.left, y = info.rcCaret.bottom };
            if (Native.ClientToScreen(info.hwndCaret, ref p) && (p.x != 0 || p.y != 0)) return new Point(p.x, p.y + 3);
        }
        // Browsers and Electron apps (Chrome, Edge, Telegram, VS Code…) draw their own caret and don't show the one above,
        // but they report it to accessibility tools. Not asked of a hung window: the question would wait for its answer
        // The question goes to the app itself, through the password-check process: an app's broken accessibility object
        // can take down only that one, and an app busy for a while doesn't hold KeyFish's window thread. No answer in
        // 150 ms: the mouse it is
        IntPtr target = info.hwndFocus != IntPtr.Zero ? info.hwndFocus : fg;
        var guard = PasswordGuardClient.Current;
        Rectangle found;
        if (fg != IntPtr.Zero && !Native.IsHungAppWindow(fg) && guard != null && guard.Caret(target, 150, out found))
            return new Point(found.Left, found.Bottom + 3);
        var c = Cursor.Position;
        return new Point(c.X + 14, c.Y + 20);
    }

    // The caret's place on screen from the window's accessibility object (MSAA, OBJID_CARET). Asked in the
    // password-check process only (PasswordGuardProcess)
    public static bool AccessibleCaret(IntPtr hwnd, out Rectangle caret)
    {
        caret = Rectangle.Empty;
        try
        {
            Guid iid = new Guid("618736E0-3C3D-11CF-810C-00AA00389B71");   // IAccessible
            object obj;
            if (Native.AccessibleObjectFromWindow(hwnd, 0xFFFFFFF8, ref iid, out obj) != 0 || obj == null) return false;
            int x, y, w, h;
            ((Accessibility.IAccessible)obj).accLocation(out x, out y, out w, out h, 0);
            Marshal.ReleaseComObject(obj);
            if ((x == 0 && y == 0) || h <= 0) return false;   // no caret right now
            caret = new Rectangle(x, y, Math.Max(w, 1), h);
            return true;
        }
        catch { return false; }
    }

    static Point Fit(Point p, Size size)
    {
        var area = Screen.FromPoint(p).WorkingArea;
        return new Point(Math.Max(area.Left, Math.Min(p.X, area.Right - size.Width)), Math.Max(area.Top, Math.Min(p.Y, area.Bottom - size.Height)));
    }

    void Draw(byte alpha)
    {
        IntPtr screen = Native.GetDC(IntPtr.Zero);
        IntPtr mem = Native.CreateCompatibleDC(screen);
        IntPtr bitmap = picture.GetHbitmap(Color.FromArgb(0));
        IntPtr old = Native.SelectObject(mem, bitmap);
        try
        {
            var size = new Native.SIZE { cx = picture.Width, cy = picture.Height };
            var pos = new Native.POINT { x = where.X, y = where.Y };
            var src = new Native.POINT();
            var blend = new Native.BLENDFUNCTION { BlendOp = 0, SourceConstantAlpha = alpha, AlphaFormat = 1 };   // AC_SRC_ALPHA
            Native.UpdateLayeredWindow(Handle, screen, ref pos, ref size, mem, ref src, 0, ref blend, 2);          // ULW_ALPHA
        }
        finally
        {
            Native.SelectObject(mem, old);
            Native.DeleteObject(bitmap);
            Native.DeleteDC(mem);
            Native.ReleaseDC(IntPtr.Zero, screen);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { timer.Dispose(); if (picture != null) picture.Dispose(); }
        base.Dispose(disposing);
    }
}

// A label drawn with soft grayscale smoothing, the way Windows 11's own apps draw text. The classic way (GDI ClearType)
// makes thin, jagged letters on a dark background. Measured and drawn by the same engine, so wrapping stays right
class SmoothLabel : Label
{
    public SmoothLabel() { UseCompatibleTextRendering = true; }

    // A text with an emoji is drawn by Windows' own text drawing: the smooth one shows an empty square instead of 🐟
    protected override void OnTextChanged(EventArgs e)
    {
        UseCompatibleTextRendering = !Theme.HasEmoji(Text);
        base.OnTextChanged(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (!UseCompatibleTextRendering) { base.OnPaint(e); return; }
        e.Graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
        e.Graphics.TextContrast = Theme.TextContrastFor(ForeColor);
        base.OnPaint(e);
        e.Graphics.TranslateTransform(Theme.Heavier, 0);   // a touch heavier, see Theme.Heavier
        base.OnPaint(e);
        e.Graphics.ResetTransform();
    }
}

// KeyFish's messages in the same style as its windows (the system message box stays light in the dark theme).
// Used like MessageBox.Show: the same buttons and icons, the same results
class ThemedMessage : Form
{
    public static DialogResult Show(string text, string caption, MessageBoxButtons buttons, MessageBoxIcon icon)
    {
        return Show(null, text, caption, buttons, icon);
    }

    public static DialogResult Show(IWin32Window owner, string text, string caption, MessageBoxButtons buttons, MessageBoxIcon icon)
    {
        using (var m = new ThemedMessage(text, caption, buttons, icon, null))
        {
            if (owner == null) { m.TopMost = true; m.StartPosition = FormStartPosition.CenterScreen; }
            return m.ShowDialog(owner);
        }
    }

    // A message with buttons of its own; returns the index of the one clicked, the last one for Esc or closing
    public static int Choose(string text, string caption, MessageBoxIcon icon, params string[] buttons)
    {
        using (var m = new ThemedMessage(text, caption, MessageBoxButtons.OK, icon, buttons))
        {
            m.TopMost = true;
            m.StartPosition = FormStartPosition.CenterScreen;
            m.ShowDialog();
            return m.chosen < 0 ? buttons.Length - 1 : m.chosen;
        }
    }

    int chosen = -1;

    ThemedMessage(string text, string caption, MessageBoxButtons buttons, MessageBoxIcon icon, string[] own)
    {
        Text = caption;
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        ShowInTaskbar = false;
        KeyPreview = true;
        Theme.Apply(this);

        const int width = 460, pad = 24, iconSize = 32;
        string glyph = icon == MessageBoxIcon.Warning ? "\uE7BA" : icon == MessageBoxIcon.Question ? "\uE9CE" : "\uE946";
        Color tint = icon == MessageBoxIcon.Warning ? Color.FromArgb(252, 185, 0) : Theme.AccentFill;
        var mark = new Label
        {
            Text = glyph, Font = Theme.IconFont(20f), ForeColor = tint, BackColor = Theme.Back, AutoSize = false,
            Location = new Point(pad, pad - 2), Size = new Size(iconSize, iconSize), TextAlign = ContentAlignment.MiddleCenter
        };
        var message = Theme.Wrapped(text, width - pad * 3 - iconSize);
        message.Location = new Point(pad * 2 + iconSize, pad);
        Controls.Add(mark);
        Controls.Add(message);

        var choices = new System.Collections.Generic.List<Tuple<string, DialogResult>>();
        if (own != null)
            // The button clicked is told by its index (chosen): DialogResult takes only the enum's own values
            foreach (string label in own) choices.Add(Tuple.Create(label, DialogResult.OK));
        else if (buttons == MessageBoxButtons.YesNo || buttons == MessageBoxButtons.YesNoCancel)
        {
            choices.Add(Tuple.Create(L.T("Да", "Yes"), DialogResult.Yes));
            choices.Add(Tuple.Create(L.T("Нет", "No"), DialogResult.No));
            if (buttons == MessageBoxButtons.YesNoCancel) choices.Add(Tuple.Create(L.T("Отмена", "Cancel"), DialogResult.Cancel));
        }
        else choices.Add(Tuple.Create("OK", DialogResult.OK));

        int y = Math.Max(message.Bottom, pad + iconSize) + pad;
        int x = width - pad;
        for (int i = choices.Count - 1; i >= 0; i--)
        {
            var c = choices[i];
            int w = Math.Max(104, (int)(TextRenderer.MeasureText(c.Item1, Theme.Body).Width / Theme.Scale) + 28);
            var b = new RoundButton { Text = c.Item1, AccentStyle = i == 0, Size = new Size(w, 34) };
            x -= b.Width;
            b.Location = new Point(x, y);
            x -= 8;
            var result = c.Item2;
            int index = i;
            b.Click += (s, e) => { chosen = own != null ? index : -1; DialogResult = result; Close(); };
            Controls.Add(b);
            if (i == 0) ActiveControl = b;
        }
        // Esc answers like the system box: Cancel, or No where there is no Cancel, or OK
        DialogResult escape = buttons == MessageBoxButtons.YesNoCancel ? DialogResult.Cancel : buttons == MessageBoxButtons.YesNo ? DialogResult.No : DialogResult.OK;
        KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) { DialogResult = escape; Close(); } };
        ClientSize = new Size(width, y + 34 + pad);
        Theme.SolidLabels(this);
        Theme.ScaleWindow(this);
    }
}

// The layout's letters in a circle (EN, RU…): the tray icon when chosen in Settings instead of the fish
static class LetterIcon
{
    // The skin's colors: blue for Latin and orange for another alphabet; on Halloween, purple and pumpkin
    public static Color Latin { get { return Theme.Skin.Latin; } }
    public static Color Other { get { return Theme.Skin.Other; } }
    public static readonly Color Off = Color.FromArgb(150, 150, 150);
    static readonly Color DarkInk = Color.FromArgb(32, 32, 32);

    // White letters as before, unless the color is so light that white barely stands out on it (white, pale yellow…):
    // then dark ones. By the WCAG contrast ratio; it leans to white, as the default colors look best with it
    public static Color InkOn(Color fill)
    {
        return 1.05 / (Luminance(fill) + 0.05) >= 2.3 ? Color.White : DarkInk;
    }

    static double Luminance(Color c)
    {
        Func<int, double> lin = v => { double s = v / 255.0; return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4); };
        return 0.2126 * lin(c.R) + 0.7152 * lin(c.G) + 0.0722 * lin(c.B);
    }

    // A light circle gets a thin darker rim, so it doesn't melt into a light taskbar or window
    static bool Light(Color fill) { return InkOn(fill) != Color.White; }

    public static Bitmap Render(string text, Color fill, Color ink, int size)
    {
        var bmp = new Bitmap(size, size);
        using (var g = Graphics.FromImage(bmp)) Draw(g, new RectangleF(0, 0, size, size), text, fill, ink);
        return bmp;
    }

    public static void Draw(Graphics g, RectangleF r, string text, Color fill, Color ink)
    {
        var saved = g.Save();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        using (var b = new SolidBrush(fill)) g.FillEllipse(b, r.X + 0.5f, r.Y + 0.5f, r.Width - 1, r.Height - 1);
        if (Light(fill))
        {
            float w = Math.Max(1, r.Width / 16);
            using (var p = new Pen(Theme.Blend(fill, Color.Black, 0.35), w))
                g.DrawEllipse(p, r.X + w / 2 + 0.5f, r.Y + w / 2 + 0.5f, r.Width - w - 1, r.Height - w - 1);
        }
        if (!string.IsNullOrEmpty(text))
            // The letters as a shape, centered by their real outline: centered by the font's metrics they sit low
            using (var path = new GraphicsPath())
            using (var family = new FontFamily("Segoe UI"))
            {
                path.AddString(text, family, (int)FontStyle.Bold, 100, PointF.Empty, StringFormat.GenericTypographic);
                var bounds = path.GetBounds();
                float scale = Math.Min(r.Width * (text.Length > 2 ? 0.66f : 0.58f) / bounds.Width, r.Height * 0.40f / bounds.Height);
                using (var m = new Matrix())
                {
                    m.Translate(-(bounds.X + bounds.Width / 2), -(bounds.Y + bounds.Height / 2), MatrixOrder.Append);
                    m.Scale(scale, scale, MatrixOrder.Append);
                    m.Translate(r.X + r.Width / 2, r.Y + r.Height / 2, MatrixOrder.Append);
                    path.Transform(m);
                }
                using (var b = new SolidBrush(ink)) g.FillPath(b, path);
            }
        g.Restore(saved);
    }
}

// A small looping picture next to a setting that shows what it does: a word typed with a mistake and fixed, the tray
// icon following the layout and so on. Every story ends the way it began, so the loop has no seam. It plays while its
// page is on screen (and from the start when the switch is flipped); hidden, it stops
class FeaturePreview : Control
{
    readonly Action<Graphics, RectangleF, int> paint;   // the picture at a moment of the story, ms from its start
    readonly int length, rest;                           // rest: the moment it stays on once told, its result
    readonly Timer timer = new Timer { Interval = 33 };
    int started, ms;

    public FeaturePreview(Action<Graphics, RectangleF, int> paint, int length, int rest = -1)
    {
        this.paint = paint;
        this.length = length;
        this.rest = rest < 0 ? length - 1 : rest;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint |
                 ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
        Size = new Size(150, 40);
        AccessibleRole = AccessibleRole.Graphic;
        timer.Tick += (s, e) => Step();
    }

    // Plays the story once from the start, after a delay (the pictures of a page start one after another), and stays
    // on its result; with Windows' animations off it shows the result at once. Pointing at it plays it again
    public void Play(int delay = 0)
    {
        if (!Theme.Animations) { timer.Stop(); ms = rest; Invalidate(); return; }
        started = Environment.TickCount + delay;
        ms = 0;
        timer.Start();
        Invalidate();
    }

    void Step()
    {
        if (!Visible) { timer.Stop(); ms = rest; return; }   // the page or the window was hidden; showing the page plays it again
        ms = Environment.TickCount - started;   // negative while the delay lasts
        if (ms >= length) { ms = rest; timer.Stop(); }
        Invalidate();
    }

    protected override void OnMouseEnter(EventArgs e) { if (!timer.Enabled) Play(); base.OnMouseEnter(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        paint(e.Graphics, new RectangleF(0, 0, Width, Height), Math.Max(0, ms));
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) timer.Dispose();
        base.Dispose(disposing);
    }
}

// The stories of the pictures and what they are made of: a small text field, tray icons, a key being pressed,
// the layout tag under a caret
static class Pictures
{
    static Font font, keyFont;
    public static void ResetFonts() { font = keyFont = null; }   // the interface size changed
    static Font Font { get { return font ?? (font = new Font(Theme.Small.FontFamily, Theme.Small.Size * 0.95f)); } }
    static Font KeyFont { get { return keyFont ?? (keyFont = new Font(Theme.Small.FontFamily, Theme.Small.Size * 0.85f)); } }

    const int Letter = 110, Start = 400;   // ms per typed letter; the empty field before the first one

    // 0 before `from`, 1 after `from + span`, eased in between
    static float Ease(int ms, int from, int span)
    {
        float t = Math.Max(0, Math.Min(1, (ms - from) / (float)span));
        return t < 0.5f ? 2 * t * t : 1 - (float)Math.Pow(-2 * t + 2, 2) / 2;
    }

    // A key held from `at` for `span` ms: fades in, stays, fades out
    static float Held(int ms, int at, int span) { return Math.Min(Ease(ms, at, 120), 1 - Ease(ms, at + span - 150, 150)); }

    // The caret blinks while nothing happens and stays on while typing
    static bool CaretOn(int ms, bool typing) { return typing || (ms / 500) % 2 == 0; }

    // ---------- a word typed with a mistake ----------

    static int FixAt(string typed) { return Start + typed.Length * Letter + 300; }

    // How long the typing story lasts: typing, the fix, (Ctrl+Z putting the word back), a look, selecting, deleting
    public static int TypingLength(string typed, bool undo) { return FixAt(typed) + (undo ? 1500 : 0) + 3000; }

    // Where the story stays once told: the fixed word (or, with undo, the word put back), before it is selected
    public static int TypingRest(string typed, bool undo) { return TypingLength(typed, undo) - 1800; }

    // The word is typed letter by letter, KeyFish fixes it (it flashes in the accent color), with undo Ctrl+Z puts
    // the typed word back; then the word is selected and deleted, and the field is empty again, as at the start
    public static void Typing(Graphics g, RectangleF r, int ms, string typed, string fixedWord, bool undo, string undoKey = "Ctrl+Z")
    {
        var box = Box(g, r);
        var inner = new RectangleF(box.X + Theme.S(5), box.Y, box.Width - Theme.S(10), box.Height);
        int fixAt = FixAt(typed), undoAt = fixAt + 1100, end = TypingLength(typed, undo);
        int selectAt = end - 1700, deleteAt = end - 1000;

        int letters = ms < Start ? 0 : Math.Min(typed.Length, (ms - Start) / Letter + 1);
        string sofar = typed.Substring(0, letters);
        float mix = Ease(ms, fixAt, 350) - (undo ? Ease(ms, undoAt + 250, 300) : 0);   // 0: the typed word, 1: the fixed one
        var fixedColor = Theme.Blend(Theme.AccentFill, Theme.Text, Ease(ms, fixAt + 500, 600));
        string word = ms >= deleteAt ? "" : mix > 0.5f ? fixedWord : sofar;
        float wordWidth = Width(g, word);

        float sel = ms >= deleteAt ? 0 : Ease(ms, selectAt, 300);   // the selection grows from the end to the start
        if (sel > 0)
            using (var b = new SolidBrush(Theme.SelectionBack))
                g.FillRectangle(b, inner.X + wordWidth * (1 - sel), box.Y + box.Height * 0.2f, wordWidth * sel + Theme.S(1), box.Height * 0.6f);

        if (ms < deleteAt)
        {
            if (mix <= 0) Text(g, sofar, inner, 1, Theme.Text);
            else if (mix >= 1) Text(g, fixedWord, inner, 1, fixedColor);
            else { Text(g, sofar, inner, 1 - mix, Theme.Text); Text(g, fixedWord, inner, mix, fixedColor); }
        }
        if (undo) Key(g, box, undoKey, Held(ms, undoAt, 650));
        if (sel <= 0 && CaretOn(ms, ms >= Start && ms < fixAt)) Caret(g, box, inner.X + wordWidth);
    }

    // ---------- the tray icon following the layout ----------

    public const int SwitchLength = 4800, SwitchRest = 2500;   // rest: the icon of the other layout

    // The layout is switched there and back: the key combination shows, the icon changes, and later back again
    public static void Switching(Graphics g, RectangleF r, int ms, Func<Image> first, Func<Image> second)
    {
        var box = Box(g, r);
        float t = Ease(ms, 1100, 350) - Ease(ms, 3500, 350);
        float s = box.Height - Theme.S(5), cx = box.X + box.Width * 0.3f;
        var dest = new RectangleF(cx - s / 2, box.Y + (box.Height - s) / 2, s, s);
        if (t < 1) Draw(g, first(), dest, 1 - t);
        if (t > 0) Draw(g, second(), dest, t);
        Key(g, box, "Alt+Shift", Math.Max(Held(ms, 900, 700), Held(ms, 3300, 700)));
    }

    static void Draw(Graphics g, Image image, RectangleF dest, float alpha)
    {
        if (alpha >= 1) { g.DrawImage(image, dest); return; }
        using (var attr = new System.Drawing.Imaging.ImageAttributes())
        {
            attr.SetColorMatrix(new System.Drawing.Imaging.ColorMatrix { Matrix33 = Math.Max(0, alpha) });
            g.DrawImage(image, Rectangle.Round(dest), 0, 0, image.Width, image.Height, GraphicsUnit.Pixel, attr);
        }
    }

    public static Image Fish(bool other)
    {
        using (var s = typeof(Pictures).Assembly.GetManifestResourceStream(other ? "fish-ru.ico" : "fish.ico"))
        using (var icon = new Icon(s, 32, 32))
            return icon.ToBitmap();
    }

    public static Image Letters(string text, Color fill) { return LetterIcon.Render(text, fill, LetterIcon.InkOn(fill), 32); }

    // ---------- the layout tag at the caret ----------

    // The layout is switched there and back while the caret waits after a word; each time the tag pops up under it
    public static void Badge(Graphics g, RectangleF r, int ms, string word, string firstTag, Color firstColor, string secondTag, Color secondColor)
    {
        var box = Box(g, r);
        var inner = new RectangleF(box.X + Theme.S(5), box.Y, box.Width - Theme.S(10), box.Height);
        Text(g, word, inner, 1, Theme.Text);
        float x = inner.X + Width(g, word);
        Caret(g, box, x);
        Key(g, box, "Alt+Shift", Math.Max(Held(ms, 900, 700), Held(ms, 3300, 700)));
        bool second = ms >= 2400;
        int at = second ? 3500 : 1100;
        float t = Math.Min(Ease(ms, at, 250), 1 - Ease(ms, at + 1000, 300));
        if (t <= 0) return;
        string text = second ? secondTag : firstTag;
        Color fill = second ? secondColor : firstColor;
        float w = Math.Max(Theme.S(22), g.MeasureString(text, KeyFont).Width + Theme.S(2)), h = Theme.S(13);
        var tag = new RectangleF(x - Theme.S(1), box.Bottom - Theme.S(5) - h * (1 - t) * 0.3f, w, h);
        int a = (int)(255 * t);
        using (var path = Theme.Rounded(tag, Theme.S(3)))
        using (var b = new SolidBrush(Color.FromArgb(a, fill))) g.FillPath(b, path);
        using (var f = new Font(Theme.Small.FontFamily, Math.Max(1, Theme.Small.Size * 0.72f), FontStyle.Bold))
            Theme.SmoothText(g, text, f, tag, Color.FromArgb(a, LetterIcon.InkOn(fill)), true, false);
    }

    public const int BadgeLength = 4800, BadgeRest = 3800;   // rest: the tag of the layout switched to

    // ---------- the layout switched while typing ----------

    const int EarlyPause = 400;   // the typing waits a moment while the layout is switched

    static int EarlyAt(int letter, int after) { return Start + letter * Letter + (letter >= after ? EarlyPause : 0); }
    static int EarlyAfter(string typed, string fixedWord) { return Math.Max(1, Math.Min(4, Math.Min(typed.Length, fixedWord.Length) - 1)); }

    public static int EarlyLength(string typed) { return FixAt(typed) + EarlyPause + 3000; }
    public static int EarlyRest(string typed) { return EarlyLength(typed) - 1800; }

    // The first letters are typed in the wrong layout; after the fourth the beginning turns into the right one
    // (it flashes in the accent color) and the rest of the word is typed in it; then selected and deleted
    public static void Early(Graphics g, RectangleF r, int ms, string typed, string fixedWord)
    {
        var box = Box(g, r);
        var inner = new RectangleF(box.X + Theme.S(5), box.Y, box.Width - Theme.S(10), box.Height);
        int n = Math.Min(typed.Length, fixedWord.Length), after = EarlyAfter(typed, fixedWord);
        int switchAt = EarlyAt(after - 1, after) + 150, end = EarlyLength(typed), selectAt = end - 1700, deleteAt = end - 1000;
        int letters = 0;
        while (letters < n && ms >= EarlyAt(letters, after)) letters++;
        float mix = Ease(ms, switchAt, 300);
        var fixedColor = Theme.Blend(Theme.AccentFill, Theme.Text, Ease(ms, switchAt + 450, 600));
        string before = typed.Substring(0, Math.Min(letters, after)), now = fixedWord.Substring(0, letters);
        string word = ms >= deleteAt ? "" : mix > 0.5f ? now : before;
        float wordWidth = Width(g, word);

        float sel = ms >= deleteAt ? 0 : Ease(ms, selectAt, 300);
        if (sel > 0)
            using (var b = new SolidBrush(Theme.SelectionBack))
                g.FillRectangle(b, inner.X + wordWidth * (1 - sel), box.Y + box.Height * 0.2f, wordWidth * sel + Theme.S(1), box.Height * 0.6f);
        if (ms < deleteAt)
        {
            if (mix <= 0) Text(g, before, inner, 1, Theme.Text);
            else if (mix >= 1) Text(g, now, inner, 1, fixedColor);
            else { Text(g, before, inner, 1 - mix, Theme.Text); Text(g, now, inner, mix, fixedColor); }
        }
        if (sel <= 0 && CaretOn(ms, ms >= Start && ms < EarlyAt(n - 1, after) + 300)) Caret(g, box, inner.X + wordWidth);
    }

    // ---------- the suggestion at the caret ----------

    public static int HintLength(string typed) { return FixAt(typed) + 2200 + 3000; }
    public static int HintRest(string typed) { return HintLength(typed) - 1800; }

    // The word is typed and left as it is; the other layout's version shows next to the caret; the layout fix key
    // replaces the word with it; then the word is selected and deleted
    public static void Hint(Graphics g, RectangleF r, int ms, string typed, string fixedWord, string key)
    {
        var box = Box(g, r);
        var inner = new RectangleF(box.X + Theme.S(5), box.Y, box.Width - Theme.S(10), box.Height);
        int shownAt = FixAt(typed), keyAt = shownAt + 1300, end = HintLength(typed);
        int selectAt = end - 1700, deleteAt = end - 1000;
        int letters = ms < Start ? 0 : Math.Min(typed.Length, (ms - Start) / Letter + 1);
        string sofar = typed.Substring(0, letters);
        float mix = Ease(ms, keyAt + 250, 300);
        var fixedColor = Theme.Blend(Theme.AccentFill, Theme.Text, Ease(ms, keyAt + 750, 600));
        string word = ms >= deleteAt ? "" : mix > 0.5f ? fixedWord : sofar;
        float wordWidth = Width(g, word);

        float sel = ms >= deleteAt ? 0 : Ease(ms, selectAt, 300);
        if (sel > 0)
            using (var b = new SolidBrush(Theme.SelectionBack))
                g.FillRectangle(b, inner.X + wordWidth * (1 - sel), box.Y + box.Height * 0.2f, wordWidth * sel + Theme.S(1), box.Height * 0.6f);
        if (ms < deleteAt)
        {
            if (mix <= 0) Text(g, sofar, inner, 1, Theme.Text);
            else if (mix >= 1) Text(g, fixedWord, inner, 1, fixedColor);
            else { Text(g, sofar, inner, 1 - mix, Theme.Text); Text(g, fixedWord, inner, mix, fixedColor); }
        }

        // The suggestion: a small frame after the caret, gone once the word is replaced
        float t = Math.Min(Ease(ms, shownAt, 250), 1 - Ease(ms, keyAt + 200, 250));
        if (t > 0)
        {
            float x = inner.X + Width(g, typed) + Theme.S(5);
            var size = g.MeasureString(fixedWord, KeyFont);
            float h = box.Height - Theme.S(8), w = size.Width + Theme.S(2);
            var tag = new RectangleF(x, box.Y + (box.Height - h) / 2 + h * (1 - t) * 0.3f, w, h);
            int a = (int)(255 * t);
            using (var path = Theme.Rounded(tag, Theme.S(3)))
            {
                using (var b = new SolidBrush(Color.FromArgb(a, Theme.Hover))) g.FillPath(b, path);
                using (var p = new Pen(Color.FromArgb(a, Theme.InputBorder))) g.DrawPath(p, path);
            }
            Theme.SmoothText(g, fixedWord, KeyFont, tag, Color.FromArgb(a, Theme.SubText), true, false);
        }
        Key(g, box, key, Held(ms, keyAt, 650));
        if (sel <= 0 && CaretOn(ms, ms >= Start && ms < shownAt)) Caret(g, box, inner.X + wordWidth);
    }

    // ---------- the bar of word variants ----------

    public const int ChoicesLength = 4600, ChoicesRest = 4599;

    static Bitmap barPlain, barHover;
    static Rectangle barCell;
    static int barShadow;
    static string barKey;

    // The bar is the one KeyFish shows over a word, drawn at the size the picture has room for. As many variants
    // as fit the width (at least one)
    static void Bars(IList<string> words, float height, float width)
    {
        string key = string.Join("|", words) + "|" + Theme.Input.ToArgb() + "|" + height + "|" + width + "|" + SystemInformation.HighContrast;
        if (key == barKey) return;
        if (barPlain != null) { barPlain.Dispose(); barHover.Dispose(); }
        float scale = height / 34f;
        var list = new List<string>(words);
        BarLook plain = BarLook.Draw(list, null, -1, Theme.Input, scale);
        while (list.Count > 1 && plain.Picture.Width - 2 * plain.Shadow > width)
        {
            plain.Picture.Dispose();
            list.RemoveAt(list.Count - 1);
            plain = BarLook.Draw(list, null, -1, Theme.Input, scale);
        }
        barPlain = plain.Picture;
        barHover = BarLook.Draw(list, null, 0, Theme.Input, scale).Picture;
        barCell = plain.Cells[0];
        barShadow = plain.Shadow;
        barKey = key;
    }

    // A misspelled word, underlined; the mouse pointer clicks it, the bar of variants shows above it, a click on
    // the first variant replaces the word and the bar goes
    public static void Choices(Graphics g, RectangleF r, int ms, string typed, IList<string> variants)
    {
        // The field stays in the middle, like in the other pictures, and moves down while the bar is over it
        const int clickWord = 1000, barAt = 1150, clickVariant = 2500;
        float fieldH = r.Height * 0.48f, middle = r.Y + (r.Height - fieldH) / 2, low = r.Bottom - fieldH - 0.5f;
        float down = Ease(ms, clickWord, 200) - Ease(ms, clickVariant + 350, 250);
        var box = new RectangleF(r.X + 0.5f, middle + (low - middle) * down, r.Width - 1, fieldH);
        using (var path = Theme.Rounded(box, Theme.S(4)))
        {
            using (var b = new SolidBrush(Theme.Input)) g.FillPath(b, path);
            using (var p = new Pen(Theme.InputBorder)) g.DrawPath(p, path);
        }
        var inner = new RectangleF(box.X + Theme.S(5), box.Y, box.Width - Theme.S(10), box.Height);
        float mix = Ease(ms, clickVariant + 150, 300);
        var fixedColor = Theme.Blend(Theme.AccentFill, Theme.Text, Ease(ms, clickVariant + 600, 600));
        string word = mix > 0.5f ? variants[0] : typed;
        float wordWidth = Width(g, word), typedWidth = Width(g, typed);

        if (mix <= 0) Text(g, typed, inner, 1, Theme.Text);
        else if (mix >= 1) Text(g, variants[0], inner, 1, fixedColor);
        else { Text(g, typed, inner, 1 - mix, Theme.Text); Text(g, variants[0], inner, mix, fixedColor); }
        if (mix < 1) Squiggle(g, inner.X + Theme.S(1), inner.X + typedWidth + Theme.S(1), box.Y + box.Height * 0.78f, 1 - mix);
        if (CaretOn(ms, false)) Caret(g, box, inner.X + wordWidth);

        // The bar above the word, its left edge a little left of the word's
        Bars(variants, low - r.Y - Theme.S(3), r.Width - Theme.S(2));
        float barX = Math.Max(r.X + 1, Math.Min(inner.X - Theme.S(4), r.Right - 1 - (barPlain.Width - 2 * barShadow)));
        float barY = low - Theme.S(2) - (barPlain.Height - 2 * barShadow);
        float shown = Ease(ms, barAt, 200) - Ease(ms, clickVariant + 100, 250);
        if (shown > 0)
            Draw(g, ms >= clickVariant - 300 && ms < clickVariant + 100 ? barHover : barPlain,
                 new RectangleF(barX - barShadow, barY - barShadow, barPlain.Width, barPlain.Height), shown);

        // The mouse pointer: comes to the word, clicks, goes to the first variant, clicks, fades
        var home = new PointF(r.Right - Theme.S(14), r.Bottom - Theme.S(4));
        var onWord = new PointF(inner.X + typedWidth * 0.55f, box.Y + box.Height * 0.5f);
        var onVariant = new PointF(barX - barShadow + barCell.X + barCell.Width * 0.5f, barY + (barCell.Height) * 0.55f);
        float toWord = Ease(ms, 250, 650), toVariant = Ease(ms, 1750, 550);
        var at = new PointF(home.X + (onWord.X - home.X) * toWord + (onVariant.X - onWord.X) * toVariant,
                            home.Y + (onWord.Y - home.Y) * toWord + (onVariant.Y - onWord.Y) * toVariant);
        bool pressed = (ms >= clickWord && ms < clickWord + 130) || (ms >= clickVariant && ms < clickVariant + 130);
        float alpha = Ease(ms, 0, 200) - Ease(ms, clickVariant + 700, 400);
        if (alpha > 0) Pointer(g, at, pressed ? 0.85f : 1, alpha);
    }

    // The red wavy line spell checkers draw under a misspelled word
    static void Squiggle(Graphics g, float from, float to, float y, float alpha)
    {
        if (to - from < 2 || alpha <= 0) return;
        float step = Math.Max(2, Theme.S(2)), amp = Math.Max(1, Theme.S(1));
        var points = new List<PointF>();
        for (float x = from; x <= to; x += step) points.Add(new PointF(x, y + ((points.Count & 1) == 0 ? 0 : amp)));
        if (points.Count < 2) return;
        using (var p = new Pen(Color.FromArgb((int)(255 * alpha), 216, 59, 59), 1)) g.DrawLines(p, points.ToArray());
    }

    // The arrow pointer, its tip at `tip`
    static void Pointer(Graphics g, PointF tip, float size, float alpha)
    {
        float u = Theme.S(1) * size * 1.05f;
        var shape = new[] { new PointF(0, 0), new PointF(0, 12), new PointF(3, 9.2f), new PointF(5.2f, 13.8f), new PointF(7.2f, 12.9f),
                            new PointF(5.1f, 8.4f), new PointF(9, 8.4f) };
        for (int i = 0; i < shape.Length; i++) shape[i] = new PointF(tip.X + shape[i].X * u, tip.Y + shape[i].Y * u);
        int a = (int)(255 * Math.Max(0, Math.Min(1, alpha)));
        using (var b = new SolidBrush(Color.FromArgb(a, Color.White))) g.FillPolygon(b, shape);
        using (var p = new Pen(Color.FromArgb(a, Color.Black), 1) { LineJoin = LineJoin.Round }) g.DrawPolygon(p, shape);
    }

    // ---------- parts ----------

    static void Text(Graphics g, string text, RectangleF r, float alpha, Color color)
    {
        if (text.Length == 0) return;
        Theme.SmoothText(g, text, Font, r, Color.FromArgb((int)(255 * Math.Max(0, Math.Min(1, alpha))), color), false, false);
    }

    // Where the caret goes after the text (MeasureString pads the text a little on both sides)
    static float Width(Graphics g, string text)
    {
        return text.Length == 0 ? 0 : Math.Max(0, g.MeasureString(text, Font).Width - Theme.S(4));
    }

    static void Caret(Graphics g, RectangleF box, float x)
    {
        using (var p = new Pen(Theme.Text, 1)) g.DrawLine(p, x + Theme.S(1), box.Y + box.Height * 0.25f, x + Theme.S(1), box.Bottom - box.Height * 0.25f);
    }

    // A key combination at the right end of the frame, shown while it is "pressed"
    static void Key(Graphics g, RectangleF box, string text, float alpha)
    {
        if (alpha <= 0) return;
        var size = g.MeasureString(text, KeyFont);
        float h = box.Height - Theme.S(8), w = size.Width + Theme.S(4);
        var key = new RectangleF(box.Right - w - Theme.S(4), box.Y + (box.Height - h) / 2, w, h);
        int a = (int)(255 * Math.Min(1, alpha));
        using (var path = Theme.Rounded(key, Theme.S(3)))
        {
            using (var b = new SolidBrush(Color.FromArgb(a, Theme.Hover))) g.FillPath(b, path);
            using (var p = new Pen(Color.FromArgb(a, Theme.InputBorder))) g.DrawPath(p, path);
        }
        Theme.SmoothText(g, text, KeyFont, key, Color.FromArgb(a, Theme.SubText), true, false);
    }

    // The frame every picture sits in: the same size in every row, so the pictures line up as one column
    public static RectangleF Box(Graphics g, RectangleF r)
    {
        var box = new RectangleF(r.X + 0.5f, r.Y + r.Height * 0.18f, r.Width - 1, r.Height * 0.64f);
        using (var path = Theme.Rounded(box, Theme.S(4)))
        {
            using (var b = new SolidBrush(Theme.Input)) g.FillPath(b, path);
            using (var p = new Pen(Theme.InputBorder)) g.DrawPath(p, path);
        }
        return box;
    }
}

// A color chosen for a layout ("EN", "RU"…): the tray fish, the letters and the layout tag use it.
// Kept in the registry as one text value: "EN=#2870DC;RU=#D83B3B"
static class LayoutColors
{
    // The palette offered in Settings, in the spirit of Windows 11's accent colors
    public static readonly Color[] Palette =
    {
        Color.FromArgb(40, 110, 220), Color.FromArgb(232, 112, 30), Color.FromArgb(216, 59, 59), Color.FromArgb(214, 65, 140),
        Color.FromArgb(142, 68, 201), Color.FromArgb(91, 95, 199), Color.FromArgb(15, 157, 154), Color.FromArgb(46, 155, 78),
        Color.FromArgb(125, 170, 30), Color.FromArgb(227, 169, 11), Color.FromArgb(141, 110, 99), Color.FromArgb(95, 107, 122)
    };

    // The palette colors the third and further layouts get by themselves, in this order
    static readonly int[] OwnOrder = { 7, 4, 6, 3, 9, 2, 5, 8, 10, 11, 0, 1 };

    // "EN" for en-US: the name a layout's color is kept under
    public static string Tag(LayoutTable t) { return (t.Name ?? "").Split('-')[0].ToUpperInvariant(); }

    // The color of a layout: the one chosen for it; otherwise the look's blue for the first Latin layout and orange for
    // the first of another alphabet, and for every further layout a palette color no other layout has
    public static Color For(string tag, bool other, IEnumerable<LayoutTable> installed, Dictionary<string, Color> chosen)
    {
        Color c;
        if (chosen.TryGetValue(tag, out c)) return c;
        var used = new HashSet<int> { LetterIcon.Latin.ToArgb(), LetterIcon.Other.ToArgb() };
        foreach (var v in chosen.Values) used.Add(v.ToArgb());
        bool latinTaken = false, otherTaken = false;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var t in installed)
        {
            string name = Tag(t);
            if (name.Length == 0 || !seen.Add(name) || chosen.ContainsKey(name)) continue;
            bool o = t.Script != null && t.Script != "Latin";
            Color d;
            if (o && !otherTaken) { d = LetterIcon.Other; otherTaken = true; }
            else if (!o && !latinTaken) { d = LetterIcon.Latin; latinTaken = true; }
            else
            {
                d = o ? LetterIcon.Other : LetterIcon.Latin;   // only if all the palette is taken
                foreach (int i in OwnOrder)
                    if (!used.Contains(Palette[i].ToArgb())) { d = Palette[i]; break; }
                used.Add(d.ToArgb());
            }
            if (string.Equals(name, tag, StringComparison.OrdinalIgnoreCase)) return d;
        }
        return other ? LetterIcon.Other : LetterIcon.Latin;
    }

    public static Dictionary<string, Color> Parse(string text)
    {
        var map = new Dictionary<string, Color>(StringComparer.OrdinalIgnoreCase);
        foreach (string part in (text ?? "").Split(';'))
        {
            int eq = part.IndexOf('=');
            int rgb;
            if (eq > 0 && part.Length > eq + 1 && part[eq + 1] == '#' &&
                int.TryParse(part.Substring(eq + 2), System.Globalization.NumberStyles.HexNumber, null, out rgb))
                map[part.Substring(0, eq).Trim()] = Color.FromArgb(255, Color.FromArgb(rgb));
        }
        return map;
    }

    public static string Format(Dictionary<string, Color> map)
    {
        var parts = new List<string>();
        foreach (var kv in map) parts.Add(kv.Key + "=#" + (kv.Value.ToArgb() & 0xFFFFFF).ToString("X6"));
        return string.Join(";", parts);
    }

    // The fish icon in another color: the colored disc takes the new color; the white fish stays white,
    // or turns dark on a light color
    public static Bitmap Recolor(Bitmap source, Color target)
    {
        var result = new Bitmap(source.Width, source.Height);
        var ink = LetterIcon.InkOn(target);
        for (int y = 0; y < source.Height; y++)
            for (int x = 0; x < source.Width; x++)
            {
                var c = source.GetPixel(x, y);
                int max = Math.Max(c.R, Math.Max(c.G, c.B)), min = Math.Min(c.R, Math.Min(c.G, c.B));
                float sat = max == 0 ? 0 : (max - min) / (float)max, value = max / 255f;
                Func<int, int, int> mix = (t, i) => (int)Math.Round((i * (1 - sat) + t * sat) * value);
                result.SetPixel(x, y, Color.FromArgb(c.A, mix(target.R, ink.R), mix(target.G, ink.G), mix(target.B, ink.B)));
            }
        return result;
    }
}

// A layout's letters in a circle of its color; a click opens the palette
class ColorSwatch : Control
{
    public string Letters;
    public Color Color;
    public bool Custom;                  // chosen by the user, not the default for the alphabet
    public Func<Color, Image> Picture;   // drawn in the color instead of the circle (the tray icon of a layout)
    bool hover;

    public ColorSwatch()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint |
                 ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor | ControlStyles.Selectable, true);
        BackColor = Color.Transparent;
        Size = new Size(34, 34);
        Cursor = Cursors.Hand;
        TabStop = true;
        AccessibleRole = AccessibleRole.PushButton;
    }

    protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
    protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) OnClick(EventArgs.Empty); base.OnKeyDown(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float ring = Theme.S(3);
        if (Picture != null)
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            float pad = Theme.S(5);
            g.DrawImage(Picture(Color), new RectangleF(pad, pad, Width - pad * 2, Height - pad * 2));
        }
        else LetterIcon.Draw(g, new RectangleF(ring, ring, Width - ring * 2, Height - ring * 2), Letters, Color, LetterIcon.InkOn(Color));
        if (hover || (Focused && ShowFocusCues))
            using (var p = new Pen(Theme.Text, Math.Max(1.5f, Theme.Scale * 1.5f))) g.DrawEllipse(p, 1, 1, Width - 2.5f, Height - 2.5f);
    }
}

// The palette that opens under a swatch: the colors, "Default" and "Other color…" (the Windows color dialog)
static class ColorPicker
{
    public static void Show(Control owner, Color current, Action<Color?> chosen)
    {
        var menu = new ToolStripDropDown { Padding = Padding.Empty };
        ThemedMenuRenderer.Apply(menu);
        menu.Padding = new Padding(0);
        const int cols = 6, dot = 26, gap = 8, pad = 12;
        var panel = new Panel { BackColor = Theme.Card, Size = new Size(pad * 2 + cols * dot + (cols - 1) * gap, pad * 2 + 2 * dot + gap + 10 + 32) };
        var palette = LayoutColors.Palette;
        int hover = -1;
        Func<int, Rectangle> cell = i => new Rectangle(pad + (i % cols) * (dot + gap), pad + (i / cols) * (dot + gap), dot, dot);
        panel.Paint += (s, e) =>
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            for (int i = 0; i < palette.Length; i++)
            {
                var r = cell(i);
                using (var b = new SolidBrush(palette[i])) g.FillEllipse(b, r.X + 2, r.Y + 2, r.Width - 4, r.Height - 4);
                if (i == hover || palette[i].ToArgb() == current.ToArgb())
                    using (var p = new Pen(Theme.Text, 1.6f)) g.DrawEllipse(p, r.X, r.Y, r.Width - 1, r.Height - 1);
            }
        };
        panel.MouseMove += (s, e) =>
        {
            int i = -1;
            for (int k = 0; k < palette.Length; k++) if (cell(k).Contains(e.Location)) i = k;
            if (i != hover) { hover = i; panel.Cursor = i >= 0 ? Cursors.Hand : Cursors.Default; panel.Invalidate(); }
        };
        panel.MouseClick += (s, e) =>
        {
            for (int k = 0; k < palette.Length; k++)
                if (cell(k).Contains(e.Location)) { menu.Close(); chosen(palette[k]); return; }
        };
        int by = pad + 2 * dot + gap + 10, bw = (panel.Width - pad * 2 - 8) / 2;
        var reset = new RoundButton { Text = L.T("По умолчанию", "Default"), Location = new Point(pad, by), Size = new Size(bw, 30), Font = Theme.Small };
        var other = new RoundButton { Text = L.T("Другой…", "Other…"), Location = new Point(pad + bw + 8, by), Size = new Size(bw, 30), Font = Theme.Small };
        reset.Click += (s, e) => { menu.Close(); chosen(null); };
        other.Click += (s, e) =>
        {
            menu.Close();
            using (var dialog = new ColorDialog { Color = current, FullOpen = true, AnyColor = true })
                if (dialog.ShowDialog(owner.FindForm()) == DialogResult.OK) chosen(dialog.Color);
        };
        panel.Controls.Add(reset);
        panel.Controls.Add(other);
        if (Math.Abs(Theme.Scale - 1) > 0.01f) panel.Scale(new SizeF(Theme.Scale, Theme.Scale));
        var host = new ToolStripControlHost(panel) { Padding = Padding.Empty, Margin = Padding.Empty, AutoSize = false, Size = panel.Size };
        menu.Items.Add(host);
        menu.Closed += (s, e) => owner.BeginInvoke(new Action(menu.Dispose));
        menu.Show(owner, new Point(owner.Width, owner.Height + 2), ToolStripDropDownDirection.BelowLeft);   // opens leftwards: the swatches sit at the right edge
    }
}

// The looks to choose from (Skin.All), each a small picture of KeyFish in it. Choosing one changes nothing until
// Settings are saved. Logo: the pictures show the skin's fish, or the classic one when that is switched off
class SkinGallery : Control
{
    const int CardW = 140, CardH = 122, Gap = 10, Thumb = 80;   // in 96-DPI pixels, before the window is scaled
    int selected, hover = -1;
    bool logo = true, dark = Theme.Dark;
    public event EventHandler SelectedChanged;

    public SkinGallery(int width)
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint |
                 ControlStyles.ResizeRedraw | ControlStyles.Selectable | ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
        TabStop = true;
        int perRow = Math.Max(1, (width + Gap) / (CardW + Gap));
        int rows = (Skin.All.Length + perRow - 1) / perRow;
        Size = new Size(width, rows * (CardH + Gap) - Gap);
        AccessibleRole = AccessibleRole.List;
    }

    // The chosen look: its Number
    public int Selected
    {
        get { return Skin.All[selected].Number; }
        set { selected = Math.Max(0, Array.IndexOf(Skin.All, Skin.Find(value))); Invalidate(); }
    }

    public Skin SelectedSkin { get { return Shown(selected); } }

    // The custom look with the colors chosen in Settings, not yet saved
    public Skin CustomSkin = Skin.Custom;
    Skin Shown(int i) { return Skin.All[i] == Skin.Custom ? CustomSkin : Skin.All[i]; }

    public bool Logo { get { return logo; } set { logo = value; Invalidate(); } }
    public bool Dark { get { return dark; } set { dark = value; Invalidate(); } }

    RectangleF CardRect(int i)
    {
        float k = Theme.Scale;
        int perRow = Math.Max(1, (int)((Width / k + Gap) / (CardW + Gap)));
        return new RectangleF((i % perRow) * (CardW + Gap) * k, (i / perRow) * (CardH + Gap) * k, CardW * k, CardH * k);
    }

    int At(Point p)
    {
        for (int i = 0; i < Skin.All.Length; i++) if (CardRect(i).Contains(p)) return i;
        return -1;
    }

    void Choose(int i)
    {
        if (i < 0 || i >= Skin.All.Length || i == selected) return;
        selected = i;
        AccessibilityNotifyClients(AccessibleEvents.NameChange, -1);
        AccessibilityNotifyClients(AccessibleEvents.Selection, i);
        AccessibilityNotifyClients(AccessibleEvents.Focus, i);
        Invalidate();
        if (SelectedChanged != null) SelectedChanged(this, EventArgs.Empty);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        int h = At(e.Location);
        if (h == hover) return;
        hover = h;
        Cursor = h >= 0 ? Cursors.Hand : Cursors.Default;
        Invalidate();
    }
    protected override void OnMouseLeave(EventArgs e) { hover = -1; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { Focus(); Choose(At(e.Location)); base.OnMouseDown(e); }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
    protected override bool IsInputKey(Keys k) { return k == Keys.Left || k == Keys.Right || k == Keys.Up || k == Keys.Down || base.IsInputKey(k); }
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Left || e.KeyCode == Keys.Up) Choose(selected - 1);
        if (e.KeyCode == Keys.Right || e.KeyCode == Keys.Down) Choose(selected + 1);
        if (e.KeyCode == Keys.Home) Choose(0);
        if (e.KeyCode == Keys.End) Choose(Skin.All.Length - 1);
        base.OnKeyDown(e);
    }

    // Narrator reads the chosen look, and each look as an item of the list
    public override string Text { get { return Skin.All[selected].Name; } set { } }

    protected override AccessibleObject CreateAccessibilityInstance() { return new ListAccessible(this); }

    class ListAccessible : ControlAccessibleObject
    {
        readonly SkinGallery owner;
        public ListAccessible(SkinGallery owner) : base(owner) { this.owner = owner; }
        public override AccessibleRole Role { get { return AccessibleRole.List; } }
        public override int GetChildCount() { return Skin.All.Length; }
        public override AccessibleObject GetChild(int index) { return index >= 0 && index < Skin.All.Length ? new ItemAccessible(owner, this, index) : null; }
        public override AccessibleObject GetFocused() { return owner.Focused ? GetChild(owner.selected) : null; }
        public override AccessibleObject GetSelected() { return GetChild(owner.selected); }
    }

    class ItemAccessible : AccessibleObject
    {
        readonly SkinGallery owner;
        readonly AccessibleObject parent;
        readonly int index;
        public ItemAccessible(SkinGallery owner, AccessibleObject parent, int index) { this.owner = owner; this.parent = parent; this.index = index; }
        public override string Name { get { var s = Skin.All[index]; return s.SeasonText == null ? s.Name : s.Name + ", " + s.SeasonText; } }
        public override AccessibleRole Role { get { return AccessibleRole.ListItem; } }
        public override AccessibleObject Parent { get { return parent; } }
        public override Rectangle Bounds { get { return owner.RectangleToScreen(Rectangle.Round(owner.CardRect(index))); } }
        public override string DefaultAction { get { return L.T("Выбрать", "Choose"); } }
        public override void DoDefaultAction() { owner.Choose(index); }
        public override AccessibleStates State
        {
            get
            {
                var s = AccessibleStates.Selectable | AccessibleStates.Focusable;
                if (index == owner.selected) s |= AccessibleStates.Selected | (owner.Focused ? AccessibleStates.Focused : 0);
                if (!owner.Enabled) s |= AccessibleStates.Unavailable;
                return s;
            }
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float k = Theme.Scale;
        for (int i = 0; i < Skin.All.Length; i++)
        {
            var r = CardRect(i);
            var skin = Shown(i);
            var thumb = new RectangleF(r.X + 2 * k, r.Y + 2 * k, r.Width - 4 * k, Thumb * k);
            Draw(g, thumb, skin, dark, logo, 0, -1);
            var name = new RectangleF(r.X + 3 * k, thumb.Bottom + 5 * k, r.Width - 6 * k, 20 * k);
            Theme.SmoothText(g, skin.Name, i == selected ? Theme.Strong : Theme.Body, name, Theme.Text, false, false);
            // A holiday's look: its days, or that it is on now
            if (skin.Season != null)
                Theme.SmoothText(g, skin.Season(DateTime.Today) && Theme.Skin == skin ? L.T("Активна", "Active") : skin.SeasonShort, Theme.Small,
                                 new RectangleF(name.X, name.Bottom, name.Width, 18 * k), Theme.SubText, false, false);
            // The chosen one is outlined in the accent color, the one under the mouse more faintly
            Color edge = i == selected ? Theme.AccentFill : i == hover ? Theme.InputBorder : Color.Empty;
            if (!edge.IsEmpty)
                using (var path = Theme.Rounded(new RectangleF(thumb.X - 1.5f * k, thumb.Y - 1.5f * k, thumb.Width + 3 * k, thumb.Height + 3 * k), 7 * k))
                using (var p = new Pen(edge, i == selected ? 2.2f * k : 1.2f * k)) g.DrawPath(p, path);
            if (Focused && ShowFocusCues && i == selected)
                using (var p = new Pen(Theme.Text) { DashStyle = DashStyle.Dot }) g.DrawRectangle(p, r.X, r.Y, r.Width - 1, r.Height - 1);
        }
    }

    // KeyFish in a skin, small: Settings with its sidebar and the fish, a card with a switch on, a field with a
    // selection, and the taskbar with the tray fish and letters. logo: the skin's fish or the classic one;
    // tail and bubbles move the fish (FishLogo.Draw). Also used by the big preview in Settings and by tests\Preview
    public static void Draw(Graphics g, RectangleF r, Skin skin, bool dark, bool logo, float tail, float bubbles)
    {
        Theme.As(skin, dark, logo, () =>
        {
            float u = r.Height / 80f;   // the picture is drawn on an 80-high grid
            using (var clip = Theme.Rounded(r, 6 * u))
            {
                var saved = g.Save();
                g.SetClip(clip, CombineMode.Intersect);
                using (var b = new SolidBrush(Theme.Back)) g.FillRectangle(b, r);
                // The sidebar: the fish, the name and three sections, the first chosen
                float side = Math.Min(r.Width * 0.36f, 56 * u);
                FishLogo.Draw(g, new RectangleF(r.X + 5 * u, r.Y + 5 * u, 20 * u, 20 * u), true, tail, 1, bubbles);
                using (var b = new SolidBrush(Theme.Blend(Theme.Text, Theme.Back, 0.45)))
                    g.FillRectangle(b, r.X + 28 * u, r.Y + 12 * u, side - 32 * u, 4 * u);
                for (int n = 0; n < 3; n++)
                {
                    float y = r.Y + (32 + n * 11) * u;
                    if (n == 0)
                    {
                        using (var path = Theme.Rounded(new RectangleF(r.X + 3 * u, y - 3.5f * u, side - 6 * u, 10 * u), 2.5f * u))
                        using (var b = new SolidBrush(Theme.Selected)) g.FillPath(b, path);
                        using (var b = new SolidBrush(Theme.AccentFill)) g.FillRectangle(b, r.X + 3 * u, y - 1 * u, 1.6f * u, 5 * u);
                    }
                    using (var b = new SolidBrush(Theme.Blend(Theme.Text, Theme.Back, 0.6)))
                        g.FillRectangle(b, r.X + 8 * u, y, side - 18 * u, 3 * u);
                }
                // A card with two lines of text and a switch that is on
                var card = new RectangleF(r.X + side, r.Y + 6 * u, r.Width - side - 5 * u, 24 * u);
                Box(g, card, 3 * u, Theme.Card, Theme.CardBorder, u);
                using (var b = new SolidBrush(Theme.Blend(Theme.Text, Theme.Card, 0.35)))
                    g.FillRectangle(b, card.X + 6 * u, card.Y + 7 * u, card.Width * 0.42f, 4 * u);
                using (var b = new SolidBrush(Theme.Blend(Theme.Text, Theme.Card, 0.65)))
                    g.FillRectangle(b, card.X + 6 * u, card.Y + 14 * u, card.Width * 0.3f, 3 * u);
                var sw = new RectangleF(card.Right - 24 * u, card.Y + 7 * u, 18 * u, 10 * u);
                using (var path = Theme.Rounded(sw, 5 * u))
                using (var b = new SolidBrush(Theme.AccentFill)) g.FillPath(b, path);
                using (var b = new SolidBrush(Theme.OnAccent)) g.FillEllipse(b, sw.Right - 8.5f * u, sw.Y + 2 * u, 6 * u, 6 * u);
                // A second card: an input field with a selection in it
                var card2 = new RectangleF(card.X, card.Bottom + 4 * u, card.Width, 22 * u);
                Box(g, card2, 3 * u, Theme.Card, Theme.CardBorder, u);
                var field = new RectangleF(card2.X + 6 * u, card2.Y + 5 * u, card2.Width - 12 * u, 12 * u);
                Box(g, field, 2 * u, Theme.Input, Theme.InputBorder, u * 0.8f);
                using (var b = new SolidBrush(Theme.SelectionBack)) g.FillRectangle(b, field.X + 4 * u, field.Y + 3 * u, field.Width * 0.4f, 6 * u);
                // The taskbar: the tray fish in its disc and the two letters icons
                var bar = new RectangleF(r.X, r.Bottom - 14 * u, r.Width, 14 * u);
                using (var b = new SolidBrush(dark ? Color.FromArgb(28, 28, 28) : Color.FromArgb(232, 232, 232))) g.FillRectangle(b, bar);
                var colors = new[] { Theme.Skin.Other, Theme.Skin.Latin };
                for (int n = 0; n < 2; n++)
                    using (var b = new SolidBrush(colors[n])) g.FillEllipse(b, bar.Right - (16 + n * 13) * u, bar.Y + 2.5f * u, 9 * u, 9 * u);
                FishLogo.Draw(g, new RectangleF(bar.Right - 43 * u, bar.Y + 1.5f * u, 11 * u, 11 * u), true, 0, 1, -1);
                if (skin.Snow)
                    foreach (var f in ThumbFlakes)
                        Snowfall.Star(g, r.X + f.X * r.Width, r.Y + f.Y * r.Height, 2.4f * u, f.X * 90, dark ? Color.FromArgb(170, Color.White) : Color.FromArgb(190, 96, 150, 214));
                g.Restore(saved);
            }
        });
    }

    static readonly PointF[] ThumbFlakes = { new PointF(0.3f, 0.1f), new PointF(0.12f, 0.72f), new PointF(0.46f, 0.43f), new PointF(0.58f, 0.2f), new PointF(0.72f, 0.74f), new PointF(0.9f, 0.4f), new PointF(0.33f, 0.62f) };

    static void Box(Graphics g, RectangleF r, float radius, Color fill, Color border, float width)
    {
        using (var path = Theme.Rounded(r, radius))
        {
            using (var b = new SolidBrush(fill)) g.FillPath(b, path);
            using (var p = new Pen(border, Math.Max(1, width))) g.DrawPath(p, path);
        }
    }
}
