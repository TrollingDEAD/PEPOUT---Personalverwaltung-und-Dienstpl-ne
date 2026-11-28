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
        if (_vm is not null)
        {
            _vm.FocusRequested += OnFocusRequested;
            _vm.PendingRequested += OnPending;
            _vm.CoverSuggested += OnCoverSuggested;
            _vm.AutoPlanProposed += OnAutoPlan;
            _vm.PublicationsRequested += OnPublications;
            Dispatcher.BeginInvoke(OnPending, System.Windows.Threading.DispatcherPriority.Loaded);
        }
    }

    private void OnPublications(IReadOnlyList<Pepout.Core.Models.PlanPublication> list)
    {
        if (_vm is null) return;
        var vm = _vm;
        new PublicationsWindow(vm.Title, list, vm.DiffToCurrent, vm.RestorePublicationAsync) { Owner = Window.GetWindow(this) }.ShowDialog();
    }

    private void OnAutoPlan(IReadOnlyList<AutoPlanVariant> variants, IReadOnlyDictionary<int, string> names, string standard)
    {
        if (_vm is null) return;
        var vm = _vm;
        new AutoPlanWindow(variants, names, standard, v => vm.ApplyAutoPlanAsync(v, standard)) { Owner = Window.GetWindow(this) }.ShowDialog();
    }

    private void OnCoverSuggested(string name, Gap gap)
    {
        if (_vm is not { } vm) return;
        var ask = Pepout.App.Services.Dialogs.Show(
            $"{name} ist krank gemeldet. Am {gap.Date:dd.MM.} fehlt dadurch Besetzung ({gap.From:HH:mm}–{gap.To:HH:mm}).\n\nJetzt Einspringer suchen?",
            "Krankmeldung", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (ask != MessageBoxResult.Yes) return;
        Dispatcher.BeginInvoke(() => new ReplacementWindow(gap, vm.FindReplacements(gap), c => vm.AssignAsync(c, gap.Date)) { Owner = Window.GetWindow(this) }.ShowDialog());
    }

    private void OnPending()
    {
        if (_vm is null) return;
        if (_vm.PendingGap is { } gap)
        {
            _vm.ClearPending();
            new ReplacementWindow(gap, _vm.FindReplacements(gap), c => _vm.AssignAsync(c, gap.Date)) { Owner = Window.GetWindow(this) }.ShowDialog();
        }
        else if (_vm.PendingFocus is { } focus)
        {
            _vm.ClearPending();
            Dispatcher.BeginInvoke(() => PlanGrid.FocusEmployeeDay(focus.EmployeeId, focus.Date), System.Windows.Threading.DispatcherPriority.Background);
        }
    }

    private void Unhook()
    {
        if (_vm is not null) { _vm.FocusRequested -= OnFocusRequested; _vm.PendingRequested -= OnPending; _vm.CoverSuggested -= OnCoverSuggested; _vm.AutoPlanProposed -= OnAutoPlan; _vm.PublicationsRequested -= OnPublications; }
        _vm = null;
    }

    private void OnFocusRequested(int? employeeId, DateOnly? date) => PlanGrid.FocusEmployeeDay(employeeId, date);

    private void Replace_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not PlanViewModel vm || (sender as FrameworkElement)?.Tag is not Gap gap) return;
        new ReplacementWindow(gap, vm.FindReplacements(gap), c => vm.AssignAsync(c, gap.Date))
            { Owner = Window.GetWindow(this) }.ShowDialog();
    }

    private async void Standard_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not PlanViewModel vm) return;
        var menu = new ContextMenu { PlacementTarget = StandardButton };
        var entries = new List<(string, string?)> { ("Standardwoche A", "A"), ("Standardwoche B", "B"), ("Automatisch nach Kalenderwoche", null) };
        var custom = (await vm.StandardVariantsAsync()).Where(v => v is not ("A" or "B")).ToList();
        foreach (var (label, variant) in entries)
        {
            var item = new MenuItem { Header = label };
            item.Click += async (_, _) => await vm.ApplyStandardWeekAsync(variant);
            menu.Items.Add(item);
        }
        if (custom.Count > 0)
        {
            menu.Items.Add(new Separator());
            foreach (var name in custom)
            {
                var item = new MenuItem { Header = $"Vorlage „{name}“" };
                item.Click += async (_, _) => await vm.ApplyStandardWeekAsync(name);
                menu.Items.Add(item);
            }
        }
        menu.IsOpen = true;
    }
}
