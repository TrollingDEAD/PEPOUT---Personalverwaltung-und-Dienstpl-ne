using System.IO;
using System.IO.Compression;
using System.Text;

namespace Pepout.App.Tests;

/// <summary>Liest den (Flate-komprimierten) Inhalt der ersten Seite aus einem PDF dieser App.</summary>
internal static class PdfTestHelper
{
    public static string PageContent(byte[] pdf)
    {
        var text = Encoding.Latin1.GetString(pdf);
        var marker = text.IndexOf("/FlateDecode >>\nstream\n", StringComparison.Ordinal);
        if (marker < 0) return text;   // unkomprimiert (Bild-PDF)
        var start = marker + "/FlateDecode >>\nstream\n".Length;
        var end = text.IndexOf("\nendstream", start, StringComparison.Ordinal);
        using var input = new MemoryStream(pdf, start, end - start);
        using var z = new ZLibStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream();
        z.CopyTo(output);
        return Encoding.Latin1.GetString(output.ToArray());
    }
}
