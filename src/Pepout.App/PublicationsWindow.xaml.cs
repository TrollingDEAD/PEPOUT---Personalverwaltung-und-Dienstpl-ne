using System.Windows;
using Pepout.Core.Models;

namespace Pepout.App;

/// <summary>Liste der veröffentlichten Stände einer Woche; ein Stand lässt sich wiederherstellen.</summary>
public partial class PublicationsWindow : Wpf.Ui.Controls.FluentWindow
{
    private readonly IReadOnlyList<PlanPublication> _items;
    private readonly Func<PlanPublication, Task> _restore;

    public PublicationsWindow(string week, IReadOnlyList<PlanPublication> items, Func<PlanPublication, int> diffToNow, Func<PlanPublication, Task> restore)
    {
        _items = items;
        _restore = restore;
        InitializeComponent();
        Heading.Text = week;
        SubHeading.Text = items.Count == 0
            ? "Noch kein Stand veröffentlicht. Mit „Veröffentlichen“ im Wochenplan hältst du den Aushang-Stand fest; spätere Änderungen werden dann markiert."
            : "Jeder Stand ist eine Momentaufnahme der Woche. Beim Wiederherstellen wird der Plan auf diesen Stand gesetzt – mit Strg+Z kommst du zurück.";
        Grid.ItemsSource = items.Select(p =>
        {
            var diff = diffToNow(p);
            return new
            {
                p.Version, When = p.PublishedAt.ToString("dd.MM.yyyy HH:mm"), By = p.PublishedBy,
                Diff = diff == 0 ? "identisch" : $"{diff} Einträge anders", p.Note,
            };
        }).ToList();
        if (items.Count > 0) Grid.SelectedIndex = 0;
    }

    private async void Restore_Click(object sender, RoutedEventArgs e)
    {
        if (Grid.SelectedIndex < 0 || Grid.SelectedIndex >= _items.Count) return;
        await _restore(_items[Grid.SelectedIndex]);
        Close();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
