namespace PcAgent.Core;

/// <summary>
/// v0.7.1 floating assistant (user: "jasy facebook mein assistant
/// show hota hy wasy hi mery pc par aye"): Facebook chat-head jaisa
/// gol button screen ke konay par hamesha upar, drag se jagah
/// badle aur jagah yaad rahe, click par chhoti Muse-jaisi chat
/// panel. Yeh file sirf pure hisaab hai (jagah, halat, menu) taake
/// bina WinForms ke test ho sakay; asal window App mein hai.
/// Login/STOP rules wahi hain jo baaki app ke: login na ho to kaam
/// nahi, sirf login page ki taraf ishara; STOP par laal nishan aur
/// kaam band. Dobara ON sirf is PC se (panel bhi local hai), aur
/// us ke baad bhi login lazmi hai.
/// </summary>
public static class FloatingAssistant
{
    // Logical design px (96dpi). App DeviceDpi se scale karta hai,
    // is liye 150% scaling par bhi kuch kata nahi.
    public const int BubbleSize = 64;
    public const int PanelWidth = 380;
    public const int PanelHeight = 540;
    public const int PanelRadius = 24;
    public const int EdgeMargin = 24;
    public const int PanelGap = 12;
    public const int DragThresholdPx = 5;
    /// <summary>Panel ke hisse (logical): header, status, composer,
    /// STOP row. Thread beech ki baaki jagah leta hai aur scroll
    /// hota hai — chhoti screen par panel height screen ke hisaab
    /// se chhoti ho jati hai, koi hissa kata nahi.</summary>
    public const int PanelHeaderHeight = 64;
    public const int PanelComposerHeight = 76;
    public const int PanelStopRowHeight = 56;
    public const int PanelMinThreadHeight = 120;

    /// <summary>Right-click menu (user tartib): App kholo,
    /// Assistant chhupao/dikhao, STOP. Dikhana tray menu aur
    /// Settings toggle se bhi hota hai.</summary>
    public static readonly string[] MenuItems =
    {
        "App kholo", "Assistant chhupao", "STOP",
    };
    public const string MenuShowLabel = "Assistant dikhao";
    public const string MenuReenableLabel = "Dobara ON Karo";

    public enum State { Ready, LoginNeeded, Stopped }

    /// <summary>STOP sab se pehle (laal nishan), phir login,
    /// phir tayyar. Relay offline ho to bhi panel khulta hai —
    /// message chat history mein save hota hai.</summary>
    public static State StateFor(bool stopped, bool loggedIn) =>
        stopped ? State.Stopped
        : !loggedIn ? State.LoginNeeded
        : State.Ready;

    /// <summary>Kaam likh kar bhejna sirf login + ON halat mein.</summary>
    public static bool CanSend(State state) => state == State.Ready;

    public static string StatusText(State state) => state switch
    {
        State.Stopped => "STOP mode — sab band hai",
        State.LoginNeeded => "Login nahi hai",
        _ => "Agent ON hai",
    };

    public static string HintText(State state) => state switch
    {
        State.Stopped =>
            "STOP mode hai. Dobara ON yahin se hoga (sirf is PC " +
            "se), phir login lazmi hai.",
        State.LoginNeeded =>
            "Kaam login ke baad hoga. Login page khol kar " +
            "Gmail+password login karein.",
        _ => "Kaam likhein, Muse parh kar PC par karega.",
    };

    /// <summary>Gol button par nishan ka rang: STOP laal, login
    /// baqi peela, tayyar hara.</summary>
    public static string DotColor(State state) => state switch
    {
        State.Stopped => "#DC2626",
        State.LoginNeeded => "#D97706",
        _ => "#16A34A",
    };

    /// <summary>Default jagah: kaam wali screen ke neeche-dayein
    /// konay mein, kinare se margin ke saath.</summary>
    public static (int X, int Y) DefaultPosition(
        int workX, int workY, int workWidth, int workHeight,
        int bubblePx, int marginPx) =>
        (workX + Math.Max(0, workWidth - bubblePx - marginPx),
         workY + Math.Max(0, workHeight - bubblePx - marginPx));

    /// <summary>Yaad rakhi jagah screen ke andar rakho: monitor
    /// badle/resolution ghate to button screen se bahar gum na
    /// ho. Screen button se chhoti ho to kinara hi jagah hai.</summary>
    public static (int X, int Y) ClampToWorkArea(
        int x, int y, int width, int height,
        int workX, int workY, int workWidth, int workHeight)
    {
        var maxX = workX + Math.Max(0, workWidth - width);
        var maxY = workY + Math.Max(0, workHeight - height);
        return (Math.Clamp(x, workX, maxX),
                Math.Clamp(y, workY, maxY));
    }

    /// <summary>Panel ka size screen ke mutabik: bari screen par
    /// poora 380x540 (logical, scale ke saath), chhoti par kinare
    /// margin chhod kar jitna fit ho — kuch kata nahi.</summary>
    public static (int Width, int Height) PanelSizeFor(
        int workWidth, int workHeight, double dpiScale)
    {
        var scale = Math.Clamp(dpiScale, 0.75, 3.0);
        var margin = (int)Math.Ceiling(EdgeMargin * scale);
        var wantW = (int)Math.Ceiling(PanelWidth * scale);
        var wantH = (int)Math.Ceiling(PanelHeight * scale);
        return (Math.Max(240, Math.Min(wantW,
                    Math.Max(240, workWidth - margin))),
                Math.Max(320, Math.Min(wantH,
                    Math.Max(320, workHeight - margin))));
    }

    /// <summary>Panel gol button ke paas khule: button neeche ho
    /// to panel upar, dayein ho to panel bayein taraf se align —
    /// phir poora panel screen ke andar clamp. Panel band honay
    /// par button apni yaad rakhi jagah par wapas aata hai.</summary>
    public static (int X, int Y) PanelPosition(
        int bubbleX, int bubbleY, int bubblePx,
        int panelWidth, int panelHeight, int gapPx,
        int workX, int workY, int workWidth, int workHeight)
    {
        // Dayein aadhi screen: panel ka dayein kinara button ke
        // dayein kinare se mile; bayein aadhi: bayein kinara mile.
        var bubbleCenterX = bubbleX + bubblePx / 2;
        var x = bubbleCenterX > workX + workWidth / 2
            ? bubbleX + bubblePx - panelWidth
            : bubbleX;
        // Neeche aadhi screen: panel button ke upar; upar aadhi:
        // panel button ke neeche.
        var bubbleCenterY = bubbleY + bubblePx / 2;
        var y = bubbleCenterY > workY + workHeight / 2
            ? bubbleY - gapPx - panelHeight
            : bubbleY + bubblePx + gapPx;
        return ClampToWorkArea(x, y, panelWidth, panelHeight,
            workX, workY, workWidth, workHeight);
    }

    /// <summary>Drag ya click? Thora sa hilna click hi hai
    /// (panel khulega), zyada hilna drag hai (jagah badlegi).</summary>
    public static bool IsDrag(int dx, int dy, int thresholdPx) =>
        Math.Abs(dx) > thresholdPx || Math.Abs(dy) > thresholdPx;
}
