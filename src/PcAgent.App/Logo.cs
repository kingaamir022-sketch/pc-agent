using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace PcAgent.App;

/// <summary>
/// Original PC Agent logo (v0.3.0, user ne logo-option-4 chuna),
/// vector drawing in code (koi copyrighted art nahi): gehri navy
/// rounded square, chamakta glass AI orb (cyan se banafshi gradient,
/// safed core), gird do orbit rings aur cyan/banafshi node. Same
/// artwork as docs/logo-options/logo-option-4.png aur
/// Assets/pc-agent-*.png/.ico, taake window, tray, taskbar aur
/// installer sab ek jaisay lagain.
/// </summary>
internal static class Logo
{
    // v0.9.3 fast open: logo har jagah (splash, window, tray,
    // sidebar, avatar, floating) alag se vector draw hota tha.
    // Ab har size ek dafa banta hai, baaki dafa copy milti hai —
    // copy is liye ke har control apni image dispose kar sakta hai.
    private static readonly Dictionary<int, Bitmap> Cache = new();
    private static readonly object CacheLock = new();

    public static Bitmap CreateBitmap(int size)
    {
        lock (CacheLock)
        {
            if (Cache.TryGetValue(size, out var cached))
                return (Bitmap)cached.Clone();
            var drawn = DrawBitmap(size);
            Cache[size] = drawn;
            return (Bitmap)drawn.Clone();
        }
    }

    private static Bitmap DrawBitmap(int size)
    {
        var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.Transparent);
        float u = size / 1024f;
        float S(float v) => v * u;

        // Gehri navy rounded-square background + halki roshni
        var rect = new RectangleF(0, 0, size - 1, size - 1);
        using (var path = RoundedF(rect, S(225)))
        using (var grad = new LinearGradientBrush(rect,
                   Color.FromArgb(10, 18, 52), Color.FromArgb(5, 8, 30),
                   LinearGradientMode.ForwardDiagonal))
        {
            g.FillPath(grad, path);
            g.SetClip(path);
        }
        using (var glow = new SolidBrush(Color.FromArgb(40, 76, 29, 149)))
            g.FillEllipse(glow, S(150), S(120), S(700), S(700));
        using (var glow2 = new SolidBrush(Color.FromArgb(34, 8, 145, 178)))
            g.FillEllipse(glow2, S(420), S(430), S(640), S(640));

        // Peeche wali orbit ring (banafshi)
        DrawOrbit(g, S, -28f, Color.FromArgb(150, 167, 139, 250), 7f);

        // Glass AI orb: cyan (bayein) se banafshi (dayein-uper), neeche gehra
        var orb = new RectangleF(S(242), S(242), S(540), S(540));
        using (var orbGrad = new LinearGradientBrush(orb,
                   Color.FromArgb(34, 211, 238), Color.FromArgb(124, 58, 237),
                   LinearGradientMode.ForwardDiagonal))
            g.FillEllipse(orbGrad, orb);
        using (var shade = new SolidBrush(Color.FromArgb(90, 2, 6, 23)))
            g.FillEllipse(shade, S(430), S(560), S(360), S(230));
        // Uper-bayein chamak
        using (var hi = new SolidBrush(Color.FromArgb(110, 191, 219, 254)))
            g.FillEllipse(hi, S(360), S(300), S(190), S(130));
        // Safed core
        using (var coreGlow = new SolidBrush(Color.FromArgb(90, 255, 255, 255)))
            g.FillEllipse(coreGlow, S(452), S(452), S(120), S(120));
        using (var core = new SolidBrush(Color.White))
            g.FillEllipse(core, S(482), S(482), S(60), S(60));
        using (var rim = new Pen(Color.FromArgb(190, 224, 242, 254),
                   Math.Max(1f, S(4))))
            g.DrawEllipse(rim, orb);

        // Saamne wali orbit ring (halki cyan)
        DrawOrbit(g, S, 18f, Color.FromArgb(190, 165, 243, 252), 8f);
        g.ResetClip();

        // Orbit node: cyan bayein, banafshi dayein, safed chhota
        using (var cyan = new SolidBrush(Color.FromArgb(34, 211, 238)))
            g.FillEllipse(cyan, S(92), S(588), S(44), S(44));
        using (var violet = new SolidBrush(Color.FromArgb(192, 132, 252)))
            g.FillEllipse(violet, S(888), S(382), S(40), S(40));
        if (size >= 48)
            using (var white = new SolidBrush(Color.White))
                g.FillEllipse(white, S(788), S(724), S(26), S(26));
        return bmp;
    }

    private static void DrawOrbit(Graphics g, Func<float, float> S,
        float angle, Color color, float width)
    {
        var state = g.Save();
        g.TranslateTransform(S(512), S(512));
        g.RotateTransform(angle);
        using var pen = new Pen(color, Math.Max(1f, S(width)));
        g.DrawEllipse(pen, S(-430), S(-165), S(860), S(330));
        g.Restore(state);
    }

    /// <summary>Logo fail ho to saada khali bitmap: window
    /// lazmi khule (v0.5.3 audit).</summary>
    public static Bitmap CreateBitmapSafe(int size)
    {
        try { return CreateBitmap(size); }
        catch { return new Bitmap(Math.Max(1, size), Math.Max(1, size)); }
    }

    public static Icon CreateIcon(int size = 64)
    {
        using var bmp = CreateBitmap(size);
        var handle = bmp.GetHicon();
        try { return (Icon)Icon.FromHandle(handle).Clone(); }
        finally { DestroyIcon(handle); }
    }

    private static GraphicsPath RoundedF(RectangleF r, float radius)
    {
        var path = new GraphicsPath();
        var d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr handle);
}
