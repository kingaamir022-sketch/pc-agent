using System.Drawing.Drawing2D;

namespace PcAgent.App;

/// <summary>
/// Hand-drawn vector line icons (System.Drawing paths only — no font glyphs,
/// so nothing can render as a missing-glyph "tofu" box on any Windows).
/// Consistent 1.8px stroke, round caps/joins, drawn in a 20x20 box.
/// </summary>
internal static class Icons
{
    public static void Draw(Graphics g, string kind, RectangleF box, Color color, float stroke = 1.8f)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float s = box.Width / 20f;
        float X(float v) => box.X + v * s;
        float Y(float v) => box.Y + v * s;
        PointF P(float x, float y) => new(X(x), Y(y));
        using var pen = new Pen(color, stroke * s)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round,
            LineJoin = LineJoin.Round,
        };
        void Line(float x1, float y1, float x2, float y2) => g.DrawLine(pen, P(x1, y1), P(x2, y2));
        void Lines(params (float, float)[] pts) =>
            g.DrawLines(pen, pts.Select(p => P(p.Item1, p.Item2)).ToArray());
        void Rect(float x, float y, float w, float h) =>
            g.DrawRectangle(pen, X(x), Y(y), w * s, h * s);
        void RoundRect(float x, float y, float w, float h, float r)
        {
            using var path = Theme.Rounded(
                new Rectangle((int)X(x), (int)Y(y), (int)(w * s), (int)(h * s)),
                Math.Max(1, (int)(r * s)));
            g.DrawPath(pen, path);
        }
        void Circle(float cx, float cy, float r) =>
            g.DrawEllipse(pen, X(cx - r), Y(cy - r), 2 * r * s, 2 * r * s);
        void Dot(float cx, float cy, float r)
        {
            using var b = new SolidBrush(color);
            g.FillEllipse(b, X(cx - r), Y(cy - r), 2 * r * s, 2 * r * s);
        }

        switch (kind)
        {
            case "home":
                Lines((3, 10), (10, 3.5f), (17, 10));
                Lines((5, 8.5f), (5, 16.5f), (15, 16.5f), (15, 8.5f));
                Lines((8.5f, 16.5f), (8.5f, 12.5f), (11.5f, 12.5f), (11.5f, 16.5f));
                break;
            case "pairing": // two linked nodes
                Circle(6, 6, 2.6f);
                Circle(14, 14, 2.6f);
                Line(8, 8, 12, 12);
                Line(6, 12.5f, 6, 16.5f);
                Line(14, 3.5f, 14, 7.5f);
                break;
            case "login": // person + andar aata teer
                Circle(7.5f, 6.5f, 3f);
                using (var path = new GraphicsPath())
                {
                    path.AddArc(X(2.2f), Y(11.5f), 10.6f * s, 7.5f * s, 180, 180);
                    g.DrawPath(pen, path);
                }
                Line(12.5f, 10, 17.5f, 10);
                Lines((15.2f, 7.6f), (17.6f, 10), (15.2f, 12.4f));
                break;
            case "health": // heart + pulse
                using (var path = new GraphicsPath())
                {
                    path.AddBezier(P(10, 16.5f), P(4, 12), P(3.2f, 8.2f), P(5.6f, 6));
                    path.AddBezier(P(5.6f, 6), P(7.4f, 4.4f), P(9.6f, 5.2f), P(10, 7));
                    path.AddBezier(P(10, 7), P(10.4f, 5.2f), P(12.6f, 4.4f), P(14.4f, 6));
                    path.AddBezier(P(14.4f, 6), P(16.8f, 8.2f), P(16, 12), P(10, 16.5f));
                    g.DrawPath(pen, path);
                }
                Lines((6.5f, 10.5f), (8.8f, 10.5f), (10, 8.4f), (11.2f, 12.4f), (12.2f, 10.5f), (13.8f, 10.5f));
                break;
            case "khyal": // shield ke andar dil — har cheez ka khyal
                using (var path = new GraphicsPath())
                {
                    path.AddLines(new[] { P(10, 2.8f), P(16.2f, 4.8f), P(16.2f, 9.8f) });
                    path.AddBezier(P(16.2f, 9.8f), P(16.2f, 13.8f), P(13.6f, 15.9f), P(10, 17.4f));
                    path.AddBezier(P(10, 17.4f), P(6.4f, 15.9f), P(3.8f, 13.8f), P(3.8f, 9.8f));
                    path.AddLine(P(3.8f, 9.8f), P(3.8f, 4.8f));
                    path.CloseFigure();
                    g.DrawPath(pen, path);
                }
                using (var path = new GraphicsPath())
                {
                    path.AddBezier(P(10, 13.8f), P(6.6f, 11.2f), P(6.2f, 8.6f), P(7.7f, 7.3f));
                    path.AddBezier(P(7.7f, 7.3f), P(8.8f, 6.4f), P(9.8f, 6.9f), P(10, 8));
                    path.AddBezier(P(10, 8), P(10.2f, 6.9f), P(11.2f, 6.4f), P(12.3f, 7.3f));
                    path.AddBezier(P(12.3f, 7.3f), P(13.8f, 8.6f), P(13.4f, 11.2f), P(10, 13.8f));
                    g.DrawPath(pen, path);
                }
                break;
            case "security": // shield + check
                using (var path = new GraphicsPath())
                {
                    path.AddLines(new[] { P(10, 3), P(16, 5), P(16, 10) });
                    path.AddBezier(P(16, 10), P(16, 14), P(13.5f, 16), P(10, 17.5f));
                    path.AddBezier(P(10, 17.5f), P(6.5f, 16), P(4, 14), P(4, 10));
                    path.AddLine(P(4, 10), P(4, 5));
                    path.CloseFigure();
                    g.DrawPath(pen, path);
                }
                Lines((7.4f, 10.2f), (9.3f, 12.1f), (12.8f, 8.2f));
                break;
            case "ijazat": // toggle switch + tick — ijazat ON/OFF
                RoundRect(2.5f, 6.5f, 15, 7.5f, 3.7f);
                Circle(13.2f, 10.2f, 2.3f);
                Lines((5.2f, 10.4f), (6.6f, 11.8f), (9.2f, 8.8f));
                break;
            case "kaam": // briefcase
                RoundRect(3, 6.5f, 14, 10, 2);
                Lines((7.5f, 6.5f), (7.5f, 4.8f), (12.5f, 4.8f), (12.5f, 6.5f));
                Line(3, 11, 17, 11);
                Rect(8.6f, 10, 2.8f, 2);
                break;
            case "chats": // speech bubble
                RoundRect(3.5f, 4, 13, 10, 3);
                Lines((7, 14), (7, 17.5f), (11, 14));
                Dot(7.2f, 9, 0.9f); Dot(10, 9, 0.9f); Dot(12.8f, 9, 0.9f);
                break;
            case "settings": // gear
                Circle(10, 10, 2.8f);
                for (int i = 0; i < 8; i++)
                {
                    double a = i * Math.PI / 4;
                    Line(10 + 4.6f * (float)Math.Cos(a), 10 + 4.6f * (float)Math.Sin(a),
                         10 + 6.6f * (float)Math.Cos(a), 10 + 6.6f * (float)Math.Sin(a));
                }
                break;
            case "log": // list
                Line(7.5f, 5.5f, 16.5f, 5.5f);
                Line(7.5f, 10, 16.5f, 10);
                Line(7.5f, 14.5f, 16.5f, 14.5f);
                Dot(4.5f, 5.5f, 1); Dot(4.5f, 10, 1); Dot(4.5f, 14.5f, 1);
                break;
            case "stop": // octagon + bar
                using (var path = new GraphicsPath())
                {
                    var pts = new List<PointF>();
                    for (int i = 0; i < 8; i++)
                    {
                        double a = Math.PI / 8 + i * Math.PI / 4;
                        pts.Add(P(10 + 7f * (float)Math.Cos(a), 10 + 7f * (float)Math.Sin(a)));
                    }
                    path.AddPolygon(pts.ToArray());
                    g.DrawPath(pen, path);
                }
                Line(7.5f, 10, 12.5f, 10);
                break;
            case "capcut": // scissors + play (video editor)
                Circle(6, 6, 2.4f); Circle(6, 14, 2.4f);
                Line(8, 7.6f, 16.5f, 15.5f);
                Line(8, 12.4f, 16.5f, 4.5f);
                break;
            case "chrome": // browser circle + inner ring
                Circle(10, 10, 7);
                Circle(10, 10, 3);
                Line(10, 3, 16.2f, 6.2f);
                Line(3.4f, 12.5f, 7.2f, 11.2f);
                Line(12.8f, 11.2f, 14.5f, 16);
                break;
            case "camera": // screenshot camera
                RoundRect(3, 6.5f, 14, 10, 2);
                Lines((7, 6.5f), (8.2f, 4.2f), (11.8f, 4.2f), (13, 6.5f));
                Circle(10, 11.5f, 3);
                break;
            case "send": // paper plane
                Lines((3.5f, 10), (16.5f, 3.5f), (12.5f, 16.5f), (9.5f, 11.5f), (3.5f, 10));
                Line(9.5f, 11.5f, 16.5f, 3.5f);
                break;
            case "check":
                Lines((4.5f, 10.5f), (8.5f, 14.5f), (15.5f, 5.5f));
                break;
            case "clock":
                Circle(10, 10, 7);
                Lines((10, 6), (10, 10), (13.5f, 12));
                break;
            case "alert": // triangle + !
                Lines((10, 3.5f), (17, 16), (3, 16), (10, 3.5f));
                Line(10, 8.5f, 10, 12);
                Dot(10, 14.2f, 0.9f);
                break;
            case "mail": // envelope
                RoundRect(3, 5.5f, 14, 9.5f, 2);
                Lines((3.5f, 6.5f), (10, 11.5f), (16.5f, 6.5f));
                break;
            case "refresh": // circular arrow
                using (var path = new GraphicsPath())
                {
                    path.AddArc(X(4), Y(4), 12 * s, 12 * s, -40, 290);
                    g.DrawPath(pen, path);
                }
                Lines((16.8f, 3.6f), (16.6f, 7.4f), (13, 6.8f));
                break;
            case "trash":
                Line(4, 5.5f, 16, 5.5f);
                Lines((6, 5.5f), (6.8f, 16.5f), (13.2f, 16.5f), (14, 5.5f));
                Lines((8, 5.5f), (8.4f, 3.8f), (11.6f, 3.8f), (12, 5.5f));
                Line(10, 8.5f, 10, 13.5f);
                break;
            case "save": // floppy
                Lines((4.5f, 3.5f), (13.5f, 3.5f), (16.5f, 6.5f), (16.5f, 16.5f),
                      (4.5f, 16.5f), (4.5f, 3.5f));
                Rect(7, 3.5f, 6, 4.5f);
                Rect(6.5f, 11.5f, 7, 5);
                break;
            case "folder":
                Lines((3, 6), (8, 6), (9.8f, 8), (17, 8), (17, 16), (3, 16), (3, 6));
                break;
            case "target":
                Circle(10, 10, 6.8f); Circle(10, 10, 3.6f); Dot(10, 10, 1.2f);
                break;
            case "calendar":
                RoundRect(3.5f, 5, 13, 11.5f, 2);
                Line(3.5f, 9, 16.5f, 9);
                Line(7, 3.5f, 7, 6.5f); Line(13, 3.5f, 13, 6.5f);
                Dot(7, 12.5f, 0.9f); Dot(10, 12.5f, 0.9f); Dot(13, 12.5f, 0.9f);
                break;
            case "eye":
                using (var path = new GraphicsPath())
                {
                    path.AddBezier(P(2.8f, 10), P(5.5f, 5.8f), P(14.5f, 5.8f), P(17.2f, 10));
                    path.AddBezier(P(17.2f, 10), P(14.5f, 14.2f), P(5.5f, 14.2f), P(2.8f, 10));
                    g.DrawPath(pen, path);
                }
                Circle(10, 10, 2.8f);
                break;
            case "power":
                using (var path = new GraphicsPath())
                {
                    path.AddArc(X(4.2f), Y(4.2f), 11.6f * s, 11.6f * s, -55, 290);
                    g.DrawPath(pen, path);
                }
                Line(10, 3, 10, 9.5f);
                break;
            case "info":
                Circle(10, 10, 7);
                Line(10, 9.5f, 10, 14);
                Dot(10, 6.4f, 1);
                break;
            case "wifi":
                using (var path = new GraphicsPath())
                {
                    path.AddArc(X(2.5f), Y(2.5f), 15 * s, 15 * s, 215, 110);
                    g.DrawPath(pen, path);
                }
                using (var path = new GraphicsPath())
                {
                    path.AddArc(X(5.2f), Y(5.2f), 9.6f * s, 9.6f * s, 215, 110);
                    g.DrawPath(pen, path);
                }
                Dot(10, 15.5f, 1.3f);
                break;
            case "plug": // connector plug
                Line(7, 3.5f, 7, 7.5f); Line(13, 3.5f, 13, 7.5f);
                Lines((5, 7.5f), (15, 7.5f), (15, 10.5f), (12, 13.5f),
                      (8, 13.5f), (5, 10.5f), (5, 7.5f));
                Line(10, 13.5f, 10, 17);
                break;
            case "pause":
                Line(7.5f, 5, 7.5f, 15); Line(12.5f, 5, 12.5f, 15);
                break;
            case "archive":
                Rect(3, 4.5f, 14, 3.6f);
                Lines((4.5f, 8.1f), (4.5f, 16), (15.5f, 16), (15.5f, 8.1f));
                Line(8, 11.5f, 12, 11.5f);
                break;
            case "swap":
                Lines((4, 7), (15, 7)); Lines((12.2f, 4.2f), (15.2f, 7), (12.2f, 9.8f));
                Lines((16, 13), (5, 13)); Lines((7.8f, 10.2f), (4.8f, 13), (7.8f, 15.8f));
                break;
            case "file":
                Lines((5.5f, 3), (12, 3), (15.5f, 6.5f), (15.5f, 17), (5.5f, 17), (5.5f, 3));
                Lines((12, 3), (12, 6.5f), (15.5f, 6.5f));
                break;
            case "bell":
                Lines((5.5f, 15.5f), (5.5f, 10), (7, 6), (10, 4.8f), (13, 6),
                      (14.5f, 10), (14.5f, 15.5f));
                Line(3.8f, 15.5f, 16.2f, 15.5f);
                Dot(10, 17.6f, 1);
                break;
            case "user":
                Circle(10, 7, 3.2f);
                using (var path = new GraphicsPath())
                {
                    path.AddArc(X(3.8f), Y(11), 12.4f * s, 9 * s, 180, 180);
                    g.DrawPath(pen, path);
                }
                break;
            case "mic": // microphone (direct voice)
                RoundRect(7.5f, 2.5f, 5, 9, 2.5f);
                using (var path = new GraphicsPath())
                {
                    path.AddArc(X(4.5f), Y(6), 11 * s, 9 * s, 0, 180);
                    g.DrawPath(pen, path);
                }
                Line(10, 15, 10, 17.5f);
                Line(7, 17.5f, 13, 17.5f);
                break;
            case "cpu": // chip + pins (v0.7.6 live cards)
                RoundRect(5.5f, 5.5f, 9, 9, 1.6f);
                Rect(8.2f, 8.2f, 3.6f, 3.6f);
                Line(8, 2.8f, 8, 5.5f); Line(12, 2.8f, 12, 5.5f);
                Line(8, 14.5f, 8, 17.2f); Line(12, 14.5f, 12, 17.2f);
                Line(2.8f, 8, 5.5f, 8); Line(2.8f, 12, 5.5f, 12);
                Line(14.5f, 8, 17.2f, 8); Line(14.5f, 12, 17.2f, 12);
                break;
            case "ram": // memory stick + chips
                RoundRect(2.8f, 6.5f, 14.4f, 7, 1.4f);
                Line(6.2f, 6.5f, 6.2f, 13.5f);
                Line(10, 6.5f, 10, 13.5f);
                Line(13.8f, 6.5f, 13.8f, 13.5f);
                Line(5, 16.2f, 5, 13.5f); Line(10, 16.2f, 10, 13.5f);
                Line(15, 16.2f, 15, 13.5f);
                break;
            case "disk": // drive circle + hub
                Circle(10, 10, 6.8f);
                Circle(10, 10, 2.2f);
                Dot(10, 10, 0.8f);
                Line(14.8f, 5.2f, 12.2f, 7.8f);
                break;
            case "gpu": // card + fan
                RoundRect(2.8f, 5.8f, 14.4f, 8.4f, 1.6f);
                Circle(8.2f, 10, 2.7f);
                Dot(8.2f, 10, 0.8f);
                Line(13.6f, 8.4f, 15.4f, 8.4f);
                Line(13.6f, 11.6f, 15.4f, 11.6f);
                Line(5, 16.6f, 5, 14.2f); Line(9, 16.6f, 9, 14.2f);
                break;
            case "temp": // thermometer
                RoundRect(8.2f, 2.8f, 3.6f, 10.4f, 1.8f);
                Circle(10, 15.2f, 2.9f);
                Dot(10, 15.2f, 1.3f);
                Line(10, 13.4f, 10, 7);
                break;
            case "edit": // pencil
                Lines((4, 16), (5, 12.5f), (13.5f, 4), (16, 6.5f),
                    (7.5f, 15), (4, 16));
                Line(12, 5.5f, 14.5f, 8);
                break;
            case "search": // magnifier
                Circle(8.8f, 8.8f, 5.2f);
                Line(12.8f, 12.8f, 17, 17);
                break;
            case "update": // circular arrow
                Lines((15.5f, 6), (15.5f, 10), (11.5f, 10));
                Lines((15, 10), (13, 14), (9, 16.5f), (5, 14.5f),
                    (4.5f, 10), (7, 6), (11, 4.8f), (15.5f, 6));
                break;
            default:
                Circle(10, 10, 6);
                break;
        }
    }
}
