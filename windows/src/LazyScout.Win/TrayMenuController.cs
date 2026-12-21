using System.Drawing;
using System.Windows.Forms;
using LazyScout.Core;

namespace LazyScout.Win;

/// <summary>
/// System tray icon (AppIcon.ico with SystemIcons.Application fallback) and the
/// complete bilingual right-click menu matching LazyScout macOS v0.5.2.
/// Double-click toggles the overlay visibility.
/// </summary>
internal sealed class TrayMenuController : IDisposable
{
    private readonly MainController _controller;
    private readonly NotifyIcon _notifyIcon;
    private readonly ContextMenuStrip _menu;
    private readonly Icon? _ownedIcon;
    private bool _disposed;

    public TrayMenuController(MainController controller)
    {
        _controller = controller;
        _menu = new ContextMenuStrip();
        _menu.Opening += (_, _) => RebuildMenu();

        _ownedIcon = TryLoadAppIcon();

        _notifyIcon = new NotifyIcon
        {
            Icon = _ownedIcon ?? SystemIcons.Application,
            Text = "LazyScout",
            Visible = true,
            ContextMenuStrip = _menu
        };
        _notifyIcon.DoubleClick += (_, _) => _controller.ToggleVisibility();

        RebuildMenu();
        UpdateTrayText();
    }

    public void Refresh()
    {
        if (_disposed) return;
        UpdateTrayText();
        if (!_menu.Visible)
        {
            RebuildMenu();
        }
    }

    public void UpdateTrayText()
    {
        if (_disposed) return;
        try
        {
            bool en = _controller.State.IsEnglish;
            string mode = _controller.IsInteractiveActive
                ? L10n.Pick(en, "操作态", "Interactive")
                : L10n.Pick(en, "穿透中", "Stealth");
            string text = "LazyScout · " + mode;
            if (text.Length > 63) text = text.Substring(0, 63);
            _notifyIcon.Text = text;
        }
        catch
        {
            // Tray tooltip is best-effort.
        }
    }

