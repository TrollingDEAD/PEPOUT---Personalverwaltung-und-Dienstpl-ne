using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Pepout.App.Services;

/// <summary>
/// Schreibt ein WPF-Element als Vektor-PDF: Flächen, Linien und Text werden direkt gezeichnet statt als Bild.
/// Das Ergebnis bleibt in jeder Größe scharf, ist klein und der Text lässt sich markieren und suchen.
/// Quelle sind die Zeichenbefehle der Oberfläche (VisualTreeHelper.GetDrawing); Verläufe und Bilder werden nicht übernommen.
/// </summary>
internal static class VectorPdf
{
    private const double A4W = 595.28, A4H = 841.89, A3W = 841.89, A3H = 1190.55;

    /// <summary>Liefert null, wenn das Element nichts Zeichenbares enthält oder etwas schiefgeht (dann nimmt der Aufrufer das Bild-PDF).</summary>
    public static byte[]? TryBuild(UIElement element, bool a3, bool landscape, string title)
    {
        var host = new Border { Background = Brushes.White, Padding = new Thickness(ImageExport.Padding), Child = element };
        try
        {
            host.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            host.Arrange(new Rect(host.DesiredSize));
            host.UpdateLayout();
            if (host.ActualWidth < 1 || host.ActualHeight < 1) return null;

            var (pw, ph) = a3 ? (A3W, A3H) : (A4W, A4H);
            if (landscape) (pw, ph) = (ph, pw);
            const double margin = 18;
            var k = Math.Min((pw - 2 * margin) / host.ActualWidth, (ph - 2 * margin) / host.ActualHeight);
            var page = new PageMap(k, (pw - host.ActualWidth * k) / 2, ph - margin);

            var c = new Canvas(page);
            Walk(host, Matrix.Identity, 1, c);
            if (c.Shapes == 0) return null;
            return Assemble(c.Content.ToString(), c.Alphas, pw, ph, title);
        }
        catch { return null; }
        finally { host.Child = null; }
    }

    internal readonly record struct PageMap(double K, double OffX, double TopY);

    private sealed class Canvas(PageMap page)
    {
        public PageMap Page { get; } = page;
        public StringBuilder Content { get; } = new();
        public SortedSet<int> Alphas { get; } = [];
        public int Shapes;
    }

    // ------------------------------------------------------------------ Baum durchlaufen

