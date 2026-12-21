using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using LazyScout.Core;

namespace LazyScout.Win;

/// <summary>
/// Delegate used to forward WM_HOTKEY messages from the overlay window procedure
/// into <see cref="HotKeyManager.HandleWndProc"/>.
/// </summary>
internal delegate void HotKeyMessageHandler(ref Message m);

/// <summary>
/// Small Win32 helpers shared by the WinForms shell windows. Kept local so the
/// dynamic extended window style bits can be toggled atomically without
/// depending on additional members beyond the shared <see cref="NativeMethods"/>.
/// </summary>
internal static class WindowShellInterop
{
    public const int GwlExStyle = NativeMethods.GWL_EXSTYLE;
    public const int WsExLayered = NativeMethods.WS_EX_LAYERED;
    public const int WsExTransparent = NativeMethods.WS_EX_TRANSPARENT;
    public const int WsExToolWindow = NativeMethods.WS_EX_TOOLWINDOW;
    public const int WsExNoActivate = NativeMethods.WS_EX_NOACTIVATE;
    public const int LwaAlpha = 0x00000002;

    public static int GetExStyle(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return 0;
        try
        {
            return unchecked((int)NativeMethods.GetWindowLong(hwnd, GwlExStyle).ToInt64());
        }
        catch
        {
            return 0;
        }
    }

    public static void SetExStyle(IntPtr hwnd, int exStyle)
    {
        if (hwnd == IntPtr.Zero) return;
        try
        {
            NativeMethods.SetWindowLong(hwnd, GwlExStyle, new IntPtr(exStyle));
        }
        catch
        {
            // Never let an interop failure break the UI thread.
        }
    }

    public static void SetLayeredAlpha(IntPtr hwnd, byte alpha)
    {
        if (hwnd == IntPtr.Zero) return;
        try
        {
            NativeMethods.SetLayeredWindowAttributes(hwnd, 0, alpha, LwaAlpha);
        }
        catch
        {
            // Ignore interop failures.
        }
    }

    public static void RaiseTopMostNoActivate(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return;
        try
        {
            NativeMethods.SetWindowPos(
                hwnd,
                NativeMethods.HWND_TOPMOST,
                0,
                0,
                0,
                0,
                NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
        }
        catch
        {
            // Best-effort z-order nudge.
        }
    }

    public static void ApplyCaptureProtection(IntPtr hwnd, bool hideFromCapture)
    {
        if (hwnd == IntPtr.Zero) return;
        try
        {
            uint affinity = hideFromCapture ? NativeMethods.WDA_EXCLUDEFROMCAPTURE : NativeMethods.WDA_NONE;
            bool ok = NativeMethods.SetWindowDisplayAffinity(hwnd, affinity);
            if (!ok)
            {
                DiagLog.Warn($"SetWindowDisplayAffinity({affinity}) failed win32={Marshal.GetLastWin32Error()}");
            }
        }
        catch (Exception ex)
        {
            DiagLog.Error("SetWindowDisplayAffinity exception", ex);
        }
    }
}

/// <summary>
/// Main borderless topmost overlay window hosting the WebView2 surface.
/// Supports dynamic click-through (layered + transparent + no-activate), full-color
/// login mode, screen-share protection, opacity and an 8px edge resize grip when
/// the window is interactive.
/// </summary>
internal sealed class OverlayForm : Form
{
    private const int ResizeGrip = 8;

    private const int HtCaption = 2;
    private const int HtLeft = 10;
    private const int HtRight = 11;
    private const int HtTop = 12;
    private const int HtTopLeft = 13;
    private const int HtTopRight = 14;
    private const int HtBottom = 15;
    private const int HtBottomLeft = 16;
    private const int HtBottomRight = 17;

    private readonly System.Windows.Forms.Timer _boundsDebounceTimer;

    private bool _clickThrough = true;
    private bool _loginMode;
    private bool _hideFromCapture = true;
    private double _opacityLevel = AppConstants.DefaultOpacity;

    /// <summary>Raised ~220ms after the last move/resize so the controller can persist the frame.</summary>
    public event Action<Rectangle>? BoundsChangedDebounced;

