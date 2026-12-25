using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace PcAgent.App;

/// <summary>
/// Original PC Agent logo, drawn as vectors in code (no copyrighted art):
/// blue→teal gradient rounded square, white monitor with cursor arrow,
/// green check badge. Same artwork as Assets/pc-agent-*.png / .ico
/// (generated from this spec) so window, tray, taskbar and installer match.
/// </summary>
internal static class Logo
{
    public static Bitmap CreateBitmap(int size)
    {
        var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.Transparent);
        float u = size / 1024f;
        float S(float v) => v * u;

        var rect = new RectangleF(0, 0, size - 1, size - 1);
        using (var path = RoundedF(rect, S(225)))
        using (var grad = new LinearGradientBrush(rect,
                   Color.FromArgb(37, 99, 235), Color.FromArgb(8, 145, 178),
                   LinearGradientMode.Vertical))
        {
            g.FillPath(grad, path);
            g.SetClip(path);
        }
        using (var glow = new SolidBrush(Color.FromArgb(30, 255, 255, 255)))
            g.FillEllipse(glow, S(560), S(-260), S(600), S(600));
        using (var screen = new SolidBrush(Color.FromArgb(38, 255, 255, 255)))
        using (var screenPath = RoundedF(
                   new RectangleF(S(252), S(296), S(520), S(288)), S(36)))
            g.FillPath(screen, screenPath);
        g.ResetClip();

        using var white = new SolidBrush(Color.White);
        using (var pen = new Pen(Color.White, Math.Max(2f, S(44))))
        using (var monitor = RoundedF(
                   new RectangleF(S(196), S(240), S(632), S(400)), S(64)))
            g.DrawPath(pen, monitor);
        // Cursor arrow
        PointF[] cursor =
        {
            new(S(452), S(356)), new(S(452), S(560)), new(S(540), S(492)),
            new(S(596), S(600)), new(S(652), S(572)), new(S(596), S(464)),
            new(S(700), S(464)),
        };
        g.FillPolygon(white, cursor);
        // Stand
        using (var stand = RoundedF(new RectangleF(S(472), S(664), S(80), S(60)), S(20)))
            g.FillPath(white, stand);
        using (var baseBar = RoundedF(new RectangleF(S(356), S(724), S(312), S(52)), S(26)))
            g.FillPath(white, baseBar);
        // Green check badge
        var badge = new RectangleF(S(574), S(574), S(336), S(336));
        using (var green = new SolidBrush(Color.FromArgb(22, 163, 74)))
            g.FillEllipse(green, badge);
        using (var ring = new Pen(Color.White, Math.Max(2f, S(26))))
            g.DrawEllipse(ring, badge);
        using var check = new Pen(Color.White, Math.Max(2f, S(52)))
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round,
            LineJoin = LineJoin.Round,
        };
        g.DrawLines(check, new[]
        {
            new PointF(S(664), S(748)),
            new PointF(S(722), S(806)),
            new PointF(S(828), S(682)),
        });
        return bmp;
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
