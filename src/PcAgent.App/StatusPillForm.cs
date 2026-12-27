using System.Drawing.Drawing2D;
using PcAgent.Core;

namespace PcAgent.App;

/// <summary>
/// v0.10.2 status patti (user order pehle yah banao): screen
/// upar chhoti patti/pill hamesha, kaam wali app dhake nahi.
/// Kaam kar raha hai (hara) / Ruka hua hai (peela, wajah ke
/// saath) / STOP hai (laal) / Offline hai (laal) / Mukammal
/// ho gaya (hara). Kaam ka naam + abhi konsa step + gintee
/// (23/42) + timer minute:second. Kaam rukay to bhi kul
/// timer chalta rehta hai, ruka time/wajah alag dikhta hai. Progress na ho to
/// Core tracker khud "Ruka hua hai — wajah" kar deta hai,
/// khamoshi nahi.
/// Patti focus nahi cheenti (ShowWithoutActivation), drag se
/// jagah badle aur yaad rahe, double-click par app khule.
/// 150% scaling auto-fit: size DeviceDpi se, text kata nahi
/// (lamba naam chhota karke … ke saath).
/// </summary>
internal sealed class StatusPillForm : Form
{
    private readonly AgentHost _host;
    private readonly Action _openApp;
    private readonly Action _saveSettings;
    private readonly System.Windows.Forms.Timer _timer = new()
        { Interval = 500 };
    private WorkStatusSnapshot? _snapshot;
    private string _signature = "";
    private bool _mouseDown;
    private bool _dragging;
    private Point _dragStartCursor;
    private Point _dragStartForm;
    private bool _placed;

    public StatusPillForm(AgentHost host, Action openApp,
        Action saveSettings)
    {
        _host = host;
        _openApp = openApp;
        _saveSettings = saveSettings;
        Text = "PC Agent Status";
        try { Icon = Logo.CreateIcon(32); } catch { }
        FormBorderStyle = FormBorderStyle.None;
        TopMost = true;
        ShowInTaskbar = false;
        AutoScaleMode = AutoScaleMode.None;
        DoubleBuffered = true;
        BackColor = Theme.CardBg;
        Font = Theme.Font(11f);
        StartPosition = FormStartPosition.Manual;
        Cursor = Cursors.Hand;
        Opacity = 0.97;
        MouseDown += OnMouseDown;
        MouseMove += OnMouseMove;
        MouseUp += OnMouseUp;
        DoubleClick += (_, _) => _openApp();
        DpiChanged += (_, _) =>
        {
            _signature = "";
            RefreshPill(forcePlace: true);
        };
        _timer.Tick += (_, _) => RefreshPill();
        FormClosed += (_, _) =>
        {
            try { _timer.Stop(); _timer.Dispose(); } catch { }
        };
    }

    protected override bool ShowWithoutActivation => true;

    private double ScaleFactor =>
        Math.Clamp(DeviceDpi / 96.0, 0.75, 3.0);
    private int Px(double logical) =>
        (int)Math.Ceiling(logical * ScaleFactor);

    /// <summary>Patti sirf kaam ke doran: timer chalta rahe
    /// taake kaam start hotay hi aye; kaam na ho to chhupi,
    /// mukammal report kuch dair dikha kar chhup jaye.</summary>
    public void ShowPill()
    {
        if (IsDisposed) return;
        _timer.Start();
        RefreshPill(forcePlace: true);
    }

