using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

// The falling snow of the New Year look: the flakes themselves, wherever they are drawn (SnowLayer over a window,
// tests\Preview on its pictures)
class Snowfall
{
    class Flake { public float X, Y, Size, Speed, Sway, Phase, Angle, Spin; }

    readonly List<Flake> flakes = new List<Flake>();
    readonly Random random = new Random();
    float width, height;

    // For an area of this size, in pixels: the number of flakes follows it
    public void Resize(int w, int h)
    {
        width = w; height = h;
        int count = Math.Max(12, Math.Min(90, (int)(w / Theme.Scale * (h / Theme.Scale) / 11000)));
        if (flakes.Count > count) flakes.RemoveRange(count, flakes.Count - count);
        while (flakes.Count < count) flakes.Add(New((float)random.NextDouble() * h));
    }

    public int Count { get { return flakes.Count; } }

    // A third are large: nearer, so falling faster
    Flake New(float y)
    {
        float near = random.Next(3) == 0 ? 0.5f + 0.5f * (float)random.NextDouble() : 0.4f * (float)random.NextDouble();
        return new Flake
        {
            X = (float)random.NextDouble() * width, Y = y, Size = (1.3f + 5.7f * near) * Theme.Scale, Speed = (16 + 34 * near) * Theme.Scale,
            Sway = (5 + 12 * (float)random.NextDouble()) * Theme.Scale, Phase = (float)(random.NextDouble() * Math.PI * 2),
            Angle = random.Next(360), Spin = -25 + 50 * (float)random.NextDouble()
        };
    }

    public void Step(float seconds)
    {
        for (int i = 0; i < flakes.Count; i++)
        {
            var f = flakes[i];
            f.Y += f.Speed * seconds;
            f.Phase += seconds * 0.9f;
            f.Angle += f.Spin * seconds;
            if (f.Y > height + f.Size) flakes[i] = New(-8 * Theme.Scale);
        }
    }

