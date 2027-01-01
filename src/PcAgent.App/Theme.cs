using System.Drawing.Drawing2D;
using PcAgent.Core;

namespace PcAgent.App;

/// <summary>
/// v0.6.9 Muse-jaisa design system: halki cream satah, halka sidebar,
/// gol konay, naram saaye, soft chips/bubbles, button hierarchy.
/// Custom-drawn controls, no external dependencies; System.Drawing
/// scales cleanly at 100%/125%/150% (paint metrics DPI se).
/// </summary>
internal static class Theme
{
    public static Color C(string hex) => ColorTranslator.FromHtml(hex);
    /// <summary>v0.12.0 Dark mode: Windows AppsUseLightTheme se
    /// Program shuru mein set karta hai, phir saari satahen
    /// isi ek design system se rang leti hain.</summary>
    public static bool Dark { get; set; }
    public static Color SidebarTop => C(Dark
        ? UiLayout.DarkSidebarTop : UiLayout.SidebarTop);
    public static Color SidebarBottom => C(Dark
        ? UiLayout.DarkSidebarBottom : UiLayout.SidebarBottom);
    public static Color ContentBg => C(Dark
        ? UiLayout.DarkContentBg : UiLayout.ContentBg);
    public static Color CardBg => C(Dark
        ? UiLayout.DarkCardBg : UiLayout.CardBg);
    public static Color CardBorder => C(Dark
        ? UiLayout.DarkCardBorder : UiLayout.CardBorder);
    public static Color Ink => C(Dark
        ? UiLayout.DarkInk : UiLayout.Ink);
    public static Color Muted => C(Dark
        ? UiLayout.DarkMuted : UiLayout.Muted);
    public static Color GradientFrom => C(UiLayout.GradientFrom);
    public static Color GradientTo => C(UiLayout.GradientTo);
    public static readonly Color Primary = C(UiLayout.Primary);
    public static readonly Color PrimaryDark = C(UiLayout.PrimaryDark);
    public static readonly Color Success = C(UiLayout.Success);
    public static readonly Color Danger = C(UiLayout.Danger);
    public static readonly Color WarningBg = C(UiLayout.WarningBg);
    public static readonly Color WarningInk = C(UiLayout.WarningInk);
    public static readonly Color SuccessBg = Color.FromArgb(220, 252, 231);
    public static readonly Color DangerBg = Color.FromArgb(254, 226, 226);
    public static Color PrimaryBg => C(Dark ? UiLayout.DarkAccentBg : UiLayout.AccentBg);
    public static readonly Color Amber = Color.FromArgb(217, 119, 6);
    public static readonly Color AmberBg = Color.FromArgb(254, 243, 199);
    public static Color SlateBg => C(Dark ? UiLayout.DarkSoftSurface : UiLayout.SoftSurface);
    public static Color InputBorder => C(Dark ? UiLayout.DarkInputBorder : UiLayout.InputBorder);

    /// <summary>Font fail ho to default font (v0.5.3): font ki
    /// wajah se window kabhi na ruke.</summary>
    private static readonly Dictionary<(float, FontStyle), Font>
        FontCache = new();

    /// <summary>Cached shared font (audit: paint mein har dafa naya
    /// Font GDI handle leak karta tha). Dispose NA karein.</summary>
    public static Font Font(float size,
        FontStyle style = FontStyle.Regular)
    {
        lock (FontCache)
        {
            if (FontCache.TryGetValue((size, style), out var cached))
            {
                // v0.10.3 jad: kisi paint ne cached shared font
                // dispose kar diya tha, phir har agli paint
                // exception deti thi. Kharab cached font khud
                // badal do, app khud recover ho jaye.
                try { _ = cached.Size; return cached; }
                catch { FontCache.Remove((size, style)); }
            }
            Font created;
            try { created = new Font("Segoe UI", size, style); }
            catch
            {
                created = new Font(FontFamily.GenericSansSerif,
                    size, style);
            }
            FontCache[(size, style)] = created;
            return created;
        }
    }

    /// <summary>Parent chain mein pehla opaque BackColor. Transparent
    /// parent par erase na karne se purani paint (dohra nav text, sab
    /// nav neelay) reh jati thi — v0.3.1 fix ki jad yahi hai.</summary>
    public static Color EffectiveBackColor(Control control)
    {
        for (var c = control.Parent; c is not null; c = c.Parent)
            if (c.BackColor != Color.Transparent) return c.BackColor;
        return ContentBg;
    }

    /// <summary>Control ka DPI scale (1.0 = 96dpi). Paint metrics
    /// hamesha isi se scale hon — font pt se khud barta hai, rect
    /// agar logical reh jaye to text neeche se kat jata hai.</summary>
    /// <summary>Main window ka asal DPI scale. Jo page abhi host
    /// se bahar cache mein bana hai us ke controls ka DeviceDpi
    /// 96 milta hai, is liye un ki preferred height logical reh
    /// jati thi aur 150% par hero/tile ka text neeche se kata
    /// tha (v0.8.1 user screenshot: PC Health). Detached control
    /// ke liye app scale istemal hota hai; handle wala control
    /// apni screen ka asal DPI leta hai.</summary>
    public static double AppScale { get; set; } = 1.0;

    // v0.9.4 design safai (user video): page logical size mein
    // banta hai aur phir ScaleControl use ek dafa physical karta
    // hai. Lekin build ke dauran GetPreferredSize Theme.Scale se
    // pehle hi physical height de deta tha, phir ScaleControl use
    // dobara 1.5x kar deta tha — tile/button/card 2.25x lambay
    // khali (video: CPU/RAM tiles, baray khali button). Ab build
    // ke dauran scale 1.0 (logical), ScaleControl sirf ek dafa.
    private static int _logicalBuildDepth;
    public static bool InLogicalBuild => _logicalBuildDepth > 0;

    public sealed class LogicalBuildScope : IDisposable
    {
        public LogicalBuildScope() => _logicalBuildDepth++;
        public void Dispose() =>
            _logicalBuildDepth = Math.Max(0, _logicalBuildDepth - 1);
    }

    /// <summary>Font asal DPI par banta hai: logical build mein
    /// naapi hui text height/width physical hoti hai, use logical
    /// mein badalna parta hai warna ScaleControl dobara barha
    /// deta hai.</summary>
    public static double FontScale(Control control) =>
        Math.Clamp(control.IsHandleCreated
            ? control.DeviceDpi / 96.0 : AppScale, 0.75, 3.0);

    public static int LogicalFromMeasured(Control control,
        int measuredPx) => InLogicalBuild
        ? (int)Math.Ceiling(measuredPx / FontScale(control))
        : measuredPx;

    public static double Scale(Control control)
    {
        if (InLogicalBuild) return 1.0;
        var attached = control.IsHandleCreated;
        for (var c = control.Parent; !attached && c is not null;
             c = c.Parent)
            attached = c.IsHandleCreated;
        var scale = attached
            ? control.DeviceDpi / 96.0
            : AppScale;
        return Math.Clamp(scale, 0.75, 3.0);
    }

    public static int Px(Control control, double logical) =>
        (int)Math.Ceiling(logical * Scale(control));

    public static void Erase(Graphics g, Control control)
    {
        using var bg = new SolidBrush(EffectiveBackColor(control));
        g.FillRectangle(bg, control.ClientRectangle);
    }


