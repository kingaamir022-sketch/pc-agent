using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace PcAgent.App;

/// <summary>
/// Original PC Agent logo (v0.3.0, user ne logo-option-4 chuna),
/// vector drawing in code (koi copyrighted art nahi): v0.9.9
/// user order — background remove, PNG jaisa: peeche kuch nahi
/// (bahar transparent), kaala/safed background bilkul nahi,
/// sirf poora gol NEELA daira kinare se kinare tak (chhota orb
/// kaale daire ke andar wala purana design khatam), andar
/// chamak, safed core, orbit rings aur node, sab neelay daire
/// ke andar. Same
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

        // Poora gol NEELA daira (v0.9.9 user screenshot: peeche
        // kaala background tha, neeli circle poori nahi thi).
        // Ab daira khud neela hai, kinare se kinare tak; bahar
        // transparent, kaala/safed background bilkul nahi.
        // Aadha pixel inset har taraf barabar, kata nahi.
        var rect = new RectangleF(0.5f, 0.5f, size - 1, size - 1);
        using (var path = new GraphicsPath())
        using (var grad = new LinearGradientBrush(rect,
                   Color.FromArgb(56, 189, 248),
                   Color.FromArgb(29, 78, 216),
                   LinearGradientMode.ForwardDiagonal))
        {
            path.AddEllipse(rect);
            g.FillPath(grad, path);
            g.SetClip(path);
        }
        // Halki chamak uper-bayein, gehri neeli neeche-dayein —
        // dono neelay rang ke andar, kaala nahi.
        using (var glow = new SolidBrush(
                   Color.FromArgb(70, 186, 230, 253)))
            g.FillEllipse(glow, S(90), S(60), S(620), S(520));
        using (var glow2 = new SolidBrush(
                   Color.FromArgb(60, 30, 64, 175)))
            g.FillEllipse(glow2, S(430), S(500), S(640), S(560));

        // Peeche wali orbit ring (halki safed-neeli)
        DrawOrbit(g, S, -28f, Color.FromArgb(150, 224, 242, 254), 7f);

        // Uper-bayein chamak
        using (var hi = new SolidBrush(Color.FromArgb(120, 224, 242, 254)))
            g.FillEllipse(hi, S(250), S(210), S(330), S(210));
        // Safed core
        using (var coreGlow = new SolidBrush(Color.FromArgb(90, 255, 255, 255)))
            g.FillEllipse(coreGlow, S(452), S(452), S(120), S(120));
        using (var core = new SolidBrush(Color.White))
            g.FillEllipse(core, S(482), S(482), S(60), S(60));

        // Saamne wali orbit ring (safed)
        DrawOrbit(g, S, 18f, Color.FromArgb(200, 255, 255, 255), 8f);
        // Kinare ki halki lakeer, daira saaf gol dikhe
        using (var rim = new Pen(Color.FromArgb(160, 186, 230, 253),
                   Math.Max(1f, S(4))))
            g.DrawEllipse(rim, rect);
        g.ResetClip();

        // Orbit node neelay daire ke andar: safed bayein,
        // halka cyan dayein, safed chhota.
        using (var white = new SolidBrush(Color.White))
            g.FillEllipse(white, S(128), S(588), S(44), S(44));
        using (var cyan = new SolidBrush(Color.FromArgb(165, 243, 252)))
            g.FillEllipse(cyan, S(852), S(382), S(40), S(40));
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


    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr handle);
}
