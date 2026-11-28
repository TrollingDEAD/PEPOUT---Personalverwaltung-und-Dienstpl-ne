using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace Pepout.App.Services;

/// <summary>
/// Barrierefreiheit: Schaltflächen, die nur ein Symbol zeigen, bekommen ihren Tooltip als Namen,
/// damit Screenreader und Sprachsteuerung sie ansprechen können.
/// </summary>
public static class Accessibility
{
    private static bool _installed;

    public static void Install()
    {
        if (_installed) return;
        _installed = true;
        EventManager.RegisterClassHandler(typeof(Wpf.Ui.Controls.Button), FrameworkElement.LoadedEvent, new RoutedEventHandler(NameFromToolTip));
        EventManager.RegisterClassHandler(typeof(ToggleButton), FrameworkElement.LoadedEvent, new RoutedEventHandler(NameFromToolTip));
    }

    private static void NameFromToolTip(object sender, RoutedEventArgs e)
    {
        if (sender is not ContentControl button) return;
        if (!string.IsNullOrWhiteSpace(AutomationProperties.GetName(button))) return;
        if (button.Content is string { Length: > 0 }) return;                    // Text im Knopf ist schon der Name
        if (button is Wpf.Ui.Controls.Button ui && ui.Content is null && ui.ToolTip is string tip && tip.Length > 0)
            AutomationProperties.SetName(button, tip);
        else if (button.Content is not string && button.ToolTip is string tip2 && tip2.Length > 0)
            AutomationProperties.SetName(button, tip2);
    }
}