    public static GraphicsPath Rounded(Rectangle r, int radius)
    {
        var path = new GraphicsPath();
        var d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        if (d <= 0)
        {
            // Zero/negative size paint crash na kare.
            path.AddRectangle(new Rectangle(r.X, r.Y,
                Math.Max(1, r.Width), Math.Max(1, r.Height)));
            return path;
        }
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    public static void StyleTextBox(TextBox box, bool mono = false, float size = 11f)
    {
        try
        {
            box.Font = mono
                ? new Font("Consolas", size, FontStyle.Bold)
                : Font(size);
        }
        catch { box.Font = Font(size); }
        box.BorderStyle = BorderStyle.FixedSingle;
        box.BackColor = Color.White;
        box.ForeColor = Ink;
        box.Margin = new Padding(0, 4, 0, 12);
        box.Height = UiLayout.InputHeight;
        if (box.Tag as string != "styled")
        {
            box.Tag = "styled";
            box.Enter += (_, _) =>
                box.BackColor = Color.FromArgb(238, 242, 255);
            box.Leave += (_, _) => box.BackColor = Color.White;
        }
    }

    public static void StyleList(ListBox list, int height)
    {
        list.Height = height;
        list.Font = Font(10.5f);
        list.BorderStyle = BorderStyle.FixedSingle;
        list.BackColor = CardBg;
        list.ForeColor = Ink;
        list.Margin = new Padding(0, 4, 0, 12);
        list.IntegralHeight = false;
        list.ItemHeight = Px(list, UiLayout.ListItemHeight);
        list.DrawMode = DrawMode.OwnerDrawFixed;
        if (list.Tag as string == "styled") return;
        list.Tag = "styled";
        list.DrawItem += (_, e) =>
        {
            if (e.Index < 0) return;
            var selected = (e.State & DrawItemState.Selected) != 0;
            using (var bg = new SolidBrush(selected
                       ? PrimaryBg
                       : e.Index % 2 == 0 ? CardBg : SlateBg))
                e.Graphics.FillRectangle(bg, e.Bounds);
            TextRenderer.DrawText(e.Graphics,
                list.Items[e.Index]?.ToString() ?? "", list.Font,
                new Rectangle(e.Bounds.X + Px(list, 12), e.Bounds.Y,
                    e.Bounds.Width - Px(list, 20), e.Bounds.Height),
                selected ? Ink : Ink,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
                TextFormatFlags.EndEllipsis);
        };
    }
    /// <summary>Dropdown: text bayein se kata nahi (v0.5.1 video:
    /// Settings dropdown ka text left se kata tha) — owner-draw
    /// padding ke saath, height font ke hisaab se.</summary>
    public static void StyleCombo(ComboBox combo)
    {
        combo.DropDownStyle = ComboBoxStyle.DropDownList;
        combo.Font = Font(11f);
        combo.Height = UiLayout.InputHeight;
        combo.IntegralHeight = false;
        combo.ItemHeight = Math.Max(1, Px(combo, UiLayout.InputHeight - 8));
        combo.DrawMode = DrawMode.OwnerDrawFixed;
        combo.FlatStyle = FlatStyle.Flat;
        if (combo.Tag as string == "styled") return;
        combo.Tag = "styled";
        combo.BackColor = Color.White;
        combo.ForeColor = Ink;
        combo.DrawItem += (_, e) =>
        {
            if (e.Index < 0) return;
            var selected = (e.State & DrawItemState.Selected) != 0;
            using (var bg = new SolidBrush(selected ? PrimaryBg : CardBg))
                e.Graphics.FillRectangle(bg, e.Bounds);
            TextRenderer.DrawText(e.Graphics,
                combo.Items[e.Index]?.ToString() ?? "", combo.Font,
                new Rectangle(e.Bounds.X + Px(combo, 12), e.Bounds.Y,
                    Math.Max(10, e.Bounds.Width - Px(combo, 20)),
                    e.Bounds.Height),
                Ink,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
                TextFormatFlags.EndEllipsis);
        };
    }

    /// <summary>Number box: value saaf center mein, khali/kata nahi.</summary>
    public static void StyleNumber(NumericUpDown box)
    {
        box.Font = Font(11f);
        box.Height = UiLayout.InputHeight;
        box.TextAlign = HorizontalAlignment.Center;
        box.BorderStyle = BorderStyle.FixedSingle;
        box.BackColor = Color.White;
        box.ForeColor = Ink;
    }
}

/// <summary>Primary action button: rounded, centered text, hover/press states.</summary>
internal sealed class RoundedButton : Button
{
    public Color Fill { get; set; } = Theme.Primary;
    public Color FillHover { get; set; } = Theme.PrimaryDark;
    public int Radius { get; set; } = UiLayout.ButtonRadius;
    public string? IconKind { get; set; }
    /// <summary>Icon ka logical size (tab mein 18, aam 20) —
    /// bara icon + label tang button mein kata tha (Health).</summary>
    public int IconSize { get; set; } = 20;
    /// <summary>v0.13.1: lamba text (GPU naam) kata nahi —
    /// wrap hokar poora dikhe, ellipsis kabhi nahi.</summary>
    public bool WrapText { get; set; }
    /// <summary>primary | secondary | success | danger | ghost</summary>
    public string Variant { get; set; } = "primary";
    private bool _hover, _down;

    public RoundedButton()
    {
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        BackColor = Theme.CardBg;
        ForeColor = Color.White;
        Font = Theme.Font(11f, FontStyle.Bold);
        Height = UiLayout.PrimaryButtonHeight;
        Cursor = Cursors.Hand;
        Margin = new Padding(0, 4, 0, 8); // 8px grid
        TextAlign = ContentAlignment.MiddleCenter;
        UseVisualStyleBackColor = false;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Opaque, true);
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; _down = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { _down = true; Invalidate(); base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { _down = false; Invalidate(); base.OnMouseUp(e); }

    // Height logical design px mein set hoti hai (52/48/32);
    // AutoSize row ko asal DPI wali height chahiye warna 150%
    // par button chhota aur text kata lagta hai (v0.8.1).
    // ScaleControl ke baad Height pehle se physical hai, is
    // liye dono mein se bari value li jati hai.
    public override Size GetPreferredSize(Size proposedSize)
    {
        var scale = Theme.Scale(this);
        var logical = Height <= 64 ? Height : Height / scale;
        var height = Math.Max(Height,
            (int)Math.Ceiling(logical * scale));
        height = Math.Max(height,
            UiLayout.MinTextHeightPx(Font.Size, scale,
                padLogical: 14));
        if (WrapText && Text.Length > 0)
        {
            // Wrap wali height asal naap se: jitni lines
            // chahiyein utni jagah, 150% par bhi kata nahi.
            var w = proposedSize.Width > 0
                ? proposedSize.Width : Width;
            var avail = Math.Max(60, w - Theme.Px(this, 56));
            var measured = TextRenderer.MeasureText(Text, Font,
                new Size(avail, int.MaxValue),
                TextFormatFlags.WordBreak);
            height = Math.Max(height,
                measured.Height + Theme.Px(this, 16));
        }
        // Proposed width na mile to purani (center wali) chauraai
        // wapas na do — wahi Settings modal mein card ko dayein
        // se kata karti thi. Hadd 360 logical.
        var prefW = proposedSize.Width > 0 ? proposedSize.Width
            : Math.Min(Width, Theme.Px(this, 360));
        return new Size(prefW, height);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        // Paint parent background first so rounded corners blend.
        Theme.Erase(g, this);
        var rect = new Rectangle(0, 0, Width - 1, Height - 1);
        // Button hierarchy: primary/success solid, secondary white+border,
        // danger light-red outline (secondary weight), ghost text-only.
        var (fill, ink, border) = Variant switch
        {
            "secondary" => (_hover ? Theme.SlateBg : Theme.CardBg, Theme.Ink,
                _hover ? Theme.Primary : Theme.CardBorder),
            "danger" => (_hover ? Theme.DangerBg : Theme.CardBg, Theme.Danger,
                Color.FromArgb(252, 165, 165)),
            "ghost" => (_hover ? Theme.SlateBg : Color.Transparent,
                Theme.Muted, Color.Transparent),
            "success" => (_down ? Color.FromArgb(21, 128, 61)
                : _hover ? Color.FromArgb(21, 128, 61) : Theme.Success,
                Color.White, Color.Transparent),
            _ => (_down ? Theme.PrimaryDark : _hover ? FillHover : Fill,
                Color.White, Color.Transparent),
        };
        // Disabled (STOP mode mein STOP button): saaf gray, koi
        // hover nahi — halat ek nazar mein samajh aaye.
        if (!Enabled)
        {
            fill = Color.FromArgb(226, 232, 246);
            ink = Color.FromArgb(148, 163, 184);
            border = Theme.CardBorder;
        }
        using var path = Theme.Rounded(rect, Radius);
        if (fill != Color.Transparent && Enabled &&
            Variant is "primary" or "success")
        {
            // v0.12.0 colourful: primary indigo->violet,
            // success green->teal gradient.
            var (gFrom, gTo) = Variant == "success"
                ? (Color.FromArgb(16, 185, 129),
                   Color.FromArgb(13, 148, 136))
                : (Theme.GradientFrom, Theme.GradientTo);
            if (_down) (gFrom, gTo) = (gTo, gFrom);
            using var brush = new LinearGradientBrush(rect,
                gFrom, gTo, LinearGradientMode.Horizontal);
            g.FillPath(brush, path);
        }
        else if (fill != Color.Transparent)
            using (var brush = new SolidBrush(fill)) g.FillPath(brush, path);
        if (border != Color.Transparent)
            using (var pen = new Pen(border, 1.2f)) g.DrawPath(pen, path);
        ForeColor = ink;
        var textRect = rect;
        if (WrapText)
        {
            // v0.13.1 GPU naam: icon bayein, text baqi poori
            // chaudi jagah mein wrap — "Intel(R) UH" kata
            // wala masla jad se khatam.
            var sc2 = Theme.Scale(this);
            var pad = Theme.Px(this, 12);
            var left = pad;
            if (IconKind is not null)
            {
                var iconSize2 = (float)(22 * sc2);
                Icons.Draw(g, IconKind,
                    new RectangleF(pad,
                        (Height - iconSize2) / 2f,
                        iconSize2, iconSize2), ink,
                    (float)(2 * sc2));
                left += (int)iconSize2 + Theme.Px(this, 8);
            }
            textRect = new Rectangle(left, 0,
                Math.Max(40, Width - left - pad), Height);
            TextRenderer.DrawText(g, Text, Font, textRect, ink,
                TextFormatFlags.HorizontalCenter |
                TextFormatFlags.VerticalCenter |
                TextFormatFlags.WordBreak);
            return;
        }
        if (IconKind is not null)
        {
            // Icon + text ek group ban kar darmiyan mein (v0.9.4
            // video: icon bayein, text dayein dhakela hua tha).
            var sc = Theme.Scale(this);
            var iconSize = (float)(IconSize * sc);
            var tw = Text.Length == 0 ? 0
                : TextRenderer.MeasureText(Text, Font).Width;
            var gap = tw > 0 ? Theme.Px(this, 7) : 0;
            var groupW = (int)iconSize + gap + tw;
            var ix = Math.Max(Theme.Px(this, 6),
                (Width - groupW) / 2);
            Icons.Draw(g, IconKind,
                new RectangleF(ix, (Height - iconSize) / 2f,
                    iconSize, iconSize), ink, (float)(2 * sc));
            // Text rect button ke andar hi rahe — group chaura ho
            // to ellipsis, dayein se kata kabhi nahi.
            var textX = ix + (int)iconSize + gap;
            textRect = new Rectangle(textX, 0,
                Math.Max(10, Math.Min(tw + Theme.Px(this, 4),
                    Width - textX - Theme.Px(this, 6))), Height);
        }
        TextRenderer.DrawText(g, Text, Font, textRect, ink,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
            TextFormatFlags.EndEllipsis);
    }
}

/// <summary>Har page ke upar halka soft hero card (v0.6.9 Muse-jaisa:
/// cream satah, naram border/saaya, terracotta icon tile, ink title,
/// muted subtitle — rang-daar gradient khatam).</summary>
internal sealed class PageHero : Panel
{
    private readonly string _icon;
    private readonly string _title, _subtitle;
    private readonly Color _from, _to;