    // Faint enough for the text under it to read: white in the dark theme, ice blue in the light one
    public void Draw(Graphics g, bool dark)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        foreach (var f in flakes)
        {
            float x = f.X + f.Sway * (float)Math.Sin(f.Phase);
            // They melt over the last stretch at the bottom
            float left = Math.Max(0, Math.Min(1, (height - f.Y) / (40 * Theme.Scale)));
            int alpha = (int)((dark ? 120 : 130) * left);
            if (alpha > 2) Draw(g, x, f.Y, f.Size, f.Angle, Color.FromArgb(alpha, dark ? Color.White : Color.FromArgb(96, 150, 214)));
        }
    }

    // One snowflake: six arms with twigs, or a dot when it is too small for them. r — its radius
    public static void Draw(Graphics g, float x, float y, float r, float angle, Color color)
    {
        if (r < 2.6f * Theme.Scale) { using (var b = new SolidBrush(color)) g.FillEllipse(b, x - r, y - r, r * 2, r * 2); return; }
        Star(g, x, y, r, angle, color);
    }

    // The six-armed flake whatever its size. One path, so that where the arms cross isn't brighter
    public static void Star(Graphics g, float x, float y, float r, float angle, Color color)
    {
        using (var path = new GraphicsPath())
        using (var p = new Pen(color, r * 0.2f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
        {
            for (int i = 0; i < 6; i++)
            {
                double a = (angle + i * 60) * Math.PI / 180;
                path.StartFigure();
                path.AddLine(x, y, x + r * (float)Math.Cos(a), y + r * (float)Math.Sin(a));
                float mx = x + r * 0.55f * (float)Math.Cos(a), my = y + r * 0.55f * (float)Math.Sin(a);
                for (int side = -1; side <= 1; side += 2)
                {
                    double t = a + side * Math.PI / 4;
                    path.StartFigure();
                    path.AddLine(mx, my, mx + r * 0.36f * (float)Math.Cos(t), my + r * 0.36f * (float)Math.Sin(t));
                }
            }
            g.DrawPath(p, path);
        }
    }
}

// Snow over a KeyFish window while the look in use has it: a see-through window the mouse goes through, over the
// window's inside and moving with it. Only over the window in front; none when Windows' animations are off or
// over Remote Desktop, which would send every frame.
// Not a Form: the window mustn't count it among its dialogs (Form.OwnedForms)
class SnowLayer : NativeWindow
{
    const int Frame = 33, Idle = 400;   // ms between frames; and between looks whether there is snow to show
    readonly Form form;
    readonly Timer timer = new Timer { Interval = Idle };
    readonly Snowfall snow = new Snowfall();
    readonly System.Diagnostics.Stopwatch clock = new System.Diagnostics.Stopwatch();
    bool shown;
    float fade;   // it comes in over a second: 0…1
    IntPtr dc, dib, oldBitmap;
    Bitmap picture;

    public static void Over(Form f) { new SnowLayer(f); }

    SnowLayer(Form f)
    {
        form = f;
        timer.Tick += (s, e) => Step();
        f.Shown += (s, e) => { timer.Start(); Step(); };
        f.Activated += (s, e) => { if (timer.Enabled) Step(); };
        f.Deactivate += (s, e) => Hide();
        f.LocationChanged += (s, e) => { if (shown) Step(); };
        f.VisibleChanged += (s, e) => { if (!f.Visible) Hide(); };
        f.FormClosed += (s, e) => End();
        f.Disposed += (s, e) => End();
    }

    // Tests put their own here: on a desktop nobody sees, no window is ever in front
    internal static Func<Form, bool> InFront = f => Form.ActiveForm == f;

    bool Wanted()
    {
        return Theme.Skin.Snow && Theme.Snow && !Theme.Contrast && !SystemInformation.TerminalServerSession && form.Visible && form.WindowState != FormWindowState.Minimized &&
               InFront(form) && Theme.Animations;
    }

    void Step()
    {
        if (!Wanted()) { Hide(); return; }
        try
        {
            var area = form.RectangleToScreen(form.ClientRectangle);
            if (area.Width < 8 || area.Height < 8) return;
            if (Handle == IntPtr.Zero) CreateHandle(new CreateParams
            {
                Parent = form.Handle, Style = unchecked((int)0x80000000),          // a popup owned by the form: always just above it
                ExStyle = 0x80000 | 0x20 | 0x80 | 0x08000000                       // layered, click-through, no taskbar button, never activated
            });
            if (picture == null || picture.Size != area.Size) { Free(); Make(area.Size); snow.Resize(area.Width, area.Height); }
            float seconds = shown ? Math.Min(0.1f, (float)clock.Elapsed.TotalSeconds) : 0;   // a pause (the window busy) isn't caught up
            clock.Restart();
            if (!shown) fade = 0;
            fade = Math.Min(1, fade + seconds);
            snow.Step(seconds);
            using (var g = Graphics.FromImage(picture))
            {
                g.Clear(Color.Transparent);
                snow.Draw(g, Theme.Dark);
                g.Flush(FlushIntention.Sync);
            }
            var size = new Native.SIZE { cx = area.Width, cy = area.Height };
            var pos = new Native.POINT { x = area.X, y = area.Y };
            var src = new Native.POINT();
            var blend = new Native.BLENDFUNCTION { BlendOp = 0, SourceConstantAlpha = (byte)(255 * fade), AlphaFormat = 1 };   // AC_SRC_ALPHA
            Native.UpdateLayeredWindow(Handle, IntPtr.Zero, ref pos, ref size, dc, ref src, 0, ref blend, 2);                  // ULW_ALPHA
            if (!shown) Native.ShowWindow(Handle, 4);   // SW_SHOWNOACTIVATE
            shown = true;
            if (timer.Interval != Frame) timer.Interval = Frame;
        }
        catch (Exception) { End(); }   // no snow is better than a broken window
    }

    void Hide()
    {
        if (timer.Interval != Idle) timer.Interval = Idle;
        if (!shown) return;
        shown = false;
        if (Handle != IntPtr.Zero) Native.ShowWindow(Handle, 0);
        Free();   // nothing is kept while there is no snow
    }

    void End()
    {
        timer.Dispose();
        shown = false;
        if (Handle != IntPtr.Zero) DestroyHandle();
        Free();
    }

    // The picture drawn on and shown are the same memory: nothing is copied from frame to frame
    void Make(Size size)
    {
        var info = new BITMAPINFOHEADER { Size = 40, Width = size.Width, Height = -size.Height, Planes = 1, BitCount = 32 };
        IntPtr bits;
        dc = Native.CreateCompatibleDC(IntPtr.Zero);
        dib = CreateDIBSection(dc, ref info, 0, out bits, IntPtr.Zero, 0);
        if (dib == IntPtr.Zero) throw new InvalidOperationException();
        oldBitmap = Native.SelectObject(dc, dib);
        picture = new Bitmap(size.Width, size.Height, size.Width * 4, PixelFormat.Format32bppPArgb, bits);
    }

    void Free()
    {
        if (picture != null) picture.Dispose();
        picture = null;
        if (dib != IntPtr.Zero) { Native.SelectObject(dc, oldBitmap); Native.DeleteObject(dib); }
        if (dc != IntPtr.Zero) Native.DeleteDC(dc);
        dc = dib = IntPtr.Zero;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct BITMAPINFOHEADER
    {
        public int Size, Width, Height;
        public short Planes, BitCount;
        public int Compression, SizeImage, XPels, YPels, ClrUsed, ClrImportant;
    }
    [DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr dc, ref BITMAPINFOHEADER info, uint usage, out IntPtr bits, IntPtr section, uint offset);
}
