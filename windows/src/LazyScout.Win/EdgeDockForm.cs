using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using LazyScout.Core;

namespace LazyScout.Win;

/// <summary>Snapshot of everything the Edge Dot Dock needs to render itself.</summary>
internal sealed class DockState
{
    public bool InteractiveActive { get; set; }
    public bool LoginMode { get; set; }
    public bool Muted { get; set; } = true;
    public bool IsNovel { get; set; }
    public bool NovelLogStyle { get; set; }
    public bool MimicActive { get; set; }
    public Color MimicColor { get; set; } = Color.FromArgb(46, 51, 64);
    public DisplayMode DisplayMode { get; set; } = DisplayMode.Sketch;
    public IReadOnlyList<SavedMark> Marks { get; set; } = Array.Empty<SavedMark>();
    public int ActiveMarkIndex { get; set; } = -1;
    public bool IsEnglish { get; set; }
    public string Side { get; set; } = "right";
}

/// <summary>
/// Borderless topmost non-activating floating dot dock anchored to the left or
/// right edge of the overlay window. Uses a (1,0,1) chroma-key background with
/// crisp opaque GDI+ shapes so anti-aliased edges leave no pink/gray artifacts.
/// Collapsed: one faint dot. Click: expand 7 action dots + bottom ★ marks dot.
/// ★: toggle second column (+ add mark, up to 8 saved mark badges).
/// </summary>
internal sealed class EdgeDockForm : Form
{
    private const int DockWidth = 30;
    private const int RowHeight = 30;
    private const int ButtonSize = 26;
    private const int ActionCount = 7; // indexes 0..6
    private const int StarRowIndex = ActionCount + 1; // row 8 (rows: main=0, actions=1..7, star=8)
    private const int MainColumnRows = StarRowIndex + 1; // 9 rows when expanded
    private const int DragThreshold = 8;

    private static readonly Color KeyColor = Color.FromArgb(1, 0, 1);

    private static readonly Color DarkFill = Color.FromArgb(36, 40, 48);
    private static readonly Color DarkFillHover = Color.FromArgb(62, 68, 82);
    private static readonly Color IconLight = Color.FromArgb(242, 244, 248);
    private static readonly Color StrokeSoft = Color.FromArgb(96, 102, 114);
    private static readonly Color StrokeHover = Color.FromArgb(164, 170, 184);
    private static readonly Color MintFill = Color.FromArgb(32, 194, 142);
    private static readonly Color MintHover = Color.FromArgb(46, 216, 162);
    private static readonly Color GoldFill = Color.FromArgb(224, 160, 42);
    private static readonly Color GoldHover = Color.FromArgb(240, 180, 62);
    private static readonly Color BlueFill = Color.FromArgb(56, 140, 230);
    private static readonly Color BlueHover = Color.FromArgb(80, 164, 246);
    private static readonly Color BlueStroke = Color.FromArgb(158, 220, 255);

    private enum HitKind
    {
        None,
        Main,
        Action,
        Star,
        AddMark,
        Mark
    }

    private readonly record struct HitTarget(HitKind Kind, int Index)
    {
        public static HitTarget None => new(HitKind.None, -1);
    }

    private readonly ToolTip _toolTip;
    private readonly Font _badgeFontLarge;
    private readonly Font _badgeFontSmall;

    private DockState _state = new();
    private Rectangle _overlayBounds;
    private string _side = "right";
    private bool _expanded;
    private bool _markExpanded;
    private bool _markColumnOnLeft;
    private bool _hideFromCapture = true;

    private HitTarget _hover = HitTarget.None;
    private HitTarget _pressTarget = HitTarget.None;
    private Point _pressScreen;
    private Point _dragLastScreen;
    private bool _dragging;
    private string _currentTooltip = "";
    private ContextMenuStrip? _markMenu;

    /// <summary>Raised when an action dot (0..6) is clicked.</summary>
    public event Action<int>? ActionRequested;

    /// <summary>Raised when the content action dot (index 5) is clicked.</summary>
    public event Action<Point>? ContentMenuRequested;

    /// <summary>Raised when the + add-mark button is clicked.</summary>
    public event Action? AddMarkRequested;

    /// <summary>Raised when a saved mark badge (visible index) is left-clicked.</summary>
    public event Action<int>? MarkRequested;

    /// <summary>Raised when the context-menu "Remove Mark" item is clicked.</summary>
    public event Action<int>? MarkDeleteRequested;

    /// <summary>Raised while dragging the main dot to nudge the overlay window.</summary>
    public event Action<int, int>? OverlayNudgeRequested;

