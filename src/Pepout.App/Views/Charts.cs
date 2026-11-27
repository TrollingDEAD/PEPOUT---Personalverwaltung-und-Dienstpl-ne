using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Pepout.App.ViewModels;

namespace Pepout.App.Views;

/// <summary>Gemeinsame Hilfen für die Diagramm-Elemente: eigene Zeichnung, passt sich über Brush-Eigenschaften dem Theme an.</summary>
internal static class ChartDraw
{
    public static readonly Brush Track = Freeze(new SolidColorBrush(Color.FromArgb(0x1E, 0x80, 0x80, 0x80)));
    public static readonly Brush Plus = Freeze(new SolidColorBrush(Color.FromRgb(0x42, 0xA5, 0xF5)));
    public static readonly Brush Minus = Freeze(new SolidColorBrush(Color.FromRgb(0xF2, 0xB1, 0x34)));
    public static readonly Brush Soft = Freeze(new SolidColorBrush(Color.FromArgb(0x80, 0x90, 0xA4, 0xAE)));

    private static Brush Freeze(Brush b) { b.Freeze(); return b; }

    public static FormattedText Text(UIElement owner, string text, double size, Brush brush, FontWeight? weight = null) =>
        new(text, CultureInfo.GetCultureInfo("de-DE"), FlowDirection.LeftToRight,
            new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, weight ?? FontWeights.Normal, FontStretches.Normal), size, brush,
            VisualTreeHelper.GetDpi(owner).PixelsPerDip);
}

/// <summary>Balken um eine Mittelachse: links minus, rechts plus. Strichmarken zeigen Warn- und Alarmschwelle.</summary>
public class DivergingBar : FrameworkElement
{
    private static DependencyProperty Dp<T>(string name, T def) =>
        DependencyProperty.Register(name, typeof(T), typeof(DivergingBar), new FrameworkPropertyMetadata(def, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ValueProperty = Dp("Value", 0.0);
    public static readonly DependencyProperty ScaleProperty = Dp("Scale", 1.0);
    public static readonly DependencyProperty WarnAtProperty = Dp("WarnAt", 0.0);
    public static readonly DependencyProperty AlertAtProperty = Dp("AlertAt", 0.0);
    public static readonly DependencyProperty FillProperty = Dp<Brush>("Fill", Brushes.Gray);
    public static readonly DependencyProperty AxisBrushProperty = Dp<Brush>("AxisBrush", Brushes.Gray);

    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public double Scale { get => (double)GetValue(ScaleProperty); set => SetValue(ScaleProperty, value); }
    public double WarnAt { get => (double)GetValue(WarnAtProperty); set => SetValue(WarnAtProperty, value); }
    public double AlertAt { get => (double)GetValue(AlertAtProperty); set => SetValue(AlertAtProperty, value); }
    public Brush Fill { get => (Brush)GetValue(FillProperty); set => SetValue(FillProperty, value); }
    public Brush AxisBrush { get => (Brush)GetValue(AxisBrushProperty); set => SetValue(AxisBrushProperty, value); }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w < 10 || h < 4 || Scale <= 0) return;
        var cx = w / 2;
        var unit = (cx - 3) / Scale;
        var barH = Math.Min(14, h * 0.6);
        var y = (h - barH) / 2;

        dc.DrawRoundedRectangle(ChartDraw.Track, null, new Rect(0, y, w, barH), barH / 2, barH / 2);

        var dash = new Pen(AxisBrush, 1) { DashStyle = DashStyles.Dot };
        foreach (var t in new[] { WarnAt, AlertAt })
        {
            if (t <= 0) continue;
            dc.DrawLine(dash, new Point(cx + t * unit, 2), new Point(cx + t * unit, h - 2));
            dc.DrawLine(dash, new Point(cx - t * unit, 2), new Point(cx - t * unit, h - 2));
        }

        var len = Math.Abs(Value) * unit;
        if (Value != 0)
        {
            len = Math.Max(len, 3);
            var rect = Value > 0 ? new Rect(cx, y, len, barH) : new Rect(cx - len, y, len, barH);
            dc.DrawRoundedRectangle(Fill, null, rect, 4, 4);
        }
        dc.DrawLine(new Pen(AxisBrush, 1.5), new Point(cx, 0), new Point(cx, h));
    }
}