    /// <summary>Har aadha second: STOP/offline asal halat
    /// tracker ko do, snapshot lo, sirf tabdeeli par paint.
    /// Timer second badle tab bhi paint (minute:second).</summary>
    public void RefreshPill(bool forcePlace = false)
    {
        if (IsDisposed) return;
        try
        {
            var offline = _host.IsPaired &&
                !string.IsNullOrWhiteSpace(
                    _host.Settings.RelayUrl) &&
                !_host.Relay.IsConnected;
            _host.WorkStatus.SetExternal(
                _host.Stop.IsStopped, offline,
                offline ? _host.Relay.StatusText : null);
            var snapshot = _host.WorkStatus.Snapshot();
            var signature = string.Join("|",
                snapshot.State, snapshot.Label,
                snapshot.WorkName, snapshot.StepName,
                snapshot.ProgressText, snapshot.Reason,
                snapshot.ElapsedText, snapshot.PillVisible);
            var changed = signature != _signature;
            _snapshot = snapshot;
            if (!snapshot.PillVisible)
            {
                if (Visible) Hide();
                _signature = signature;
                return;
            }
            if (!Visible) Show();
            if (changed || forcePlace)
            {
                _signature = signature;
                PlacePill(forcePlace);
                Invalidate();
            }
            if (Visible) TopMost = true;
        }
        catch { /* patti ki wajah se app na rukay */ }
    }

    private void PlacePill(bool forcePlace)
    {
        var work = WorkingArea();
        var height = Px(_snapshot?.State ==
                WorkPillState.Completed
            ? StatusPillLayout.HeightLogical + 28
            : StatusPillLayout.HeightLogical);
        var desired = DesiredWidthPx();
        var (x, y, width, h) = StatusPillLayout.Place(
            work.X, work.Y, work.Width, work.Height,
            desired, height,
            Px(StatusPillLayout.TopMarginLogical));
        if (!_placed || forcePlace)
        {
            var sx = _host.Settings.StatusPillX;
            var sy = _host.Settings.StatusPillY;
            if (sx >= 0 && sy >= 0)
            {
                x = Math.Clamp(sx, work.X,
                    Math.Max(work.X, work.Right - width));
                y = Math.Clamp(sy, work.Y,
                    Math.Max(work.Y, work.Bottom - h));
            }
            _placed = true;
        }
        else
        {
            // Size badle to jagah wahin, screen ke andar.
            x = Math.Clamp(Location.X, work.X,
                Math.Max(work.X, work.Right - width));
            y = Math.Clamp(Location.Y, work.Y,
                Math.Max(work.Y, work.Bottom - h));
        }
        if (Size.Width != width || Size.Height != h)
            Size = new Size(width, h);
        if (Location.X != x || Location.Y != y)
            Location = new Point(x, y);
        ApplyRegion();
    }

    private Rectangle WorkingArea()
    {
        var sx = _host.Settings.StatusPillX;
        var sy = _host.Settings.StatusPillY;
        if (sx >= 0 && sy >= 0)
        {
            var point = new Point(sx, sy);
            foreach (var screen in Screen.AllScreens)
                if (screen.WorkingArea.Contains(point))
                    return screen.WorkingArea;
        }
        return Screen.PrimaryScreen?.WorkingArea
            ?? new Rectangle(0, 0, 1280, 720);
    }

    private int DesiredWidthPx()
    {
        var snapshot = _snapshot;
        var detail = snapshot?.DetailLine ?? "";
        // Lamba detail = chaudi patti, hadd ke andar.
        var logical = StatusPillLayout.MinWidthLogical +
            Math.Min(380, detail.Length * 4);
        logical = Math.Clamp(logical,
            StatusPillLayout.MinWidthLogical,
            StatusPillLayout.MaxWidthLogical);
        return Px(logical);
    }

    private void ApplyRegion()
    {
        try
        {
            using var path = Theme.Rounded(
                new Rectangle(0, 0, Width, Height),
                Math.Max(10, Height / 2));
            Region = new Region(path);
        }
        catch { Region = null; }
    }

    private void OnMouseDown(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        _mouseDown = true;
        _dragging = false;
        _dragStartCursor = Cursor.Position;
        _dragStartForm = Location;
    }

