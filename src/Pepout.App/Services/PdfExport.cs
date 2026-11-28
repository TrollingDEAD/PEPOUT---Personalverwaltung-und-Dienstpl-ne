using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Pepout.App.Services;

/// <summary>
/// Speichert ein Element als PDF in Druckqualität (JPEG-Bild mit etwa 300 dpi auf A3/A4 quer oder hoch).
/// Das PDF wird ohne Fremdbibliothek geschrieben: eine Seite mit eingebettetem Bild.
/// </summary>
public static class PdfExport
{
    private const double A4W = 595.28, A4H = 841.89, A3W = 841.89, A3H = 1190.55;   // Punkt (1/72 Zoll)

    public static void Save(UIElement element, string path, bool a3, bool landscape, string title)
    {
        var image = ImageExport.Render(element, scale: 3.1);
        var jpeg = EncodeJpeg(image);
        File.WriteAllBytes(path, Build(jpeg, image.PixelWidth, image.PixelHeight, a3, landscape, title));
    }

    private static byte[] EncodeJpeg(BitmapSource image)
    {
        var rgb = new FormatConvertedBitmap(image, PixelFormats.Bgr24, null, 0);
        var encoder = new JpegBitmapEncoder { QualityLevel = 92 };
        encoder.Frames.Add(BitmapFrame.Create(rgb));
        using var ms = new MemoryStream();
        encoder.Save(ms);
        return ms.ToArray();
    }

    /// <summary>Baut ein PDF mit einer Seite, auf der das JPEG mit Rand eingepasst ist.</summary>
    internal static byte[] Build(byte[] jpeg, int pxW, int pxH, bool a3, bool landscape, string title)
    {
        var (w, h) = a3 ? (A3W, A3H) : (A4W, A4H);
        if (landscape) (w, h) = (h, w);
        const double margin = 18;
        var scale = Math.Min((w - 2 * margin) / pxW, (h - 2 * margin) / pxH);
        var drawW = pxW * scale;
        var drawH = pxH * scale;
        var x = (w - drawW) / 2;
        var y = h - margin - drawH;   // PDF zählt von unten: oben bündig

        string N(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);
        var content = $"q {N(drawW)} 0 0 {N(drawH)} {N(x)} {N(y)} cm /Im0 Do Q";

        using var ms = new MemoryStream();
        var offsets = new List<long>();
        void Text(string s) => ms.Write(Encoding.Latin1.GetBytes(s));
        void Obj(int n, Action body) { offsets.Add(ms.Position); Text($"{n} 0 obj\n"); body(); Text("endobj\n"); }

        Text("%PDF-1.4\n%\u00e2\u00e3\u00cf\u00d3\n");
        Obj(1, () => Text("<< /Type /Catalog /Pages 2 0 R >>\n"));
        Obj(2, () => Text("<< /Type /Pages /Kids [3 0 R] /Count 1 >>\n"));
        Obj(3, () => Text($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {N(w)} {N(h)}] /Resources << /XObject << /Im0 4 0 R >> >> /Contents 5 0 R >>\n"));
        Obj(4, () =>
        {
            Text($"<< /Type /XObject /Subtype /Image /Width {pxW} /Height {pxH} /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode /Length {jpeg.Length} >>\nstream\n");
            ms.Write(jpeg);
            Text("\nendstream\n");
        });
        Obj(5, () => Text($"<< /Length {content.Length} >>\nstream\n{content}\nendstream\n"));
        // Titel als UTF-16BE-Hexstring, damit Umlaute stimmen
        var hex = Convert.ToHexString(Encoding.BigEndianUnicode.GetBytes(title));
        Obj(6, () => Text($"<< /Title <FEFF{hex}> /Creator (PEPOUT) /Producer (PEPOUT) >>\n"));

        var xref = ms.Position;
        Text($"xref\n0 {offsets.Count + 1}\n0000000000 65535 f \n");
        foreach (var o in offsets) Text($"{o:D10} 00000 n \n");
        Text($"trailer\n<< /Size {offsets.Count + 1} /Root 1 0 R /Info 6 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return ms.ToArray();
    }
}