    public PageHero(string icon, Color from, Color to, string title,
        string subtitle)
    {
        _icon = icon;
        _from = from; _to = to;
        _title = title; _subtitle = subtitle;
        Height = UiLayout.PageHeroHeight;
        Margin = new Padding(0, 0, 0, 16);
        DoubleBuffered = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Opaque, true);
    }

    public override Size GetPreferredSize(Size proposedSize) =>
        new(proposedSize.Width > 0 ? proposedSize.Width
                : Math.Min(Width, Theme.Px(this, 640)),
            Math.Max(Height, Theme.Px(this, UiLayout.PageHeroHeight)));

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        Theme.Erase(g, this);
        var shadow = new Rectangle(0, 3, Width - 1, Height - 3);
        using (var sp = Theme.Rounded(shadow, UiLayout.CardRadius))
        using (var sb = new SolidBrush(Color.FromArgb(16, 22, 33, 58)))
            g.FillPath(sb, sp);
        var rect = new Rectangle(0, 0, Width - 2, Height - 4);
        using var path = Theme.Rounded(rect, UiLayout.CardRadius);
        // v0.12.0: har page ka apna rang-daar gradient hero
        // (pehle from/to istemal hi nahi hota tha, sab pheeka tha).
        using (var brush = new LinearGradientBrush(rect,
                   _from, _to, LinearGradientMode.Horizontal))
            g.FillPath(brush, path);
        var scale = DeviceDpi / 96f;
        var tileSize = (int)(UiLayout.PageHeroIconTile * scale);
        var tile = new Rectangle((int)(20 * scale),
            (Height - tileSize) / 2, tileSize, tileSize);
        using (var tp = Theme.Rounded(tile, 14))
        using (var tb = new SolidBrush(Color.FromArgb(64, 255, 255, 255)))
            g.FillPath(tb, tp);
        Icons.Draw(g, _icon,
            new RectangleF(tile.X + 11 * scale, tile.Y + 11 * scale,
                26 * scale, 26 * scale),
            Color.White, 2.1f * scale);
        var titleFont = Theme.Font(16f, FontStyle.Bold);
        var subFont = Theme.Font(10f);
        TextRenderer.DrawText(g, _title, titleFont,
            new Rectangle((int)(82 * scale), (int)(10 * scale),
                Math.Max(40, Width - (int)(102 * scale)),
                UiLayout.MinTextHeightPx(16, scale)), Color.White,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
            TextFormatFlags.EndEllipsis);
        TextRenderer.DrawText(g, _subtitle, subFont,
            new Rectangle((int)(82 * scale),
                (int)(10 * scale) + UiLayout.MinTextHeightPx(16, scale),
                Math.Max(40, Width - (int)(102 * scale)),
                UiLayout.MinTextHeightPx(10, scale)),
            Color.FromArgb(230, 255, 255, 255),
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
            TextFormatFlags.EndEllipsis);
        base.OnPaint(e);
    }
}

/// <summary>White rounded card with soft border; hosts one section's controls.</summary>
internal sealed class CardPanel : Panel
{
    /// <summary>Bayein kinare ki rang-daar patti (card header icon ke rang mein).</summary>
    public Color Accent { get; set; } = Theme.Primary;

    public CardPanel()
    {
        BackColor = Theme.CardBg;
        Padding = new Padding(UiLayout.CardPadding);
        Margin = new Padding(0, 0, 0, 16);
        DoubleBuffered = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Opaque, true);
    }

    public override Size GetPreferredSize(Size proposedSize)
    {
        var pad = Math.Max(Padding.Left,
            Theme.Px(this, UiLayout.CardPadding));
        var width = proposedSize.Width > 0 ? proposedSize.Width
            : Math.Min(Width, Theme.Px(this, 640));
        if (Controls.Count == 0) return new Size(width, pad * 2);
        var inner = Controls[0].GetPreferredSize(
            new Size(Math.Max(40, width - pad * 2), 0));
        return new Size(width, inner.Height + pad * 2);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        Theme.Erase(g, this);
        var shadow = new Rectangle(0, 3, Width - 1, Height - 3);
        using (var sp = Theme.Rounded(shadow, UiLayout.CardRadius))
        using (var sb = new SolidBrush(Color.FromArgb(16, 22, 33, 58)))
            g.FillPath(sb, sp);
        var rect = new Rectangle(0, 0, Width - 2, Height - 4);
        using var path = Theme.Rounded(rect, UiLayout.CardRadius);
        using (var brush = new SolidBrush(Theme.CardBg)) g.FillPath(brush, path);
        using var pen = new Pen(Theme.CardBorder, 1f);
        g.DrawPath(pen, path);
        // area E colourful: bayein kinare rang-daar accent patti
        // (har card ka apna rang), Home/Settings pheeke nahi.
        var sc = Theme.Scale(this);
        var bar = new Rectangle(Theme.Px(this, 2),
            Theme.Px(this, 16),
            Math.Max(3, Theme.Px(this, UiLayout.CardAccentWidth)),
            Math.Max(10, Height - Theme.Px(this, 36)));
        using (var bp = Theme.Rounded(bar, bar.Width / 2))
        using (var bb = new SolidBrush(Accent)) g.FillPath(bb, bp);
        base.OnPaint(e);
    }
}

/// <summary>Status pill chip (Pair / Relay / Login / STOP) in the header.</summary>
internal sealed class ChipLabel : Label
{
    public Color ChipFill { get; set; } = Color.FromArgb(226, 232, 240);
    public Color ChipInk { get; set; } = Theme.Ink;

    public ChipLabel()
    {
        AutoSize = false;
        Font = Theme.Font(9.5f, FontStyle.Bold);
        TextAlign = ContentAlignment.MiddleCenter;
        BackColor = Theme.ContentBg;
        Margin = new Padding(0, 0, 8, 0);
        DoubleBuffered = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Opaque, true);
    }

    private string _stateKey = "";

    public void SetState(string text, bool ok, bool bad = false)
    {
        // Sirf asal tabdeeli par paint/layout (v0.6.0): refresh
        // timer har 3 second wahi halat dobara likh kar screen
        // ko hilata tha.
        var key = text + "|" + ok + "|" + bad;
        if (key == _stateKey) return;
        _stateKey = key;
        Text = text;
        ChipFill = bad ? Color.FromArgb(254, 226, 226)
            : ok ? Color.FromArgb(220, 252, 231)
            : Theme.SlateBg;
        ChipInk = bad ? Color.FromArgb(153, 27, 27)
            : ok ? Color.FromArgb(22, 101, 52) : Theme.Muted;
        var scale = DeviceDpi / 96f;
        Width = TextRenderer.MeasureText(text, Font).Width +
            (int)(38 * scale);
        Height = UiLayout.MinTextHeightPx(9.5, scale, padLogical: 12);
        Invalidate();
    }

    public override Size GetPreferredSize(Size proposedSize)
    {
        var scale = DeviceDpi / 96f;
        return new Size(
            TextRenderer.MeasureText(Text, Font).Width +
                (int)(38 * scale),
            UiLayout.MinTextHeightPx(9.5, scale, padLogical: 12));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        Theme.Erase(g, this);
        var rect = new Rectangle(0, 0, Width - 1, Height - 1);
        using var path = Theme.Rounded(rect, Height / 2);
        using (var brush = new SolidBrush(ChipFill)) g.FillPath(brush, path);
        var sc = DeviceDpi / 96f;
        using (var dot = new SolidBrush(ChipInk))
            g.FillEllipse(dot, 11 * sc, (Height - 7 * sc) / 2f,
                7 * sc, 7 * sc);
        TextRenderer.DrawText(g, Text, Font,
            new Rectangle((int)(20 * (DeviceDpi / 96f)), 0,
                Width - (int)(26 * (DeviceDpi / 96f)), Height), ChipInk,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
    }
}

/// <summary>Sidebar navigation item with icon glyph + label, selected state.</summary>
internal sealed class NavButton : Button
{
    public string SectionId { get; }
    public string IconKind { get; }
    public bool Selected { get; set; }
    /// <summary>v0.3.2 icon-only sidebar: sirf icon center mein,
    /// label tooltip/accessible name mein rehta hai.</summary>
    public bool Compact { get; set; }
    private bool _hover;

    public NavButton(string sectionId, string iconKind, string label)
    {
        SectionId = sectionId;
        IconKind = iconKind;
        Text = label;
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        BackColor = Theme.SidebarTop;
        ForeColor = Theme.Ink;
        Font = Theme.Font(10.5f);
        Height = UiLayout.NavItemHeight;
        Cursor = Cursors.Hand;
        Margin = new Padding(0, 2, 0, 2);
        UseVisualStyleBackColor = false;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Opaque, true);
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

    public override Size GetPreferredSize(Size proposedSize) =>
        new(proposedSize.Width > 0 ? proposedSize.Width
            : Math.Min(Width, Theme.Px(this, 260)), Height);

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        // Pehle poora erase sidebar gradient ke usi hisse se — warna
        // purana selected neela + dohra text reh jata hai (v0.3.0
        // user screenshot: saaray nav neelay, label overlap).
        var offsetY = Top + (Parent?.Top ?? 0);
        var sideH = Math.Max(Height,
            Parent?.Parent?.ClientSize.Height ?? Height);
        using (var grad = new LinearGradientBrush(
                   new Rectangle(0, -offsetY, Width, sideH),
                   Theme.SidebarTop, Theme.SidebarBottom,
                   LinearGradientMode.Vertical))
            g.FillRectangle(grad, ClientRectangle);
        var rect = new Rectangle(0, 0, Width - 1, Height - 1);
        if (Selected || _hover)
        {
            // Selected: safed gol pill + naram border (Muse sidebar);
            // hover: halki cream satah.
            using var path = Theme.Rounded(rect, 12);
            using var brush = new SolidBrush(Selected
                ? Theme.SlateBg : Color.FromArgb(70, 203, 213, 245));
            g.FillPath(brush, path);
            if (Selected)
                using (var pen = new Pen(Theme.CardBorder, 1f))
                    g.DrawPath(pen, path);
        }
        var ink = Selected ? Theme.Ink : Color.FromArgb(62, 74, 99);
        // Paint metrics DPI ke mutabik (physical px mein draw hota hai).
        var scale = DeviceDpi / 96f;
        var icon = UiLayout.NavIconSize * scale;
        if (Compact)
        {
            Icons.Draw(g, IconKind,
                new RectangleF((Width - icon) / 2f, (Height - icon) / 2f,
                    icon, icon), ink, 1.9f * scale);
            return;
        }
        Icons.Draw(g, IconKind,
            new RectangleF(16 * scale, (Height - icon) / 2f, icon, icon),
            ink, 1.9f * scale);
        TextRenderer.DrawText(g, Text, Font,
            new Rectangle((int)(48 * scale), 0,
                Width - (int)(56 * scale), Height), ink,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
            TextFormatFlags.EndEllipsis);
    }
}