    private static void Walk(Visual v, Matrix parent, double opacity, Canvas c)
    {
        if (v is UIElement { Visibility: not Visibility.Visible }) return;
        if (v is UIElement { Opacity: var o }) { opacity *= o; if (opacity <= 0.004) return; }

        var m = VisualTreeHelper.GetTransform(v)?.Value ?? Matrix.Identity;
        var off = VisualTreeHelper.GetOffset(v);
        m.Translate(off.X, off.Y);
        m.Append(parent);

        if (VisualTreeHelper.GetDrawing(v) is { } drawing) Draw(drawing, m, opacity, c);
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(v); i++)
            if (VisualTreeHelper.GetChild(v, i) is Visual child) Walk(child, m, opacity, c);
    }

    private static void Draw(Drawing d, Matrix m, double opacity, Canvas c)
    {
        switch (d)
        {
            case DrawingGroup g:
                var gm = g.Transform?.Value ?? Matrix.Identity;
                gm.Append(m);
                var go = opacity * g.Opacity;
                foreach (var child in g.Children) Draw(child, gm, go, c);
                break;
            case GeometryDrawing gd: Shape(gd, m, opacity, c); break;
            case GlyphRunDrawing gr: Text(gr, m, opacity, c); break;
        }
    }

    // ------------------------------------------------------------------ Flächen und Linien

    private static (double R, double G, double B, double A)? Rgb(Brush? brush, double opacity)
    {
        Color? color = brush switch
        {
            SolidColorBrush s => s.Color,
            LinearGradientBrush { GradientStops.Count: > 0 } l => l.GradientStops[l.GradientStops.Count / 2].Color,
            RadialGradientBrush { GradientStops.Count: > 0 } r => r.GradientStops[r.GradientStops.Count / 2].Color,
            _ => null,
        };
        if (color is not { } col) return null;
        var a = col.A / 255.0 * (brush?.Opacity ?? 1) * opacity;
        return a <= 0.004 ? null : (col.R / 255.0, col.G / 255.0, col.B / 255.0, a);
    }

    private static string N(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);

    private static string Color3(string op, (double R, double G, double B, double A) rgb) => $"{N(rgb.R)} {N(rgb.G)} {N(rgb.B)} {op}";

    private static string Gs(Canvas c, double alpha)
    {
        var pct = (int)Math.Round(Math.Clamp(alpha, 0, 1) * 100);
        c.Alphas.Add(pct);
        return $"/A{pct} gs";
    }

    private static void Shape(GeometryDrawing gd, Matrix m, double opacity, Canvas c)
    {
        if (gd.Geometry is null || gd.Geometry.IsEmpty()) return;
        var path = BuildPath(gd.Geometry, m, c.Page, out var evenOdd);
        if (path.Length == 0) return;

        if (Rgb(gd.Brush, opacity) is { } fill)
        {
            c.Content.Append($"q {Gs(c, fill.A)} {Color3("rg", fill)} {path}{(evenOdd ? "f*" : "f")} Q\n");
            c.Shapes++;
        }
        if (gd.Pen is { Thickness: > 0 } pen && Rgb(pen.Brush, opacity) is { } stroke)
        {
            var width = Math.Max(0.25, pen.Thickness * Math.Sqrt(m.M11 * m.M11 + m.M12 * m.M12) * c.Page.K);
            c.Content.Append($"q {Gs(c, stroke.A)} {Color3("RG", stroke)} {N(width)} w {path}S Q\n");
            c.Shapes++;
        }
    }

    private static string BuildPath(Geometry geometry, Matrix m, PageMap page, out bool evenOdd)
    {
        var flat = geometry.GetFlattenedPathGeometry(0.2, ToleranceType.Absolute);
        evenOdd = flat.FillRule == FillRule.EvenOdd;
        var sb = new StringBuilder();
        string P(Point p)
        {
            var t = m.Transform(p);
            return $"{N(page.OffX + t.X * page.K)} {N(page.TopY - t.Y * page.K)}";
        }
        foreach (var fig in flat.Figures)
        {
            sb.Append(P(fig.StartPoint)).Append(" m ");
            foreach (var seg in fig.Segments)
            {
                switch (seg)
                {
                    case LineSegment l: sb.Append(P(l.Point)).Append(" l "); break;
                    case PolyLineSegment pl: foreach (var pt in pl.Points) sb.Append(P(pt)).Append(" l "); break;
                }
            }
            if (fig.IsClosed) sb.Append("h ");
        }
        return sb.ToString();
    }

    // ------------------------------------------------------------------ Text

    private static void Text(GlyphRunDrawing gr, Matrix m, double opacity, Canvas c)
    {
        var run = gr.GlyphRun;
        if (run is null || Rgb(gr.ForegroundBrush, opacity) is not { } color) return;
        var text = CharactersOf(run);
        if (string.IsNullOrWhiteSpace(text) || text.Any(ch => ch is >= '' and <= '')) return;   // Symbolschrift (Icons) nicht als Buchstaben ausgeben

        var scale = Math.Sqrt(m.M11 * m.M11 + m.M12 * m.M12);
        var size = run.FontRenderingEmSize * scale * c.Page.K;
        if (size < 1) return;
        var bold = run.GlyphTypeface.Weight >= FontWeights.SemiBold;
        var wpfWidth = run.AdvanceWidths.Sum() * scale * c.Page.K;
        var helv = Helvetica.Width(text, bold) / 1000.0 * size;
        var tz = helv > 0 ? Math.Clamp(100 * wpfWidth / helv, 40, 200) : 100;

        var origin = m.Transform(run.BaselineOrigin);
        var angle = Math.Atan2(-m.M12, m.M11);   // PDF zählt die y-Achse nach oben
        var (cos, sin) = (Math.Cos(angle), Math.Sin(angle));
        c.Content.Append($"q {Gs(c, color.A)} {Color3("rg", color)} BT /{(bold ? "F2" : "F1")} {N(size)} Tf {N(tz)} Tz " +
            $"{N(cos)} {N(sin)} {N(-sin)} {N(cos)} {N(c.Page.OffX + origin.X * c.Page.K)} {N(c.Page.TopY - origin.Y * c.Page.K)} Tm {PdfExport.PdfString(text)} Tj ET Q\n");
        c.Shapes++;
    }

    private static string CharactersOf(GlyphRun run)
    {
        if (run.Characters is { Count: > 0 } chars) return new string([.. chars]);
        var reverse = run.GlyphTypeface.CharacterToGlyphMap.GroupBy(kv => kv.Value).ToDictionary(g => g.Key, g => (char)g.First().Key);
        return new string([.. run.GlyphIndices.Select(i => reverse.TryGetValue(i, out var ch) ? ch : '?')]);
    }

    // ------------------------------------------------------------------ Dokument

    private static byte[] Assemble(string content, IEnumerable<int> alphas, double w, double h, string title)
    {
        using var ms = new MemoryStream();
        var offsets = new List<long>();
        void Raw(string s) => ms.Write(Encoding.Latin1.GetBytes(s));
        void Obj(int n, Action body) { offsets.Add(ms.Position); Raw($"{n} 0 obj\n"); body(); Raw("endobj\n"); }

        byte[] packed;
        using (var z = new MemoryStream())
        {
            using (var zs = new ZLibStream(z, CompressionLevel.Optimal, leaveOpen: true)) zs.Write(Encoding.Latin1.GetBytes(content));
            packed = z.ToArray();
        }
        var gs = string.Concat(alphas.Select(a => $"/A{a} << /ca {N(a / 100.0)} /CA {N(a / 100.0)} >> "));

        Raw("%PDF-1.4\n%âãÏÓ\n");
        Obj(1, () => Raw("<< /Type /Catalog /Pages 2 0 R >>\n"));
        Obj(2, () => Raw("<< /Type /Pages /Kids [3 0 R] /Count 1 >>\n"));
        Obj(3, () => Raw($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {N(w)} {N(h)}] /Resources << /Font << /F1 5 0 R /F2 6 0 R >> /ExtGState << {gs}>> >> /Contents 4 0 R >>\n"));
        Obj(4, () => { Raw($"<< /Length {packed.Length} /Filter /FlateDecode >>\nstream\n"); ms.Write(packed); Raw("\nendstream\n"); });
        Obj(5, () => Raw("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>\n"));
        Obj(6, () => Raw("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold /Encoding /WinAnsiEncoding >>\n"));
        var hex = Convert.ToHexString(Encoding.BigEndianUnicode.GetBytes(title));
        Obj(7, () => Raw($"<< /Title <FEFF{hex}> /Creator (PEPOUT) /Producer (PEPOUT) >>\n"));

        var xref = ms.Position;
        Raw($"xref\n0 {offsets.Count + 1}\n0000000000 65535 f \n");
        foreach (var o in offsets) Raw($"{o:D10} 00000 n \n");
        Raw($"trailer\n<< /Size {offsets.Count + 1} /Root 1 0 R /Info 7 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return ms.ToArray();
    }

    /// <summary>Breiten der Standardschrift Helvetica (Tausendstel Schriftgröße), um Text auf die Breite der Oberfläche zu strecken.</summary>
    private static class Helvetica
    {
        private static readonly int[] Ascii =
        [
            278, 278, 355, 556, 556, 889, 667, 191, 333, 333, 389, 584, 278, 333, 278, 278,   // 32–47
            556, 556, 556, 556, 556, 556, 556, 556, 556, 556, 278, 278, 584, 584, 584, 556,   // 48–63
            1015, 667, 667, 722, 722, 667, 611, 778, 722, 278, 500, 667, 556, 833, 722, 778,   // 64–79
            667, 778, 722, 667, 611, 722, 667, 944, 667, 667, 611, 278, 278, 278, 469, 556,   // 80–95
            333, 556, 556, 500, 556, 556, 278, 556, 556, 222, 222, 500, 222, 833, 556, 556,   // 96–111
            556, 556, 333, 500, 278, 556, 500, 722, 500, 500, 500, 334, 260, 334, 584,         // 112–126
        ];

        public static double Width(string text, bool bold)
        {
            double sum = 0;
            foreach (var ch in text) sum += OfChar(ch);
            return bold ? sum * 1.06 : sum;
        }

        private static int OfChar(char ch)
        {
            if (ch is >= ' ' and <= '~') return Ascii[ch - ' '];
            return ch switch
            {
                'ß' => 611, '–' => 556, '—' => 1000, '•' => 350, '…' => 1000, '€' => 556, '°' => 400, '·' => 278, '→' => 1000,
                _ => char.IsLetter(ch) && ch.ToString().Normalize(NormalizationForm.FormD) is { Length: > 0 } d && d[0] is >= ' ' and <= '~' ? Ascii[d[0] - ' '] : 556,
            };
        }
    }
}
