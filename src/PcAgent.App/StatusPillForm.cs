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
/// Patti focus nahi cheenti (ShowWithoutActivation +
/// WS_EX_NOACTIVATE), drag se jagah badle aur yaad rahe,
/// double-click par app khule.
/// v0.10.5 background kaam toggle (user wazahat: agent ko
/// kaam kaha, mujko bhi usi waqt kaam karna hai to agent
/// background mein karta rahe; mera kaam ho jaye to option
/// ON karon to kaam nazar aye jo kar raha hai): kaam doran
/// patti par toggle button — default "Samne dekho" (OFF,
/// background), click/ON par agent window/Kaam page samne
/// aur button "Background" (hara), phir click/OFF par
/// window peeche aur user apne kaam par wapas. Kaam na ho
/// to button bhi nahi, patti bhi nahi. Button asal child
/// Button control hai taake UIA mein naam "Samne dekho"/
/// "Background" mile aur ui.click naam se Invoke kar sakay
/// (painted button UIA mein nazar hi nahi ata tha — asal
/// PC jaanch mein click fail hua). Form NOACTIVATE hai aur
/// button TabStop=false, keyboard focus nahi chhinta.
/// 150% scaling auto-fit: size DeviceDpi se, text kata nahi
/// (lamba naam chhota karke … ke saath).
/// </summary>
internal sealed class StatusPillForm : Form
{
    private readonly AgentHost _host;
    private readonly Action _openApp;
    private readonly Action _sendToBackground;
    private readonly Action _saveSettings;
    private readonly System.Windows.Forms.Timer _timer = new()
        { Interval = 500 };
    private WorkStatusSnapshot? _snapshot;
    private string _signature = "";
    private bool _mouseDown;
    private bool _dragging;
    private Rectangle _viewWorkButtonRect = Rectangle.Empty;
    private bool _viewWorkHover;
    private bool _downOnButton;
    private Point _downPoint;
    private Point _dragStartCursor;
    private Point _dragStartForm;
    private bool _placed;
    private readonly Button _viewWorkButton = new();
    private bool _refreshQueued;

    public StatusPillForm(AgentHost host, Action openApp,
        Action sendToBackground, Action saveSettings)
    {
        _host = host;
        _openApp = openApp;
        _sendToBackground = sendToBackground;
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
        MouseLeave += (_, _) =>
        {
            if (_viewWorkHover)
            {
                _viewWorkHover = false;
                Invalidate();
            }
        };
        DoubleClick += (_, _) => _openApp();
        // Asal button: UIA naam + Invoke pattern. Rang/text
        // snapshot se SyncViewWorkButton mein badalta hai.
        _viewWorkButton.Text =
            WorkStatusTracker.ShowInFrontButtonText;
        _viewWorkButton.AccessibleName =
            WorkStatusTracker.ShowInFrontButtonText;
        _viewWorkButton.AccessibleRole =
            AccessibleRole.PushButton;
        _viewWorkButton.TabStop = false;
        _viewWorkButton.FlatStyle = FlatStyle.Flat;
        _viewWorkButton.FlatAppearance.BorderSize = 0;
        _viewWorkButton.UseVisualStyleBackColor = false;
        _viewWorkButton.ForeColor = Color.White;
        _viewWorkButton.BackColor = Theme.Primary;
        _viewWorkButton.Font = Theme.Font(10.5f,
            FontStyle.Bold);
        _viewWorkButton.Cursor = Cursors.Hand;
        _viewWorkButton.Visible = false;
        _viewWorkButton.Click += (_, _) => ToggleViewWork();
        _viewWorkButton.MouseEnter += (_, _) =>
        {
            _viewWorkHover = true;
            SyncViewWorkButton();
        };
        _viewWorkButton.MouseLeave += (_, _) =>
        {
            _viewWorkHover = false;
            SyncViewWorkButton();
        };
        Controls.Add(_viewWorkButton);
        // Pehli command se patti: tracker halat badle to
        // foran refresh, 500ms poll ka intezar nahi —
        // screenshot command se pehle patti nazar aye.
        _host.WorkStatus.Changed += OnWorkStatusChanged;
        DpiChanged += (_, _) =>
        {
            _signature = "";
            RefreshPill(forcePlace: true);
        };
        _timer.Tick += (_, _) => RefreshPill();
        FormClosed += (_, _) =>
        {
            try
            {
                _host.WorkStatus.Changed -=
                    OnWorkStatusChanged;
            }
            catch { }
            try { _timer.Stop(); _timer.Dispose(); } catch { }
        };
    }