/// <summary>v0.9.0 Muse web icon rail button: patli rail mein
/// sirf icon, chuna hua halki cream gol satah mein, hover halka.
/// Label tooltip/accessible name mein rehta hai.</summary>
internal sealed class RailButton : Button
{
    public string RailId { get; }
    public string IconKind { get; set; }
    public bool Selected { get; set; }
    public Color? IconColor { get; set; }
    /// <summary>Icon ke neeche chhota label (Chats/Home/Settings)
    /// — sirf tooltip par bharosa nahi (area E saboot).</summary>
    public string ShortLabel { get; set; } = "";
    /// <summary>Sirf rail par gradient erase; header/modal ke
    /// back/close button saada satah par rehte hain.</summary>
    public bool GradientBackground { get; set; }
    private bool _hover;

    public RailButton(string railId, string iconKind, string label,
        string shortLabel = "")
    {
        RailId = railId;
        IconKind = iconKind;
        ShortLabel = shortLabel;
        AccessibleName = label;
        Text = "";
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        BackColor = Theme.ContentBg;
        ForeColor = Theme.Ink;
        Cursor = Cursors.Hand;
        Margin = new Padding(0, 3, 0, 3);
        UseVisualStyleBackColor = false;
        SetStyle(ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.UserPaint | ControlStyles.ResizeRedraw |
            ControlStyles.Opaque, true);
    }

    protected override void OnMouseEnter(EventArgs e)
    { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e)
    { _hover = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        if (GradientBackground)
        {
            // Rail ka halka indigo->pink gradient, button apne
            // hisse se erase kare taake patch na bane.
            var offsetY = Top + (Parent?.Top ?? 0);
            var railH = Math.Max(Height,
                Parent?.Parent?.ClientSize.Height ?? Height);
            using var grad = new LinearGradientBrush(
                new Rectangle(0, -offsetY, Math.Max(1, Width),
                    railH),
                Theme.SidebarTop, Theme.SidebarBottom,
                LinearGradientMode.Vertical);
            g.FillRectangle(grad, ClientRectangle);
        }
        else
            Theme.Erase(g, this);
        var sc = Theme.Scale(this);
        if (Selected || _hover)
        {
            var rect = new Rectangle(1, 1, Width - 3, Height - 3);
            using var path = Theme.Rounded(rect,
                Theme.Px(this, 14));
            using var brush = new SolidBrush(Selected
                ? Theme.CardBg
                : Color.FromArgb(120, 255, 255, 255));
            g.FillPath(brush, path);
            if (Selected)
                using (var pen = new Pen(Theme.Primary,
                           (float)(1.4 * sc)))
                    g.DrawPath(pen, path);
        }
        var ink = IconColor ?? (Selected ? Theme.Primary
            : Color.FromArgb(62, 74, 99));
        var icon = (float)(UiLayout.RailIconSize * sc);
        var hasLabel = ShortLabel.Length > 0 &&
            Height >= Theme.Px(this, 40);
        var iconY = hasLabel
            ? Theme.Px(this, 5)
            : (Height - icon) / 2f;
        Icons.Draw(g, IconKind,
            new RectangleF((Width - icon) / 2f, iconY, icon, icon),
            ink, (float)(1.9 * sc));
        if (hasLabel)
            TextRenderer.DrawText(g, ShortLabel,
                Theme.Font((float)UiLayout.RailLabelPt,
                    Selected ? FontStyle.Bold : FontStyle.Regular),
                new Rectangle(0, Theme.Px(this, 5) + (int)icon,
                    Width, Height - Theme.Px(this, 5) - (int)icon),
                Selected ? Theme.Ink
                    : Color.FromArgb(62, 74, 99),
                TextFormatFlags.HorizontalCenter |
                TextFormatFlags.VerticalCenter |
                TextFormatFlags.EndEllipsis);
    }
}

/// <summary>v0.9.0 Settings modal ki bayein list row: icon +
/// naam, chuni hui neelay kinare wali gol satah mein (Muse web
/// settings jaisi), hover halka.</summary>
internal sealed class SettingsMenuButton : Button
{
    public string MenuId { get; }
    private readonly string _iconKind;
    public bool Selected { get; set; }
    private bool _hover;

    public SettingsMenuButton(string menuId, string iconKind,
        string label)
    {
        MenuId = menuId;
        _iconKind = iconKind;
        Text = label;
        AccessibleName = label;
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        BackColor = Theme.CardBg;
        ForeColor = Theme.Ink;
        Font = Theme.Font(10.5f);
        Cursor = Cursors.Hand;
        Margin = new Padding(0, 2, 0, 2);
        UseVisualStyleBackColor = false;
        SetStyle(ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.UserPaint | ControlStyles.ResizeRedraw |
            ControlStyles.Opaque, true);
    }

    protected override void OnMouseEnter(EventArgs e)
    { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e)
    { _hover = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        Theme.Erase(g, this);
        var sc = Theme.Scale(this);
        if (Selected || _hover)
        {
            var rect = new Rectangle(1, 1, Width - 3, Height - 3);
            using var path = Theme.Rounded(rect,
                (int)(12 * sc));
            using var brush = new SolidBrush(Selected
                ? Theme.PrimaryBg
                : Color.FromArgb(90, 203, 213, 245));
            g.FillPath(brush, path);
            if (Selected)
                using (var pen = new Pen(
                           Color.FromArgb(79, 70, 229),
                           (float)(1.4 * sc)))
                    g.DrawPath(pen, path);
        }
        var icon = (float)(20 * sc);
        Icons.Draw(g, _iconKind,
            new RectangleF((float)(14 * sc), (Height - icon) / 2f,
                icon, icon),
            Selected ? Theme.Ink : Color.FromArgb(62, 74, 99),
            (float)(1.8 * sc));
        TextRenderer.DrawText(g, Text, Font,
            new Rectangle((int)(44 * sc), 0,
                Math.Max(10, Width - (int)(52 * sc)), Height),
            Theme.Ink,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
            TextFormatFlags.EndEllipsis);
    }
}

/// <summary>v0.8.0 Muse sidebar chat row: chat ka naam ek saaf
/// gol row mein, chuni hui chat halki cream pill, hover halka.
/// Right-click menu MainForm lagata hai (rename/archive).</summary>
internal sealed class SidebarChatRow : Button
{
    public string ChatId { get; }
    public bool Selected { get; set; }
    private bool _hover;

    public SidebarChatRow(string chatId, string name, bool isMain)
    {
        ChatId = chatId;
        Text = isMain ? name + "  (main)" : name;
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        BackColor = Theme.SidebarTop;
        ForeColor = Theme.Ink;
        Font = Theme.Font(10.5f);
        Height = UiLayout.SidebarChatRowHeight;
        Cursor = Cursors.Hand;
        Margin = new Padding(0, 1, 0, 1);
        UseVisualStyleBackColor = false;
        SetStyle(ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint |
            ControlStyles.ResizeRedraw | ControlStyles.Opaque, true);
    }

    protected override void OnMouseEnter(EventArgs e)
    { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e)
    { _hover = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        Theme.Erase(g, this);
        if (Selected || _hover)
        {
            var rect = new Rectangle(0, 0, Width - 1, Height - 1);
            using var path = Theme.Rounded(rect, 10);
            using var brush = new SolidBrush(Selected
                ? Theme.SlateBg
                : Color.FromArgb(70, 203, 213, 245));
            g.FillPath(brush, path);
            if (Selected)
                using (var pen = new Pen(Theme.CardBorder, 1f))
                    g.DrawPath(pen, path);
        }
        var sc = DeviceDpi / 96f;
        Icons.Draw(g, "chats",
            new RectangleF(14 * sc, (Height - 16 * sc) / 2f,
                16 * sc, 16 * sc),
            Selected ? Theme.Primary : Theme.Muted, 1.8f * sc);
        TextRenderer.DrawText(g, Text, Font,
            new Rectangle((int)(40 * sc), 0,
                Math.Max(10, Width - (int)(48 * sc)), Height),
            Selected ? Theme.Ink : Color.FromArgb(62, 74, 99),
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
            TextFormatFlags.EndEllipsis);
    }
}

/// <summary>
/// Label that wraps to the available width and sizes its height to fit —
/// the fix for text/buttons being cut off at the right edge.
/// </summary>
internal sealed class WrapLabel : Label
{
    private readonly float _fontSize;
    private readonly bool _bold;

