using System.Windows;
using System.Windows.Controls;
using Pepout.App.ViewModels;

namespace Pepout.App.Views;

public partial class PostingView : UserControl
{
    public PostingView() => InitializeComponent();

    private void Print_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not PostingViewModel vm) return;
        vm.Printer.Print(() => new PlanGridView { IsPrint = true, DataContext = vm.Plan }, $"Dienstplan {vm.Plan.Title}");
    }
}