    /// <summary>Hook that receives WM_HOTKEY messages (forward to HotKeyManager.HandleWndProc).</summary>
    public HotKeyMessageHandler? HotKeyMessage { get; set; }

    public bool ClickThrough => _clickThrough;
    public bool LoginMode => _loginMode;
    public bool HideFromCapture => _hideFromCapture;
    public double OpacityLevel => _opacityLevel;
    public bool IsInteractive => !_clickThrough || _loginMode;

    public OverlayForm()
    {
        Text = "LazyScout";
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        BackColor = Color.FromArgb(14, 16, 21);
        DoubleBuffered = true;
        MinimumSize = new Size(220, 180);
        KeyPreview = true;
        Padding = new Padding(0);

        SetStyle(ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.OptimizedDoubleBuffer, true);

        _boundsDebounceTimer = new System.Windows.Forms.Timer { Interval = 220 };
        _boundsDebounceTimer.Tick += (_, _) =>
        {
            _boundsDebounceTimer.Stop();
            BoundsChangedDebounced?.Invoke(Bounds);
        };
    }

    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams cp = base.CreateParams;
            // Keep WS_EX_LAYERED permanently set so toggling click-through never recreates
            // or blanks the WebView2 DirectComposition surface.
            cp.ExStyle |= WindowShellInterop.WsExToolWindow | WindowShellInterop.WsExLayered;
            if (_clickThrough && !_loginMode)
            {
                cp.ExStyle |= WindowShellInterop.WsExTransparent | WindowShellInterop.WsExNoActivate;
            }
            return cp;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Padding = IsInteractive ? new Padding(ResizeGrip) : new Padding(0);
        WindowShellInterop.ApplyCaptureProtection(Handle, _hideFromCapture);
        ApplyExStyle();
        DiagLog.Info($"OverlayForm handle created bounds={Bounds} dpi={DeviceDpi} exStyle=0x{WindowShellInterop.GetExStyle(Handle):X}");
    }

    protected override void OnMove(EventArgs e)
    {
        base.OnMove(e);
        ScheduleBoundsDebounced();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        ScheduleBoundsDebounced();
    }

    private void ScheduleBoundsDebounced()
    {
        if (_boundsDebounceTimer == null) return;
        _boundsDebounceTimer.Stop();
        _boundsDebounceTimer.Start();
    }

    /// <summary>Hosts the WebViewHost control (docked to fill the client area).</summary>
    public void AttachContent(Control control)
    {
        if (control == null) return;
        control.Dock = DockStyle.Fill;
        if (!Controls.Contains(control))
        {
            Controls.Add(control);
        }
        if (IsHandleCreated)
        {
            ApplyExStyle();
        }
    }

    /// <summary>Applies or removes WDA_EXCLUDEFROMCAPTURE for screen-share stealth.</summary>
    public void ApplyProtection(bool hideFromCapture)
    {
        _hideFromCapture = hideFromCapture;
        if (IsHandleCreated)
        {
            WindowShellInterop.ApplyCaptureProtection(Handle, _hideFromCapture);
        }
    }

    /// <summary>
    /// Switches between click-through stealth and interactive (operate / login) mode.
    /// In click-through mode the window gets WS_EX_LAYERED | WS_EX_TRANSPARENT |
    /// WS_EX_NOACTIVATE; in interactive mode those bits are removed and the 8px
    /// resize grip padding is enabled.
    /// </summary>
    public void ApplyClickThrough(bool clickThrough, bool loginMode)
    {
        bool wasInteractive = IsInteractive;
        _clickThrough = clickThrough;
        _loginMode = loginMode;
        bool interactive = IsInteractive;
        if (wasInteractive != interactive || Padding.All != (interactive ? ResizeGrip : 0))
        {
            Padding = interactive ? new Padding(ResizeGrip) : new Padding(0);
        }
        if (IsHandleCreated)
        {
            ApplyExStyle();
        }
        if (wasInteractive != interactive)
        {
            Invalidate();
        }
    }

    /// <summary>Applies window opacity cleanly (0.15..1.0) via SetLayeredWindowAttributes.</summary>
    public void ApplyOpacityLevel(double opacity)
    {
        _opacityLevel = Math.Clamp(opacity, AppConstants.MinOpacity, AppConstants.MaxOpacity);
        if (IsHandleCreated)
        {
            ApplyExStyle();
            Invalidate();
        }
    }

