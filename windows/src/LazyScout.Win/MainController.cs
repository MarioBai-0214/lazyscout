using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using LazyScout.Core;

namespace LazyScout.Win;

/// <summary>
/// Orchestrates persisted <see cref="AppState"/>, the overlay/edge-dock/HUD forms,
/// the tray menu, global hotkeys and the WebView2 host. Implements every user-facing
/// action of LazyScout v0.5.2 for Windows.
/// </summary>
internal sealed class MainController : IDisposable
{
    private const double OpacityStep = 0.05;

    private readonly AppState _state;
    private readonly string _configPath;
    private readonly string _sharedAssetsDir;
    private readonly OverlayForm _overlay;
    private readonly EdgeDockForm _dock;
    private readonly HudForm _hud;
    private readonly WebViewHost _web;
    private readonly HotKeyManager _hotKeys;
    private readonly TrayMenuController _tray;

    private string _sourceKind = "start"; // "start" / "web" / "video" / "novel"
    private string _currentUrl = "";
    private string _currentPath = "";
    private string _currentTitle = "LazyScout";

    private DisplayMode _loginSavedDisplay = DisplayMode.Sketch;
    private double _loginSavedOpacity = AppConstants.DefaultOpacity;

    private bool _visible;
    private bool _disposed;
    private bool _webReady;

    private bool _samplingActive;
    private bool _samplingWasVisible;
    private int _samplingRemaining;
    private System.Windows.Forms.Timer? _sampleTimer;
    private System.Windows.Forms.Timer? _reapplyTimer;
    private ContextMenuStrip? _contentMenu;

    private enum MimicDialogChoice
    {
        Cancel,
        Capture,
        Eyedropper
    }

    // ---------------------------------------------------------------- properties

    public AppState State => _state;

    public bool IsOverlayVisible => _visible;

    public bool IsInteractiveActive => !_state.ClickThrough || _state.LoginMode;

    public string SourceKind => _sourceKind;

    public string CurrentTarget
    {
        get
        {
            if (_sourceKind == "web") return _currentUrl;
            if (_sourceKind == "video" || _sourceKind == "novel") return _currentPath;
            return "";
        }
    }

    public string CurrentTitle => _currentTitle;

    private string LangCode => _state.Language == "en" ? "en" : "zh";

    private string L(string zh, string en) => L10n.Pick(_state.IsEnglish, zh, en);

    // ---------------------------------------------------------------- construction

    public MainController()
    {
        _configPath = AppState.DefaultConfigPath();
        _state = AppState.LoadFromFile(_configPath);
        _sharedAssetsDir = ResolveSharedAssetsDir();

        // Remember the stealth appearance so login mode can restore it afterwards.
        bool alreadyLoginState = _state.Display == DisplayMode.Original
            && !_state.ClickThrough
            && _state.Opacity >= 0.999;
        _loginSavedDisplay = alreadyLoginState ? DisplayMode.Sketch : _state.Display;
        _loginSavedOpacity = alreadyLoginState ? AppConstants.DefaultOpacity : _state.Opacity;
        if (_state.LoginMode)
        {
            _state.ClickThrough = false;
            _state.Display = DisplayMode.Original;
            _state.Opacity = AppConstants.MaxOpacity;
        }

        _overlay = new OverlayForm();
        _dock = new EdgeDockForm();
        _hud = new HudForm();
        _web = new WebViewHost();
        _hotKeys = new HotKeyManager();

        _overlay.AttachContent(_web.Control);
        _overlay.HotKeyMessage = _hotKeys.HandleWndProc;
        _overlay.BoundsChangedDebounced += OnBoundsChangedDebounced;
        _overlay.Move += (_, _) => SyncDockAnchor();
        _overlay.Resize += (_, _) => SyncDockAnchor();

        _dock.ActionRequested += OnDockAction;
        _dock.ContentMenuRequested += ShowContentMenu;
        _dock.AddMarkRequested += AddCurrentMark;
        _dock.MarkRequested += OnDockMarkRequested;
        _dock.MarkDeleteRequested += OnDockMarkDeleteRequested;
        _dock.OverlayNudgeRequested += OnDockNudge;
        _dock.OverlayNudgeCompleted += PersistFrameNow;

        _web.MessageReceived += OnWebMessage;
        _web.NavigationCompleted += OnNavigationCompleted;
        _web.NavigationFailed += OnNavigationFailed;

        _hotKeys.HotKeyPressed += OnHotKeyPressed;

        _tray = new TrayMenuController(this);
    }

    // ---------------------------------------------------------------- startup

    public void Start()
    {
        // Create the overlay handle early so global hotkeys can bind to it.
        IntPtr hwnd = _overlay.Handle;

        ApplyProtection();
        ApplyFrameFromState();
        _overlay.ApplyClickThrough(_state.ClickThrough, _state.LoginMode);
        _overlay.ApplyOpacityLevel(_state.Opacity);

        _overlay.Show();
        _visible = true;
        _overlay.RaiseTopMostNoActivate();

        SyncDockState();
        _dock.Show();
        SyncDockState();
        _dock.RaiseTopMostNoActivate();

        DiagLog.Info($"MainController.Start version={AppConstants.Version} assets={_sharedAssetsDir} scene={_state.Scene} bounds={_overlay.Bounds} display={_state.Display} opacity={_state.Opacity:0.00}");

        try
        {
            _hotKeys.RegisterAll(hwnd);
        }
        catch
        {
            // HotKeyManager never throws on conflict; guard unexpected interop errors.
        }

        StartWebInitialization();
        _tray.Refresh();

        IReadOnlyList<HotKeyBinding> failed = _hotKeys.FailedBindings;
        if (failed != null && failed.Count > 0)
        {
            string names = string.Join(", ", failed.Select(b => string.IsNullOrWhiteSpace(b.Label) ? b.Id.ToString() : b.Label));
            Flash(L("部分热键被占用：", "Some hotkeys are already in use: ") + names);
        }
    }

    private static string ResolveSharedAssetsDir()
    {
        string baseDir = AppContext.BaseDirectory;
        try
        {
            if (File.Exists(Path.Combine(baseDir, "start.html")))
            {
                return baseDir;
            }
        }
        catch
        {
            // Fall through to parent walk.
        }

        try
        {
            var dir = new DirectoryInfo(baseDir);
            for (int i = 0; i < 6 && dir != null; i++)
            {
                dir = dir.Parent;
                if (dir == null) break;
                if (File.Exists(Path.Combine(dir.FullName, "start.html"))
                    && File.Exists(Path.Combine(dir.FullName, "novel.html")))
                {
                    return dir.FullName;
                }
            }
        }
        catch
        {
            // Fall back to the executable directory.
        }
        return baseDir;
    }

    private void StartWebInitialization()
    {
        Task<bool>? task;
        try
        {
            task = _web.InitializeAsync(_sharedAssetsDir);
        }
        catch (Exception ex)
        {
            Flash(L("WebView2 初始化失败：", "WebView2 init failed: ") + ex.Message);
            return;
        }
        if (task == null)
        {
            Flash(L("WebView2 初始化失败", "WebView2 init failed"));
            return;
        }
        task.ContinueWith(t =>
        {
            bool ok = false;
            string error = "";
            try
            {
                if (t.IsCompletedSuccessfully) ok = t.Result;
                else if (t.IsFaulted) error = t.Exception?.GetBaseException().Message ?? "error";
                else if (t.IsCanceled) error = "canceled";
            }
            catch (Exception ex)
            {
                error = ex.Message;
            }
            RunOnUi(() => OnWebInitialized(ok, error));
        }, TaskScheduler.Default);
    }

    private void OnWebInitialized(bool ok, string error)
    {
        if (_disposed) return;
        if (!ok)
        {
            DiagLog.Error($"OnWebInitialized failed: {error}");
            Flash(L("WebView2 初始化失败，请安装 WebView2 Runtime：", "WebView2 init failed — install WebView2 Runtime: ") + error);
            return;
        }
        DiagLog.Info("OnWebInitialized ok");
        _webReady = true;
        _overlay.PerformLayout();
        _overlay.RefreshInteractionStyles();
        _dock.RaiseTopMostNoActivate();
        if (_webReady)
        {
            try
            {
                _web.SetLanguage(LangCode);
                _web.ApplyMuted(_state.Muted);
            }
            catch
            {
                // Ignore transient webview errors.
            }
        }
        RestoreLastSource();
        ApplyGhost();
        ApplySmartFocus();
        ApplyNovelStyleIfNeeded();
        SyncDockState();
        _tray.Refresh();
    }

    private void RunOnUi(Action action)
    {
        if (_disposed) return;
        try
        {
            if (_overlay.IsHandleCreated && _overlay.InvokeRequired)
            {
                _overlay.BeginInvoke(action);
            }
            else
            {
                action();
            }
        }
        catch (ObjectDisposedException)
        {
            // Window already gone.
        }
        catch (InvalidOperationException)
        {
            // Handle not created or already destroyed.
        }
    }

    private void RestoreLastSource()
    {
        string kind = _state.LastSourceKind ?? "start";
        string source = _state.LastSource ?? "";
        if (kind == "web" && IsHttpUrl(source))
        {
            NavigateUrl(source);
            return;
        }
        if (kind == "video" && !string.IsNullOrWhiteSpace(source) && File.Exists(source))
        {
            OpenLocalVideo(source);
            return;
        }
        if (kind == "novel" && !string.IsNullOrWhiteSpace(source) && File.Exists(source))
        {
            OpenLocalNovel(source);
            return;
        }
        GoHomeInternal();
    }

