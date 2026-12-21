using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace LazyScout.Win;

/// <summary>
/// Tiny borderless topmost toast capsule positioned near the top-center of the
/// overlay window. Fully click-through, non-activating, hidden from screen share
/// and fades out automatically.
/// </summary>
internal sealed class HudForm : Form
{
    private const int ToastHeight = 28;
    private const int HoldMs = 1300;
    private const int FadeIntervalMs = 25;
    private const double FadeStep = 0.08;

    private readonly System.Windows.Forms.Timer _holdTimer;
    private readonly System.Windows.Forms.Timer _fadeTimer;
    private readonly Font _font;

    private string _text = "";
    private bool _hideFromCapture = true;

    public HudForm()
    {
        Text = "LazyScout HUD";
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        BackColor = Color.FromArgb(18, 20, 26);
        ForeColor = Color.FromArgb(246, 248, 252);
        DoubleBuffered = true;
        Opacity = 0;
        Size = new Size(120, ToastHeight);

        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        _font = new Font("Segoe UI", 9.5f, FontStyle.Regular, GraphicsUnit.Point);

        _fadeTimer = new System.Windows.Forms.Timer { Interval = FadeIntervalMs };
        _fadeTimer.Tick += (_, _) =>
        {
            double next = Opacity - FadeStep;
            if (next <= 0.01)
            {
                _fadeTimer.Stop();
                Opacity = 0;
                if (Visible) Hide();
            }
            else
            {
                Opacity = next;
            }
        };

        _holdTimer = new System.Windows.Forms.Timer { Interval = HoldMs };
        _holdTimer.Tick += (_, _) =>
        {
            _holdTimer.Stop();
            _fadeTimer.Start();
        };
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams cp = base.CreateParams;
            cp.ExStyle |= WindowShellInterop.WsExToolWindow
                | WindowShellInterop.WsExNoActivate
                | WindowShellInterop.WsExTransparent
                | WindowShellInterop.WsExLayered;
            return cp;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ApplyDisplayAffinity();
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

    /// <summary>Shows a fading toast near the top-center of the anchor overlay bounds.</summary>
    public void ShowToast(string text, Rectangle anchor)
    {
        if (string.IsNullOrEmpty(text)) return;

        _holdTimer.Stop();
        _fadeTimer.Stop();
        _text = text;

        Size measured = TextRenderer.MeasureText(
            text,
            _font,
            new Size(600, ToastHeight),
            TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
        int width = Math.Clamp(measured.Width + 28, 64, 560);
        int height = ToastHeight;

        Rectangle anchorRect = anchor.Width > 0 && anchor.Height > 0
            ? anchor
            : new Rectangle(0, 0, 1280, 720);
        Rectangle work = Screen.FromRectangle(anchorRect).WorkingArea;

        int x = anchor.Width > 0 ? anchor.Left + (anchor.Width - width) / 2 : work.Left + (work.Width - width) / 2;
        int y = anchor.Height > 0 ? anchor.Top + 58 : work.Top + 80;
        x = Math.Min(Math.Max(x, work.Left + 4), Math.Max(work.Left + 4, work.Right - width - 4));
        y = Math.Min(Math.Max(y, work.Top + 4), Math.Max(work.Top + 4, work.Bottom - height - 4));

        Bounds = new Rectangle(x, y, width, height);
        ApplyPillRegion();
        Opacity = 1.0;
        if (!Visible)
        {
            Show();
        }
        else
        {
            BringToFront();
        }
        Invalidate();
        _holdTimer.Start();
    }

    /// <summary>Immediately cancels any pending fade and hides the toast.</summary>
    public void HideHud()
    {
        _holdTimer.Stop();
        _fadeTimer.Stop();
        Opacity = 0;
        if (Visible) Hide();
    }

    private void ApplyPillRegion()
    {
        if (Width <= 0 || Height <= 0) return;
        int r = Height / 2;
        if (Width < Height) return;
        using var path = new GraphicsPath();
        path.AddArc(0, 0, r * 2, Height, 90, 180);
        path.AddArc(Width - r * 2, 0, r * 2, Height, 270, 180);
        path.CloseFigure();
        Region? old = Region;
        Region = new Region(path);
        old?.Dispose();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        ApplyPillRegion();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(BackColor);
        using var sf = new StringFormat
        {
            Alignment = StringAlignment.Center,
            LineAlignment = StringAlignment.Center,
            Trimming = StringTrimming.EllipsisCharacter,
            FormatFlags = StringFormatFlags.NoWrap
        };
        using var brush = new SolidBrush(Color.FromArgb(246, 248, 252));
        g.DrawString(_text, _font, brush, new RectangleF(14, 0, Math.Max(1, Width - 28), Height), sf);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _holdTimer.Stop();
            _fadeTimer.Stop();
            _holdTimer.Dispose();
            _fadeTimer.Dispose();
            _font.Dispose();
        }
        base.Dispose(disposing);
    }
}
