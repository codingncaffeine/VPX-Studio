using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;
using VpxStudio.App.ViewModels;

namespace VpxStudio.App.Views;

/// <summary>
/// Shows unlocked achievements and the next score to beat over the table that is being played, at the top right of its screen. It never takes the
/// keyboard or the mouse from the game: a click goes through it.
/// </summary>
public sealed partial class UnlockWindow : Window
{
    private readonly PixelPoint? _place;

    /// <param name="place">A point on the screen the table is on, or null for the main screen.</param>
    public UnlockWindow(UnlockQueue unlocks, ChaseBanner chase, PixelPoint? place)
    {
        _place = place;
        Title = "VPX Studio achievements";
        WindowDecorations = WindowDecorations.None;
        Background = Brushes.Transparent;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        CanResize = false;
        ShowInTaskbar = false;
        ShowActivated = false;
        Focusable = false;
        Topmost = true;
        IsHitTestVisible = false;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.Manual;

        var screen = (_place is { } point ? Screens.ScreenFromPoint(point) : null) ?? Screens.Primary ?? Screens.All.FirstOrDefault();
        var size = screen is null ? 1 : Math.Clamp(screen.Bounds.Height / screen.Scaling / 1200, 0.7, 2);

        // The badge is gone a moment before its window is, and a window of no size can't be drawn.
        Content = new Border
        {
            MinWidth = 1,
            MinHeight = 1,
            Child = new LayoutTransformControl
            {
                LayoutTransform = new ScaleTransform(size, size),
                Child = new StackPanel
                {
                    Margin = new Thickness(28),
                    Spacing = 16,
                    Children =
                    {
                        new UnlockPopup { DataContext = unlocks, HorizontalAlignment = HorizontalAlignment.Right },
                        new ChasePopup { DataContext = chase, HorizontalAlignment = HorizontalAlignment.Right },
                    },
                },
            },
        };
        SizeChanged += (_, _) => PutInCorner(screen);
        LetGameKeepInput();
        PutInCorner(screen);
    }

    /// <summary>Where the screen is that Visual Pinball's settings name. It writes the place behind the name: "Screen 1 [0, 967]".</summary>
    public static PixelPoint? PlaceOf(string? display) =>
        display is not null && display.LastIndexOf('[') is >= 0 and var at && display[(at + 1)..].TrimEnd(']', ' ').Split(',') is [var x, var y]
            && int.TryParse(x, System.Globalization.CultureInfo.InvariantCulture, out var left) && int.TryParse(y, System.Globalization.CultureInfo.InvariantCulture, out var top)
            ? new PixelPoint(left + 1, top + 1) : null;

    private void PutInCorner(Screen? screen)
    {
        if (screen is not null)
        {
            Position = new PixelPoint(screen.Bounds.Right - (int)Math.Ceiling(Math.Max(Bounds.Width, 1) * screen.Scaling), screen.Bounds.Y);
        }
    }

    private void LetGameKeepInput()
    {
        if (TryGetPlatformHandle() is not { } handle)
        {
            return;
        }

        if (OperatingSystem.IsWindows())
        {
            const int extended = -20;
            const long transparent = 0x20, tool = 0x80, noActivate = 0x08000000;
            SetWindowLong(handle.Handle, extended, (IntPtr)(GetWindowLong(handle.Handle, extended) | transparent | tool | noActivate));
        }
        else if (OperatingSystem.IsLinux() && NativeLibrary.TryLoad("libXfixes.so.3", out _) && handle.HandleDescriptor == "XID" && XOpenDisplay(null) is var display && display != IntPtr.Zero)
        {
            // A window manager keeps every window it manages below a game that fills the screen. It leaves this one alone, like a menu.
            const nuint overrideRedirect = 1 << 9;
            const int inputShape = 2;
            var attributes = new XAttributes { OverrideRedirect = 1 };
            XChangeWindowAttributes(display, handle.Handle, overrideRedirect, ref attributes);
            var nothing = XFixesCreateRegion(display, IntPtr.Zero, 0);
            XFixesSetWindowShapeRegion(display, handle.Handle, inputShape, 0, 0, nothing);
            XFixesDestroyRegion(display, nothing);
            XCloseDisplay(display);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct XAttributes
    {
        public IntPtr BackgroundPixmap;
        public nuint BackgroundPixel;
        public IntPtr BorderPixmap;
        public nuint BorderPixel;
        public int BitGravity, WinGravity, BackingStore;
        public nuint BackingPlanes, BackingPixel;
        public int SaveUnder;
        public nint EventMask, DoNotPropagateMask;
        public int OverrideRedirect;
        public IntPtr Colormap, Cursor;
    }

    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static partial long GetWindowLong(IntPtr window, int index);

    [LibraryImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static partial IntPtr SetWindowLong(IntPtr window, int index, IntPtr value);

    [LibraryImport("libX11.so.6", StringMarshalling = StringMarshalling.Utf8)]
    private static partial IntPtr XOpenDisplay(string? name);

    [LibraryImport("libX11.so.6")]
    private static partial int XCloseDisplay(IntPtr display);

    [LibraryImport("libX11.so.6")]
    private static partial int XChangeWindowAttributes(IntPtr display, IntPtr window, nuint which, ref XAttributes attributes);

    [LibraryImport("libXfixes.so.3")]
    private static partial IntPtr XFixesCreateRegion(IntPtr display, IntPtr rectangles, int count);

    [LibraryImport("libXfixes.so.3")]
    private static partial void XFixesSetWindowShapeRegion(IntPtr display, IntPtr window, int kind, int x, int y, IntPtr region);

    [LibraryImport("libXfixes.so.3")]
    private static partial void XFixesDestroyRegion(IntPtr display, IntPtr region);
}