    /// <summary>Raised when a drag of the main dot finishes.</summary>
    public event Action? OverlayNudgeCompleted;

    public bool IsExpanded => _expanded;
    public bool IsMarkColumnExpanded => _expanded && _markExpanded;
    public bool HideFromCapture => _hideFromCapture;

    public EdgeDockForm()
    {
        Text = "LazyScout Dock";
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        BackColor = KeyColor;
        TransparencyKey = KeyColor;
        AllowTransparency = true;
        DoubleBuffered = true;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        Size = new Size(DockWidth, RowHeight);

        _toolTip = new ToolTip { InitialDelay = 260, ReshowDelay = 120, AutoPopDelay = 3200, ShowAlways = true };
        _badgeFontLarge = new Font("Segoe UI", 11f, FontStyle.Bold, GraphicsUnit.Point);
        _badgeFontSmall = new Font("Segoe UI", 7.5f, FontStyle.Bold, GraphicsUnit.Point);
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams cp = base.CreateParams;
            cp.ExStyle |= WindowShellInterop.WsExToolWindow | WindowShellInterop.WsExNoActivate;
            return cp;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ApplyDisplayAffinity();
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == NativeMethods.WM_MOUSEACTIVATE)
        {
            m.Result = (IntPtr)NativeMethods.MA_NOACTIVATE;
            return;
        }
        base.WndProc(ref m);
    }

    public void RaiseTopMostNoActivate()
    {
        if (IsHandleCreated)
        {
            WindowShellInterop.RaiseTopMostNoActivate(Handle);
        }
    }

    public void ApplyProtection(bool hideFromCapture)
    {
        _hideFromCapture = hideFromCapture;
        if (IsHandleCreated)
        {
            ApplyDisplayAffinity();
        }
    }

    private void ApplyDisplayAffinity()
    {
        if (!IsHandleCreated) return;
        try
        {
            NativeMethods.SetWindowDisplayAffinity(
                Handle,
                _hideFromCapture ? NativeMethods.WDA_EXCLUDEFROMCAPTURE : NativeMethods.WDA_NONE);
        }
        catch
        {
            // WDA_EXCLUDEFROMCAPTURE needs Windows 10 2004+; ignore failures on older builds.
        }
    }

    /// <summary>Updates anchor overlay bounds and edge side, then repositions.</summary>
    public void UpdateAnchor(Rectangle overlayBounds, string side)
    {
        _overlayBounds = overlayBounds;
        _side = side == "left" ? "left" : "right";
        Relayout();
    }

    /// <summary>Applies a full visual state snapshot and repositions.</summary>
    public void SetState(DockState state)
    {
        if (state == null) return;
        _state = state;
        _side = state.Side == "left" ? "left" : "right";
        if (!_expanded && _markExpanded) _markExpanded = false;
        Relayout();
        Invalidate();
        if (_hover.Kind != HitKind.None)
        {
            RefreshTooltip();
        }
    }

    /// <summary>Collapses both the action column and the mark column.</summary>
    public void CollapseAll()
    {
        if (!_expanded && !_markExpanded) return;
        _expanded = false;
        _markExpanded = false;
        Relayout();
        Invalidate();
        RefreshTooltip();
    }

    /// <summary>Collapses only the second (marks) column.</summary>
    public void CollapseMarkColumn()
    {
        if (!_markExpanded) return;
        _markExpanded = false;
        Relayout();
        Invalidate();
        RefreshTooltip();
    }

    private bool MarkShown => _expanded && _markExpanded;

    private int MainColumnX => MarkShown && _markColumnOnLeft ? DockWidth : 0;
    private int MarkColumnX => MarkShown && _markColumnOnLeft ? 0 : DockWidth;

    private Rectangle MainCellRect() => new(MainColumnX, 0, DockWidth, RowHeight);
    private Rectangle ActionCellRect(int index) => new(MainColumnX, RowHeight * (index + 1), DockWidth, RowHeight);
    private Rectangle StarCellRect() => new(MainColumnX, RowHeight * StarRowIndex, DockWidth, RowHeight);
    private Rectangle AddMarkCellRect() => new(MarkColumnX, 0, DockWidth, RowHeight);
    private Rectangle MarkCellRect(int index) => new(MarkColumnX, RowHeight * (index + 1), DockWidth, RowHeight);

    private static RectangleF ButtonRect(Rectangle cell)
    {
        float x = cell.X + (cell.Width - ButtonSize) / 2f;
        float y = cell.Y + (cell.Height - ButtonSize) / 2f;
        return new RectangleF(x, y, ButtonSize, ButtonSize);
    }

    private int VisibleMarkCount => Math.Min(_state.Marks.Count, AppConstants.EdgeDockMaxVisibleMarks);

    private void Relayout()
    {
        if (_overlayBounds.Width <= 0 || _overlayBounds.Height <= 0) return;
        Rectangle work = Screen.FromRectangle(_overlayBounds).WorkingArea;

        bool markShown = _expanded && _markExpanded;
        int width = markShown ? DockWidth * 2 : DockWidth;

        int totalHeight = _expanded ? RowHeight * MainColumnRows : RowHeight;
        if (markShown)
        {
            int markHeight = RowHeight * (1 + VisibleMarkCount);
            if (markHeight > totalHeight) totalHeight = markHeight;
        }

        bool onLeft = _side == "left";
        int mainX;
        if (onLeft)
        {
            mainX = _overlayBounds.Left - DockWidth;
            if (mainX < work.Left + 2)
            {
                // Anchoring outside the screen would clip it: hug the inner edge of the overlay.
                mainX = _overlayBounds.Left + 2;
            }
        }
        else
        {
            mainX = _overlayBounds.Right;
            if (mainX + DockWidth > work.Right - 2)
            {
                mainX = _overlayBounds.Right - DockWidth - 2;
            }
        }

        int originX;
        bool markOnLeft = false;
        if (markShown)
        {
            if (onLeft)
            {
                if (mainX - DockWidth < work.Left + 2)
                {
                    markOnLeft = false;
                    originX = mainX;
                }
                else
                {
                    markOnLeft = true;
                    originX = mainX - DockWidth;
                }
            }
            else
            {
                if (mainX + DockWidth * 2 > work.Right - 2)
                {
                    markOnLeft = true;
                    originX = mainX - DockWidth;
                }
                else
                {
                    markOnLeft = false;
                    originX = mainX;
                }
            }
        }
        else
        {
            originX = mainX;
        }

        int originY = _overlayBounds.Top;

        if (work.Width >= width + 4)
        {
            originX = Math.Min(Math.Max(originX, work.Left + 2), work.Right - width - 2);
        }
        if (work.Height >= totalHeight + 4)
        {
            originY = Math.Min(Math.Max(originY, work.Top + 2), work.Bottom - totalHeight - 2);
        }

        _markColumnOnLeft = markOnLeft;

        var target = new Rectangle(originX, originY, width, totalHeight);
        if (Bounds != target)
        {
            Bounds = target;
        }
    }

    private HitTarget HitTest(Point p)
    {
        if (MainCellRect().Contains(p)) return new HitTarget(HitKind.Main, -1);
        if (!_expanded) return HitTarget.None;
        for (int i = 0; i < ActionCount; i++)
        {
            if (ActionCellRect(i).Contains(p)) return new HitTarget(HitKind.Action, i);
        }
        if (StarCellRect().Contains(p)) return new HitTarget(HitKind.Star, -1);
        if (!_markExpanded) return HitTarget.None;
        if (AddMarkCellRect().Contains(p)) return new HitTarget(HitKind.AddMark, -1);
        int count = VisibleMarkCount;
        for (int i = 0; i < count; i++)
        {
            if (MarkCellRect(i).Contains(p)) return new HitTarget(HitKind.Mark, i);
        }
        return HitTarget.None;
    }

    private string T(string zh, string en) => L10n.Pick(_state.IsEnglish, zh, en);

    private string TooltipFor(HitTarget target)
    {
        switch (target.Kind)
        {
            case HitKind.Main:
                return T("拖动移动窗口 · 单击展开/收起", "Drag to Move · Click to Expand/Collapse");
            case HitKind.Action:
                switch (target.Index)
                {
                    case 0:
                        return _state.InteractiveActive
                            ? T("恢复穿透摸鱼（Alt+T）", "Back to Click-through (Alt+T)")
                            : T("摸鱼操作：保持伪装可点击（Alt+T）", "Stealth Operate: Clickable (Alt+T)");
                    case 1:
                        if (_state.IsNovel)
                        {
                            return _state.NovelLogStyle
                                ? T("小说皮肤：终端日志 · 点击切换（Alt+G）", "Novel Skin: Terminal Log · Click to switch (Alt+G)")
                                : T("小说皮肤：纯净文字 · 点击切换（Alt+G）", "Novel Skin: Clean Text · Click to switch (Alt+G)");
                        }
                        return T("换伪装：线稿 / 灰度 / 原色 / 拟态（Alt+G）", "Change Disguise: Sketch / Gray / Color / Mimic (Alt+G)");
                    case 2:
                        return _state.LoginMode
                            ? T("退出登录模式（Alt+Shift+B）", "Exit Login Mode (Alt+Shift+B)")
                            : T("登录模式：原色可点击（Alt+Shift+B）", "Login Mode: Full Color (Alt+Shift+B)");
                    case 3:
                        return _state.Muted ? T("取消静音（Alt+M）", "Unmute (Alt+M)") : T("静音（Alt+M）", "Mute (Alt+M)");
                    case 4:
                        return T("截取背后卡片拟态（Alt+C）", "Capture Background Card (Alt+C)");
                    case 5:
                        return T("换内容：链接 / 本地视频 / 小说", "Change Content: Link / Video / Novel");
                    case 6:
                        return T("隐藏窗口并暂停（Alt+H）", "Hide & Pause (Alt+H)");
                }
                return "";
            case HitKind.Star:
                return _markExpanded ? T("收起收藏 Mark 列表", "Collapse Marks") : T("收藏 Mark 列表", "Marks List");
            case HitKind.AddMark:
                return T("收藏当前页面", "Mark Current Page");
            case HitKind.Mark:
                if (target.Index >= 0 && target.Index < _state.Marks.Count)
                {
                    SavedMark mark = _state.Marks[target.Index];
                    string title = string.IsNullOrWhiteSpace(mark.Title) ? mark.Target : mark.Title;
                    return title + " · " + T("右键可删除", "Right-click to remove");
                }
                return "";
            default:
                return "";
        }
    }

    private void RefreshTooltip()
    {
        if (!IsHandleCreated) return;
        string text = TooltipFor(_hover);
        if (text == _currentTooltip)
        {
            if (text.Length == 0) _toolTip.Hide(this);
            return;
        }
        _currentTooltip = text;
        if (string.IsNullOrEmpty(text))
        {
            _toolTip.Hide(this);
            return;
        }
        Rectangle cell = _hover.Kind switch
        {
            HitKind.Main => MainCellRect(),
            HitKind.Action => ActionCellRect(_hover.Index),
            HitKind.Star => StarCellRect(),
            HitKind.AddMark => AddMarkCellRect(),
            HitKind.Mark => MarkCellRect(_hover.Index),
            _ => new Rectangle(0, 0, Width, RowHeight)
        };
        Rectangle work = Screen.FromRectangle(Bounds).WorkingArea;
        Size est = TextRenderer.MeasureText(text, SystemFonts.StatusFont);
        int tipW = Math.Max(80, est.Width + 20);
        int cellScreenRight = PointToScreen(new Point(cell.Right, cell.Top)).X;
        Point anchor = (cellScreenRight + tipW + 14 > work.Right)
            ? new Point(cell.Left - tipW - 10, cell.Top)
            : new Point(cell.Right + 10, cell.Top);
        _toolTip.Show(text, this, anchor, 3200);
    }

    private void UpdateHover(Point location)
    {
        HitTarget target = HitTest(location);
        if (target == _hover) return;
        _hover = target;
        if (target.Kind == HitKind.Main)
        {
            Cursor = Cursors.SizeAll;
        }
        else if (target.Kind == HitKind.None)
        {
            Cursor = Cursors.Default;
        }
        else
        {
            Cursor = Cursors.Hand;
        }
        Invalidate();
        RefreshTooltip();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Left)
        {
            _pressScreen = PointToScreen(e.Location);
            _dragLastScreen = _pressScreen;
            _pressTarget = HitTest(e.Location);
            _dragging = false;
            Capture = true;
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if ((e.Button & MouseButtons.Left) != 0 && _pressTarget.Kind == HitKind.Main)
        {
            Point screen = PointToScreen(e.Location);
            if (!_dragging)
            {
                int ddx = screen.X - _pressScreen.X;
                int ddy = screen.Y - _pressScreen.Y;
                if (Math.Sqrt(ddx * ddx + ddy * ddy) > DragThreshold)
                {
                    _dragging = true;
                    _hover = HitTarget.None;
                    _currentTooltip = "";
                    _toolTip.Hide(this);
                    Cursor = Cursors.SizeAll;
                    Invalidate();
                }
            }
            if (_dragging)
            {
                int dx = screen.X - _dragLastScreen.X;
                int dy = screen.Y - _dragLastScreen.Y;
                _dragLastScreen = screen;
                if (dx != 0 || dy != 0)
                {
                    OverlayNudgeRequested?.Invoke(dx, dy);
                }
                return;
            }
        }
        if (!_dragging)
        {
            UpdateHover(e.Location);
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button == MouseButtons.Left)
        {
            Capture = false;
            bool wasDragging = _dragging;
            _dragging = false;
            _pressTarget = HitTarget.None;
            Cursor = Cursors.Default;
            if (wasDragging)
            {
                OverlayNudgeCompleted?.Invoke();
                _hover = HitTarget.None;
                UpdateHover(e.Location);
                return;
            }
            HitTarget target = HitTest(e.Location);
            HandleClick(target);
            UpdateHover(e.Location);
        }
        else if (e.Button == MouseButtons.Right)
        {
            HitTarget target = HitTest(e.Location);
            if (target.Kind == HitKind.Mark)
            {
                ShowMarkMenu(target.Index, PointToScreen(e.Location));
            }
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_dragging) return;
        _hover = HitTarget.None;
        _currentTooltip = "";
        _toolTip.Hide(this);
        Cursor = Cursors.Default;
        Invalidate();
    }

    private void HandleClick(HitTarget target)
    {
        DiagLog.Info($"EdgeDock click kind={target.Kind} index={target.Index} expanded={_expanded} markExpanded={_markExpanded}");
        switch (target.Kind)
        {
            case HitKind.Main:
                if (_expanded)
                {
                    // One click collapses BOTH columns back to the single faint dot.
                    _expanded = false;
                    _markExpanded = false;
                }
                else
                {
                    _expanded = true;
                    _markExpanded = false;
                }
                Relayout();
                Invalidate();
                RefreshTooltip();
                break;
            case HitKind.Action:
                if (target.Index == 5)
                {
                    Point screenPoint;
                    try
                    {
                        screenPoint = Cursor.Position;
                    }
                    catch
                    {
                        screenPoint = PointToScreen(new Point(Width / 2, Height / 2));
                    }
                    ContentMenuRequested?.Invoke(screenPoint);
                }
                else
                {
                    ActionRequested?.Invoke(target.Index);
                }
                break;
            case HitKind.Star:
                if (!_expanded)
                {
                    _expanded = true;
                    _markExpanded = true;
                }
                else
                {
                    _markExpanded = !_markExpanded;
                }
                Relayout();
                Invalidate();
                RefreshTooltip();
                break;
            case HitKind.AddMark:
                AddMarkRequested?.Invoke();
                break;
            case HitKind.Mark:
                MarkRequested?.Invoke(target.Index);
                break;
        }
    }

    private void ShowMarkMenu(int index, Point screenPoint)
    {
        try
        {
            _markMenu?.Dispose();
        }
        catch
        {
            // Ignore disposal races.
        }
        var menu = new ContextMenuStrip();
        var remove = new ToolStripMenuItem(T("删除此收藏", "Remove Mark"));
        int captured = index;
        remove.Click += (_, _) => MarkDeleteRequested?.Invoke(captured);
        menu.Items.Add(remove);
        _markMenu = menu;
        try { NativeMethods.SetForegroundWindow(Handle); } catch { }
        menu.Show(screenPoint);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.Clear(BackColor);

        DrawMainDot(g);
        if (!_expanded) return;
        for (int i = 0; i < ActionCount; i++)
        {
            DrawActionButton(g, i);
        }
        DrawStarButton(g);
        if (!_markExpanded) return;
        DrawAddMarkButton(g);
        int count = VisibleMarkCount;
        for (int i = 0; i < count; i++)
        {
            DrawMarkButton(g, i);
        }
    }

    private static Color Lighten(Color c, int amount)
    {
        return Color.FromArgb(
            Math.Min(255, c.R + amount),
            Math.Min(255, c.G + amount),
            Math.Min(255, c.B + amount));
    }

    private void DrawMainDot(Graphics g)
    {
        Rectangle cell = MainCellRect();
        float cx = cell.X + cell.Width / 2f;
        float cy = cell.Y + cell.Height / 2f;
        bool hovered = _hover.Kind == HitKind.Main || _dragging;
        bool interactive = _state.InteractiveActive || _state.LoginMode;

        // Paint a subtle 24px opaque backing circle so TransparencyKey leaves a reliable
        // click/drag hit target around the inner dot (a 10px-only dot lets clicks fall through).
        float hitD = 24f;
        var hitCircle = new RectangleF(cx - hitD / 2f, cy - hitD / 2f, hitD, hitD);
        Color hitFill = hovered ? Color.FromArgb(46, 52, 64) : Color.FromArgb(24, 27, 34);
        Color hitStroke = hovered ? Color.FromArgb(130, 138, 154) : Color.FromArgb(72, 78, 92);
        using (var hb = new SolidBrush(hitFill)) g.FillEllipse(hb, hitCircle);
        using (var hp = new Pen(hitStroke, 0.9f)) g.DrawEllipse(hp, hitCircle);

        float d = 10f;
        var dot = new RectangleF(cx - d / 2f, cy - d / 2f, d, d);
        Color fill = interactive
            ? (hovered ? MintHover : MintFill)
            : (hovered ? Color.FromArgb(152, 158, 170) : Color.FromArgb(110, 116, 128));
        Color stroke = Color.FromArgb(228, 232, 240);
        using (var brush = new SolidBrush(fill)) g.FillEllipse(brush, dot);
        using (var pen = new Pen(stroke, hovered ? 1.2f : 0.9f)) g.DrawEllipse(pen, dot);
    }

    private void DrawActionButton(Graphics g, int index)
    {
        Rectangle cell = ActionCellRect(index);
        RectangleF rect = ButtonRect(cell);
        bool hovered = _hover.Kind == HitKind.Action && _hover.Index == index;

        bool fillMint = index == 0 && _state.InteractiveActive;
        bool fillLogin = index == 2 && _state.LoginMode;
        bool fillMimic = index == 4 && _state.MimicActive;
        bool fillSound = index == 3 && !_state.Muted;

        Color fill;
        Color icon = IconLight;
        Color stroke = hovered ? StrokeHover : StrokeSoft;

        if (fillMint)
        {
            fill = hovered ? MintHover : MintFill;
        }
        else if (fillLogin)
        {
            fill = hovered ? BlueHover : BlueFill;
        }
        else if (fillMimic)
        {
            Color mc = _state.MimicColor;
            fill = hovered ? Lighten(mc, 28) : mc;
            double lum = 0.2126 * mc.R + 0.7152 * mc.G + 0.0722 * mc.B;
            icon = lum > 140 ? Color.FromArgb(18, 20, 26) : IconLight;
            stroke = hovered ? Color.White : Color.FromArgb(214, 218, 226);
        }
        else if (fillSound)
        {
            fill = hovered ? BlueHover : BlueFill;
        }
        else
        {
            fill = hovered ? DarkFillHover : DarkFill;
        }

        using (var brush = new SolidBrush(fill)) g.FillEllipse(brush, rect);
        using (var pen = new Pen(stroke, hovered ? 1.4f : 1.0f)) g.DrawEllipse(pen, rect);
        DrawIcon(g, index, rect, icon, _state.Muted);
    }

    private void DrawStarButton(Graphics g)
    {
        Rectangle cell = StarCellRect();
        RectangleF rect = ButtonRect(cell);
        bool hovered = _hover.Kind == HitKind.Star;
        Color fill;
        if (_markExpanded)
        {
            fill = hovered ? GoldHover : GoldFill;
        }
        else
        {
            fill = hovered ? DarkFillHover : DarkFill;
        }
        Color stroke = _markExpanded
            ? (hovered ? Color.FromArgb(255, 246, 214) : Color.FromArgb(252, 228, 172))
            : (hovered ? StrokeHover : StrokeSoft);
        using (var brush = new SolidBrush(fill)) g.FillEllipse(brush, rect);
        using (var pen = new Pen(stroke, hovered ? 1.4f : 1.0f)) g.DrawEllipse(pen, rect);

        Color iconColor = _markExpanded ? Color.FromArgb(255, 252, 240) : IconLight;
        DrawStar(g, rect, iconColor, filled: true);
    }

    private void DrawAddMarkButton(Graphics g)
    {
        Rectangle cell = AddMarkCellRect();
        RectangleF rect = ButtonRect(cell);
        bool hovered = _hover.Kind == HitKind.AddMark;
        Color fill = hovered ? DarkFillHover : DarkFill;
        Color stroke = hovered ? StrokeHover : StrokeSoft;
        using (var brush = new SolidBrush(fill)) g.FillEllipse(brush, rect);
        using (var pen = new Pen(stroke, hovered ? 1.4f : 1.0f)) g.DrawEllipse(pen, rect);
        DrawPlus(g, rect, IconLight);
    }

    private void DrawMarkButton(Graphics g, int index)
    {
        Rectangle cell = MarkCellRect(index);
        RectangleF rect = ButtonRect(cell);
        bool hovered = _hover.Kind == HitKind.Mark && _hover.Index == index;
        bool active = _state.ActiveMarkIndex == index;
        Color fill;
        if (active)
        {
            fill = hovered ? BlueHover : BlueFill;
        }
        else
        {
            fill = hovered ? DarkFillHover : DarkFill;
        }
        Color stroke = active
            ? BlueStroke
            : (hovered ? StrokeHover : StrokeSoft);
        using (var brush = new SolidBrush(fill)) g.FillEllipse(brush, rect);
        using (var pen = new Pen(stroke, active ? 1.5f : (hovered ? 1.4f : 1.0f))) g.DrawEllipse(pen, rect);

        string badge = index < _state.Marks.Count ? _state.Marks[index].Badge : "★";
        if (string.IsNullOrWhiteSpace(badge)) badge = "★";
        Font font = badge.Length > 1 ? _badgeFontSmall : _badgeFontLarge;
        using var sf = new StringFormat
        {
            Alignment = StringAlignment.Center,
            LineAlignment = StringAlignment.Center,
            FormatFlags = StringFormatFlags.NoWrap
        };
        using var textBrush = new SolidBrush(IconLight);
        g.DrawString(badge, font, textBrush, new RectangleF(rect.X, rect.Y - 0.5f, rect.Width, rect.Height), sf);
    }

    private static Pen IconPen(Color color, float width = 1.6f)
    {
        return new Pen(color, width)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round,
            LineJoin = LineJoin.Round
        };
    }

    private static void DrawIcon(Graphics g, int index, RectangleF rect, Color color, bool muted)
    {
        float cx = rect.X + rect.Width / 2f;
        float cy = rect.Y + rect.Height / 2f;
        switch (index)
        {
            case 0:
                DrawPointer(g, cx, cy, color);
                break;
            case 1:
                DrawHalfCircle(g, cx, cy, color);
                break;
            case 2:
                DrawKey(g, cx, cy, color);
                break;
            case 3:
                DrawSpeaker(g, cx, cy, color, muted);
                break;
            case 4:
                DrawEyedropper(g, cx, cy, color);
                break;
            case 5:
                DrawFolder(g, cx, cy, color);
                break;
            case 6:
                DrawEyeSlash(g, cx, cy, color);
                break;
            default:
                DrawPlus(g, rect, color);
                break;
        }
    }

    private static void DrawPointer(Graphics g, float cx, float cy, Color color)
    {
        PointF[] pts =
        {
            new(cx - 2.6f, cy - 5.8f),
            new(cx - 2.6f, cy + 5.4f),
            new(cx + 0.2f, cy + 2.4f),
            new(cx + 2.2f, cy + 6.0f),
            new(cx + 4.0f, cy + 5.1f),
            new(cx + 2.0f, cy + 1.6f),
            new(cx + 5.4f, cy + 1.2f)
        };
        using var brush = new SolidBrush(color);
        g.FillPolygon(brush, pts);
    }

    private static void DrawHalfCircle(Graphics g, float cx, float cy, Color color)
    {
        var circle = new RectangleF(cx - 5.6f, cy - 5.6f, 11.2f, 11.2f);
        using var brush = new SolidBrush(color);
        using var pen = new Pen(color, 1.5f);
        g.FillPie(brush, circle.X, circle.Y, circle.Width, circle.Height, -90f, 180f);
        g.DrawEllipse(pen, circle);
    }

    private static void DrawKey(Graphics g, float cx, float cy, Color color)
    {
        var head = new RectangleF(cx - 5.6f, cy - 5.6f, 6.6f, 6.6f);
        using var pen = IconPen(color, 1.6f);
        g.DrawEllipse(pen, head);
        g.DrawLine(pen, cx - 0.4f, cy - 0.4f, cx + 5.6f, cy + 5.6f);
        g.DrawLine(pen, cx + 2.6f, cy + 2.6f, cx + 1.0f, cy + 4.2f);
        g.DrawLine(pen, cx + 4.4f, cy + 4.4f, cx + 2.8f, cy + 6.0f);
    }

    private static void DrawSpeaker(Graphics g, float cx, float cy, Color color, bool muted)
    {
        using var brush = new SolidBrush(color);
        PointF[] cone =
        {
            new(cx - 5.4f, cy - 1.8f),
            new(cx - 2.6f, cy - 1.8f),
            new(cx + 0.4f, cy - 4.8f),
            new(cx + 0.4f, cy + 4.8f),
            new(cx - 2.6f, cy + 1.8f),
            new(cx - 5.4f, cy + 1.8f)
        };
        g.FillPolygon(brush, cone);
        using var pen = IconPen(color, 1.5f);
        if (muted)
        {
            // Slash marks the muted state clearly on the sound dot.
            using var slashPen = IconPen(color, 1.7f);
            g.DrawLine(slashPen, cx - 5.4f, cy + 5.6f, cx + 5.6f, cy - 5.6f);
        }
        else
        {
            g.DrawArc(pen, cx - 0.4f, cy - 3.4f, 6.4f, 6.8f, -52f, 104f);
            g.DrawArc(pen, cx + 0.6f, cy - 5.4f, 9.6f, 10.8f, -48f, 96f);
        }
    }

    private static void DrawEyedropper(Graphics g, float cx, float cy, Color color)
    {
        using var pen = IconPen(color, 1.7f);
        g.DrawLine(pen, cx + 4.2f, cy - 4.2f, cx - 1.8f, cy + 1.8f);
        g.DrawLine(pen, cx + 2.0f, cy - 5.4f, cx + 5.4f, cy - 2.0f);
        using var brush = new SolidBrush(color);
        PointF[] tip =
        {
            new(cx - 1.2f, cy + 1.2f),
            new(cx - 5.2f, cy + 2.4f),
            new(cx - 2.4f, cy + 5.2f)
        };
        g.FillPolygon(brush, tip);
    }

    private static void DrawFolder(Graphics g, float cx, float cy, Color color)
    {
        using var path = new GraphicsPath();
        path.AddLines(new[]
        {
            new PointF(cx - 6.0f, cy - 2.2f),
            new PointF(cx - 2.4f, cy - 2.2f),
            new PointF(cx - 1.2f, cy - 4.0f),
            new PointF(cx + 5.6f, cy - 4.0f),
            new PointF(cx + 5.6f, cy + 4.8f),
            new PointF(cx - 6.0f, cy + 4.8f)
        });
        path.CloseFigure();
        using var pen = IconPen(color, 1.5f);
        g.DrawPath(pen, path);
        g.DrawLine(pen, cx - 4.2f, cy + 1.2f, cx + 3.8f, cy + 1.2f);
    }

    private static void DrawEyeSlash(Graphics g, float cx, float cy, Color color)
    {
        using var eye = new GraphicsPath();
        eye.AddBezier(cx - 6.2f, cy, cx - 3.2f, cy - 5.0f, cx + 3.2f, cy - 5.0f, cx + 6.2f, cy);
        eye.AddBezier(cx + 6.2f, cy, cx + 3.2f, cy + 5.0f, cx - 3.2f, cy + 5.0f, cx - 6.2f, cy);
        using var pen = IconPen(color, 1.5f);
        g.DrawPath(pen, eye);
        using var dotBrush = new SolidBrush(color);
        g.FillEllipse(dotBrush, cx - 1.8f, cy - 1.8f, 3.6f, 3.6f);
        using var slashPen = IconPen(color, 1.7f);
        g.DrawLine(slashPen, cx - 5.6f, cy + 5.6f, cx + 5.6f, cy - 5.6f);
    }

    private static void DrawPlus(Graphics g, RectangleF rect, Color color)
    {
        float cx = rect.X + rect.Width / 2f;
        float cy = rect.Y + rect.Height / 2f;
        using var pen = IconPen(color, 1.8f);
        g.DrawLine(pen, cx - 4.6f, cy, cx + 4.6f, cy);
        g.DrawLine(pen, cx, cy - 4.6f, cx, cy + 4.6f);
    }

    private static void DrawStar(Graphics g, RectangleF rect, Color color, bool filled)
    {
        float cx = rect.X + rect.Width / 2f;
        float cy = rect.Y + rect.Height / 2f;
        const float outer = 6.2f;
        const float inner = 2.7f;
        var points = new PointF[10];
        for (int i = 0; i < 10; i++)
        {
            double angle = -Math.PI / 2.0 + i * Math.PI / 5.0;
            float radius = (i % 2 == 0) ? outer : inner;
            points[i] = new PointF(
                cx + (float)(Math.Cos(angle) * radius),
                cy + (float)(Math.Sin(angle) * radius));
        }
        if (filled)
        {
            using var brush = new SolidBrush(color);
            g.FillPolygon(brush, points);
        }
        else
        {
            using var pen = IconPen(color, 1.4f);
            g.DrawPolygon(pen, points);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _toolTip.Dispose();
            _badgeFontLarge.Dispose();
            _badgeFontSmall.Dispose();
            try
            {
                _markMenu?.Dispose();
            }
            catch
            {
                // Ignore disposal races.
            }
            _markMenu = null;
        }
        base.Dispose(disposing);
    }
}