    public WrapLabel(string text, float size = 10.5f, bool bold = false, bool muted = false)
    {
        _fontSize = size;
        _bold = bold;
        Text = text;
        Font = Theme.Font(size, bold ? FontStyle.Bold : FontStyle.Regular);
        ForeColor = muted ? Theme.Muted : Theme.Ink;
        BackColor = Theme.CardBg;
        AutoSize = false;
        Margin = new Padding(0, 0, 0, 8);
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Opaque, true);
    }

    // v0.10.6 jad: purani app mein shared font dispose honay ke
    // baad mojooda label ke paas wahi kharab font reh jata tha;
    // update banner naapte hi "Parameter is not valid" aa jata
    // tha. Naap fail ho to taaza font le kar khud dobara naapo.
    private Font FreshFont()
    {
        Font = Theme.Font(_fontSize,
            _bold ? FontStyle.Bold : FontStyle.Regular);
        return Font;
    }

    private Size Measure(int width)
    {
        try
        {
            return TextRenderer.MeasureText(Text, Font,
                new Size(width, int.MaxValue),
                TextFormatFlags.WordBreak |
                TextFormatFlags.TextBoxControl);
        }
        catch (Exception ex) when (ex is ArgumentException
            or ObjectDisposedException)
        {
            return TextRenderer.MeasureText(Text, FreshFont(),
                new Size(width, int.MaxValue),
                TextFormatFlags.WordBreak |
                TextFormatFlags.TextBoxControl);
        }
    }

    private int SafeFontHeight()
    {
        try { return Font.Height; }
        catch (Exception ex) when (ex is ArgumentException
            or ObjectDisposedException)
        {
            return FreshFont().Height;
        }
    }

    public void FitWidth(int width)
    {
        if (width <= 40) return;
        Width = width;
        var measured = Measure(width);
        Height = Theme.LogicalFromMeasured(this,
                Math.Max(measured.Height, SafeFontHeight())) +
            Theme.Px(this, 10);
    }

    public override Size GetPreferredSize(Size proposedSize)
    {
        // Proposed na mile to purani chauri (center wali) width
        // wapas na do — Settings modal mein wahi card ko dayein
        // se kata karti thi. Hadd 520 logical.
        var width = proposedSize.Width > 40 ? proposedSize.Width
            : Width > 40
                ? Math.Min(Width, Theme.Px(this, 520)) : 320;
        var measured = Measure(width);
        return new Size(width,
            Theme.LogicalFromMeasured(this,
                Math.Max(measured.Height, SafeFontHeight())) +
            Theme.Px(this, 10));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Theme.Erase(e.Graphics, this);
        try
        {
            TextRenderer.DrawText(e.Graphics, Text, Font,
                ClientRectangle, ForeColor,
                TextFormatFlags.WordBreak |
                TextFormatFlags.TextBoxControl |
                TextFormatFlags.Top | TextFormatFlags.Left);
        }
        catch (Exception ex) when (ex is ArgumentException
            or ObjectDisposedException)
        {
            TextRenderer.DrawText(e.Graphics, Text, FreshFont(),
                ClientRectangle, ForeColor,
                TextFormatFlags.WordBreak |
                TextFormatFlags.TextBoxControl |
                TextFormatFlags.Top | TextFormatFlags.Left);
        }
    }
}

/// <summary>Home quick-action card button: icon + title + subtitle,
/// white card look, hover border (TeamViewer-clean, uncrowded).</summary>
internal sealed class ActionCardButton : Button
{
    public string IconKind { get; set; } = "home";
    public string Subtitle { get; set; } = "";
    private bool _hover, _down;

    public ActionCardButton()
    {
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        BackColor = Theme.CardBg;
        Height = UiLayout.QuickActionCardHeight;
        Cursor = Cursors.Hand;
        Margin = new Padding(0, 0, 12, 12);
        UseVisualStyleBackColor = false;
        Font = Theme.Font(12f, FontStyle.Bold);
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Opaque, true);
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; _down = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { _down = true; Invalidate(); base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { _down = false; Invalidate(); base.OnMouseUp(e); }

    public override Size GetPreferredSize(Size proposedSize) =>
        new(proposedSize.Width > 0 ? proposedSize.Width
                : Math.Min(Width, Theme.Px(this, 420)),
            Math.Max(Height, Theme.Px(this,
                UiLayout.QuickActionCardHeight)));

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        Theme.Erase(g, this);
        var rect = new Rectangle(0, 0, Width - 2, Height - 2);
        using var path = Theme.Rounded(rect, UiLayout.CardRadius);
        using (var brush = new SolidBrush(!Enabled
                   ? Theme.SlateBg
                   : _down ? Theme.PrimaryBg : Theme.CardBg))
            g.FillPath(brush, path);
        using (var pen = new Pen(_hover && Enabled ? Theme.Primary : Theme.CardBorder,
                   _hover && Enabled ? 2f : 1f))
            g.DrawPath(pen, path);
        // Icon in a soft blue disc, title + subtitle to its right.
        var sc = DeviceDpi / 96f;
        var discSize = (int)(44 * sc);
        var disc = new Rectangle((int)(16 * sc),
            (Height - discSize) / 2, discSize, discSize);
        using (var b = new SolidBrush(Theme.PrimaryBg))
            g.FillEllipse(b, disc);
        Icons.Draw(g, IconKind,
            new RectangleF(disc.X + 12 * sc, disc.Y + 12 * sc,
                24 * sc, 24 * sc), Theme.Primary, 1.9f * sc);
        var ink = Enabled ? Theme.Ink : Theme.Muted;
        var titleH = UiLayout.MinTextHeightPx(12, sc);
        var subH = UiLayout.MinTextHeightPx(10, sc);
        var textTop = Math.Max(0, (Height - titleH - subH) / 2);
        TextRenderer.DrawText(g, Text, Font,
            new Rectangle((int)(80 * sc), textTop,
                Width - (int)(92 * sc), titleH), ink,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
            TextFormatFlags.EndEllipsis);
        TextRenderer.DrawText(g, Subtitle, Theme.Font(10f),
            new Rectangle((int)(80 * sc), textTop + titleH,
                Width - (int)(92 * sc), subH), Theme.Muted,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
            TextFormatFlags.EndEllipsis);
    }
}

/// <summary>One live step row: state disc (check/alert/clock) + plain
/// words + time, with a connecting line (desktop-agent step list).</summary>
internal sealed class StepRow : Panel
{
    public string StepText { get; set; } = "";
    public string TimeText { get; set; } = "";
    public bool Ok { get; set; } = true;
    public bool IsLast { get; set; }

    public StepRow()
    {
        Height = UiLayout.StepRowHeight;
        BackColor = Theme.CardBg;
        Margin = new Padding(0);
        DoubleBuffered = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Opaque, true);
    }

    public override Size GetPreferredSize(Size proposedSize) =>
        new(proposedSize.Width > 0 ? proposedSize.Width
                : Math.Min(Width, Theme.Px(this, 640)),
            Math.Max(Height, Theme.Px(this, UiLayout.StepRowHeight)));

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        Theme.Erase(g, this);
        var sc = Theme.Scale(this);
        int Px(double v) => (int)Math.Ceiling(v * sc);
        if (!IsLast)
            using (var pen = new Pen(Theme.CardBorder, (float)(2 * sc)))
                g.DrawLine(pen, Px(13), Px(32), Px(13), Height);
        var disc = new Rectangle(Px(2), Px(8), Px(22), Px(22));
        using (var b = new SolidBrush(Ok
                   ? Color.FromArgb(220, 252, 231)
                   : Color.FromArgb(254, 226, 226)))
            g.FillEllipse(b, disc);
        Icons.Draw(g, Ok ? "check" : "alert",
            new RectangleF((float)(6 * sc), (float)(12 * sc),
                (float)(14 * sc), (float)(14 * sc)),
            Ok ? Theme.Success : Theme.Danger, (float)(2.2 * sc));
        TextRenderer.DrawText(g, StepText, Theme.Font(11f),
            new Rectangle(Px(36), 0,
                Math.Max(Px(60), Width - Px(130)), Height), Theme.Ink,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
            TextFormatFlags.EndEllipsis);
        TextRenderer.DrawText(g, TimeText, Theme.Font(9.5f),
            new Rectangle(Width - Px(88), 0, Px(84), Height), Theme.Muted,
            TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
    }
}

/// <summary>Chat message bubble: user right (blue), assistant left
/// (white/gray), rounded, wraps, height fits text at set width.</summary>
internal sealed class ChatBubble : Panel
{
    public string Role { get; }
    public string MessageText { get; }
    public string TimeText { get; }

    public ChatBubble(string role, string text, string timeText)
    {
        Role = role;
        MessageText = text;
        TimeText = timeText;
        BackColor = Theme.CardBg;
        Margin = new Padding(0, 0, 0, 10);
        DoubleBuffered = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Opaque, true);
    }

    public void FitWidth(int hostWidth)
    {
        var sc = Theme.Scale(this);
        int Px(double v) => (int)Math.Ceiling(v * sc);
        var maxBubble = Math.Max(Px(200),
            hostWidth * UiLayout.BubbleMaxWidthPercent / 100);
        var measured = TextRenderer.MeasureText(MessageText, Theme.Font(11f),
            new Size(maxBubble - Px(32), int.MaxValue),
            TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl);
        var bubbleW = Math.Min(maxBubble,
            Math.Max(Px(140), measured.Width + Px(32)));
        Width = hostWidth;
        // Text + waqt wali line + padding, sab scale ke saath —
        // tang column mein bubble kata nahi karega.
        Height = measured.Height +
            UiLayout.MinTextHeightPx(8.5, sc) + Px(18);
        _bubble = new Rectangle(
            UiLayout.BubbleOnRight(Role) ? hostWidth - bubbleW : 0,
            0, bubbleW, Height - 2);
        Invalidate();
    }

    private Rectangle _bubble;

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        Theme.Erase(g, this);
        if (_bubble.Width <= 0) return;
        var mine = UiLayout.BubbleOnRight(Role);
        using var path = Theme.Rounded(_bubble, UiLayout.BubbleRadius);
        // Muse-jaisa: user bubble naram cream dayein, assistant
        // safed + naram border bayein, dono par ink text.
        using (var brush = new SolidBrush(mine
                   ? Theme.SlateBg : Theme.CardBg))
            g.FillPath(brush, path);
        if (!mine)
            using (var pen = new Pen(Theme.CardBorder))
                g.DrawPath(pen, path);
        var ink = Theme.Ink;
        var sc = Theme.Scale(this);
        int Px(double v) => (int)Math.Ceiling(v * sc);
        var timeH = UiLayout.MinTextHeightPx(8.5, sc);
        TextRenderer.DrawText(g, MessageText, Theme.Font(11f),
            new Rectangle(_bubble.X + Px(16), Px(10),
                _bubble.Width - Px(32),
                _bubble.Height - timeH - Px(14)), ink,
            TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl |
            TextFormatFlags.Top | TextFormatFlags.Left);
        TextRenderer.DrawText(g, TimeText, Theme.Font(8.5f),
            new Rectangle(_bubble.X + Px(16), _bubble.Bottom - timeH - Px(4),
                _bubble.Width - Px(32), timeH),
            Theme.Muted,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
    }
}