    protected override bool ShowWithoutActivation => true;

    // v0.10.4 jad: ShowWithoutActivation sirf pehli Show par tha;
    // har 500ms TopMost=true keyboard focus chheen sakta tha
    // (password khana click par type nahi hota tha).
    // WS_EX_NOACTIVATE: patti kabhi active window nahi banti,
    // keyboard focus hamesha kaam wali app/password khane par.
    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= 0x08000000; // WS_EX_NOACTIVATE
            cp.ExStyle |= 0x00000080; // WS_EX_TOOLWINDOW
            return cp;
        }
    }

    // v0.11.0: patti click-through hai siwae Samne/Background
    // button ke — neeche wala control (Clients/test mark)
    // kabhi dhaka/click chura nahi sakta.
    protected override void WndProc(ref Message m)
    {
        const int WM_NCHITTEST = 0x0084;
        const int HTTRANSPARENT = -1;
        if (m.Msg == WM_NCHITTEST &&
            _snapshot?.ViewWorkButtonVisible == true)
        {
            var screen = new Point(
                (short)(m.LParam.ToInt64() & 0xFFFF),
                (short)((m.LParam.ToInt64() >> 16) & 0xFFFF));
            var client = PointToClient(screen);
            if (!_viewWorkButtonRect.Contains(client))
            {
                m.Result = (IntPtr)HTTRANSPARENT;
                return;
            }
        }
        base.WndProc(ref m);
    }

    private double ScaleFactor =>
        Math.Clamp(DeviceDpi / 96.0, 0.75, 3.0);
    private int Px(double logical) =>
        (int)Math.Ceiling(logical * ScaleFactor);

    private void OnWorkStatusChanged()
    {
        try
        {
            if (IsDisposed || !IsHandleCreated) return;
            if (!InvokeRequired)
            {
                RefreshPill();
                return;
            }
            if (!Visible)
            {
                // Pehli dafa dikhana hai: command aage
                // barhne se pehle patti screen par ho
                // (screenshot mein nazar aye). UI thread
                // await par hota hai, block nahi hota.
                Invoke(() =>
                {
                    RefreshPill(forcePlace: true);
                    Update();
                });
                return;
            }
            if (_refreshQueued) return;
            _refreshQueued = true;
            BeginInvoke(() =>
            {
                _refreshQueued = false;
                RefreshPill();
            });
        }
        catch { /* patti ki wajah se kaam na rukay */ }
    }

    /// <summary>Samne dekho/Background asal toggle: ON par
    /// agent window/Kaam page samne, OFF par window peeche
    /// aur user apne kaam par wapas.</summary>
    private void ToggleViewWork()
    {
        try
        {
            // UIA Invoke click poll se pehle bhi aa sakta
            // hai: snapshot taza karke phir toggle.
            RefreshPill();
            if (_snapshot?.ViewWorkButtonVisible != true)
                return;
            var showInFront = _host.WorkStatus
                .ToggleShowWorkInFront();
            if (showInFront) _openApp();
            else _sendToBackground();
            _signature = "";
            RefreshPill();
            Update();
        }
        catch { }
    }

    /// <summary>Button ki jagah/naam/rang snapshot ke hisaab
    /// se: UIA naam hamesha wahi jo patti par dikhta hai
    /// ("Samne dekho" OFF, "Background" ON).</summary>
    private void SyncViewWorkButton()
    {
        try
        {
            var snapshot = _snapshot;
            var visible = snapshot?.ViewWorkButtonVisible ==
                true && Visible;
            _viewWorkButton.Visible = visible;
            if (!visible) return;
            _viewWorkButton.Bounds = _viewWorkButtonRect;
            var text = snapshot!.ViewWorkButtonText;
            if (_viewWorkButton.Text != text)
                _viewWorkButton.Text = text;
            if (_viewWorkButton.AccessibleName != text)
                _viewWorkButton.AccessibleName = text;
            _viewWorkButton.BackColor =
                snapshot.ShowWorkInFront
                    ? (_viewWorkHover
                        ? Color.FromArgb(21, 128, 61)
                        : Theme.Success)
                    : (_viewWorkHover
                        ? Theme.PrimaryDark : Theme.Primary);
            _viewWorkButton.BringToFront();
        }
        catch { }
    }

    /// <summary>Patti sirf kaam ke doran: timer chalta rahe
    /// taake kaam start hotay hi aye; kaam na ho to chhupi,
    /// mukammal report kuch dair dikha kar chhup jaye.</summary>
    public void ShowPill()
    {
        if (IsDisposed) return;
        // Handle pehle bana lo taake pehli command ka
        // Changed event foran Invoke kar sakay; warna
        // patti 500ms poll tak late hoti thi.
        try { _ = Handle; } catch { }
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
                snapshot.ElapsedText, snapshot.PillVisible,
                snapshot.ViewWorkButtonVisible,
                snapshot.ShowWorkInFront);
            var changed = signature != _signature;
            _snapshot = snapshot;
            if (!snapshot.PillVisible)
            {
                _viewWorkButtonRect = Rectangle.Empty;
                _viewWorkHover = false;
                _viewWorkButton.Visible = false;
                if (Visible) Hide();
                _signature = signature;
                return;
            }
            // Pehle jagah/size tayyar, phir Show — warna patti
            // ek jhalak purani/default jagah (0,0) par nazar
            // ati thi, phir uchhal kar sahi jagah jati thi.
            if (changed || forcePlace || !Visible)
            {
                _signature = signature;
                PlacePill(forcePlace);
                Invalidate();
            }
            if (!Visible) Show();
            if (Visible && !TopMost) TopMost = true;
            SyncViewWorkButton();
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
            // v0.10.8: purani mehfooz jagah screen ke upar
            // wale hisse mein ho (top-nav/Bell dhakti thi)
            // to use chhod kar nayi neeche wali jagah lo;
            // user drag karke jahan rakhe wahi yaad rahegi.
            if (sx >= 0 && sy >= Px(90))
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
        UpdateButtonRect();
        // Background mein patti halki, Samne dekho mein
        // poori saaf — farq nazar aye ke toggle chala.
        Opacity = _snapshot?.ShowWorkInFront == true
            ? 0.97 : 0.88;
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
        // Toggle button ki jagah alag, text na kate.
        if (snapshot?.ViewWorkButtonVisible == true)
            logical += StatusPillLayout
                .ViewWorkButtonWidthLogical +
                StatusPillLayout.ViewWorkButtonGapLogical;
        logical = Math.Clamp(logical,
            StatusPillLayout.MinWidthLogical,
            StatusPillLayout.MaxWidthLogical);
        return Px(logical);
    }

    /// <summary>Button ki jagah paint se pehle bhi tayyar:
    /// pehle rect sirf Paint mein banta tha, size badalne
    /// ke baad pehla click purani jagah par lagta tha.</summary>
    private void UpdateButtonRect()
    {
        _viewWorkButtonRect =
            _snapshot?.ViewWorkButtonVisible == true
            ? ToRectangle(StatusPillLayout.PlaceViewWorkButton(
                Width, Height, Px(16),
                Px(StatusPillLayout.ViewWorkButtonWidthLogical),
                Px(StatusPillLayout
                    .ViewWorkButtonHeightLogical)))
            : Rectangle.Empty;
    }

    private void ApplyRegion()
    {
        // Purana Region har dafa dispose: OnResize/PlacePill
        // se yah bar bar chalta hai, dispose na ho to GDI
        // handle leak hota rehta tha.
        Region? old = null;
        try
        {
            using var path = Theme.Rounded(
                new Rectangle(0, 0, Width, Height),
                Math.Max(10, Height / 2));
            old = Region;
            Region = new Region(path);
        }
        catch
        {
            old ??= Region;
            Region = null;
        }
        finally { old?.Dispose(); }
    }

    private void OnMouseDown(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        _mouseDown = true;
        _dragging = false;
        _downPoint = e.Location;
        UpdateButtonRect();
        _downOnButton =
            _snapshot?.ViewWorkButtonVisible == true &&
            _viewWorkButtonRect.Contains(e.Location);
        _dragStartCursor = Cursor.Position;
        _dragStartForm = Location;
    }

    private void OnMouseMove(object? sender, MouseEventArgs e)
    {
        if (!_mouseDown)
        {
            // Button par hover rang badle; focus phir bhi
            // nahi chhinta (NOACTIVATE form hai).
            var hover = _snapshot?.ViewWorkButtonVisible ==
                    true &&
                _viewWorkButtonRect.Contains(e.Location);
            if (hover != _viewWorkHover)
            {
                _viewWorkHover = hover;
                Invalidate();
            }
            return;
        }
        if (e.Button != MouseButtons.Left) return;
        var dx = Cursor.Position.X - _dragStartCursor.X;
        var dy = Cursor.Position.Y - _dragStartCursor.Y;
        // Button par down = click, drag kabhi nahi.
        if (!_downOnButton && !_dragging &&
            Math.Abs(dx) + Math.Abs(dy) > Px(10))
            _dragging = true;
        if (_dragging)
            Location = new Point(_dragStartForm.X + dx,
                _dragStartForm.Y + dy);
    }

    private void OnMouseUp(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left || !_mouseDown) return;
        _mouseDown = false;
        var wasButton = _downOnButton;
        _downOnButton = false;
        if (!_dragging)
        {
            // Toggle click sirf kaam doran: ON ("Samne
            // dekho") = agent window/Kaam page samne; OFF
            // ("Background") = window peeche, user apne
            // kaam par. Sirf user ke click par focus
            // badlega, background kaam khud kabhi samne
            // aa kar user ka kaam nahi rokega.
            if (_snapshot?.ViewWorkButtonVisible == true &&
                StatusPillLayout.IsToggleClick(wasButton,
                    _downPoint.X, _downPoint.Y,
                    e.Location.X, e.Location.Y, Px(28)))
                ToggleViewWork();
            return;
        }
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
        // v0.10.5 toggle button sirf active kaam par.
        UpdateButtonRect();
        var buttonReserve = _viewWorkButtonRect.IsEmpty
            ? 0
            : _viewWorkButtonRect.Width +
              Px(StatusPillLayout.ViewWorkButtonGapLogical);
        // v0.12.0 colourful patti: bayein gradient kinara
        // (indigo->violet), halat wala dot ring ke saath.
        using (var grad = new System.Drawing.Drawing2D
                   .LinearGradientBrush(rect,
                   Theme.GradientFrom, Theme.GradientTo,
                   System.Drawing.Drawing2D
                       .LinearGradientMode.Vertical))
        using (var clip = Theme.Rounded(rect,
                   Math.Max(10, Height / 2)))
        {
            // g.Clip getter clone deta hai — wapas lagane ke
            // baad dispose, warna har paint par Region leak.
            using var oldClip = g.Clip;
            g.SetClip(clip);
            g.FillRectangle(grad, 0, 0, Px(6), Height);
            g.Clip = oldClip;
        }
        var dot = Px(14);
        using (var ring = new Pen(dotColor, Math.Max(1.5f, Px(2))))
            g.DrawEllipse(ring, pad - Px(3),
                (Height - dot) / 2 - Px(3), dot + Px(6),
                dot + Px(6));
        using (var fill = new SolidBrush(dotColor))
            g.FillEllipse(fill, pad, (Height - dot) / 2,
                dot, dot);

        // Dayein timer minute:second hamesha saaf.
        var timerText = snapshot.ElapsedText;
        var timerFont = Theme.Font(13f, FontStyle.Bold);
        var timerSize = TextRenderer.MeasureText(
            timerText, timerFont);
        var timerRect = new Rectangle(
            Width - pad - buttonReserve - timerSize.Width,
            Px(4), timerSize.Width, Px(26));
        TextRenderer.DrawText(g, timerText, timerFont,
            timerRect, Theme.Ink,
            TextFormatFlags.Right |
            TextFormatFlags.VerticalCenter);

        var textX = pad + dot + Px(10);
        var textWidth = Math.Max(Px(120),
            Width - textX - timerSize.Width - buttonReserve -
            pad - Px(12));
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

        // Button asal child control hai (UIA naam ke saath),
        // yahan paint nahi hota — SyncViewWorkButton us ki
        // jagah/naam/rang snapshot se rakhta hai.
    }

    private static Rectangle ToRectangle(
        (int X, int Y, int Width, int Height) rect) =>
        new(rect.X, rect.Y, rect.Width, rect.Height);

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        ApplyRegion();
    }
}
