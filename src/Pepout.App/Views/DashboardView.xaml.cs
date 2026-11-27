using System.ComponentModel;
using System.Windows.Controls;
using Pepout.App.ViewModels;

namespace Pepout.App.Views;

public partial class DashboardView : UserControl
{
    private DashboardViewModel? _vm;

    public DashboardView()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            Detach();
            _vm = DataContext as DashboardViewModel;
            if (_vm is not null) _vm.PropertyChanged += OnChanged;
            Scroll.ScrollToTop();
        };
        Unloaded += (_, _) => Detach();
    }

    private void Detach()
    {
        if (_vm is not null) _vm.PropertyChanged -= OnChanged;
        _vm = null;
    }

    /// <summary>Nach dem Laden immer oben beginnen – sonst springt die Seite durch die nachladenden Inhalte nach unten.</summary>
    private void OnChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DashboardViewModel.IsLoading) && _vm is { IsLoading: false })
            Dispatcher.BeginInvoke(() => Scroll.ScrollToTop());
    }
}
