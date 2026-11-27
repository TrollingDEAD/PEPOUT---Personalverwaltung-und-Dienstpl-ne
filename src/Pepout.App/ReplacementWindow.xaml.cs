using System.Windows;
using Pepout.Core.Planning;

namespace Pepout.App;

/// <summary>Zeigt geeignete Personen für eine Lücke und trägt die Wahl in den Plan ein.</summary>
public partial class ReplacementWindow : Wpf.Ui.Controls.FluentWindow
{
    private readonly IReadOnlyList<Candidate> _candidates;
    private readonly Gap _gap;
    private readonly Func<Candidate, Task> _assign;

    public ReplacementWindow(Gap gap, IReadOnlyList<Candidate> candidates, Func<Candidate, Task> assign)
    {
        _gap = gap;
        _candidates = candidates;
        _assign = assign;
        InitializeComponent();

        Heading.Text = $"{gap.Date:dddd, dd.MM.}  {gap.From:HH\\:mm}–{gap.To:HH\\:mm}";
        SubHeading.Text = (string.IsNullOrWhiteSpace(gap.Skill) ? "" : $"Benötigt: {gap.Skill}. ") +
            (candidates.Count == 0 ? "Niemand verfügbar." : "Reihenfolge nach Eignung: Stunden bis zum Soll, Wünsche, Ruhezeit.");
        Grid.ItemsSource = candidates.Select(c => new
        {
            Name = c.Employee.DisplayName,
            c.Info,
            Notes = string.Join(" · ", c.Notes),
        }).ToList();
        if (candidates.Count > 0) Grid.SelectedIndex = 0;
    }

    private async void Assign_Click(object sender, RoutedEventArgs e)
    {
        if (Grid.SelectedIndex < 0 || Grid.SelectedIndex >= _candidates.Count) return;
        var c = _candidates[Grid.SelectedIndex];
        await _assign(c);
        Result.Text = $"{c.Employee.DisplayName} eingeplant ({c.Proposed.Start:HH\\:mm}–{c.Proposed.End:HH\\:mm}).";
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
