using Pepout.App.Services;
using Pepout.App.ViewModels;
using Xunit;

namespace Pepout.App.Tests;

public class NotificationTests
{
    private static ActionItem Item(string title) => new(System.Windows.Media.Brushes.Red, Wpf.Ui.Controls.SymbolRegular.Info24, title, "", "", null!);

    [Fact]
    public void Same_hint_is_reported_once_per_day_even_when_the_number_changes()
    {
        var log = new Dictionary<string, string>();
        var day = new DateOnly(2026, 3, 2);

        Assert.Single(NotificationService.SelectNew([Item("3 Urlaubsanträge offen")], log, day));
        Assert.Empty(NotificationService.SelectNew([Item("4 Urlaubsanträge offen")], log, day));
    }

    [Fact]
    public void Next_day_reports_again_and_old_entries_are_dropped()
    {
        var log = new Dictionary<string, string>();
        NotificationService.SelectNew([Item("Lücke morgen")], log, new DateOnly(2026, 3, 2));

        var fresh = NotificationService.SelectNew([Item("Lücke morgen")], log, new DateOnly(2026, 3, 3));

        Assert.Single(fresh);
        Assert.All(log.Values, v => Assert.Equal("2026-03-03", v));
    }
}
