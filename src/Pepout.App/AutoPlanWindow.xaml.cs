using System.Windows;
using System.Windows.Media;
using Pepout.Core.Planning;

namespace Pepout.App;

public record MetricRow(string Label, string Value, Brush Brush);

public class VariantView(AutoPlanVariant variant, IReadOnlyList<MetricRow> metrics)
{
    public AutoPlanVariant Variant { get; } = variant;
    public string Name => Variant.Name;
    public string Description => Variant.Description;
    public IReadOnlyList<MetricRow> Metrics { get; } = metrics;
    public string Summary => $"{Variant.Result.FromStandard} aus der Standardwoche · {Variant.Result.FromGaps} Lücken geschlossen";
}

/// <summary>Vergleicht die Planungsvarianten und trägt die gewählte ein.</summary>
public partial class AutoPlanWindow : Wpf.Ui.Controls.FluentWindow
{
    private readonly IReadOnlyList<AutoPlanVariant> _variants;
    private readonly IReadOnlyDictionary<int, string> _names;
    private readonly Func<AutoPlanVariant, Task> _apply;

    public AutoPlanWindow(IReadOnlyList<AutoPlanVariant> variants, IReadOnlyDictionary<int, string> names, string standardVariant, Func<AutoPlanVariant, Task> apply)
    {
        _variants = variants;
        _names = names;
        _apply = apply;
        InitializeComponent();
        SubHeading.Text = $"Vorhandene Einträge bleiben unverändert. Die Standardwoche {standardVariant} wird zuerst eingetragen, danach werden Lücken geschlossen. Mit Strg+Z nimmst du alles wieder heraus.";

        var best = new
        {
            Gaps = variants.Min(v => v.Metrics.OpenGaps), Deviation = variants.Min(v => v.Metrics.HoursDeviation),
            Wishes = variants.Min(v => v.Metrics.WishConflicts), Spread = variants.Min(v => v.Metrics.BurdenSpread),
        };
        MetricRow Row(string label, string value, bool isBest) => new(label, value + (isBest ? "  ★" : ""), isBest ? Brushes.MediumSeaGreen : Brushes.Gray);
        VariantList.ItemsSource = variants.Select(v => new VariantView(v,
        [
            Row("Offene Lücken", v.Metrics.OpenGaps.ToString(), v.Metrics.OpenGaps == best.Gaps),
            Row("Abweichung vom Soll", $"{v.Metrics.HoursDeviation:0.#} Std", Math.Abs(v.Metrics.HoursDeviation - best.Deviation) < 0.05),
            Row("Wunschkonflikte", v.Metrics.WishConflicts.ToString(), v.Metrics.WishConflicts == best.Wishes),
            Row("Spät-/Wochenend-Spreizung", $"±{v.Metrics.BurdenSpread}", v.Metrics.BurdenSpread == best.Spread),
        ])).ToList();
        VariantList.SelectedIndex = 0;
    }

    private void Variant_Changed(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (VariantList.SelectedIndex < 0) return;
        var v = _variants[VariantList.SelectedIndex];
        Grid.ItemsSource = v.Result.Changes.OrderBy(c => c.Date).ThenBy(c => _names.GetValueOrDefault(c.EmployeeId, "?")).Select(c => new
        {
            Person = _names.GetValueOrDefault(c.EmployeeId, "?"),
            Day = c.Date.ToString("ddd dd.MM."),
            Shift = ShiftParser.Format(c.Entry),
            Why = c.Why.Length > 0 ? c.Why : c.Reason,
        }).ToList();
        Result.Text = v.Result.Open.Count > 0 ? $"{v.Result.Open.Count} Lücke(n) bleiben offen" : v.Result.Skipped.Count > 0 ? $"{v.Result.Skipped.Count} Standardwochen-Einträge übersprungen (Wünsche/Regeln)" : "";
    }

    private async void Apply_Click(object sender, RoutedEventArgs e)
    {
        if (VariantList.SelectedIndex < 0) return;
        ApplyButton.IsEnabled = false;
        await _apply(_variants[VariantList.SelectedIndex]);
        Close();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