/// <summary>Status tile: colored icon tile + chhota label + bold value +
/// rang wala dot. Health/Security/Login pages ki upar wali row.
/// Detail/UserAction set hon to tile Khyal dashboard wali bari tile
/// ban jati hai: value + tafseel + "Aap ko:" wali line, kuch kata nahi.</summary>
internal sealed class StatusTile : Panel
{
    public string IconKind { get; set; } = "info";
    public string TileLabel { get; set; } = "";
    public string Value { get; set; } = "Maloom nahi";
    public string Detail { get; set; } = "";
    public string UserAction { get; set; } = "";
    /// <summary>ok (hara) | warn (peela) | bad (laal) |
    /// unknown (gray, maloom nahi) | neutral</summary>
    public string State { get; set; } = "neutral";

    public StatusTile()
    {
        Height = UiLayout.StatusTileHeight;
        BackColor = Theme.ContentBg;
        Margin = new Padding(0, 0, 12, 12);
        DoubleBuffered = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Opaque, true);
    }

    public void Set(string value, string state, string detail = "",
        string userAction = "")
    {
        // Khali/"—" kabhi nahi: saaf "Maloom nahi" (v0.5.1 video).
        var nextValue = UiLayout.TileValueOrUnknown(value);
        var nextState = nextValue == "Maloom nahi" && state == "neutral"
            ? "unknown" : state;
        // Sirf asal tabdeeli par paint (v0.6.0 refresh rule).
        if (nextValue == Value && nextState == State &&
            detail == Detail && userAction == UserAction)
            return;
        Value = nextValue;
        State = nextState;
        Detail = detail; UserAction = userAction;
        Invalidate();
    }

    public override Size GetPreferredSize(Size proposedSize)
    {
        var logical = Detail.Length > 0 || UserAction.Length > 0
            ? UiLayout.CareTileHeight : UiLayout.StatusTileHeight;
        return new Size(
            proposedSize.Width > 0 ? proposedSize.Width
                : Math.Min(Width, Theme.Px(this, 320)),
            Math.Max(Height, Theme.Px(this, logical)));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        Theme.Erase(g, this);
        var (tileBg, ink) = State switch
        {
            "ok" => (Theme.SuccessBg, Theme.Success),
            "bad" => (Theme.DangerBg, Theme.Danger),
            "warn" => (Theme.AmberBg, Theme.Amber),
            // Maloom nahi: gray, koi jhoota rang nahi.
            "unknown" => (Theme.SlateBg, Theme.Muted),
            _ => (Theme.PrimaryBg, Theme.Primary),
        };
        var rect = new Rectangle(0, 0, Width - 2, Height - 2);
        using var path = Theme.Rounded(rect, UiLayout.CardRadius);
        using (var brush = new SolidBrush(Theme.CardBg)) g.FillPath(brush, path);
        using (var pen = new Pen(Theme.CardBorder)) g.DrawPath(pen, path);
        var sc = DeviceDpi / 96f;
        // Upar halat-rang ki patti: tile pheeka/khali nahi lagta.
        using (var ab = new SolidBrush(ink))
            g.FillRectangle(ab, (int)(14 * sc), 0,
                Math.Max(10, Width - (int)(30 * sc)),
                Math.Max(2, (int)(4 * sc)));
        var tile = new Rectangle((int)(12 * sc), (int)(12 * sc),
            (int)(36 * sc), (int)(36 * sc));
        using (var tp = Theme.Rounded(tile, 11))
        using (var tb = new SolidBrush(tileBg)) g.FillPath(tb, tp);
        Icons.Draw(g, IconKind, new RectangleF(19 * sc, 19 * sc,
            22 * sc, 22 * sc), ink, 1.9f * sc);
        TextRenderer.DrawText(g, TileLabel.ToUpperInvariant(),
            Theme.Font(8.5f, FontStyle.Bold),
            new Rectangle((int)(58 * sc), (int)(10 * sc),
                Math.Max(30, Width - (int)(70 * sc)),
                UiLayout.MinTextHeightPx(8.5, sc)), Theme.Muted,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
            TextFormatFlags.EndEllipsis);
        using var dot = new SolidBrush(ink);
        if (Detail.Length == 0 && UserAction.Length == 0)
        {
            TextRenderer.DrawText(g, Value, Theme.Font(13f, FontStyle.Bold),
                new Rectangle((int)(58 * sc),
                    (int)(10 * sc) + UiLayout.MinTextHeightPx(8.5, sc),
                    Math.Max(30, Width - (int)(84 * sc)),
                    UiLayout.MinTextHeightPx(13, sc)), Theme.Ink,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
                TextFormatFlags.WordBreak |
                TextFormatFlags.EndEllipsis);
            // Halat dot value ke saath dayein — neeche khali
            // jagah mein akela dot nahi (Health saboot).
            g.FillEllipse(dot, Width - 24 * sc, 16 * sc,
                9 * sc, 9 * sc);
            return;
        }
        // Khyal wali bari tile: dot upar dayein, value poori chauraai
        // mein wrap, phir tafseel, phir "Aap ko:" line. Height
        // MainForm 224 rakhta hai taake tang tile par bhi kuch na kate.
        g.FillEllipse(dot, Width - 26 * sc, 20 * sc, 9 * sc, 9 * sc);
        var textW = Width - (int)(32 * sc);
        var valueH = UiLayout.MinTextHeightPx(13, sc, lines: 2);
        var detailH = UiLayout.MinTextHeightPx(9.5, sc, lines: UiLayout.TileDetailLines);
        TextRenderer.DrawText(g, Value, Theme.Font(13f, FontStyle.Bold),
            new Rectangle((int)(16 * sc), (int)(UiLayout.TileTextTop * sc), textW,
                valueH), Theme.Ink,
            TextFormatFlags.Left | TextFormatFlags.Top |
            TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis);
        if (Detail.Length > 0)
            TextRenderer.DrawText(g, Detail, Theme.Font(9.5f),
                new Rectangle((int)(16 * sc),
                    (int)(UiLayout.TileTextTop * sc) + valueH + (int)(4 * sc), textW,
                    detailH), Theme.Muted,
                TextFormatFlags.Left | TextFormatFlags.Top |
                TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis);
        if (UserAction.Length > 0)
            TextRenderer.DrawText(g, "Aap ko: " + UserAction,
                Theme.Font(9.5f, FontStyle.Bold),
                new Rectangle((int)(16 * sc),
                    (int)(UiLayout.TileTextTop * sc) + valueH + detailH + (int)(8 * sc),
                    textW, UiLayout.MinTextHeightPx(9.5, sc, lines: 2)),
                ink,
                TextFormatFlags.Left | TextFormatFlags.Top |
                TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis);
    }
}


/// <summary>v0.7.6 live metric card (Home): har cheez ka apna gol
/// card — upar icon tile + naam + halat dot, darmiyan bara number,
/// neeche tafseel aur apna chhota graph (naram bhara hua). Rang
/// sirf halat par: normal hara, dhyan peela, zyada laal, maloom
/// nahi gray. Ek laal line + uljha graph (v0.7.5) khatam.</summary>
internal sealed class LiveMetricCard : Panel
{
    public string IconKind { get; set; } = "health";
    public string MetricLabel { get; set; } = "";
    public string Value { get; set; } = "—";
    public string Detail { get; set; } = "";
    /// <summary>ok | warn | bad | unknown</summary>
    public string State { get; set; } = "unknown";
    private List<double> _points = new();

