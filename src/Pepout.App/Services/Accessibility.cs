using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls.Primitives;

namespace Pepout.App.Services;

/// <summary>Barrierefreiheit: Knöpfe nur mit Symbol bekommen ihren Hinweistext als Namen für Screenreader.</summary>
public static class Accessibility
{
    public static void Register() =>
        EventManager.RegisterClassHandler(typeof(ButtonBase), FrameworkElement.LoadedEvent, new RoutedEventHandler((s, _) => NameFromToolTip(s as ButtonBase)));

    public static void NameFromToolTip(ButtonBase? button)
    {
        if (button is null || !string.IsNullOrEmpty(AutomationProperties.GetName(button)) || button.Content is string { Length: > 0 }) return;
        if (button.ToolTip is string tip && !string.IsNullOrWhiteSpace(tip)) AutomationProperties.SetName(button, tip);
    }
}
