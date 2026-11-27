using System.Windows;
using System.Windows.Controls;
using Pepout.App.ViewModels;
using Pepout.Core.Planning;

namespace Pepout.App.Views;

public partial class DayView : UserControl
{
    public DayView() => InitializeComponent();

    private void Replace_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not DayViewModel vm || (sender as FrameworkElement)?.Tag is not Gap gap) return;
        new ReplacementWindow(gap, vm.FindReplacements(gap), c => vm.AssignAsync(c, gap.Date))
            { Owner = Window.GetWindow(this) }.ShowDialog();
    }
}
