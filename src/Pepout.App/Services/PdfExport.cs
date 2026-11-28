using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Pepout.App.Services;

/// <summary>
/// Speichert ein Element als PDF in Druckqualität (JPEG-Bild mit etwa 300 dpi auf A3/A4 quer oder hoch).
/// Das PDF wird ohne Fremdbibliothek geschrieben: eine Seite mit eingebettetem Bild und unsichtbarer Textebene (durchsuchbar).
/// </summary>
public static class PdfExport
{
    private const double A4W = 595.28, A4H = 841.89, A3W = 841.89, A3H = 1190.55;   // Punkt (1/72 Zoll)

    /// <summary>Speichert als Vektor-PDF (scharf, klein, Text durchsuchbar); fällt bei Problemen auf das Bild-PDF zurück.</summary>
    public static void Save(UIElement element, string path, bool a3, bool landscape, string title)
    {
        if (VectorPdf.TryBuild(element, a3, landscape, title) is { } vector)
        {
            File.WriteAllBytes(path, vector);
            return;
        }
        SaveAsImage(element, path, a3, landscape, title);
    }

    /// <summary>Bild-PDF mit unsichtbarer Textebene: sieht exakt aus wie die Oberfläche, auch bei Verläufen und Bildern.</summary>
    public static void SaveAsImage(UIElement element, string path, bool a3, bool landscape, string title)
    {
        var image = ImageExport.Render(element, scale: 3.1);
        var jpeg = EncodeJpeg(image);
        File.WriteAllBytes(path, Build(jpeg, image.PixelWidth, image.PixelHeight, a3, landscape, title, CollectText(element), 3.1));
    }

    /// <summary>Ein Textstück samt Lage (in geräteunabhängigen Pixeln, Ursprung oben links im Element).</summary>
    internal readonly record struct TextRun(string Text, double X, double Y, double W, double H);

    /// <summary>Liest alle sichtbaren Texte des Elements samt Position – für die unsichtbare Textebene (Suche/Kopieren im PDF).</summary>
    internal static List<TextRun> CollectText(UIElement element)
    {
        var runs = new List<TextRun>();
        void Walk(DependencyObject d)
        {
            if (d is UIElement { Visibility: not Visibility.Visible }) return;
            if (d is System.Windows.Controls.TextBlock tb && !string.IsNullOrWhiteSpace(tb.Text) && tb.ActualWidth > 0)
            {
                try
                {
                    var p = tb.TransformToAncestor(element).Transform(new Point(0, 0));
                    runs.Add(new TextRun(tb.Text, p.X + ImageExport.Padding, p.Y + ImageExport.Padding, tb.ActualWidth, tb.ActualHeight));
                }
                catch (InvalidOperationException) { /* nicht im selben Baum */ }
            }
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++) Walk(VisualTreeHelper.GetChild(d, i));
        }
        Walk(element);
        return runs;
    }

    /// <summary>Zeichen → WinAnsi-Byte (Latin-1 plus Typografie-Zeichen wie – • … €); unbekanntes wird zu „?“.</summary>
    private static char WinAnsi(char c) => c switch
    {
        '–' => (char)0x96, '—' => (char)0x97, '•' => (char)0x95, '…' => (char)0x85, '€' => (char)0x80,
        '„' => (char)0x84, '“' => (char)0x93, '”' => (char)0x94, '‚' => (char)0x82, '‘' => (char)0x91, '’' => (char)0x92,
        >= ' ' and <= (char)0xff => c,
        _ => '?',
    };

    internal static string PdfString(string s)
    {
        var sb = new StringBuilder("(");
        foreach (var c in s)
        {
            var ch = WinAnsi(c);
            if (ch is '(' or ')' or '\\') sb.Append('\\');
            sb.Append(ch);
        }
        return sb.Append(')').ToString();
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
    internal static byte[] Build(byte[] jpeg, int pxW, int pxH, bool a3, bool landscape, string title, IReadOnlyList<TextRun>? runs = null, double pxPerDip = 1)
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
        var content = new StringBuilder($"q {N(drawW)} 0 0 {N(drawH)} {N(x)} {N(y)} cm /Im0 Do Q");
        if (runs is { Count: > 0 })
        {
            // Unsichtbare Textebene (Render-Modus 3) über dem Bild: macht das PDF durchsuchbar und kopierbar.
            var k = scale * pxPerDip;   // geräteunabhängige Pixel → Punkt
            content.Append("\nBT 3 Tr\n");
            foreach (var r in runs)
            {
                var size = Math.Max(4, r.H * k * 0.8);
                var tx = x + r.X * k;
                var ty = y + drawH - (r.Y + r.H * 0.8) * k;
                content.Append($"/F1 {N(size)} Tf 1 0 0 1 {N(tx)} {N(ty)} Tm {PdfString(r.Text)} Tj\n");
            }
            content.Append("ET");
        }
        var contentText = content.ToString();

        using var ms = new MemoryStream();
        var offsets = new List<long>();
        void Text(string s) => ms.Write(Encoding.Latin1.GetBytes(s));
        void Obj(int n, Action body) { offsets.Add(ms.Position); Text($"{n} 0 obj\n"); body(); Text("endobj\n"); }

        Text("%PDF-1.4\n%\u00e2\u00e3\u00cf\u00d3\n");
        Obj(1, () => Text("<< /Type /Catalog /Pages 2 0 R >>\n"));
        Obj(2, () => Text("<< /Type /Pages /Kids [3 0 R] /Count 1 >>\n"));
        Obj(3, () => Text($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {N(w)} {N(h)}] /Resources << /XObject << /Im0 4 0 R >> /Font << /F1 7 0 R >> >> /Contents 5 0 R >>\n"));
        Obj(4, () =>
        {
            Text($"<< /Type /XObject /Subtype /Image /Width {pxW} /Height {pxH} /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode /Length {jpeg.Length} >>\nstream\n");
            ms.Write(jpeg);
            Text("\nendstream\n");
        });
        Obj(5, () => Text($"<< /Length {contentText.Length} >>\nstream\n{contentText}\nendstream\n"));
        // Titel als UTF-16BE-Hexstring, damit Umlaute stimmen
        var hex = Convert.ToHexString(Encoding.BigEndianUnicode.GetBytes(title));
        Obj(6, () => Text($"<< /Title <FEFF{hex}> /Creator (PEPOUT) /Producer (PEPOUT) >>\n"));

        Obj(7, () => Text("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>\n"));

        var xref = ms.Position;
        Text($"xref\n0 {offsets.Count + 1}\n0000000000 65535 f \n");
        foreach (var o in offsets) Text($"{o:D10} 00000 n \n");
        Text($"trailer\n<< /Size {offsets.Count + 1} /Root 1 0 R /Info 6 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return ms.ToArray();
    }
}