    /// <summary>Raises this top-level overlay above normal windows without activating it.</summary>
    public void RaiseTopMostNoActivate()
    {
        if (IsHandleCreated)
        {
            WindowShellInterop.RaiseTopMostNoActivate(Handle);
        }
    }

    private void ApplyExStyle()
    {
        if (!IsHandleCreated) return;
        int previousStyle = WindowShellInterop.GetExStyle(Handle);
        int style = previousStyle;
        // Always keep WS_EX_LAYERED on the top-level window so WebView2's child surface
        // never gets blanked by layered-bit toggles. Never apply WS_EX_TRANSPARENT or
        // WS_EX_NOACTIVATE to child HWNDs (Panel / WebView2) — Win32 propagates click-through
        // from the top-level window automatically and child flags break DirectComposition paint.
        style |= WindowShellInterop.WsExToolWindow | WindowShellInterop.WsExLayered;

        bool clickThrough = _clickThrough && !_loginMode;
        if (clickThrough)
        {
            style |= WindowShellInterop.WsExTransparent | WindowShellInterop.WsExNoActivate;
        }
        else
        {
            style &= ~(WindowShellInterop.WsExTransparent | WindowShellInterop.WsExNoActivate);
        }

        if (style != previousStyle)
        {
            WindowShellInterop.SetExStyle(Handle, style);
            try
            {
                NativeMethods.SetWindowPos(
                    Handle,
                    IntPtr.Zero,
                    0,
                    0,
                    0,
                    0,
                    NativeMethods.SWP_NOMOVE
                        | NativeMethods.SWP_NOSIZE
                        | NativeMethods.SWP_NOZORDER
                        | NativeMethods.SWP_NOACTIVATE
                        | NativeMethods.SWP_FRAMECHANGED);
            }
            catch
            {
                // Style still takes effect on the next window update.
            }
        }

        byte alpha = (byte)Math.Clamp((int)Math.Round(_opacityLevel * 255.0), 0, 255);
        WindowShellInterop.SetLayeredAlpha(Handle, alpha);
    }

    /// <summary>Re-applies interaction styles to the top-level overlay window.</summary>
    public void RefreshInteractionStyles()
    {
        if (IsHandleCreated)
        {
            ApplyExStyle();
        }
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == NativeMethods.WM_HOTKEY)
        {
            HotKeyMessage?.Invoke(ref m);
            base.WndProc(ref m);
            return;
        }

        if (m.Msg == NativeMethods.WM_NCHITTEST && IsInteractive)
        {
            if (TryResizeHitTest(ref m))
            {
                return;
            }
        }

        base.WndProc(ref m);
    }

    private bool TryResizeHitTest(ref Message m)
    {
        if (WindowState != FormWindowState.Normal) return false;
        Point screenPoint;
        try
        {
            screenPoint = Cursor.Position;
        }
        catch
        {
            return false;
        }
        Point p = PointToClient(screenPoint);
        int w = ClientSize.Width;
        int h = ClientSize.Height;
        if (w <= 0 || h <= 0) return false;

        bool left = p.X < ResizeGrip;
        bool right = p.X >= w - ResizeGrip;
        bool top = p.Y < ResizeGrip;
        bool bottom = p.Y >= h - ResizeGrip;

        int hit = 0;
        if (left && top) hit = HtTopLeft;
        else if (right && top) hit = HtTopRight;
        else if (left && bottom) hit = HtBottomLeft;
        else if (right && bottom) hit = HtBottomRight;
        else if (left) hit = HtLeft;
        else if (right) hit = HtRight;
        else if (top) hit = HtTop;
        else if (bottom) hit = HtBottom;

        if (hit == 0) return false;
        // Keep the caption constant referenced so the drag fallback stays obvious.
        _ = HtCaption;
        m.Result = (IntPtr)hit;
        return true;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _boundsDebounceTimer.Stop();
            _boundsDebounceTimer.Dispose();
        }
        base.Dispose(disposing);
    }
}