    // ---------------------------------------------------------------- frame / state persistence

    private static RectD ToRectD(Rectangle r) => new(r.X, r.Y, r.Width, r.Height);

    private static Rectangle ToRectangle(RectD r)
    {
        return new Rectangle(
            (int)Math.Round(r.X),
            (int)Math.Round(r.Y),
            Math.Max(1, (int)Math.Round(r.Width)),
            Math.Max(1, (int)Math.Round(r.Height)));
    }

    private static bool IsFrameUsable(RectD frame)
    {
        if (double.IsNaN(frame.X) || double.IsNaN(frame.Y) || double.IsNaN(frame.Width) || double.IsNaN(frame.Height)) return false;
        if (double.IsInfinity(frame.X) || double.IsInfinity(frame.Y) || double.IsInfinity(frame.Width) || double.IsInfinity(frame.Height)) return false;
        if (frame.Width < 200 || frame.Height < 180) return false;
        Rectangle rect = ToRectangle(frame);
        foreach (Screen screen in Screen.AllScreens)
        {
            Rectangle inter = Rectangle.Intersect(screen.WorkingArea, rect);
            if (inter.Width >= 80 && inter.Height >= 80) return true;
        }
        return false;
    }

    private void ApplyFrameFromState()
    {
        SceneSnapshot? snapshot = _state.GetSceneSnapshot(_state.Scene);
        RectD? stored = snapshot?.Frame;
        if (stored.HasValue && IsFrameUsable(stored.Value))
        {
            _overlay.Bounds = ToRectangle(stored.Value);
        }
        else
        {
            _overlay.Bounds = DefaultFrameForScene(_state.Scene);
        }
    }

