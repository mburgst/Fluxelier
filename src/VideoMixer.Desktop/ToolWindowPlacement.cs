using Avalonia;
using Avalonia.Controls;

namespace VideoMixer.Desktop;

internal static class ToolWindowPlacement
{
    // Width and Height describe the client area. Reserve room for the Windows frame and title bar.
    private static readonly Size FrameAllowance = new(16, 48);

    internal static void ShowTool(this Window window, Window owner)
    {
        Prepare(window, owner);
        window.Show(owner);
    }

    internal static Task ShowToolDialog(this Window window, Window owner) => window.ShowToolDialog<object?>(owner);

    internal static Task<TResult> ShowToolDialog<TResult>(this Window window, Window owner)
    {
        Prepare(window, owner);
        return window.ShowDialog<TResult>(owner);
    }

    private static void Prepare(Window window, Window owner)
    {
        window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        if ((owner.Screens.ScreenFromWindow(owner) ?? owner.Screens.Primary) is not { } screen) return;

        ConstrainInitialSize(window, screen.WorkingArea, screen.Scaling);
        window.Opened += KeepFrameInView;

        void KeepFrameInView(object? sender, EventArgs e)
        {
            window.Opened -= KeepFrameInView;
            var size = PixelSize.FromSize(window.FrameSize ?? window.ClientSize, window.DesktopScaling);
            window.Position = FitPosition(window.Position, size, screen.WorkingArea);
        }
    }

    internal static void ConstrainInitialSize(Window window, PixelRect area, double scaling)
    {
        var maxWidth = area.Width / scaling - FrameAllowance.Width;
        var maxHeight = area.Height / scaling - FrameAllowance.Height;
        if (window.Width > maxWidth) window.Width = Math.Max(window.MinWidth, maxWidth);
        if (window.Height > maxHeight) window.Height = Math.Max(window.MinHeight, maxHeight);
    }

    internal static PixelPoint FitPosition(PixelPoint position, PixelSize size, PixelRect area) => new(
        Math.Clamp(position.X, area.X, Math.Max(area.X, area.Right - size.Width)),
        Math.Clamp(position.Y, area.Y, Math.Max(area.Y, area.Bottom - size.Height)));
}
