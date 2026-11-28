using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace ADBPhoneExplorer.App.Services;

/// <summary>Application icons — the same as in the notification area (a phone symbol).</summary>
public static class AppIcons
{
    private static readonly Geometry PhoneGeometry = Geometry.Parse(
        "M8 3h8a2 2 0 012 2v14a2 2 0 01-2 2H8a2 2 0 01-2-2V5a2 2 0 012-2zm0 2v12h8V5H8zm3.5 13.5h1v1h-1z");

    /// <summary>
    /// Icon size. 256 pixels is what the window managers like: the icon is published to X11 as
    /// <c>_NET_WM_ICON</c> and the taskbar scales it down, so there is no need to look for a
    /// theme icon (a missing theme icon is exactly the generic «gear» placeholder).
    /// </summary>
    private const int IconSize = 256;

    private static WindowIcon? _colored;
    private static WindowIcon? _gray;

    /// <summary>The icon every window of the application uses.</summary>
    public static WindowIcon Default => Colored;

    /// <summary>Colored application icon (as in the tray when a phone is connected).</summary>
    public static WindowIcon Colored => _colored ??= Create(
        Color.FromRgb(0x6B, 0xAF, 0x32),
        Colors.White);

    /// <summary>Grey icon (demo mode, no connection).</summary>
    public static WindowIcon Gray => _gray ??= Create(
        Color.FromRgb(0x8A, 0x8A, 0x8A),
        Colors.White);

    /// <summary>Icon with the skin's accent color.</summary>
    public static WindowIcon FromAccent(string accentHex) =>
        Create(Color.Parse(accentHex), Colors.White);

    private static WindowIcon Create(Color background, Color glyph)
    {
        const int size = IconSize;
        var bitmap = new RenderTargetBitmap(new PixelSize(size, size), new Vector(96, 96));

        using (var context = bitmap.CreateDrawingContext())
        {
            context.DrawRectangle(new SolidColorBrush(background), null,
                new Rect(2, 2, size - 4, size - 4), 12, 12);

            var scale = size / 24.0;
            using (context.PushTransform(Matrix.CreateScale(scale, scale)))
            {
                context.DrawGeometry(null, new Pen(new SolidColorBrush(glyph), 1.6), PhoneGeometry);
            }
        }

        using var stream = new MemoryStream();
        bitmap.Save(stream);
        stream.Position = 0;
        return new WindowIcon(stream);
    }
}