    private void OnMouseMove(object? sender, MouseEventArgs e)
    {
        if (!_mouseDown || e.Button != MouseButtons.Left) return;
        var dx = Cursor.Position.X - _dragStartCursor.X;
        var dy = Cursor.Position.Y - _dragStartCursor.Y;
        if (!_dragging && Math.Abs(dx) + Math.Abs(dy) > Px(6))
            _dragging = true;
        if (_dragging)
            Location = new Point(_dragStartForm.X + dx,
                _dragStartForm.Y + dy);
    }

    private void OnMouseUp(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left || !_mouseDown) return;
        _mouseDown = false;
        if (!_dragging) return;
        _dragging = false;
        var work = Screen.FromControl(this).WorkingArea;
        Location = new Point(
            Math.Clamp(Location.X, work.X,
                Math.Max(work.X, work.Right - Width)),
            Math.Clamp(Location.Y, work.Y,
                Math.Max(work.Y, work.Bottom - Height)));
        _host.Settings.StatusPillX = Location.X;
        _host.Settings.StatusPillY = Location.Y;
        try { _saveSettings(); } catch { }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        // v0.10.3: paint exception kaam beech crash dialog na
        // laye. Theme.Font cached shared hai — dispose karna
        // agli paint ko gira deta tha (asal jad).
        try { PaintPill(e); } catch { }
    }

    private void PaintPill(PaintEventArgs e)
    {
        base.OnPaint(e);
        var snapshot = _snapshot;
        if (snapshot is null) return;
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var rect = new Rectangle(0, 0, Width, Height);
        using (var bg = new SolidBrush(Theme.CardBg))
        using (var path = Theme.Rounded(rect,
                   Math.Max(10, Height / 2)))
        {
            g.FillPath(bg, path);
            using var pen = new Pen(Theme.CardBorder,
                Math.Max(1f, Px(1)));
            g.DrawPath(pen, path);
        }
        var dotColor = snapshot.ColorName switch
        {
            "hara" => Theme.Success,
            "peela" => Theme.Amber,
            _ => Theme.Danger,
        };
        var pad = Px(16);
        var dot = Px(14);
        using (var fill = new SolidBrush(dotColor))
            g.FillEllipse(fill, pad, (Height - dot) / 2,
                dot, dot);

        // Dayein timer minute:second hamesha saaf.
        var timerText = snapshot.ElapsedText;
        var timerFont = Theme.Font(13f, FontStyle.Bold);
        var timerSize = TextRenderer.MeasureText(
            timerText, timerFont);
        var timerRect = new Rectangle(
            Width - pad - timerSize.Width, Px(4),
            timerSize.Width, Px(26));
        TextRenderer.DrawText(g, timerText, timerFont,
            timerRect, Theme.Ink,
            TextFormatFlags.Right |
            TextFormatFlags.VerticalCenter);

        var textX = pad + dot + Px(10);
        var textWidth = Math.Max(Px(120),
            Width - textX - timerSize.Width - pad - Px(12));
        // Pehli line: halat (rang wala lafz).
        var labelFont = Theme.Font(11.5f, FontStyle.Bold);
        TextRenderer.DrawText(g, snapshot.Label, labelFont,
            new Rectangle(textX, Px(3), textWidth, Px(24)),
            dotColor,
            TextFormatFlags.Left |
            TextFormatFlags.VerticalCenter |
            TextFormatFlags.EndEllipsis);
        // Doosri line: kaam — step · gintee · wajah.
        var detail = snapshot.DetailLine;
        if (detail.Length == 0)
            detail = snapshot.State == WorkPillState.Ready
                ? "PC Agent tayyar hai" : "";
        var detailFont = Theme.Font(10f);
        TextRenderer.DrawText(g, detail, detailFont,
            new Rectangle(textX, Px(25), textWidth,
                Math.Max(Px(24), Height - Px(28))),
            Theme.Muted,
            TextFormatFlags.Left |
            (snapshot.State == WorkPillState.Completed
                ? TextFormatFlags.WordBreak |
                  TextFormatFlags.EndEllipsis
                : TextFormatFlags.VerticalCenter |
                  TextFormatFlags.EndEllipsis));
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        ApplyRegion();
    }
}
