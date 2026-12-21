namespace LazyScout.Core;

public static class AspectFit
{
    private const double MinAspect = 0.42;
    private const double MaxAspect = 2.40;

    private static double Round(double value) => Math.Round(value, MidpointRounding.AwayFromZero);

    public static RectD ComputeFittedFrame(RectD current, double rawAspect, RectD visibleScreen, double minWidth = 220, double minHeight = 180)
    {
        if (double.IsNaN(rawAspect) || double.IsInfinity(rawAspect) || rawAspect <= 0) return current;
        if (double.IsNaN(visibleScreen.Width) || double.IsNaN(visibleScreen.Height)
            || double.IsInfinity(visibleScreen.Width) || double.IsInfinity(visibleScreen.Height)
            || visibleScreen.Width <= 0 || visibleScreen.Height <= 0)
        {
            return current;
        }

        double aspect = Math.Min(Math.Max(rawAspect, MinAspect), MaxAspect);
        double width = current.Width;
        double height = current.Height;
        double maxVisibleW = Math.Max(120.0, visibleScreen.Width - 40.0);
        double maxVisibleH = Math.Max(120.0, visibleScreen.Height - 40.0);

        if (aspect < 0.85)
        {
            // Portrait: prioritize target height, derive width, then keep it inside the screen.
            double targetHeight = Math.Min(Math.Max(current.Height, 460.0), Math.Min(680.0, visibleScreen.Height - 60.0));
            height = targetHeight;
            width = Math.Min(Math.Max(Round(height * aspect), 240.0), 480.0);
            height = Round(width / aspect);
            if (height > maxVisibleH)
            {
                height = maxVisibleH;
                width = Math.Max(60.0, Round(height * aspect));
            }
        }
        else if (aspect > 1.15)
        {
            // Landscape: prioritize target width, derive height, then keep it inside the screen.
            double targetWidth = Math.Min(Math.Max(current.Width, 460.0), Math.Min(660.0, visibleScreen.Width - 80.0));
            width = targetWidth;
            height = Math.Min(Math.Max(Round(width / aspect), 220.0), 460.0);
            width = Round(height * aspect);
            if (width > maxVisibleW)
            {
                width = maxVisibleW;
                height = Math.Max(60.0, Round(width / aspect));
            }
        }
        else
        {
            // Near-square: use the shorter side as the base length.
            double baseSize = Math.Min(Math.Max(Math.Min(current.Width, current.Height), 340.0), 480.0);
            if (aspect >= 1.0)
            {
                height = Round(baseSize);
                width = Round(height * aspect);
            }
            else
            {
                width = Round(baseSize);
                height = Round(width / aspect);
            }
            if (width > maxVisibleW)
            {
                width = maxVisibleW;
                height = Round(width / aspect);
            }
            if (height > maxVisibleH)
            {
                height = maxVisibleH;
                width = Round(height * aspect);
            }
        }

        // Respect minimum window dimensions while preserving the fitted aspect ratio.
        double safeMinWidth = Math.Max(1.0, minWidth);
        double safeMinHeight = Math.Max(1.0, minHeight);
        if (width < safeMinWidth)
        {
            width = safeMinWidth;
            height = Round(width / aspect);
        }
        if (height < safeMinHeight)
        {
            height = safeMinHeight;
            width = Round(height * aspect);
        }

        // Never exceed the visible screen bounds.
        if (width > visibleScreen.Width)
        {
            width = visibleScreen.Width;
            height = Math.Min(visibleScreen.Height, Round(width / aspect));
        }
        if (height > visibleScreen.Height)
        {
            height = visibleScreen.Height;
            width = Math.Min(visibleScreen.Width, Round(height * aspect));
        }

        // Stable anchor: keep the right edge and vertical origin unless clamping is needed.
        double originX = current.X + current.Width - width;
        double originY = current.Y;
        double minX = visibleScreen.X;
        double maxX = Math.Max(minX, visibleScreen.X + visibleScreen.Width - width);
        double minY = visibleScreen.Y;
        double maxY = Math.Max(minY, visibleScreen.Y + visibleScreen.Height - height);
        originX = Math.Min(Math.Max(originX, minX), maxX);
        originY = Math.Min(Math.Max(originY, minY), maxY);

        return new RectD(Round(originX), Round(originY), width, height);
    }
}