    public LiveMetricCard()
    {
        Height = UiLayout.LiveMetricCardHeight;
        BackColor = Theme.CardBg;
        Margin = new Padding(0, 0, UiLayout.LiveMetricGap,
            UiLayout.LiveMetricGap);
        DoubleBuffered = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.UserPaint | ControlStyles.ResizeRedraw |
            ControlStyles.Opaque, true);
    }

    public void Set(string value, string detail, string state,
        IEnumerable<double> points)
    {
        var next = points.ToList();
        if (value == Value && detail == Detail &&
            state == State && next.SequenceEqual(_points)) return;
        Value = value; Detail = detail; State = state;
        _points = next;
        Invalidate();
    }

    public override Size GetPreferredSize(Size proposedSize) =>
        new(proposedSize.Width > 0 ? proposedSize.Width
                : Math.Min(Width, Theme.Px(this, 320)),
            Math.Max(Height,
                Theme.Px(this, UiLayout.LiveMetricCardHeight)));

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        Theme.Erase(g, this);
        var sc = DeviceDpi / 96f;
        int Px(double v) => (int)Math.Round(v * sc);
        var (tileBg, ink) = State switch
        {
            "ok" => (Theme.SuccessBg, Theme.Success),
            "warn" => (Theme.AmberBg, Theme.Amber),
            "bad" => (Theme.DangerBg, Theme.Danger),
            _ => (Theme.SlateBg, Theme.Muted),
        };
        // Gol card, naram border, halka saaya.
        var shadow = new Rectangle(0, Px(3), Width - Px(2),
            Height - Px(5));
        using (var sp = Theme.Rounded(shadow,
                   UiLayout.LiveMetricCardRadius))
        using (var sb = new SolidBrush(
                   Color.FromArgb(14, 22, 33, 58)))
            g.FillPath(sb, sp);
        var rect = new Rectangle(0, 0, Width - Px(2),
            Height - Px(6));
        using (var path = Theme.Rounded(rect,
                   UiLayout.LiveMetricCardRadius))
        {
            using (var brush = new SolidBrush(Theme.CardBg))
                g.FillPath(brush, path);
            using var pen = new Pen(Theme.CardBorder);
            g.DrawPath(pen, path);
        }
        var pad = Px(14);
        // Upar halat-rang patti + icon tile + naam + dot.
        using (var ab = new SolidBrush(ink))
            g.FillRectangle(ab, pad, 0,
                Math.Max(10, Width - pad * 2), Px(4));
        var tile = new Rectangle(pad, Px(12), Px(30), Px(30));
        using (var tp = Theme.Rounded(tile, Px(9)))
        using (var tb = new SolidBrush(tileBg)) g.FillPath(tb, tp);
        Icons.Draw(g, IconKind,
            new RectangleF(pad + Px(6), Px(18), Px(18), Px(18)),
            ink, 1.8f * sc);
        TextRenderer.DrawText(g,
            MetricLabel.ToUpperInvariant(),
            Theme.Font(8.5f, FontStyle.Bold),
            new Rectangle(pad + Px(38), Px(12),
                Math.Max(Px(30), Width - pad - Px(54)), Px(30)),
            Theme.Muted,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
            TextFormatFlags.EndEllipsis);
        using (var dot = new SolidBrush(ink))
            g.FillEllipse(dot, Width - pad - Px(10), Px(22),
                Px(9), Px(9));
        // Bara number (ink — rang dot/patti/graph par).
        var valueY = Px(42);
        var valueH = UiLayout.MinTextHeightPx(
            UiLayout.LiveMetricValuePt, sc);
        TextRenderer.DrawText(g, Value,
            Theme.Font(UiLayout.LiveMetricValuePt, FontStyle.Bold),
            new Rectangle(pad, valueY,
                Math.Max(Px(40), Width - pad * 2), valueH),
            Theme.Ink,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
            TextFormatFlags.EndEllipsis);
        // Tafseel do line tak wrap — "Sensor maloom nahi" GPU/
        // TEMP par kata nahi (area E saboot).
        if (Detail.Length > 0)
            TextRenderer.DrawText(g, Detail, Theme.Font(9f),
                new Rectangle(pad, valueY + valueH,
                    Math.Max(Px(40), Width - pad * 2),
                    UiLayout.MinTextHeightPx(9, sc, lines: 2)),
                Theme.Muted,
                TextFormatFlags.Left | TextFormatFlags.Top |
                TextFormatFlags.WordBreak |
                TextFormatFlags.EndEllipsis);
        // Neeche apna chhota graph: naram bhara + saaf line.
        var graph = new Rectangle(pad, Height - Px(26),
            Math.Max(Px(30), Width - pad * 2), Px(16));
        if (_points.Count >= 2)
        {
            var pts = _points.Select((v, i) => new PointF(
                graph.X + graph.Width * i /
                    (float)(_points.Count - 1),
                graph.Bottom - (float)(Math.Clamp(v, 0, 1) *
                    graph.Height))).ToArray();
            using (var fill = new GraphicsPath())
            {
                fill.AddLines(pts);
                fill.AddLine(pts[^1].X, graph.Bottom,
                    pts[0].X, graph.Bottom);
                fill.CloseFigure();
                using var fb = new SolidBrush(
                    Color.FromArgb(36, ink));
                g.FillPath(fb, fill);
            }
            using var linePen = new Pen(ink, 2f * sc)
            {
                StartCap = LineCap.Round,
                EndCap = LineCap.Round,
                LineJoin = LineJoin.Round,
            };
            g.DrawLines(linePen, pts);
            using var endDot = new SolidBrush(ink);
            g.FillEllipse(endDot, pts[^1].X - Px(3),
                pts[^1].Y - Px(3), Px(6), Px(6));
        }
        else
        {
            // Graph ke liye data aa raha hai: halki dotted line.
            using var pen = new Pen(Theme.CardBorder, 1.6f * sc)
            { DashStyle = DashStyle.Dot };
            g.DrawLine(pen, graph.X, graph.Bottom - Px(4),
                graph.Right, graph.Bottom - Px(4));
        }
    }
}

/// <summary>v0.7.6 Editing Mode band ki hui cheez ki saaf row:
/// naram satah, pause icon tile, naam + wajah, dayein "band hai"
/// chip. Text blob ki jagah khoobsurat rows.</summary>
internal sealed class ClosedAppRow : Panel
{
    public string AppName { get; set; } = "";
    public string Reason { get; set; } = "";

    public ClosedAppRow()
    {
        Height = UiLayout.ClosedAppRowHeight;
        BackColor = Theme.CardBg;
        Margin = new Padding(0, 0, 0, 8);
        Dock = DockStyle.Top;
        DoubleBuffered = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.UserPaint | ControlStyles.ResizeRedraw |
            ControlStyles.Opaque, true);
    }

    public override Size GetPreferredSize(Size proposedSize) =>
        new(proposedSize.Width > 0 ? proposedSize.Width
                : Math.Min(Width, Theme.Px(this, 640)),
            Math.Max(Height,
                Theme.Px(this, UiLayout.ClosedAppRowHeight)));

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        Theme.Erase(g, this);
        var sc = DeviceDpi / 96f;
        int Px(double v) => (int)Math.Round(v * sc);
        var rect = new Rectangle(0, 0, Width - 1, Height - 1);
        using (var path = Theme.Rounded(rect, 14))
        {
            using (var brush = new SolidBrush(Theme.SlateBg))
                g.FillPath(brush, path);
            using var pen = new Pen(Theme.CardBorder);
            g.DrawPath(pen, path);
        }
        var tile = new Rectangle(Px(12), (Height - Px(34)) / 2,
            Px(34), Px(34));
        using (var tp = Theme.Rounded(tile, Px(10)))
        using (var tb = new SolidBrush(Theme.AmberBg))
            g.FillPath(tb, tp);
        Icons.Draw(g, "pause",
            new RectangleF(Px(19), (Height - Px(20)) / 2f,
                Px(20), Px(20)), Theme.Amber, 1.8f * sc);
        var chipText = "band hai";
        var chipFont = Theme.Font(8.5f, FontStyle.Bold);
        var chipW = TextRenderer.MeasureText(chipText, chipFont)
            .Width + Px(26);
        var chip = new Rectangle(Width - Px(12) - chipW,
            (Height - Px(26)) / 2, chipW, Px(26));
        using (var cp = Theme.Rounded(chip, Px(13)))
        using (var cb = new SolidBrush(Theme.AmberBg))
            g.FillPath(cb, cp);
        TextRenderer.DrawText(g, chipText, chipFont, chip,
            Theme.Amber,
            TextFormatFlags.HorizontalCenter |
            TextFormatFlags.VerticalCenter);
        var textX = Px(58);
        var textW = Math.Max(Px(40), chip.X - textX - Px(10));
        TextRenderer.DrawText(g, AppName,
            Theme.Font(11f, FontStyle.Bold),
            new Rectangle(textX, Px(6), textW,
                UiLayout.MinTextHeightPx(11, sc)), Theme.Ink,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
            TextFormatFlags.EndEllipsis);
        if (Reason.Length > 0)
            TextRenderer.DrawText(g, Reason, Theme.Font(9f),
                new Rectangle(textX, Px(6) +
                    UiLayout.MinTextHeightPx(11, sc), textW,
                    UiLayout.MinTextHeightPx(9, sc)), Theme.Muted,
                TextFormatFlags.Left |
                TextFormatFlags.VerticalCenter |
                TextFormatFlags.EndEllipsis);
    }
}

/// <summary>Drawn toggle switch (checkbox ki jagah), CheckBox API same.</summary>
internal sealed class ToggleSwitch : CheckBox
{
    public ToggleSwitch()
    {
        AutoSize = false;
        Height = UiLayout.ToggleHeight;
        Font = Theme.Font(11f);
        ForeColor = Theme.Ink;
        BackColor = Theme.CardBg;
        Cursor = Cursors.Hand;
        Margin = new Padding(0, 4, 0, 8);
        DoubleBuffered = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Opaque, true);
    }

    public override Size GetPreferredSize(Size proposedSize) =>
        new(proposedSize.Width > 0 ? proposedSize.Width
                : Math.Min(Width, Theme.Px(this, 480)),
            Math.Max(Height, Theme.Px(this, UiLayout.ToggleHeight)));

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        Theme.Erase(g, this);
        var sc = DeviceDpi / 96f;
        var trackH = (int)(UiLayout.ToggleSwitchHeight * sc);
        var trackW = (int)(UiLayout.ToggleSwitchWidth * sc);
        var track = new Rectangle(0, (Height - trackH) / 2, trackW, trackH);
        using var path = Theme.Rounded(track, trackH / 2);
        using (var brush = new SolidBrush(!Enabled
                   ? Color.FromArgb(203, 213, 235)
                   : Checked ? Theme.Primary : Color.FromArgb(170, 182, 205)))
            g.FillPath(brush, path);
        var knobSize = (int)(20 * sc);
        var knobX = Checked ? track.Right - knobSize - (int)(3 * sc)
            : track.X + (int)(3 * sc);
        using (var knob = new SolidBrush(Color.White))
            g.FillEllipse(knob, knobX, track.Y + (int)(3 * sc),
                knobSize, knobSize);
        TextRenderer.DrawText(g, Text, Font,
            new Rectangle(trackW + (int)(12 * sc), 0,
                Width - trackW - (int)(16 * sc), Height),
            Enabled ? ForeColor : Theme.Muted,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
            TextFormatFlags.WordBreak);
    }
}

