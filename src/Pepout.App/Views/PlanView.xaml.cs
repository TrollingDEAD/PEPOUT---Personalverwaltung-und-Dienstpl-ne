using System.Windows;
using System.Windows.Controls;
using Pepout.App.ViewModels;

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
}
