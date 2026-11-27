using System.Windows;
using System.Windows.Controls;
using Pepout.App.ViewModels;
using Pepout.Core.Planning;

namespace Pepout.App.Views;

public partial class PlanView : UserControl
{
    private PlanViewModel? _vm;

    public PlanView()
    {
        InitializeComponent();
        // Raster füllt mindestens die sichtbare Breite (Sternspalten dehnen sich), sonst horizontal scrollen.
        PlanScroll.SizeChanged += (_, _) => PlanGrid.MinWidth = Math.Max(0, PlanScroll.ActualWidth - 20);
        Loaded += (_, _) => Hook();
        Unloaded += (_, _) => Unhook();
    }

    private void Hook()
    {
        Unhook();
        _vm = DataContext as PlanViewModel;
        if (_vm is not null) _vm.FocusRequested += OnFocusRequested;
    }

    private void Unhook()
    {
        if (_vm is not null) _vm.FocusRequested -= OnFocusRequested;
        _vm = null;
    }

    private void OnFocusRequested(int? employeeId, DateOnly? date) => PlanGrid.FocusEmployeeDay(employeeId, date);

    private void Replace_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not PlanViewModel vm || (sender as FrameworkElement)?.Tag is not Gap gap) return;
        new ReplacementWindow(gap, vm.FindReplacements(gap), c => vm.AssignAsync(c, gap.Date))
            { Owner = Window.GetWindow(this) }.ShowDialog();
    }

    private void Standard_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not PlanViewModel vm) return;
        var menu = new ContextMenu { PlacementTarget = StandardButton };
        foreach (var (label, variant) in new (string, string?)[] { ("Standardwoche A", "A"), ("Standardwoche B", "B"), ("Automatisch nach Kalenderwoche", null) })
        {
            var item = new MenuItem { Header = label };
            item.Click += async (_, _) => await vm.ApplyStandardWeekAsync(variant);
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }
}
