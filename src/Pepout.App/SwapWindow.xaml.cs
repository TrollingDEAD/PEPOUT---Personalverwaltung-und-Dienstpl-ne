using System.Windows;
using Pepout.Core.Models;
using Pepout.Core.Planning;

namespace Pepout.App;

/// <summary>Zeigt, mit wem ein Dienst am selben Tag getauscht werden kann und was der Tausch an den Regeln ändert.</summary>
public partial class SwapWindow : Wpf.Ui.Controls.FluentWindow
{
    private readonly IReadOnlyList<SwapOption> _options;
    private readonly Func<SwapOption, Task> _swap;

    public SwapWindow(string who, DateOnly date, ShiftEntry mine, IReadOnlyList<SwapOption> options, Func<SwapOption, Task> swap)
    {
        _options = options;
        _swap = swap;
        InitializeComponent();

        Heading.Text = $"{who} · {date:dddd, dd.MM.}";
        SubHeading.Text = $"Dienst {ShiftParser.Format(mine)}. Reihenfolge: zuerst Tausche ohne neue Regelverstöße. " +
                          (options.Count == 0 ? "Niemand kommt für einen Tausch in Frage." : "Beim Tausch bekommt die andere Person diesen Dienst, du bekommst ihren Eintrag.");
        Grid.ItemsSource = options.Select(o => new
        {
            Name = o.Other.DisplayName,
            Has = o.OtherEntry.Kind == AssignmentKind.Unplanned ? "nichts eingetragen" : ShiftParser.Format(o.OtherEntry),
            Verdict = o.IsClean ? "✓ keine neuen Verstöße" : (o.Worst == CheckSeverity.Error ? "✗ " : "! ") + string.Join(" · ", o.Problems.Take(3)) + (o.Problems.Count > 3 ? " …" : ""),
        }).ToList();
        if (options.Count > 0) Grid.SelectedIndex = 0;
    }

    private async void Swap_Click(object sender, RoutedEventArgs e)
    {
        if (Grid.SelectedIndex < 0 || Grid.SelectedIndex >= _options.Count) return;
        var option = _options[Grid.SelectedIndex];
        if (!option.IsClean && option.Worst == CheckSeverity.Error)
        {
            var ask = MessageBox.Show($"Der Tausch verursacht Fehler:\n{string.Join("\n", option.Problems.Take(5))}\n\nTrotzdem tauschen?", "Dienst tauschen",
                MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (ask != MessageBoxResult.Yes) return;
        }
        await _swap(option);
        Close();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