    public void RebuildMenu()
    {
        if (_disposed) return;
        try
        {
            _menu.SuspendLayout();
            _menu.Items.Clear();

            AppState state = _controller.State;
            bool en = state.IsEnglish;
            string L(string zh, string enText) => L10n.Pick(en, zh, enText);

            ToolStripMenuItem Item(string text, Action action, bool showCheck = false, bool isChecked = false)
            {
                var item = new ToolStripMenuItem(text)
                {
                    Checked = showCheck && isChecked
                };
                item.Click += (_, _) =>
                {
                    try
                    {
                        action();
                    }
                    catch
                    {
                        // Never let a menu callback crash the message loop.
                    }
                };
                return item;
            }

            // ---- visibility / operate / login
            _menu.Items.Add(Item(
                _controller.IsOverlayVisible ? L("隐藏窗口　Alt+H", "Hide Window　Alt+H") : L("显示窗口　Alt+H", "Show Window　Alt+H"),
                _controller.ToggleVisibility));

            _menu.Items.Add(Item(
                (!state.ClickThrough && !state.LoginMode)
                    ? L("恢复穿透摸鱼（Alt+T）", "Back to Click-through (Alt+T)")
                    : L("摸鱼操作：保持伪装可点击（Alt+T）", "Stealth Operate: Clickable (Alt+T)"),
                _controller.ToggleClickThrough,
                showCheck: true,
                isChecked: !state.ClickThrough && !state.LoginMode));

            _menu.Items.Add(Item(
                state.LoginMode
                    ? L("退出登录模式（Alt+Shift+B）", "Exit Login Mode (Alt+Shift+B)")
                    : L("登录模式：原色可点击（Alt+Shift+B）", "Login Mode: Full Color (Alt+Shift+B)"),
                _controller.ToggleLoginMode,
                showCheck: true,
                isChecked: state.LoginMode));

            _menu.Items.Add(new ToolStripSeparator());

            // ---- scene mode submenu
            var sceneRoot = new ToolStripMenuItem(L("场景模式", "Scene Mode"));
            var sceneMenu = new ToolStripMenuItem[4];
            sceneMenu[0] = Item(L("短视频模式　Alt+1", "Short Video Mode　Alt+1"), () => _controller.SetSceneMode(SceneMode.ShortVideo), true, state.Scene == SceneMode.ShortVideo);
            sceneMenu[1] = Item(L("视频模式　Alt+2", "Video Mode　Alt+2"), () => _controller.SetSceneMode(SceneMode.Video), true, state.Scene == SceneMode.Video);
            sceneMenu[2] = Item(L("小说模式　Alt+3", "Novel Mode　Alt+3"), () => _controller.SetSceneMode(SceneMode.Novel), true, state.Scene == SceneMode.Novel);
            sceneMenu[3] = Item(L("新闻模式　Alt+4", "News Mode　Alt+4"), () => _controller.SetSceneMode(SceneMode.News), true, state.Scene == SceneMode.News);
            sceneRoot.DropDownItems.AddRange(sceneMenu);
            _menu.Items.Add(sceneRoot);

            // ---- display mode submenu
            var displayRoot = new ToolStripMenuItem(L("显示模式（Alt+G 切换）", "Display Mode (Alt+G to cycle)"));
            displayRoot.DropDownItems.Add(Item(L("原色", "Original Color"), () => _controller.SetDisplayMode(DisplayMode.Original), true, state.Display == DisplayMode.Original));
            displayRoot.DropDownItems.Add(Item(L("灰度隐身", "Gray Stealth"), () => _controller.SetDisplayMode(DisplayMode.Gray), true, state.Display == DisplayMode.Gray));
            displayRoot.DropDownItems.Add(Item(L("线稿", "Sketch"), () => _controller.SetDisplayMode(DisplayMode.Sketch), true, state.Display == DisplayMode.Sketch));
            if (state.MimicHasSample)
            {
                displayRoot.DropDownItems.Add(Item(
                    string.IsNullOrEmpty(state.MimicBgHex)
                        ? L("拟态配色", "Mimic Color")
                        : L($"拟态配色（{state.MimicBgHex}）", $"Mimic Color ({state.MimicBgHex})"),
                    () => _controller.SetDisplayMode(DisplayMode.Mimic),
                    true,
                    state.Display == DisplayMode.Mimic));
            }
            _menu.Items.Add(displayRoot);

            // ---- card mimicry
            _menu.Items.Add(Item(
                L("截取背后卡片拟态（Alt+C）", "Capture Background Card (Alt+C)"),
                _controller.TriggerCardMimicCapture));
            _menu.Items.Add(Item(
                L("单点吸管拟态（0 截图）", "Eyedropper Mimic (0 Screenshot)"),
                _controller.SampleMimicBackground));

            _menu.Items.Add(new ToolStripSeparator());

            // ---- focus / aspect / dock side / sound
            _menu.Items.Add(Item(
                L("智能聚焦（提取视频/正文）　Alt+F", "Smart Focus (Extract Video/Article)　Alt+F"),
                _controller.ToggleSmartFocus,
                true,
                state.SmartFocus));

            _menu.Items.Add(Item(
                L("自动贴合画面比例", "Auto-Fit Aspect Ratio"),
                _controller.ToggleAutoFitAspect,
                true,
                state.AutoFitAspect));

            var edgeRoot = new ToolStripMenuItem(L("侧边小点", "Edge Dots"));
            edgeRoot.DropDownItems.Add(Item(L("左侧", "Left"), () => _controller.SetEdgeDockSide("left"), true, state.EdgeDockSide == "left"));
            edgeRoot.DropDownItems.Add(Item(L("右侧", "Right"), () => _controller.SetEdgeDockSide("right"), true, state.EdgeDockSide == "right"));
            _menu.Items.Add(edgeRoot);

            _menu.Items.Add(Item(
                state.Muted ? L("静音（Alt+M）", "Muted (Alt+M)") : L("有声音（Alt+M）", "Sound On (Alt+M)"),
                _controller.ToggleMute,
                true,
                state.Muted));

            _menu.Items.Add(Item(L("播放/暂停　Alt+Space", "Play/Pause　Alt+Space"), _controller.TogglePlayPause));
            _menu.Items.Add(Item(L("下一条 / 快进 10s　Alt+Down", "Next / Forward 10s　Alt+Down"), () => _controller.StepMedia(true)));
            _menu.Items.Add(Item(L("上一条 / 快退 10s　Alt+Up", "Prev / Rewind 10s　Alt+Up"), () => _controller.StepMedia(false)));

            _menu.Items.Add(new ToolStripSeparator());

            // ---- opacity submenu + quick steps
            var opacityRoot = new ToolStripMenuItem(L("透明度", "Opacity"));
            int currentPercent = (int)Math.Round(state.Opacity * 100.0);
            foreach (int percent in new[] { 15, 20, 25, 30, 40, 50, 70, 100 })
            {
                int captured = percent;
                opacityRoot.DropDownItems.Add(Item(
                    $"{captured}%",
                    () => _controller.SetOpacity(captured / 100.0),
                    true,
                    currentPercent == captured));
            }
            _menu.Items.Add(opacityRoot);
            _menu.Items.Add(Item(L("更不透明　Alt+=", "More Opaque　Alt+="), () => _controller.AdjustOpacity(0.05)));
            _menu.Items.Add(Item(L("更透明　Alt+-", "More Transparent　Alt+-"), () => _controller.AdjustOpacity(-0.05)));

            _menu.Items.Add(new ToolStripSeparator());

            // ---- content sources
            _menu.Items.Add(Item(L("打开链接…", "Open Link…"), _controller.OpenUrlPrompt));
            _menu.Items.Add(Item(L("打开剪贴板里的链接　Alt+L", "Open Link from Clipboard　Alt+L"), _controller.LoadClipboard));
            _menu.Items.Add(Item(L("打开本地视频…", "Open Local Video…"), _controller.OpenLocalVideoDialog));
            _menu.Items.Add(Item(L("打开本地小说 (.txt / .md)…", "Open Local Novel (.txt / .md)…"), _controller.OpenLocalNovelDialog));

            // ---- saved marks submenu
            var marksRoot = new ToolStripMenuItem(L("收藏站点", "Marks"));
            marksRoot.DropDownItems.Add(Item(L("收藏当前页面", "Mark Current Page"), _controller.AddCurrentMark));
            marksRoot.DropDownItems.Add(new ToolStripSeparator());
            IReadOnlyList<SavedMark> savedMarks = state.SavedMarks;
            string activeTarget = _controller.CurrentTarget;
            foreach (SavedMark mark in savedMarks)
            {
                SavedMark captured = mark;
                string label = $"{(string.IsNullOrWhiteSpace(mark.Badge) ? "★" : mark.Badge)}  {(string.IsNullOrWhiteSpace(mark.Title) ? mark.Target : mark.Title)}";
                marksRoot.DropDownItems.Add(Item(
                    label,
                    () => _controller.OpenSavedMark(captured),
                    true,
                    !string.IsNullOrEmpty(activeTarget) && mark.Target == activeTarget));
            }
            if (savedMarks.Count > 0)
            {
                marksRoot.DropDownItems.Add(new ToolStripSeparator());
                marksRoot.DropDownItems.Add(Item(L("清空全部收藏", "Clear All Marks"), _controller.ClearAllMarks));
            }
            _menu.Items.Add(marksRoot);

            // ---- novel skin / screen share / language / cache
            _menu.Items.Add(Item(
                L("小说皮肤：终端日志", "Novel Skin: Terminal Log"),
                _controller.ToggleNovelLogStyle,
                true,
                state.NovelLogStyle));

            _menu.Items.Add(new ToolStripSeparator());

            _menu.Items.Add(Item(
                state.ScreenShareHidden
                    ? L("防投屏/防录屏隐身（已开启）", "Hide from Screen Share/Recording (On)")
                    : L("防投屏/防录屏隐身（已关闭）", "Hide from Screen Share/Recording (Off)"),
                _controller.ToggleScreenShareProtection,
                true,
                state.ScreenShareHidden));

            var languageRoot = new ToolStripMenuItem(L("语言", "Language"));
            languageRoot.DropDownItems.Add(Item("中文", () => _controller.SetLanguage("zh"), true, state.Language != "en"));
            languageRoot.DropDownItems.Add(Item("English", () => _controller.SetLanguage("en"), true, state.Language == "en"));
            _menu.Items.Add(languageRoot);

            _menu.Items.Add(Item(L("清除网站登录态与缓存", "Clear Cookies & Cache"), _controller.ClearCookiesAndCache));

            _menu.Items.Add(new ToolStripSeparator());

            _menu.Items.Add(Item(L("恢复默认窗口大小", "Reset Window Size"), _controller.ResetWindowFrame));
            _menu.Items.Add(Item(L("回到首页", "Back to Home"), _controller.GoHome));
            _menu.Items.Add(Item(L("打开诊断日志", "Open Diagnostic Log"), _controller.OpenDiagnosticLog));

            _menu.Items.Add(new ToolStripSeparator());

            var versionItem = new ToolStripMenuItem(
                L($"LazyScout v{AppConstants.Version} · Windows 版", $"LazyScout v{AppConstants.Version} · Windows"))
            {
                Enabled = false
            };
            _menu.Items.Add(versionItem);

            _menu.Items.Add(Item(L("退出摸鱼播放器", "Quit LazyScout"), _controller.Quit));

            _menu.ResumeLayout();
        }
        catch
        {
            try
            {
                _menu.ResumeLayout();
            }
            catch
            {
                // Ignore.
            }
        }
    }

