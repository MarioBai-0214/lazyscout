using Xunit;

namespace LazyScout.Core.Tests;

public class AspectFitTests
{
    private static void AssertInside(RectD frame, RectD visible)
    {
        Assert.True(frame.Width > 0 && frame.Height > 0);
        Assert.True(frame.X >= visible.X - 0.001, $"x {frame.X} < {visible.X}");
        Assert.True(frame.Y >= visible.Y - 0.001, $"y {frame.Y} < {visible.Y}");
        Assert.True(frame.X + frame.Width <= visible.X + visible.Width + 0.001, "right edge overflow");
        Assert.True(frame.Y + frame.Height <= visible.Y + visible.Height + 0.001, "bottom edge overflow");
    }

    private static void AssertAspectClose(RectD frame, double expectedAspect, double tolerance = 0.03)
    {
        double actual = frame.Width / frame.Height;
        Assert.True(Math.Abs(actual - expectedAspect) <= tolerance, $"aspect {actual} != {expectedAspect}");
    }

    [Fact]
    public void Fits16x9LandscapeInsideVisibleScreen()
    {
        var visible = new RectD(0, 0, 1280, 720);
        var current = new RectD(900, 100, 380, 644);
        var fitted = AspectFit.ComputeFittedFrame(current, 16.0 / 9.0, visible);
        AssertInside(fitted, visible);
        AssertAspectClose(fitted, 16.0 / 9.0, 0.01);
        Assert.True(fitted.Width > fitted.Height);
        Assert.InRange(fitted.Width, 400, 660);
        Assert.InRange(fitted.Height, 200, 460);
        Assert.Equal(current.X + current.Width, fitted.X + fitted.Width, 3);
        Assert.Equal(current.Y, fitted.Y, 3);
    }

    [Fact]
    public void Fits9x16PortraitInsideVisibleScreen()
    {
        var visible = new RectD(0, 0, 1920, 1080);
        var current = new RectD(100, 100, 380, 644);
        var fitted = AspectFit.ComputeFittedFrame(current, 9.0 / 16.0, visible);
        AssertInside(fitted, visible);
        AssertAspectClose(fitted, 9.0 / 16.0, 0.01);
        Assert.True(fitted.Height > fitted.Width);
        Assert.InRange(fitted.Height, 460, 680);
        Assert.Equal(current.X + current.Width, fitted.X + fitted.Width, 3);
        Assert.Equal(current.Y, fitted.Y, 3);
    }

    [Fact]
    public void Fits21x9UltraWideAndClampsInsideScreen()
    {
        var visible = new RectD(0, 0, 1024, 768);
        var current = new RectD(700, 500, 520, 400);
        var fitted = AspectFit.ComputeFittedFrame(current, 21.0 / 9.0, visible);
        AssertInside(fitted, visible);
        AssertAspectClose(fitted, 21.0 / 9.0, 0.02);
        Assert.True(fitted.Width > fitted.Height * 2.0);
        Assert.Equal(current.Y, fitted.Y, 3);
        Assert.Equal(visible.Width, fitted.X + fitted.Width, 3);

        var large = new RectD(0, 0, 2560, 1440);
        var wide = AspectFit.ComputeFittedFrame(new RectD(1800, 300, 520, 300), 21.0 / 9.0, large);
        AssertInside(wide, large);
        AssertAspectClose(wide, 21.0 / 9.0, 0.01);
        Assert.InRange(wide.Width, 460, 660);
    }

    [Fact]
    public void ClampsExtremeAspectAndHandlesInvalidInput()
    {
        var visible = new RectD(-1920, 0, 1920, 1080);
        var current = new RectD(-1500, 200, 380, 644);

        var ultraWide = AspectFit.ComputeFittedFrame(current, 8.0, visible);
        AssertInside(ultraWide, visible);
        AssertAspectClose(ultraWide, 2.40, 0.02);
        Assert.InRange(ultraWide.Width, 400, 700);

        var ultraTall = AspectFit.ComputeFittedFrame(current, 0.1, visible);
        AssertInside(ultraTall, visible);
        AssertAspectClose(ultraTall, 0.42, 0.02);
        Assert.True(ultraTall.Height > ultraTall.Width);

        Assert.Equal(current, AspectFit.ComputeFittedFrame(current, 0, visible));
        Assert.Equal(current, AspectFit.ComputeFittedFrame(current, -1.5, visible));
        Assert.Equal(current, AspectFit.ComputeFittedFrame(current, double.NaN, visible));
        Assert.Equal(current, AspectFit.ComputeFittedFrame(current, 1.5, new RectD(0, 0, 0, 0)));
    }

    [Fact]
    public void SmallVisibleScreen_ClampsInsideBounds()
    {
        var visible = new RectD(0, 0, 500, 400);
        var current = new RectD(300, 300, 380, 644);

        var landscape = AspectFit.ComputeFittedFrame(current, 16.0 / 9.0, visible);
        AssertInside(landscape, visible);
        AssertAspectClose(landscape, 16.0 / 9.0, 0.02);
        Assert.True(landscape.Width >= 220);
        Assert.True(landscape.Height >= 180);

        var portrait = AspectFit.ComputeFittedFrame(current, 9.0 / 16.0, visible);
        AssertInside(portrait, visible);
        AssertAspectClose(portrait, 9.0 / 16.0, 0.02);
        Assert.True(portrait.Width >= 220);
        Assert.True(portrait.Height >= 180);

        var customMin = AspectFit.ComputeFittedFrame(current, 16.0 / 9.0, visible, minWidth: 300, minHeight: 250);
        AssertInside(customMin, visible);
        Assert.True(customMin.Width >= 300);
        Assert.True(customMin.Height >= 250);
    }
}
