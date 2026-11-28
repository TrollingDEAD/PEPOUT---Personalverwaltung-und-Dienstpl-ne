using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Pepout.App.Services;

/// <summary>Rendert ein Element als Bild, z. B. zum Weitergeben des Einzelplans per Messenger.</summary>
public static class ImageExport
{
    /// <summary>Weißer Rand um das Element (geräteunabhängige Pixel).</summary>
    public const double Padding = 24;

    public static BitmapSource Render(UIElement element, double scale = 2)
    {
        var host = new System.Windows.Controls.Border { Background = Brushes.White, Padding = new Thickness(Padding), Child = element };
        host.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        host.Arrange(new Rect(host.DesiredSize));
        host.UpdateLayout();

        var bmp = new RenderTargetBitmap((int)Math.Ceiling(host.ActualWidth * scale), (int)Math.Ceiling(host.ActualHeight * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bmp.Render(host);
        bmp.Freeze();
        host.Child = null;   // Element wieder freigeben
        return bmp;
    }

    public static void SavePng(BitmapSource image, string path)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }
}