    private Rectangle DefaultFrameForScene(SceneMode mode)
    {
        Rectangle work = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1280, 800);
        RectD d = AppConstants.DefaultFrame(mode, work.Width, work.Height);
        int w = Math.Max(220, Math.Min(work.Width - 8, (int)Math.Round(d.Width)));
        int h = Math.Max(180, Math.Min(work.Height - 8, (int)Math.Round(d.Height)));
        int x = work.Left + (int)Math.Round(d.X);
        int y = work.Top + (int)Math.Round(d.Y);
        x = Math.Min(Math.Max(x, work.Left + 4), Math.Max(work.Left + 4, work.Right - w - 4));
        y = Math.Min(Math.Max(y, work.Top + 4), Math.Max(work.Top + 4, work.Bottom - h - 4));
        return new Rectangle(x, y, w, h);
    }

    private void OnBoundsChangedDebounced(Rectangle bounds)
    {
        if (_disposed) return;
        PersistFrameNow(bounds);
        SyncDockAnchor();
    }

    public void PersistFrameNow()
    {
        PersistFrameNow(_overlay.Bounds);
    }

    private void PersistFrameNow(Rectangle bounds)
    {
        if (_disposed) return;
        if (bounds.Width <= 0 || bounds.Height <= 0) return;
        _state.PersistSceneSnapshot(_state.Scene, ToRectD(bounds));
        SceneSnapshot? snapshot = _state.GetSceneSnapshot(_state.Scene);
        if (snapshot != null)
        {
            snapshot.Opacity = _state.Opacity;
            snapshot.DisplayMode = (int)_state.Display;
        }
        Save();
    }

    private void Save()
    {
        if (_disposed) return;
        try
        {
            _state.SaveToFile(_configPath);
        }
        catch
        {
            // Config persistence must never crash the app.
        }
    }

    // ---------------------------------------------------------------- visual application

    private void ApplyProtection()
    {
        _overlay.ApplyProtection(_state.ScreenShareHidden);
        _dock.ApplyProtection(_state.ScreenShareHidden);
        _hud.ApplyProtection(_state.ScreenShareHidden);
    }

    private void ApplyInteractionAndDisplay()
    {
        _overlay.ApplyProtection(_state.ScreenShareHidden);
        _overlay.ApplyClickThrough(_state.ClickThrough, _state.LoginMode);
        _overlay.ApplyOpacityLevel(_state.Opacity);
        ApplyGhost();
        ApplySmartFocus();
        SyncDockState();
    }

    private static double Clamp01(double v) => Math.Clamp(v, 0.0, 1.0);

    private static int ClampByte(double v) => (int)Math.Round(Clamp01(v) * 255.0);

    private static bool IsSystemDarkTheme()
    {
        try
        {
            using Microsoft.Win32.RegistryKey? key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            if (key != null)
            {
                object? value = key.GetValue("AppsUseLightTheme");
                if (value is int i) return i == 0;
            }
        }
        catch
        {
            // Registry unavailable: default to light theme (dark sketch lines).
        }
        return false;
    }

    private RgbColor ComputeGhostLineRgb(DisplayMode mode)
    {
        if (mode == DisplayMode.Mimic && _state.MimicHasSample)
        {
            return new RgbColor(Clamp01(_state.MimicLineR), Clamp01(_state.MimicLineG), Clamp01(_state.MimicLineB));
        }
        return IsSystemDarkTheme()
            ? new RgbColor(0.95, 0.95, 0.95)
            : new RgbColor(0.05, 0.05, 0.05);
    }

    private void ApplyGhost()
    {
        if (!_webReady) return;
        DisplayMode mode = _visible && _sourceKind != "start" ? _state.Display : DisplayMode.Original;
        RgbColor rgb = ComputeGhostLineRgb(mode);
        string field = "";
        if (mode == DisplayMode.Mimic && _state.MimicHasSample)
        {
            field = _state.MimicCardFieldB64 ?? "";
        }
        try
        {
            _web.ApplyGhost(mode, rgb, _state.Scene, field);
        }
        catch
        {
            // Ignore transient webview errors.
        }
    }

    private void ApplyNovelStyleIfNeeded()
    {
        if (!_webReady || _sourceKind != "novel") return;
        RgbColor rgb = ComputeGhostLineRgb(_state.Display);
        double lum = 0.2126 * rgb.R + 0.7152 * rgb.G + 0.0722 * rgb.B;
        bool isDark = lum > 0.5;
        try
        {
            _web.ApplyNovelStyle(isDark, _state.NovelLogStyle);
        }
        catch
        {
            // Ignore transient webview errors.
        }
    }

    private bool EffectiveSmartFocus => _state.SmartFocus
        && _state.ClickThrough
        && !_state.LoginMode
        && _sourceKind != "start"
        && _sourceKind != "novel";

    private void ApplySmartFocus()
    {
        if (!_webReady) return;
        bool enabled = EffectiveSmartFocus && _visible;
        try
        {
            _web.ApplySmartFocus(enabled, _state.Scene);
        }
        catch
        {
            // Ignore transient webview errors.
        }
    }

    private void ApplyAfterContentChange()
    {
        if (_webReady)
        {
            try
            {
                _web.SetLanguage(LangCode);
                _web.ApplyMuted(_state.Muted);
            }
            catch
            {
                // Ignore transient webview errors.
            }
        }
        ApplyGhost();
        ApplyNovelStyleIfNeeded();
        ApplySmartFocus();
        Save();
        SyncDockState();
        _tray.Refresh();
    }

    private void Flash(string text)
    {
        if (_disposed || string.IsNullOrEmpty(text)) return;
        try
        {
            _hud.ShowToast(text, _overlay.Bounds);
        }
        catch
        {
            // HUD is best-effort.
        }
    }

    // ---------------------------------------------------------------- dock wiring

    private void SyncDockAnchor()
    {
        if (_disposed || _dock.IsDisposed) return;
        _dock.UpdateAnchor(_overlay.Bounds, _state.EdgeDockSide);
    }

    private void SyncDockState()
    {
        if (_disposed || _dock.IsDisposed) return;
        List<SavedMark> visibleMarks = _state.VisibleMarks().Take(AppConstants.EdgeDockMaxVisibleMarks).ToList();
        string target = CurrentTarget;
        int activeIndex = -1;
        if (!string.IsNullOrEmpty(target))
        {
            for (int i = 0; i < visibleMarks.Count; i++)
            {
                if (visibleMarks[i].Target == target)
                {
                    activeIndex = i;
                    break;
                }
            }
        }
        var dockState = new DockState
        {
            InteractiveActive = IsInteractiveActive,
            LoginMode = _state.LoginMode,
            Muted = _state.Muted,
            IsNovel = _sourceKind == "novel",
            NovelLogStyle = _state.NovelLogStyle,
            MimicActive = _state.Display == DisplayMode.Mimic && _state.MimicHasSample,
            MimicColor = Color.FromArgb(
                ClampByte(_state.MimicLineR),
                ClampByte(_state.MimicLineG),
                ClampByte(_state.MimicLineB)),
            DisplayMode = _state.Display,
            Marks = visibleMarks,
            ActiveMarkIndex = activeIndex,
            IsEnglish = _state.IsEnglish,
            Side = _state.EdgeDockSide
        };
        _dock.UpdateAnchor(_overlay.Bounds, _state.EdgeDockSide);
        _dock.SetState(dockState);
    }

    private void OnDockAction(int index)
    {
        switch (index)
        {
            case 0:
                ToggleClickThrough();
                break;
            case 1:
                ToggleGhost();
                break;
            case 2:
                ToggleLoginMode();
                break;
            case 3:
                ToggleMute();
                break;
            case 4:
                TriggerCardMimicCapture();
                break;
            case 5:
                ShowContentMenu(GetCursorScreenPoint());
                break;
            case 6:
                HideWindow();
                break;
        }
    }

    private Point GetCursorScreenPoint()
    {
        try
        {
            return Cursor.Position;
        }
        catch
        {
            return new Point(_overlay.Right, _overlay.Top);
        }
    }

    private void OnDockNudge(int dx, int dy)
    {
        if (dx == 0 && dy == 0) return;
        _overlay.Location = new Point(_overlay.Left + dx, _overlay.Top + dy);
    }

    private void OnDockMarkRequested(int visibleIndex)
    {
        IReadOnlyList<SavedMark> marks = _state.VisibleMarks();
        if (visibleIndex < 0 || visibleIndex >= marks.Count) return;
        if (visibleIndex >= AppConstants.EdgeDockMaxVisibleMarks) return;
        OpenSavedMark(marks[visibleIndex]);
    }

    private void OnDockMarkDeleteRequested(int visibleIndex)
    {
        IReadOnlyList<SavedMark> marks = _state.VisibleMarks();
        if (visibleIndex < 0 || visibleIndex >= marks.Count) return;
        if (visibleIndex >= AppConstants.EdgeDockMaxVisibleMarks) return;
        DeleteMark(marks[visibleIndex].Target);
    }

    private void ShowContentMenu(Point screenPoint)
    {
        try
        {
            _contentMenu?.Dispose();
        }
        catch
        {
            // Ignore disposal races.
        }
        var menu = new ContextMenuStrip();
        menu.Items.Add(new ToolStripMenuItem(L("打开 / 粘贴链接…", "Open / Paste Link…"), null, (_, _) => OpenUrlPrompt()));
        menu.Items.Add(new ToolStripMenuItem(L("从剪贴板打开", "Open from Clipboard"), null, (_, _) => LoadClipboard()));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem(L("打开本地视频…", "Open Local Video…"), null, (_, _) => OpenLocalVideoDialog()));
        menu.Items.Add(new ToolStripMenuItem(L("打开本地小说 (.txt / .md)…", "Open Local Novel (.txt / .md)…"), null, (_, _) => OpenLocalNovelDialog()));
        _contentMenu = menu;
        try
        {
            NativeMethods.SetForegroundWindow(_dock.IsHandleCreated ? _dock.Handle : _overlay.Handle);
        }
        catch
        {
            // Best effort.
        }
        menu.Show(screenPoint);
    }

    // ---------------------------------------------------------------- window visibility

    public void ToggleVisibility()
    {
        if (_visible)
        {
            HideWindow();
        }
        else
        {
            ShowWindow();
        }
    }

    public void HideWindow()
    {
        if (!_visible) return;
        PauseMedia();
        try
        {
            _hud.HideHud();
        }
        catch
        {
            // Ignore.
        }
        _dock.CollapseAll();
        _visible = false;
        _overlay.Hide();
        _dock.Hide();
        ApplyGhost();
        ApplySmartFocus();
        SyncDockState();
        _tray.Refresh();
    }

    public void ShowWindow()
    {
        if (!_visible)
        {
            _overlay.Show();
            _visible = true;
            _overlay.RaiseTopMostNoActivate();
            SyncDockState();
            _dock.Show();
            SyncDockState();
            _dock.RaiseTopMostNoActivate();
        }
        else
        {
            if (!_overlay.Visible) _overlay.Show();
            _overlay.RaiseTopMostNoActivate();
            if (!_dock.Visible)
            {
                SyncDockState();
                _dock.Show();
                SyncDockState();
            }
            _dock.RaiseTopMostNoActivate();
        }
        if (!_state.ClickThrough || _state.LoginMode)
        {
            try
            {
                _overlay.Activate();
            }
            catch
            {
                // Ignore activation failures.
            }
        }
        ApplyProtection();
        ApplyGhost();
        ApplySmartFocus();
        ApplyNovelStyleIfNeeded();
        if (_webReady)
        {
            try
            {
                _web.ApplyMuted(_state.Muted);
            }
            catch
            {
                // Ignore.
            }
        }
        SyncDockState();
        _tray.Refresh();
    }

    private void EnsureOverlayShown()
    {
        if (!_visible)
        {
            ShowWindow();
            return;
        }
        if (!_overlay.Visible)
        {
            _overlay.Show();
        }
        if (!_dock.Visible)
        {
            SyncDockState();
            _dock.Show();
            SyncDockState();
        }
        _dock.RaiseTopMostNoActivate();
    }

    private void PauseMedia()
    {
        if (!_webReady) return;
        try
        {
            _ = _web.ExecuteScriptAsync(
                "(function(){try{var l=document.querySelectorAll('video,audio');for(var i=0;i<l.length;i++){try{l[i].pause();}catch(e){}}var n=window.__stealthNovelPauseAutoScroll;if(typeof n==='function'){try{n();}catch(e){}}}catch(e){}})()");
        }
        catch
        {
            // Ignore.
        }
    }

    // ---------------------------------------------------------------- operate / login / disguise

    /// <summary>⌥T: Stealth Operate keeps the disguise but disables click-through and pauses Smart Focus.</summary>
    public void ToggleClickThrough()
    {
        if (_state.LoginMode)
        {
            ToggleLoginMode();
            return;
        }
        _state.ClickThrough = !_state.ClickThrough;
        ApplyInteractionAndDisplay();
        if (!_state.ClickThrough)
        {
            EnsureOverlayShown();
            try
            {
                _overlay.Activate();
            }
            catch
            {
                // Ignore activation failures.
            }
        }
        Save();
        SyncDockState();
        _tray.Refresh();
        Flash(_state.ClickThrough
            ? L("摸鱼态：穿透隐身", "Stealth: Click-through")
            : L("摸鱼操作：保持伪装可点击", "Stealth Operate: Clickable"));
    }

    /// <summary>⌥⇧B: Full-color opaque clickable login mode; pressing again (or ⌥T) returns to stealth.</summary>
    public void ToggleLoginMode()
    {
        if (!_state.LoginMode)
        {
            bool alreadyLoginState = _state.Display == DisplayMode.Original
                && !_state.ClickThrough
                && _state.Opacity >= 0.999;
            _loginSavedDisplay = alreadyLoginState ? DisplayMode.Sketch : _state.Display;
            _loginSavedOpacity = alreadyLoginState ? AppConstants.DefaultOpacity : _state.Opacity;
            _state.LoginMode = true;
            _state.ClickThrough = false;
            _state.Display = DisplayMode.Original;
            _state.Opacity = AppConstants.MaxOpacity;
            ApplyInteractionAndDisplay();
            EnsureOverlayShown();
            try
            {
                _overlay.Activate();
            }
            catch
            {
                // Ignore activation failures.
            }
            Save();
            SyncDockState();
            _tray.Refresh();
            Flash(L("登录模式：原色 + 可点击", "Login Mode: Full Color"));
        }
        else
        {
            ExitLoginMode();
        }
    }

    private void ExitLoginMode()
    {
        if (!_state.LoginMode)
        {
            _state.ClickThrough = true;
            return;
        }
        _state.LoginMode = false;
        _state.Display = _loginSavedDisplay;
        _state.Opacity = Math.Clamp(_loginSavedOpacity, AppConstants.MinOpacity, AppConstants.MaxOpacity);
        _state.ClickThrough = true;
        ApplyInteractionAndDisplay();
        Save();
        SyncDockState();
        _tray.Refresh();
        Flash(L("已恢复摸鱼", "Back to Stealth"));
    }

    private void ExitLoginModeSilently()
    {
        if (!_state.LoginMode) return;
        _state.LoginMode = false;
        _state.Display = _loginSavedDisplay;
        _state.Opacity = Math.Clamp(_loginSavedOpacity, AppConstants.MinOpacity, AppConstants.MaxOpacity);
        _state.ClickThrough = true;
    }

    public void ToggleGhost()
    {
        if (_sourceKind == "novel")
        {
            ToggleNovelLogStyle();
            return;
        }
        CycleDisplayMode();
    }

    public void CycleDisplayMode()
    {
        DisplayMode next;
        switch (_state.Display)
        {
            case DisplayMode.Sketch:
                next = DisplayMode.Gray;
                break;
            case DisplayMode.Gray:
                next = DisplayMode.Original;
                break;
            case DisplayMode.Original:
                next = _state.MimicHasSample ? DisplayMode.Mimic : DisplayMode.Sketch;
                break;
            case DisplayMode.Mimic:
                next = DisplayMode.Sketch;
                break;
            default:
                next = DisplayMode.Sketch;
                break;
        }
        SetDisplayMode(next);
    }

    public void SetDisplayMode(DisplayMode mode)
    {
        if (mode != DisplayMode.Original && mode != DisplayMode.Gray && mode != DisplayMode.Sketch && mode != DisplayMode.Mimic)
        {
            mode = DisplayMode.Sketch;
        }
        if (_state.LoginMode) ExitLoginModeSilently();
        _state.Display = mode;
        ApplyInteractionAndDisplay();
        Save();
        SyncDockState();
        _tray.Refresh();
        Flash(L("魔术布：", "Magic Cloth: ") + L10n.DisplayModeTitle(mode, _state.IsEnglish));
    }

    // ---------------------------------------------------------------- scenes

    public void SetSceneMode(SceneMode mode, bool announce = true)
    {
        if (!Enum.IsDefined(typeof(SceneMode), mode)) return;

        if (mode == _state.Scene)
        {
            ApplyInteractionAndDisplay();
            SyncDockState();
            _tray.Refresh();
            if (announce) Flash(L("模式：", "Mode: ") + L10n.SceneTitle(mode, _state.IsEnglish));
            return;
        }

        // Leave login mode quietly so full-color opaque state is not stored in scene memory.
        ExitLoginModeSilently();

        SceneMode oldMode = _state.Scene;
        _state.PersistSceneSnapshot(oldMode, ToRectD(_overlay.Bounds));
        SceneSnapshot? oldSnap = _state.GetSceneSnapshot(oldMode);
        if (oldSnap != null)
        {
            oldSnap.Opacity = _state.Opacity;
            oldSnap.DisplayMode = (int)_state.Display;
        }

        _state.Scene = mode;

        SceneSnapshot? snap = _state.GetSceneSnapshot(mode);
        RectD? storedFrame = snap?.Frame;
        Rectangle targetFrame = storedFrame.HasValue && IsFrameUsable(storedFrame.Value)
            ? ToRectangle(storedFrame.Value)
            : DefaultFrameForScene(mode);
        _overlay.Bounds = targetFrame;

        double opacity = snap?.Opacity ?? AppConstants.DefaultOpacity;
        _state.Opacity = Math.Clamp(opacity, AppConstants.MinOpacity, AppConstants.MaxOpacity);

        DisplayMode display = DisplayMode.Sketch;
        if (snap?.DisplayMode is int rawDisplay && rawDisplay >= 0 && rawDisplay <= 3)
        {
            display = (DisplayMode)rawDisplay;
        }
        _state.Display = display;

        ApplyInteractionAndDisplay();
        Save();
        SyncDockAnchor();
        SyncDockState();
        _tray.Refresh();
        if (announce) Flash(L("模式：", "Mode: ") + L10n.SceneTitle(mode, _state.IsEnglish));
    }

    // ---------------------------------------------------------------- sound / focus / appearance

    public void ToggleMute()
    {
        _state.Muted = !_state.Muted;
        if (_webReady)
        {
            try
            {
                _web.ApplyMuted(_state.Muted);
            }
            catch
            {
                // Ignore.
            }
        }
        Save();
        SyncDockState();
        _tray.Refresh();
        Flash(_state.Muted ? L("已静音", "Muted") : L("已开声音", "Sound On"));
    }

    public void ToggleSmartFocus()
    {
        _state.SmartFocus = !_state.SmartFocus;
        ApplySmartFocus();
        Save();
        _tray.Refresh();
        Flash(_state.SmartFocus ? L("智能聚焦：开", "Smart Focus: On") : L("智能聚焦：关", "Smart Focus: Off"));
    }

    public void ToggleAutoFitAspect()
    {
        _state.AutoFitAspect = !_state.AutoFitAspect;
        Save();
        _tray.Refresh();
        Flash(_state.AutoFitAspect ? L("自动贴合比例：开", "Auto-Fit: On") : L("自动贴合比例：关", "Auto-Fit: Off"));
    }

    public void ToggleScreenShareProtection()
    {
        _state.ScreenShareHidden = !_state.ScreenShareHidden;
        ApplyProtection();
        Save();
        _tray.Refresh();
        Flash(_state.ScreenShareHidden ? L("防投屏隐身：开", "Screen-share stealth: On") : L("防投屏隐身：关", "Screen-share stealth: Off"));
    }

    public void ToggleEdgeDockSide()
    {
        SetEdgeDockSide(_state.EdgeDockSide == "left" ? "right" : "left");
    }

    public void SetEdgeDockSide(string side)
    {
        _state.EdgeDockSide = side == "left" ? "left" : "right";
        Save();
        SyncDockState();
        _tray.Refresh();
        Flash(_state.EdgeDockSide == "left" ? L("侧边小点：左侧", "Edge Dots: Left") : L("侧边小点：右侧", "Edge Dots: Right"));
    }

    public void AdjustOpacity(double delta)
    {
        SetOpacity(_state.Opacity + delta);
    }

    public void SetOpacity(double value)
    {
        if (_state.LoginMode) ExitLoginModeSilently();
        double clamped = Math.Clamp(value, AppConstants.MinOpacity, AppConstants.MaxOpacity);
        double stepped = Math.Round(clamped * 20.0) / 20.0;
        stepped = Math.Clamp(stepped, AppConstants.MinOpacity, AppConstants.MaxOpacity);
        _state.Opacity = Math.Round(stepped, 2);
        ApplyInteractionAndDisplay();
        Save();
        _tray.Refresh();
        Flash($"{Math.Round(_state.Opacity * 100.0):0}%");
    }

    public void ToggleNovelLogStyle()
    {
        _state.NovelLogStyle = !_state.NovelLogStyle;
        ApplyNovelStyleIfNeeded();
        Save();
        SyncDockState();
        _tray.Refresh();
        Flash(_state.NovelLogStyle ? L("小说皮肤：终端日志", "Novel Skin: Terminal Log") : L("小说皮肤：纯净文字", "Novel Skin: Clean Text"));
    }

    public void SetLanguage(string lang)
    {
        string normalized = NormalizeLang(lang);
        _state.Language = normalized;
        if (_webReady)
        {
            try
            {
                _web.SetLanguage(normalized);
            }
            catch
            {
                // Ignore.
            }
        }
        ApplyGhost();
        ApplySmartFocus();
        Save();
        SyncDockState();
        _tray.Refresh();
        Flash(normalized == "en" ? "Language: English" : "界面语言：中文");
    }

    public void ResetWindowFrame()
    {
        _overlay.Bounds = DefaultFrameForScene(_state.Scene);
        SyncDockAnchor();
        PersistFrameNow(_overlay.Bounds);
        SyncDockState();
        Flash(L("已恢复默认窗口大小", "Window Size Reset"));
    }

    public void GoHome()
    {
        GoHomeInternal();
        EnsureOverlayShown();
        SyncDockAnchor();
        SyncDockState();
        _tray.Refresh();
        Flash(L("回到首页", "Back to Home"));
    }

    private void GoHomeInternal()
    {
        _sourceKind = "start";
        _currentUrl = "";
        _currentPath = "";
        _currentTitle = "LazyScout";
        _state.LastSource = "";
        _state.LastSourceKind = "start";
        if (_webReady)
        {
            try
            {
                _web.NavigateStartPage(LangCode);
            }
            catch
            {
                // Ignore.
            }
        }
        ApplyAfterContentChange();
    }

    // ---------------------------------------------------------------- media controls

    public void TogglePlayPause()
    {
        if (_sourceKind == "novel")
        {
            if (_webReady)
            {
                try
                {
                    _ = _web.ExecuteScriptAsync(
                        "(function(){try{if(typeof window.__stealthNovelToggleAutoScroll==='function'){return window.__stealthNovelToggleAutoScroll();}return false;}catch(e){return false;}})()");
                }
                catch
                {
                    // Ignore.
                }
            }
            Flash(L("自动滚屏切换", "Auto-scroll toggled"));
            return;
        }
        if (_webReady)
        {
            try
            {
                _web.TogglePlayPause();
            }
            catch
            {
                // Ignore.
            }
        }
        Flash(L("播放/暂停", "Play/Pause"));
    }

    public void StepMedia(bool forward)
    {
        if (_webReady)
        {
            try
            {
                _web.StepMedia(forward, _state.Scene);
            }
            catch
            {
                // Ignore.
            }
        }
        switch (_state.Scene)
        {
            case SceneMode.Video:
                Flash(forward ? L("快进 10 秒", "Forward 10s") : L("快退 10 秒", "Rewind 10s"));
                break;
            case SceneMode.Novel:
                Flash(forward ? L("下一页", "Next Page") : L("上一页", "Previous Page"));
                break;
            case SceneMode.News:
                Flash(forward ? L("向下滚动", "Scroll Down") : L("向上滚动", "Scroll Up"));
                break;
            default:
                Flash(forward ? L("下一条", "Next") : L("上一条", "Previous"));
                break;
        }
    }

    // ---------------------------------------------------------------- content opening

    private static bool IsHttpUrl(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        if (!Uri.TryCreate(value, UriKind.Absolute, out Uri? uri)) return false;
        return uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps;
    }

    private static string NormalizeLang(string? lang)
    {
        return string.Equals(lang, "en", StringComparison.OrdinalIgnoreCase) ? "en" : "zh";
    }

    public void NavigateUrl(string url)
    {
        if (!IsHttpUrl(url))
        {
            Flash(L("无效链接", "Invalid link"));
            return;
        }
        _sourceKind = "web";
        _currentUrl = url;
        _currentPath = "";
        _currentTitle = MarkWebTitle(url);
        _state.LastSource = url;
        _state.LastSourceKind = "web";
        if (_webReady)
        {
            try
            {
                _web.NavigateUrl(url);
            }
            catch
            {
                // Ignore.
            }
        }
        EnsureOverlayShown();
        ApplyAfterContentChange();
    }

    private string MarkWebTitle(string url)
    {
        if (_webReady && !string.IsNullOrWhiteSpace(_web.CurrentUrl) && _web.CurrentUrl == url && !string.IsNullOrWhiteSpace(_web.CurrentTitle))
        {
            return _web.CurrentTitle.Trim();
        }
        if (Uri.TryCreate(url, UriKind.Absolute, out Uri? uri))
        {
            string host = uri.Host;
            if (host.StartsWith("www.", StringComparison.OrdinalIgnoreCase)) host = host.Substring(4);
            if (!string.IsNullOrWhiteSpace(host)) return host;
        }
        return url;
    }

    public void OpenLocalVideo(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        if (!File.Exists(path))
        {
            Flash(L("文件不存在", "File not found"));
            return;
        }
        string ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext != ".mp4" && ext != ".mov" && ext != ".mkv" && ext != ".webm" && ext != ".m4v")
        {
            Flash(L("只支持 mp4 / mov / mkv / webm / m4v", "Only mp4 / mov / mkv / webm / m4v are supported"));
            return;
        }
        _sourceKind = "video";
        _currentPath = path;
        _currentUrl = "";
        _currentTitle = Path.GetFileNameWithoutExtension(path);
        if (string.IsNullOrWhiteSpace(_currentTitle)) _currentTitle = Path.GetFileName(path);
        _state.LastSource = path;
        _state.LastSourceKind = "video";
        if (_webReady)
        {
            try
            {
                _web.NavigateLocalVideo(path);
            }
            catch
            {
                // Ignore.
            }
        }
        EnsureOverlayShown();
        ApplyAfterContentChange();
    }

    public void OpenLocalNovel(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        if (!File.Exists(path))
        {
            Flash(L("文件不存在", "File not found"));
            return;
        }
        string ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext != ".txt" && ext != ".md")
        {
            Flash(L("只支持 .txt / .md 小说", "Only .txt / .md novels are supported"));
            return;
        }
        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(path);
        }
        catch
        {
            Flash(L("读取失败", "Failed to read file"));
            return;
        }
        string text;
        try
        {
            text = NovelEncoding.DecodeTextFile(bytes);
        }
        catch
        {
            text = Encoding.UTF8.GetString(bytes);
        }
        string title = Path.GetFileNameWithoutExtension(path);
        if (string.IsNullOrWhiteSpace(title)) title = Path.GetFileName(path);

        _sourceKind = "novel";
        _currentPath = path;
        _currentUrl = "";
        _currentTitle = title;
        _state.LastSource = path;
        _state.LastSourceKind = "novel";

        if (_state.Scene != SceneMode.Novel)
        {
            SetSceneMode(SceneMode.Novel, announce: false);
        }
        if (_webReady)
        {
            try
            {
                _web.NavigateLocalNovel(path, title, text);
            }
            catch
            {
                // Ignore.
            }
        }
        EnsureOverlayShown();
        ApplyAfterContentChange();
    }

    private void LoadLocalFileByPath(string path)
    {
        if (!File.Exists(path))
        {
            Flash(L("文件不存在", "File not found"));
            return;
        }
        string ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext == ".txt" || ext == ".md")
        {
            OpenLocalNovel(path);
        }
        else
        {
            OpenLocalVideo(path);
        }
    }

    public void LoadSourceFromText(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            Flash(L("没找到链接", "No link found"));
            return;
        }
        string trimmed = raw.Trim();
        if (IsHttpUrl(trimmed))
        {
            NavigateUrl(trimmed);
            return;
        }
        string candidatePath = trimmed.Trim('"');
        try
        {
            if (!candidatePath.Contains('\n') && candidatePath.Length > 0 && File.Exists(candidatePath))
            {
                LoadLocalFileByPath(candidatePath);
                return;
            }
        }
        catch
        {
            // Treat as text below.
        }
        string? url = ExtractFirstUrl(raw);
        if (url == null)
        {
            Flash(L("没找到链接", "No link found"));
            return;
        }
        if (url.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                if (Uri.TryCreate(url, UriKind.Absolute, out Uri? fileUri) && fileUri.IsFile)
                {
                    LoadLocalFileByPath(fileUri.LocalPath);
                    return;
                }
            }
            catch
            {
                // Fall through.
            }
        }
        NavigateUrl(url);
    }

    private static string? ExtractFirstUrl(string text)
    {
        string trimmed = text.Trim();
        if (IsHttpUrl(trimmed)) return trimmed;
        try
        {
            foreach (Match match in Regex.Matches(text, @"https?://[^\s<>""'）】]+", RegexOptions.IgnoreCase))
            {
                string candidate = match.Value;
                while (candidate.Length > 0 && ".,;!?)，。；！%".IndexOf(candidate[candidate.Length - 1]) >= 0)
                {
                    candidate = candidate.Substring(0, candidate.Length - 1);
                }
                if (IsHttpUrl(candidate)) return candidate;
            }
        }
        catch
        {
            // Malformed regex/input: no URL.
        }
        return null;
    }

    public void LoadClipboard()
    {
        string? text = null;
        string? file = null;
        try
        {
            if (Clipboard.ContainsFileDropList())
            {
                System.Collections.Specialized.StringCollection files = Clipboard.GetFileDropList();
                if (files != null)
                {
                    foreach (string? f in files)
                    {
                        if (!string.IsNullOrWhiteSpace(f) && File.Exists(f))
                        {
                            file = f;
                            break;
                        }
                    }
                }
            }
            if (file == null && Clipboard.ContainsText())
            {
                text = Clipboard.GetText();
            }
        }
        catch
        {
            Flash(L("无法读取剪贴板", "Could not read clipboard"));
            return;
        }
        if (file != null)
        {
            LoadLocalFileByPath(file);
            return;
        }
        if (string.IsNullOrWhiteSpace(text))
        {
            Flash(L("剪贴板是空的", "Clipboard is empty"));
            return;
        }
        LoadSourceFromText(text!);
    }

    public void OpenUrlPrompt()
    {
        string initial = "";
        try
        {
            if (Clipboard.ContainsText())
            {
                initial = Clipboard.GetText() ?? "";
            }
        }
        catch
        {
            initial = "";
        }

        using var dialog = new Form
        {
            Text = L("打开链接", "Open Link"),
            FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterScreen,
            MinimizeBox = false,
            MaximizeBox = false,
            ShowInTaskbar = false,
            TopMost = true,
            ClientSize = new Size(470, 156)
        };
        var hint = new Label
        {
            Text = L(
                "粘贴网页链接（抖音分享文案也行）；本地视频 / 小说请用菜单打开。",
                "Paste a web link (Douyin share text also works); for local videos/novels use the menu."),
            Bounds = new Rectangle(16, 14, 438, 40),
            AutoSize = false
        };
        var box = new TextBox
        {
            Bounds = new Rectangle(16, 60, 438, 26),
            Text = initial
        };
        var openButton = new Button
        {
            Text = L("打开", "Open"),
            DialogResult = DialogResult.OK,
            Bounds = new Rectangle(280, 106, 84, 30)
        };
        var cancelButton = new Button
        {
            Text = L("取消", "Cancel"),
            DialogResult = DialogResult.Cancel,
            Bounds = new Rectangle(372, 106, 84, 30)
        };
        dialog.Controls.AddRange(new Control[] { hint, box, openButton, cancelButton });
        dialog.AcceptButton = openButton;
        dialog.CancelButton = cancelButton;
        dialog.Shown += (_, _) =>
        {
            box.Focus();
            box.SelectAll();
        };
        if (dialog.ShowDialog() == DialogResult.OK)
        {
            string value = box.Text.Trim();
            if (value.Length > 0)
            {
                LoadSourceFromText(value);
            }
        }
    }

    public void OpenLocalVideoDialog()
    {
        using var dialog = new OpenFileDialog
        {
            Title = L("选择要播放的视频", "Choose a video to play"),
            Filter = "Video (*.mp4;*.mov;*.mkv;*.webm;*.m4v)|*.mp4;*.mov;*.mkv;*.webm;*.m4v|All Files (*.*)|*.*",
            Multiselect = false,
            CheckFileExists = true
        };
        if (ShowDialogWithOverlayDemoted(() => dialog.ShowDialog() == DialogResult.OK) && !string.IsNullOrWhiteSpace(dialog.FileName))
        {
            OpenLocalVideo(dialog.FileName);
        }
    }

    public void OpenLocalNovelDialog()
    {
        using var dialog = new OpenFileDialog
        {
            Title = L("选择本地小说文件", "Choose a local novel"),
            Filter = "Novel (*.txt;*.md)|*.txt;*.md|All Files (*.*)|*.*",
            Multiselect = false,
            CheckFileExists = true
        };
        if (ShowDialogWithOverlayDemoted(() => dialog.ShowDialog() == DialogResult.OK) && !string.IsNullOrWhiteSpace(dialog.FileName))
        {
            OpenLocalNovel(dialog.FileName);
        }
    }

    private bool ShowDialogWithOverlayDemoted(Func<bool> showDialog)
    {
        bool overlayTopMost = _overlay.TopMost;
        bool dockTopMost = _dock.TopMost;
        if (overlayTopMost) _overlay.TopMost = false;
        if (dockTopMost) _dock.TopMost = false;
        try
        {
            return showDialog();
        }
        finally
        {
            try
            {
                if (overlayTopMost) _overlay.TopMost = true;
                if (dockTopMost) _dock.TopMost = true;
                if (_visible)
                {
                    if (!_overlay.Visible) _overlay.Show();
                    if (!_dock.Visible)
                    {
                        SyncDockState();
                        _dock.Show();
                        SyncDockState();
                    }
                    SyncDockAnchor();
                    SyncDockState();
                }
            }
            catch
            {
                // Ignore restore races.
            }
        }
    }

    // ---------------------------------------------------------------- clear cookies

    public void ClearCookiesAndCache()
    {
        string message = L(
            "确定要清除网站登录态、Cookie 与缓存吗？下次打开需要重新登录。",
            "Clear website logins, cookies and cache? You will need to sign in again next time.");
        string caption = L("清除登录态与缓存", "Clear Cookies & Cache");
        DialogResult result = DialogResult.No;
        ShowDialogWithOverlayDemoted(() =>
        {
            result = MessageBox.Show(message, caption, MessageBoxButtons.OKCancel, MessageBoxIcon.Question);
            return result == DialogResult.OK;
        });
        if (result != DialogResult.OK) return;
        _ = ClearCookiesAsync();
    }

    private async Task ClearCookiesAsync()
    {
        bool ok = true;
        try
        {
            await _web.ClearCookiesAndCacheAsync();
        }
        catch
        {
            ok = false;
        }
        RunOnUi(() => Flash(ok ? L("已清除登录态与缓存", "Cookies & cache cleared") : L("清除缓存失败", "Failed to clear cookies & cache")));
    }

    // ---------------------------------------------------------------- saved marks

    public void AddCurrentMark()
    {
        string target = CurrentTarget;
        if (string.IsNullOrWhiteSpace(target))
        {
            Flash(L("当前无可收藏内容", "Nothing to mark"));
            return;
        }
        string kind = _sourceKind == "video" || _sourceKind == "novel" ? _sourceKind : "web";
        string title = string.IsNullOrWhiteSpace(_currentTitle) ? target : _currentTitle.Trim();
        var (mark, updated) = _state.UpsertMark(target, title, kind, (int)_state.Scene);
        Save();
        SyncDockState();
        _tray.Refresh();
        Flash(updated
            ? L("已更新收藏：", "Updated mark: ") + mark.Title
            : L("已收藏：", "Marked: ") + mark.Title);
    }

    public void OpenSavedMark(SavedMark mark)
    {
        if (mark == null || string.IsNullOrWhiteSpace(mark.Target)) return;
        SceneMode storedMode = Enum.IsDefined(typeof(SceneMode), mark.SceneMode) ? (SceneMode)mark.SceneMode : _state.Scene;
        switch (mark.SourceKind)
        {
            case "web":
                if (!IsHttpUrl(mark.Target))
                {
                    Flash(L("无效链接", "Invalid link"));
                    return;
                }
                break;
            case "video":
            case "novel":
                if (!File.Exists(mark.Target))
                {
                    Flash(L("文件不存在", "File not found"));
                    return;
                }
                break;
            default:
                Flash(L("不支持的收藏类型", "Unsupported mark type"));
                return;
        }

        _dock.CollapseMarkColumn();
        if (storedMode != _state.Scene)
        {
            SetSceneMode(storedMode, announce: false);
        }
        switch (mark.SourceKind)
        {
            case "web":
                NavigateUrl(mark.Target);
                break;
            case "video":
                OpenLocalVideo(mark.Target);
                break;
            case "novel":
                OpenLocalNovel(mark.Target);
                break;
        }
        EnsureOverlayShown();
        SyncDockAnchor();
        SyncDockState();
        _tray.Refresh();
    }

    public void DeleteMark(string target)
    {
        if (string.IsNullOrWhiteSpace(target)) return;
        int index = -1;
        for (int i = 0; i < _state.SavedMarks.Count; i++)
        {
            if (_state.SavedMarks[i].Target == target)
            {
                index = i;
                break;
            }
        }
        if (index < 0) return;
        if (_state.RemoveMarkAt(index))
        {
            Save();
            SyncDockState();
            _tray.Refresh();
            Flash(L("已删除收藏", "Mark removed"));
        }
    }

    public void ClearAllMarks()
    {
        if (_state.SavedMarks.Count == 0) return;
        _state.SavedMarks.Clear();
        Save();
        SyncDockState();
        _tray.Refresh();
        Flash(L("已清空收藏", "Marks cleared"));
    }

    // ---------------------------------------------------------------- card mimicry

    public void TriggerCardMimicCapture()
    {
        if (!_state.SuppressMimicCaptureNotice)
        {
            MimicDialogChoice choice = ShowMimicNoticeDialog(out bool suppress);
            if (suppress && !_state.SuppressMimicCaptureNotice)
            {
                _state.SuppressMimicCaptureNotice = true;
                Save();
            }
            if (choice == MimicDialogChoice.Cancel) return;
            if (choice == MimicDialogChoice.Eyedropper)
            {
                SampleMimicBackground();
                return;
            }
        }
        CaptureBackgroundCardAndApplyMimic();
    }

    private MimicDialogChoice ShowMimicNoticeDialog(out bool suppressChecked)
    {
        suppressChecked = false;
        bool en = _state.IsEnglish;
        string title = L10n.Pick(en, "准备「偷瞄」一眼背后的桌布？", "Take a quick 1-frame peek behind the window?");
        string bodyText = L10n.Pick(
            en,
            "背景卡片拟态会拍下窗口正后面的 1 帧静态画面（比如左黑右白的 IDE 和 Excel），像变色龙一样自动算出哪里该用深线、哪里该用浅线，并温柔淡化你的真实文字。\n\n• 仅点击时拍 1 帧，拍完就放手——平时 0 后台录屏、0 联网上传\n• 哪怕只拍 1 帧，Windows 也可能弹出截屏提示，不是我要偷看你摸鱼\n• 不想截屏？点「只用单点吸管（0 截图）」照样 0 权限玩拟态",
            "Card Mimicry takes just 1 static snapshot of the background card directly behind LazyScout (like your split dark IDE and white Excel sheet) so lines adapt per region and gently fade over your real text — camouflage like a chameleon.\n\n• One frame on click only — zero background recording, zero uploads\n• Even a single snapshot may trigger a capture prompt — not us spying on your slacking\n• Prefer zero screenshots? Use the 1-Click Eyedropper for a permission-free mimic.");
        string captureText = L10n.Pick(en, "截取背景卡片", "Capture Card");
        string eyedropperText = L10n.Pick(en, "只用单点吸管（0 截图）", "Use Eyedropper (0 Screenshot)");
        string cancelText = L10n.Pick(en, "取消", "Cancel");
        string suppressText = L10n.Pick(en, "不再提醒", "Don't show again");

        using var dialog = new Form
        {
            Text = L10n.Pick(en, "背景卡片拟态", "Card Mimicry"),
            FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterScreen,
            MinimizeBox = false,
            MaximizeBox = false,
            ShowInTaskbar = false,
            TopMost = true,
            ClientSize = new Size(540, 342)
        };
        var titleLabel = new Label
        {
            Text = title,
            Bounds = new Rectangle(20, 16, 500, 28),
            AutoSize = false,
            Font = new Font("Segoe UI", 11.5f, FontStyle.Bold)
        };
        var bodyLabel = new Label
        {
            Text = bodyText,
            Bounds = new Rectangle(20, 50, 500, 186),
            AutoSize = false
        };
        var suppressBox = new CheckBox
        {
            Text = suppressText,
            Bounds = new Rectangle(20, 244, 260, 26),
            AutoSize = false
        };
        var captureButton = new Button
        {
            Text = captureText,
            Bounds = new Rectangle(20, 288, 160, 34),
            DialogResult = DialogResult.Yes
        };
        var eyedropperButton = new Button
        {
            Text = eyedropperText,
            Bounds = new Rectangle(190, 288, 226, 34),
            DialogResult = DialogResult.No
        };
        var cancelButton = new Button
        {
            Text = cancelText,
            Bounds = new Rectangle(426, 288, 94, 34),
            DialogResult = DialogResult.Cancel
        };
        dialog.Controls.AddRange(new Control[] { titleLabel, bodyLabel, suppressBox, captureButton, eyedropperButton, cancelButton });
        dialog.AcceptButton = captureButton;
        dialog.CancelButton = cancelButton;

        DialogResult result = DialogResult.Cancel;
        ShowDialogWithOverlayDemoted(() =>
        {
            result = dialog.ShowDialog();
            return result != DialogResult.Cancel;
        });
        suppressChecked = suppressBox.Checked;

        if (result == DialogResult.Yes) return MimicDialogChoice.Capture;
        if (result == DialogResult.No) return MimicDialogChoice.Eyedropper;
        return MimicDialogChoice.Cancel;
    }

    private void CaptureBackgroundCardAndApplyMimic()
    {
        RgbaImage? image = null;
        try
        {
            image = ScreenCaptureHelper.CaptureBehindRect(_overlay.Bounds);
        }
        catch
        {
            image = null;
        }
        if (image == null)
        {
            Flash(L(
                "背景卡片截取失败：请检查截屏权限，或改用「单点吸管拟态」",
                "Card capture failed — check screen capture permission or use the Eyedropper"));
            return;
        }
        MimicFieldResult? built = null;
        try
        {
            built = MimicColor.BuildMimicField(image);
        }
        catch
        {
            built = null;
        }
        if (built == null)
        {
            Flash(L("背景卡片解析失败，请改用单点吸管", "Could not analyze the card — try the Eyedropper"));
            return;
        }

        _state.MimicCardFieldB64 = built.PngDataUrl ?? "";
        _state.MimicLineR = built.MeanLineRgb.R;
        _state.MimicLineG = built.MeanLineRgb.G;
        _state.MimicLineB = built.MeanLineRgb.B;
        _state.MimicBgHex = built.SummaryHex ?? "";
        _state.MimicHasSample = true;
        ExitLoginModeSilently();
        _state.Display = DisplayMode.Mimic;
        ApplyInteractionAndDisplay();
        Save();
        SyncDockState();
        _tray.Refresh();
        Flash(L("已按背后卡片拟态", "Card Camouflage Applied"));
    }

    public void SampleMimicBackground()
    {
        if (_samplingActive) return;
        _samplingActive = true;
        _samplingWasVisible = _visible && _overlay.Visible;
        _samplingRemaining = 3;
        if (_samplingWasVisible)
        {
            _overlay.Hide();
            _dock.Hide();
        }
        UpdateSamplingToast();
        try
        {
            _sampleTimer?.Stop();
            _sampleTimer?.Dispose();
        }
        catch
        {
            // Ignore.
        }
        var timer = new System.Windows.Forms.Timer { Interval = 750 };
        _sampleTimer = timer;
        timer.Tick += (_, _) =>
        {
            if (_disposed)
            {
                timer.Stop();
                return;
            }
            _samplingRemaining--;
            if (_samplingRemaining > 0)
            {
                UpdateSamplingToast();
                return;
            }
            timer.Stop();
            FinishEyedropperSample();
        };
        timer.Start();
    }

    private void UpdateSamplingToast()
    {
        string text = L(
            $"吸管取样：{_samplingRemaining} 秒后取光标下的背景色（保持鼠标不动）",
            $"Eyedropper: sampling color under cursor in {_samplingRemaining}s — hold pointer still");
        try
        {
            _hud.ShowToast(text, _overlay.Bounds);
        }
        catch
        {
            // Ignore.
        }
    }

    private void RestoreAfterSampling()
    {
        if (!_samplingWasVisible) return;
        if (!_overlay.Visible) _overlay.Show();
        if (!_dock.Visible)
        {
            SyncDockState();
            _dock.Show();
            SyncDockState();
        }
        ApplyProtection();
        SyncDockAnchor();
        SyncDockState();
    }

    private void FinishEyedropperSample()
    {
        (byte R, byte G, byte B)? sampled = null;
        try
        {
            sampled = ScreenCaptureHelper.SamplePixelAtCursor();
        }
        catch
        {
            sampled = null;
        }
        _samplingActive = false;
        RestoreAfterSampling();
        try
        {
            _sampleTimer?.Dispose();
        }
        catch
        {
            // Ignore.
        }
        _sampleTimer = null;

        if (!sampled.HasValue)
        {
            Flash(L("吸管取样失败，请重试", "Eyedropper sample failed — please try again"));
            return;
        }

        var pixel = sampled.Value;
        MimicSampleResult result = MimicColor.ComputeMimicLineRgb(pixel.R, pixel.G, pixel.B);
        _state.MimicLineR = result.R;
        _state.MimicLineG = result.G;
        _state.MimicLineB = result.B;
        _state.MimicBgHex = result.BgHex;
        _state.MimicHasSample = true;
        _state.MimicCardFieldB64 = "";
        ExitLoginModeSilently();
        _state.Display = DisplayMode.Mimic;
        ApplyInteractionAndDisplay();
        Save();
        SyncDockState();
        _tray.Refresh();
        Flash(L("拟态已提取 " + result.BgHex, "Camouflage: " + result.BgHex));
    }

    // ---------------------------------------------------------------- web messages

    private void OnWebMessage(string json)
    {
        if (_disposed || string.IsNullOrWhiteSpace(json)) return;
        try
        {
            string handler = "";
            JsonElement body = default;
            using (JsonDocument document = JsonDocument.Parse(json))
            {
                JsonElement root = document.RootElement;
                if (root.ValueKind == JsonValueKind.String)
                {
                    string? inner = root.GetString();
                    if (string.IsNullOrWhiteSpace(inner)) return;
                    using JsonDocument innerDocument = JsonDocument.Parse(inner);
                    if (innerDocument.RootElement.ValueKind != JsonValueKind.Object) return;
                    ParseEnvelope(innerDocument.RootElement, out handler, out JsonElement innerBody);
                    body = innerBody.Clone();
                }
                else if (root.ValueKind == JsonValueKind.Object)
                {
                    ParseEnvelope(root, out handler, out JsonElement parsedBody);
                    body = parsedBody.Clone();
                }
                else
                {
                    return;
                }
            }
            HandleWebEnvelope(handler, body);
        }
        catch
        {
            // Ignore malformed page messages.
        }
    }

    private static void ParseEnvelope(JsonElement root, out string handler, out JsonElement body)
    {
        handler = "";
        body = default;
        if (root.ValueKind != JsonValueKind.Object) return;
        if (root.TryGetProperty("handler", out JsonElement handlerEl))
        {
            if (handlerEl.ValueKind == JsonValueKind.String)
            {
                handler = handlerEl.GetString() ?? "";
            }
            else if (handlerEl.ValueKind == JsonValueKind.Object
                && handlerEl.TryGetProperty("name", out JsonElement nestedName)
                && nestedName.ValueKind == JsonValueKind.String)
            {
                handler = nestedName.GetString() ?? "";
            }
        }
        if (root.TryGetProperty("body", out JsonElement bodyEl))
        {
            body = bodyEl;
        }
        else if (root.TryGetProperty("payload", out JsonElement payloadEl))
        {
            body = payloadEl;
        }
        if (string.IsNullOrEmpty(handler)
            && root.TryGetProperty("name", out JsonElement nameEl)
            && nameEl.ValueKind == JsonValueKind.String)
        {
            handler = nameEl.GetString() ?? "";
        }
    }

    private void HandleWebEnvelope(string handler, JsonElement body)
    {
        if (string.IsNullOrWhiteSpace(handler)) return;
        JsonDocument? innerDoc = null;
        try
        {
            JsonElement effective = body;
            if (body.ValueKind == JsonValueKind.String)
            {
                string? text = body.GetString();
                if (!string.IsNullOrWhiteSpace(text))
                {
                    string trimmed = text.TrimStart();
                    if (trimmed.StartsWith("{", StringComparison.Ordinal) || trimmed.StartsWith("[", StringComparison.Ordinal))
                    {
                        try
                        {
                            innerDoc = JsonDocument.Parse(text);
                            effective = innerDoc.RootElement;
                        }
                        catch
                        {
                            innerDoc?.Dispose();
                            innerDoc = null;
                        }
                    }
                }
            }

            switch (handler)
            {
                case "stealthFocus":
                case "smartFocus":
                    HandleSmartFocusMessage(effective);
                    break;
                case "stealthStart":
                    HandleStealthStartMessage(effective);
                    break;
                case "stealthNovel":
                case "novelProgress":
                    HandleStealthNovelMessage(effective);
                    break;
                case "stealthGhost":
                case "ghostFrame":
                    ApplyGhost();
                    ApplySmartFocus();
                    ApplyNovelStyleIfNeeded();
                    if (_webReady)
                    {
                        try
                        {
                            _web.ApplyMuted(_state.Muted);
                        }
                        catch
                        {
                            // Ignore.
                        }
                    }
                    break;
            }
        }
        finally
        {
            innerDoc?.Dispose();
        }
    }

    private static string? GetStringProperty(JsonElement obj, string name)
    {
        if (obj.ValueKind != JsonValueKind.Object) return null;
        if (!obj.TryGetProperty(name, out JsonElement el)) return null;
        switch (el.ValueKind)
        {
            case JsonValueKind.String:
                return el.GetString();
            case JsonValueKind.Number:
                return el.GetRawText();
            case JsonValueKind.True:
                return "true";
            case JsonValueKind.False:
                return "false";
            default:
                return null;
        }
    }

    private static bool TryGetDoubleProperty(JsonElement obj, string name, out double value)
    {
        value = 0;
        if (obj.ValueKind != JsonValueKind.Object) return false;
        if (!obj.TryGetProperty(name, out JsonElement el)) return false;
        if (el.ValueKind == JsonValueKind.Number && el.TryGetDouble(out value)) return true;
        if (el.ValueKind == JsonValueKind.String
            && double.TryParse(el.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out value))
        {
            return true;
        }
        return false;
    }

    private void HandleSmartFocusMessage(JsonElement body)
    {
        if (body.ValueKind != JsonValueKind.Object) return;
        string kind = GetStringProperty(body, "kind") ?? GetStringProperty(body, "type") ?? "";
        if (!string.IsNullOrEmpty(kind) && !string.Equals(kind, "video", StringComparison.OrdinalIgnoreCase)) return;

        double aspect = 0;
        if (TryGetDoubleProperty(body, "width", out double width)
            && TryGetDoubleProperty(body, "height", out double height)
            && width >= 64 && height >= 64)
        {
            aspect = width / height;
        }
        else if (TryGetDoubleProperty(body, "aspect", out double explicitAspect)
            && double.IsFinite(explicitAspect) && explicitAspect > 0)
        {
            aspect = explicitAspect;
        }
        if (double.IsFinite(aspect) && aspect > 0)
        {
            FitWindowToAspect(aspect);
        }
    }

    private void HandleStealthStartMessage(JsonElement body)
    {
        if (body.ValueKind == JsonValueKind.Object)
        {
            string? lang = GetStringProperty(body, "lang") ?? GetStringProperty(body, "language");
            if (!string.IsNullOrWhiteSpace(lang) && _webReady)
            {
                try
                {
                    _web.SetLanguage(NormalizeLang(lang));
                }
                catch
                {
                    // Ignore.
                }
            }
            if (TryGetDoubleProperty(body, "scene", out double sceneRaw))
            {
                int sceneInt = (int)Math.Round(sceneRaw);
                if (sceneInt >= 1 && sceneInt <= 4)
                {
                    SetSceneMode((SceneMode)sceneInt, announce: false);
                }
            }
            string action = (GetStringProperty(body, "action") ?? GetStringProperty(body, "type") ?? "").ToLowerInvariant();
            switch (action)
            {
                case "openurl":
                case "url":
                case "openlink":
                    string? url = GetStringProperty(body, "url") ?? GetStringProperty(body, "text") ?? GetStringProperty(body, "value");
                    if (!string.IsNullOrWhiteSpace(url))
                    {
                        LoadSourceFromText(url);
                    }
                    return;
                case "clipboard":
                    LoadClipboard();
                    return;
                case "video":
                case "openvideo":
                    OpenLocalVideoDialog();
                    return;
                case "novel":
                case "opennovel":
                    OpenLocalNovelDialog();
                    return;
                case "hide":
                    HideWindow();
                    return;
                case "show":
                    ShowWindow();
                    return;
                case "mimic":
                    TriggerCardMimicCapture();
                    return;
                case "login":
                    ToggleLoginMode();
                    return;
                case "clickthrough":
                case "operate":
                    ToggleClickThrough();
                    return;
            }
        }

        if (_webReady)
        {
            try
            {
                _web.SetLanguage(LangCode);
                _web.ApplyMuted(_state.Muted);
            }
            catch
            {
                // Ignore.
            }
        }
        ApplyGhost();
        ApplySmartFocus();
        ApplyNovelStyleIfNeeded();
        SyncDockState();
    }

    private void HandleStealthNovelMessage(JsonElement body)
    {
        if (body.ValueKind == JsonValueKind.Object)
        {
            bool changed = false;
            if (body.TryGetProperty("logStyle", out JsonElement logEl)
                && (logEl.ValueKind == JsonValueKind.True || logEl.ValueKind == JsonValueKind.False))
            {
                bool value = logEl.GetBoolean();
                if (_state.NovelLogStyle != value)
                {
                    _state.NovelLogStyle = value;
                    changed = true;
                }
            }
            string? style = GetStringProperty(body, "style");
            if (!string.IsNullOrWhiteSpace(style))
            {
                bool value = style.Equals("log", StringComparison.OrdinalIgnoreCase)
                    || style.Equals("terminal", StringComparison.OrdinalIgnoreCase);
                if (_state.NovelLogStyle != value)
                {
                    _state.NovelLogStyle = value;
                    changed = true;
                }
            }
            if (changed)
            {
                Save();
                SyncDockState();
                _tray.Refresh();
            }
        }
        if (_webReady)
        {
            try
            {
                _web.SetLanguage(LangCode);
                _web.ApplyMuted(_state.Muted);
            }
            catch
            {
                // Ignore.
            }
        }
        ApplyGhost();
        ApplyNovelStyleIfNeeded();
        ApplySmartFocus();
    }

    private void OnNavigationCompleted(string url, string title)
    {
        if (_disposed) return;
        _webReady = true;
        if (_sourceKind == "web" && !string.IsNullOrWhiteSpace(url))
        {
            _currentUrl = url;
            if (!string.IsNullOrWhiteSpace(title))
            {
                _currentTitle = title.Trim();
            }
            else
            {
                _currentTitle = MarkWebTitle(url);
            }
        }
        if (_webReady)
        {
            try
            {
                _web.SetLanguage(LangCode);
                _web.ApplyMuted(_state.Muted);
            }
            catch
            {
                // Ignore.
            }
        }
        ApplyGhost();
        ApplySmartFocus();
        ApplyNovelStyleIfNeeded();
        ScheduleWebReapply();
        SyncDockState();
        _tray.Refresh();
    }

    private void OnNavigationFailed(string error)
    {
        if (_disposed) return;
        DiagLog.Warn($"OnNavigationFailed: {error}");
        Flash(L("加载失败：", "Load failed: ") + (error ?? ""));
    }

    public void OpenDiagnosticLog()
    {
        DiagLog.OpenInExplorerOrEditor();
    }

    private void ScheduleWebReapply()
    {
        if (_disposed) return;
        if (_reapplyTimer == null)
        {
            _reapplyTimer = new System.Windows.Forms.Timer { Interval = 450 };
            _reapplyTimer.Tick += (_, _) =>
            {
                _reapplyTimer?.Stop();
                if (_disposed || !_webReady) return;
                try
                {
                    _web.SetLanguage(LangCode);
                    _web.ApplyMuted(_state.Muted);
                }
                catch
                {
                    // Ignore.
                }
                ApplyGhost();
                ApplySmartFocus();
                ApplyNovelStyleIfNeeded();
            };
        }
        _reapplyTimer.Stop();
        _reapplyTimer.Start();
    }

    private void FitWindowToAspect(double rawAspect)
    {
        if (!_visible) return;
        if (!_state.SmartFocus || !_state.AutoFitAspect || _state.LoginMode) return;
        if (!double.IsFinite(rawAspect) || rawAspect <= 0) return;
        if (_sourceKind == "start" || _sourceKind == "novel") return;

        Rectangle currentRect = _overlay.Bounds;
        if (currentRect.Width <= 0 || currentRect.Height <= 0) return;
        Rectangle work = Screen.FromRectangle(currentRect).WorkingArea;
        var current = new RectD(currentRect.X, currentRect.Y, currentRect.Width, currentRect.Height);
        var visibleScreen = new RectD(work.Left, work.Top, work.Width, work.Height);
        RectD fitted = AspectFit.ComputeFittedFrame(current, rawAspect, visibleScreen);
        if (Math.Abs(fitted.Width - current.Width) <= 6 && Math.Abs(fitted.Height - current.Height) <= 6) return;

        Rectangle target = ToRectangle(fitted);
        _overlay.Bounds = target;
        SyncDockAnchor();
        PersistFrameNow(target);
        SyncDockState();
        Flash(L("已贴合 ", "Fitted to ") + AspectLabel(rawAspect));
    }

    private static string AspectLabel(double aspect)
    {
        double clamped = Math.Clamp(aspect, 0.42, 2.40);
        (double Ratio, string Label)[] candidates =
        {
            (16.0 / 9.0, "16:9"),
            (9.0 / 16.0, "9:16"),
            (4.0 / 3.0, "4:3"),
            (3.0 / 4.0, "3:4"),
            (21.0 / 9.0, "21:9"),
            (1.0, "1:1")
        };
        foreach (var candidate in candidates)
        {
            if (Math.Abs(clamped - candidate.Ratio) < 0.03) return candidate.Label;
        }
        return aspect.ToString("0.00", CultureInfo.InvariantCulture);
    }

    // ---------------------------------------------------------------- hotkeys

    private void OnHotKeyPressed(HotKeyId id)
    {
        if (_disposed) return;
        switch (id)
        {
            case HotKeyId.ToggleVisibility:
                ToggleVisibility();
                break;
            case HotKeyId.ToggleClickThrough:
                ToggleClickThrough();
                break;
            case HotKeyId.ToggleLoginMode:
                ToggleLoginMode();
                break;
            case HotKeyId.CycleDisplay:
                ToggleGhost();
                break;
            case HotKeyId.PlayPause:
                TogglePlayPause();
                break;
            case HotKeyId.PrevOrBack:
                StepMedia(false);
                break;
            case HotKeyId.NextOrForward:
                StepMedia(true);
                break;
            case HotKeyId.OpacityDown:
                AdjustOpacity(-OpacityStep);
                break;
            case HotKeyId.OpacityUp:
                AdjustOpacity(OpacityStep);
                break;
            case HotKeyId.OpenClipboard:
                LoadClipboard();
                break;
            case HotKeyId.ToggleMute:
                ToggleMute();
                break;
            case HotKeyId.Scene1:
                SetSceneMode(SceneMode.ShortVideo);
                break;
            case HotKeyId.Scene2:
                SetSceneMode(SceneMode.Video);
                break;
            case HotKeyId.Scene3:
                SetSceneMode(SceneMode.Novel);
                break;
            case HotKeyId.Scene4:
                SetSceneMode(SceneMode.News);
                break;
            case HotKeyId.ToggleSmartFocus:
                ToggleSmartFocus();
                break;
            case HotKeyId.MimicSample:
                TriggerCardMimicCapture();
                break;
        }
    }

    // ---------------------------------------------------------------- quit / dispose

    public void Quit()
    {
        try
        {
            Save();
        }
        catch
        {
            // Ignore save errors on quit.
        }
        Application.Exit();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try
        {
            _sampleTimer?.Stop();
            _sampleTimer?.Dispose();
        }
        catch
        {
            // Ignore.
        }
        _sampleTimer = null;
        try
        {
            _reapplyTimer?.Stop();
            _reapplyTimer?.Dispose();
        }
        catch
        {
            // Ignore.
        }
        _reapplyTimer = null;
        try
        {
            _contentMenu?.Dispose();
        }
        catch
        {
            // Ignore.
        }
        _contentMenu = null;
        try
        {
            _hotKeys.HotKeyPressed -= OnHotKeyPressed;
            _hotKeys.UnregisterAll();
            _hotKeys.Dispose();
        }
        catch
        {
            // Ignore.
        }
        try
        {
            _web.MessageReceived -= OnWebMessage;
            _web.NavigationCompleted -= OnNavigationCompleted;
            _web.NavigationFailed -= OnNavigationFailed;
            _web.Dispose();
        }
        catch
        {
            // Ignore.
        }
        try
        {
            _tray.Dispose();
        }
        catch
        {
            // Ignore.
        }
        try
        {
            _hud.Dispose();
        }
        catch
        {
            // Ignore.
        }
        try
        {
            _dock.Dispose();
        }
        catch
        {
            // Ignore.
        }
        try
        {
            _overlay.Dispose();
        }
        catch
        {
            // Ignore.
        }
    }
}
