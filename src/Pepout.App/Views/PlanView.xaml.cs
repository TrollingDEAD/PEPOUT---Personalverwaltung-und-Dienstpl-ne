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
        // Das Raster füllt die sichtbare Fläche: in der Breite dehnen sich die Spalten (erst unterhalb der Mindestbreite wird gescrollt),
        // in der Höhe scrollt nur der Körper – die Kopfzeile mit der Besetzung bleibt stehen.
        PlanScroll.SizeChanged += (_, _) => FitGrid();
        PlanScroll.ScrollChanged += (_, _) => FitGrid();
        Loaded += (_, _) => Hook();
        Unloaded += (_, _) => Unhook();
    }

    private void FitGrid()
    {
        var w = Math.Max(PlanGridView.MinContentWidth, PlanScroll.ViewportWidth);
        var h = Math.Max(120, PlanScroll.ViewportHeight);
        if (Math.Abs(PlanGrid.Width - w) > 0.5 || double.IsNaN(PlanGrid.Width)) PlanGrid.Width = w;
        if (Math.Abs(PlanGrid.Height - h) > 0.5 || double.IsNaN(PlanGrid.Height)) PlanGrid.Height = h;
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