/// <summary>Kleine Säulen für die letzten Wochen: nach oben Plus, nach unten Minus.</summary>
public class SparkBars : FrameworkElement
{
    public static readonly DependencyProperty ValuesProperty = DependencyProperty.Register(nameof(Values), typeof(IReadOnlyList<double>), typeof(SparkBars),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty ScaleProperty = DependencyProperty.Register(nameof(Scale), typeof(double), typeof(SparkBars),
        new FrameworkPropertyMetadata(10.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty AxisBrushProperty = DependencyProperty.Register(nameof(AxisBrush), typeof(Brush), typeof(SparkBars),
        new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));

    public IReadOnlyList<double>? Values { get => (IReadOnlyList<double>?)GetValue(ValuesProperty); set => SetValue(ValuesProperty, value); }
    public double Scale { get => (double)GetValue(ScaleProperty); set => SetValue(ScaleProperty, value); }
    public Brush AxisBrush { get => (Brush)GetValue(AxisBrushProperty); set => SetValue(AxisBrushProperty, value); }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        var v = Values;
        if (v is null || v.Count == 0 || w < 10 || h < 6) return;
        var mid = h / 2;
        var slot = w / Math.Max(4, v.Count);
        var colW = Math.Min(14, slot - 4);
        dc.DrawLine(new Pen(AxisBrush, 1), new Point(0, mid), new Point(w, mid));
        for (var i = 0; i < v.Count; i++)
        {
            var height = Math.Min(mid - 1, Math.Abs(v[i]) / Scale * (mid - 1));
            if (Math.Abs(v[i]) > 0.01) height = Math.Max(height, 2);
            var x = i * slot + (slot - colW) / 2;
            var rect = v[i] >= 0 ? new Rect(x, mid - height, colW, height) : new Rect(x, mid, colW, height);
            dc.DrawRoundedRectangle(v[i] >= 0 ? ChartDraw.Plus : ChartDraw.Minus, null, rect, 2, 2);
        }
    }
}

/// <summary>Waagerechter Balken mit Durchschnittsmarke (für die Fairness).</summary>
public class ValueBar : FrameworkElement
{
    private static DependencyProperty Dp<T>(string name, T def) =>
        DependencyProperty.Register(name, typeof(T), typeof(ValueBar), new FrameworkPropertyMetadata(def, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ValueProperty = Dp("Value", 0.0);
    public static readonly DependencyProperty MaxProperty = Dp("Max", 1.0);
    public static readonly DependencyProperty MeanProperty = Dp("Mean", 0.0);
    public static readonly DependencyProperty FillProperty = Dp<Brush>("Fill", Brushes.Gray);
    public static readonly DependencyProperty MarkBrushProperty = Dp<Brush>("MarkBrush", Brushes.White);

    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public double Max { get => (double)GetValue(MaxProperty); set => SetValue(MaxProperty, value); }
    public double Mean { get => (double)GetValue(MeanProperty); set => SetValue(MeanProperty, value); }
    public Brush Fill { get => (Brush)GetValue(FillProperty); set => SetValue(FillProperty, value); }
    public Brush MarkBrush { get => (Brush)GetValue(MarkBrushProperty); set => SetValue(MarkBrushProperty, value); }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w < 6 || h < 4 || Max <= 0) return;
        var barH = Math.Min(12, h * 0.7);
        var y = (h - barH) / 2;
        dc.DrawRoundedRectangle(ChartDraw.Track, null, new Rect(0, y, w, barH), 3, 3);
        if (Value > 0)
            dc.DrawRoundedRectangle(Fill, null, new Rect(0, y, Math.Max(4, Math.Min(w, Value / Max * w)), barH), 3, 3);
        if (Mean > 0)
        {
            var x = Math.Min(w - 1, Mean / Max * w);
            dc.DrawLine(new Pen(MarkBrush, 1.5), new Point(x, y - 2), new Point(x, y + barH + 2));
        }
    }
}

/// <summary>Spalten je Kalenderwoche: Mindestbedarf, geplante Stunden und Vertragsstunden. Klick wählt eine Woche.</summary>
public class DemandChart : FrameworkElement
{
    public static readonly DependencyProperty ItemsProperty = DependencyProperty.Register(nameof(Items), typeof(IReadOnlyList<DemandWeekItem>), typeof(DemandChart),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty SelectedIndexProperty = DependencyProperty.Register(nameof(SelectedIndex), typeof(int), typeof(DemandChart),
        new FrameworkPropertyMetadata(-1, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty TextBrushProperty = DependencyProperty.Register(nameof(TextBrush), typeof(Brush), typeof(DemandChart),
        new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty GridBrushProperty = DependencyProperty.Register(nameof(GridBrush), typeof(Brush), typeof(DemandChart),
        new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));

    public IReadOnlyList<DemandWeekItem>? Items { get => (IReadOnlyList<DemandWeekItem>?)GetValue(ItemsProperty); set => SetValue(ItemsProperty, value); }
    public int SelectedIndex { get => (int)GetValue(SelectedIndexProperty); set => SetValue(SelectedIndexProperty, value); }
    public Brush TextBrush { get => (Brush)GetValue(TextBrushProperty); set => SetValue(TextBrushProperty, value); }
    public Brush GridBrush { get => (Brush)GetValue(GridBrushProperty); set => SetValue(GridBrushProperty, value); }

    public event Action<int>? ItemClicked;

    private const double Left = 46, Bottom = 26, Top = 14;

    private (double groupW, double plotH, double max) Geometry()
    {
        var items = Items ?? [];
        var max = items.Count == 0 ? 1 : items.Max(i => Math.Max(i.Required, Math.Max(i.Planned, i.Capacity)));
        var nice = Math.Pow(10, Math.Floor(Math.Log10(Math.Max(max, 1))));
        max = Math.Ceiling(max / (nice / 2)) * (nice / 2);
        return ((ActualWidth - Left - 6) / Math.Max(1, items.Count), ActualHeight - Bottom - Top, Math.Max(max, 1));
    }

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, ActualWidth, ActualHeight));   // damit die Maus auch über leeren Flächen reagiert
        var items = Items;
        if (items is null || items.Count == 0 || ActualWidth < 100 || ActualHeight < 80) return;
        var (groupW, plotH, max) = Geometry();
        var gridPen = new Pen(GridBrush, 1) { DashStyle = DashStyles.Dot };

        // Hilfslinien mit Stundenwerten
        for (var i = 0; i <= 4; i++)
        {
            var y = Top + plotH - plotH * i / 4;
            dc.DrawLine(gridPen, new Point(Left, y), new Point(ActualWidth - 6, y));
            var label = ChartDraw.Text(this, (max * i / 4).ToString("0", CultureInfo.GetCultureInfo("de-DE")), 10.5, TextBrush);
            dc.DrawText(label, new Point(Left - label.Width - 6, y - label.Height / 2));
        }

        var barW = Math.Min(24, groupW * 0.24);
        for (var g = 0; g < items.Count; g++)
        {
            var it = items[g];
            var x0 = Left + g * groupW;

            if (g == SelectedIndex)
                dc.DrawRoundedRectangle(Palette.AccentTint(0.12), null, new Rect(x0 + 3, Top - 4, groupW - 6, plotH + Bottom + 2), 6, 6);

            var cx = x0 + groupW / 2;
            void Column(int slot, double value, Brush fill)
            {
                if (value <= 0) return;
                var hgt = Math.Max(2, value / max * plotH);
                var x = cx + (slot - 1) * (barW + 3) - barW / 2;
                dc.DrawRoundedRectangle(fill, null, new Rect(x, Top + plotH - hgt, barW, hgt), 3, 3);
            }

            Column(0, it.Required, ChartDraw.Soft);
            Column(1, it.Planned, it.Planned >= it.Required ? Palette.Ok : Palette.Error);
            Column(2, it.Capacity, Palette.AccentTint(0.55));

            var week = ChartDraw.Text(this, it.Label, 11, TextBrush, g == SelectedIndex ? FontWeights.SemiBold : FontWeights.Normal);
            dc.DrawText(week, new Point(cx - week.Width / 2, Top + plotH + 6));

            if (it.Planned <= 0) continue;   // keine Beschriftung über leeren Wochen
            var planned = ChartDraw.Text(this, it.Planned.ToString("0", CultureInfo.GetCultureInfo("de-DE")), 10.5, TextBrush);
            var py = Top + plotH - Math.Max(2, it.Planned / max * plotH) - planned.Height - 1;
            dc.DrawText(planned, new Point(cx - planned.Width / 2, Math.Max(0, py)));
        }
    }

    private int IndexAt(Point p)
    {
        var (groupW, _, _) = Geometry();
        if (Items is null || Items.Count == 0 || p.X < Left) return -1;
        var i = (int)((p.X - Left) / groupW);
        return i >= 0 && i < Items.Count ? i : -1;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var i = IndexAt(e.GetPosition(this));
        Cursor = i >= 0 ? Cursors.Hand : Cursors.Arrow;
        ToolTip = i < 0 ? null : Items![i].Tip;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        var i = IndexAt(e.GetPosition(this));
        if (i >= 0) ItemClicked?.Invoke(i);
    }
}