    private static Icon? TryLoadAppIcon()
    {
        foreach (string path in CandidateIconPaths())
        {
            try
            {
                if (File.Exists(path))
                {
                    return new Icon(path);
                }
            }
            catch
            {
                // Try next candidate.
            }
        }
        return null;
    }

    private static IEnumerable<string> CandidateIconPaths()
    {
        string baseDir = AppContext.BaseDirectory;
        yield return Path.Combine(baseDir, "AppIcon.ico");

        DirectoryInfo? dir = new DirectoryInfo(baseDir);
        for (int i = 0; i < 6 && dir != null; i++)
        {
            dir = dir.Parent;
            if (dir == null) yield break;
            yield return Path.Combine(dir.FullName, "AppIcon.ico");
            yield return Path.Combine(dir.FullName, "assets", "AppIcon.ico");
            yield return Path.Combine(dir.FullName, "windows", "assets", "AppIcon.ico");
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try
        {
            _notifyIcon.Visible = false;
        }
        catch
        {
            // Ignore.
        }
        try
        {
            _notifyIcon.Dispose();
        }
        catch
        {
            // Ignore.
        }
        try
        {
            _menu.Dispose();
        }
        catch
        {
            // Ignore.
        }
        if (_ownedIcon != null)
        {
            try
            {
                _ownedIcon.Dispose();
            }
            catch
            {
                // Ignore.
            }
        }
    }
}