/// <summary>Numbered step badge (1-2-3) Pairing/Login step cards ke liye.</summary>
internal sealed class StepBadge : Panel
{
    public int Number { get; set; } = 1;
    public StepBadge()
    {
        Size = new Size(34, 34);
        BackColor = Theme.CardBg;
        DoubleBuffered = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Opaque, true);
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        Theme.Erase(g, this);
        using (var b = new SolidBrush(Theme.Primary))
            g.FillEllipse(b, 1, 1, Width - 2, Height - 2);
        TextRenderer.DrawText(g, Number.ToString(),
            Theme.Font(13f, FontStyle.Bold), ClientRectangle, Color.White,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
    }
}

/// <summary>Kaam task card: title, halat, progress bar, step count.</summary>
internal sealed class TaskCard : Panel
{
    public string TaskTitle { get; set; } = "";
    public string Detail { get; set; } = "";
    public int Percent { get; set; }
    public bool SelectedCard { get; set; }
    private bool _hover;

    public TaskCard()
    {
        Height = UiLayout.TaskCardHeight;
        BackColor = Theme.CardBg;
        Margin = new Padding(0, 0, 0, 10);
        Cursor = Cursors.Hand;
        DoubleBuffered = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Opaque, true);
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

    public override Size GetPreferredSize(Size proposedSize) =>
        new(proposedSize.Width > 0 ? proposedSize.Width
                : Math.Min(Width, Theme.Px(this, 640)),
            Math.Max(Height, Theme.Px(this, UiLayout.TaskCardHeight)));

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        Theme.Erase(g, this);
        var rect = new Rectangle(0, 0, Width - 2, Height - 2);
        using var path = Theme.Rounded(rect, UiLayout.CardRadius);
        using (var brush = new SolidBrush(SelectedCard
                   ? Color.FromArgb(238, 242, 255) : Theme.CardBg))
            g.FillPath(brush, path);
        using (var pen = new Pen(SelectedCard || _hover
                   ? Theme.Primary : Theme.CardBorder,
                   SelectedCard || _hover ? 2f : 1f))
            g.DrawPath(pen, path);
        var sc = DeviceDpi / 96f;
        var tile = new Rectangle((int)(14 * sc), (int)(14 * sc),
            (int)(40 * sc), (int)(40 * sc));
        using (var tp = Theme.Rounded(tile, 11))
        using (var tb = new SolidBrush(Theme.AmberBg)) g.FillPath(tb, tp);
        Icons.Draw(g, "pause",
            new RectangleF((float)(23 * sc), (float)(23 * sc),
                (float)(22 * sc), (float)(22 * sc)),
            Theme.Amber, (float)(2 * sc));
        var titleH = UiLayout.MinTextHeightPx(11.5, sc);
        TextRenderer.DrawText(g, TaskTitle, Theme.Font(11.5f, FontStyle.Bold),
            new Rectangle((int)(66 * sc), (int)(10 * sc),
                Width - (int)(150 * sc), titleH), Theme.Ink,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
            TextFormatFlags.EndEllipsis);
        TextRenderer.DrawText(g, Percent + "%", Theme.Font(11f, FontStyle.Bold),
            new Rectangle(Width - (int)(76 * sc), (int)(10 * sc),
                (int)(60 * sc), titleH), Theme.Primary,
            TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
        TextRenderer.DrawText(g, Detail, Theme.Font(9.5f),
            new Rectangle((int)(66 * sc),
                (int)(10 * sc) + titleH, Width - (int)(82 * sc),
                UiLayout.MinTextHeightPx(9.5, sc)), Theme.Muted,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
            TextFormatFlags.EndEllipsis);
        var bar = new Rectangle((int)(66 * sc),
            Height - (int)(18 * sc), Width - (int)(82 * sc),
            (int)Math.Ceiling(UiLayout.ProgressBarHeight * sc));
        using (var bp = Theme.Rounded(bar, 4))
        using (var bb = new SolidBrush(Theme.SlateBg)) g.FillPath(bb, bp);
        var filled = Math.Max(0, bar.Width * Percent / 100);
        if (filled > 6)
        {
            var fr = new Rectangle(bar.X, bar.Y, filled, bar.Height);
            using var fp = Theme.Rounded(fr, 4);
            using var fb = new SolidBrush(Theme.Primary);
            g.FillPath(fb, fp);
        }
    }
}

/// <summary>Filter chip button (Activity Log).</summary>
internal sealed class FilterChip : Button
{
    public bool Active { get; set; }
    public FilterChip()
    {
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        BackColor = Theme.CardBg;
        Font = Theme.Font(10f, FontStyle.Bold);
        Height = UiLayout.FilterChipHeight;
        Cursor = Cursors.Hand;
        Margin = new Padding(0, 0, 8, 8);
        UseVisualStyleBackColor = false;
        AutoSize = false;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Opaque, true);
    }
    public override Size GetPreferredSize(Size proposedSize) =>
        new(Math.Max(Width, TextRenderer.MeasureText(Text, Font).Width +
                Theme.Px(this, 36)),
            Math.Max(Height, Theme.Px(this, UiLayout.FilterChipHeight)));

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        Theme.Erase(g, this);
        var rect = new Rectangle(0, 0, Width - 1, Height - 1);
        using var path = Theme.Rounded(rect, Height / 2);
        using (var brush = new SolidBrush(Active
                   ? Theme.Ink : Theme.SlateBg)) g.FillPath(brush, path);
        TextRenderer.DrawText(g, Text, Font, rect,
            Active ? Color.White : Theme.Muted,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
    }
}

/// <summary>Double-buffered panel: page badalne par purana page
/// ghost/overlap nahi karta (v0.4.1).</summary>
internal sealed class BufferedPanel : Panel
{
    public BufferedPanel()
    {
        DoubleBuffered = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.ResizeRedraw, true);
    }

    // v0.6.0 rendering architecture: scroll walay panel par
    // WS_EX_COMPOSITED — poora panel (bachon samet) ek offscreen
    // buffer mein banta hai, scroll par lafz dohre/smear nahi
    // hote ("Kul halat" bar bar wala masla). Bachay Opaque hain
    // aur apna background khud bharte hain, is liye composited
    // paint saaf rehta hai.
    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= 0x02000000; // WS_EX_COMPOSITED
            return cp;
        }
    }
}

/// <summary>Double-buffered flow host: scroll par rows ghost/overlap
/// nahi karte (v0.5.1 video: Activity rows scroll par overlap).</summary>
internal sealed class BufferedFlowLayoutPanel : FlowLayoutPanel
{
    public BufferedFlowLayoutPanel()
    {
        DoubleBuffered = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.ResizeRedraw, true);
    }

    // v0.6.0 rendering architecture: scroll walay panel par
    // WS_EX_COMPOSITED — poora panel (bachon samet) ek offscreen
    // buffer mein banta hai, scroll par lafz dohre/smear nahi
    // hote ("Kul halat" bar bar wala masla). Bachay Opaque hain
    // aur apna background khud bharte hain, is liye composited
    // paint saaf rehta hai.
    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= 0x02000000; // WS_EX_COMPOSITED
            return cp;
        }
    }
}

/// <summary>v0.7.0 Muse gol composer box: safed gol satah, naram
/// border, halka saaya. Andar + button, likhne ki jagah, gol send.</summary>
internal sealed class ComposerPanel : Panel
{
    public ComposerPanel()
    {
        BackColor = Theme.ContentBg;
        DoubleBuffered = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.UserPaint | ControlStyles.ResizeRedraw |
            ControlStyles.Opaque, true);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        Theme.Erase(g, this);
        var rect = new Rectangle(1, 1, Width - 3, Height - 3);
        using (var sp = Theme.Rounded(
                   new Rectangle(rect.X, rect.Y + 3, rect.Width,
                       rect.Height), UiLayout.ComposerRadius))
        using (var sb = new SolidBrush(Color.FromArgb(22, 22, 33, 58)))
            g.FillPath(sb, sp);
        using var path = Theme.Rounded(rect, UiLayout.ComposerRadius);
        using (var brush = new SolidBrush(Theme.CardBg))
            g.FillPath(brush, path);
        using var pen = new Pen(Theme.InputBorder, 1.2f);
        g.DrawPath(pen, path);
    }
}

/// <summary>v0.7.3 channel avatar: gol rang-daar dayra, beech mein
/// channel naam ka pehla harf. Rang naam se pakka (Core hisaab),
/// har channel door se pehchana jata hai. Size DeviceDpi se —
/// 150% scaling par harf kata nahi.</summary>
internal sealed class ChannelAvatar : Panel
{
    private string _initial = "C";
    private Color _fill = Theme.Primary;

    public ChannelAvatar()
    {
        BackColor = Theme.CardBg;
        DoubleBuffered = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.UserPaint | ControlStyles.ResizeRedraw |
            ControlStyles.Opaque, true);
        Margin = new Padding(0, 0, 12, 0);
    }

    public void SetChannel(string channelName)
    {
        var initial = ChannelRules.AvatarInitial(channelName);
        var fill = Theme.C(ChannelRules.AvatarColorHex(channelName));
        if (_initial == initial && _fill == fill) return;
        _initial = initial;
        _fill = fill;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        Theme.Erase(g, this);
        var size = Math.Min(Width, Height);
        if (size <= 4) return;
        var x = (Width - size) / 2;
        var y = (Height - size) / 2;
        using (var brush = new SolidBrush(_fill))
            g.FillEllipse(brush, x, y, size - 1, size - 1);
        var fontSize = Math.Max(11f, size * 0.42f *
            96f / Math.Max(96, DeviceDpi));
        TextRenderer.DrawText(g, _initial,
            Theme.Font(fontSize, FontStyle.Bold),
            new Rectangle(x, y, size, size), Color.White,
            TextFormatFlags.HorizontalCenter |
            TextFormatFlags.VerticalCenter |
            TextFormatFlags.NoPadding);
    }
}
