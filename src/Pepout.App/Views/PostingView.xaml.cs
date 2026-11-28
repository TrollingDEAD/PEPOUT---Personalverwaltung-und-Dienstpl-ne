using System.Windows;
using System.Windows.Controls;
using Pepout.App.ViewModels;

namespace Pepout.App.Views;

public partial class PostingView : UserControl
{
    public PostingView() => InitializeComponent();

    private void Pdf_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not PostingViewModel vm) return;
        var dlg = new Microsoft.Win32.SaveFileDialog { Filter = "PDF (*.pdf)|*.pdf", FileName = $"Dienstplan_{vm.Plan.WeekLabel.Replace(" ", "")}_{vm.Plan.Monday:yyyy}.pdf" };
        if (dlg.ShowDialog() != true) return;
        try
        {
            Services.PdfExport.Save(new PlanGridView { IsPrint = true, DataContext = vm.Plan }, dlg.FileName, a3: true, landscape: true, $"Dienstplan {vm.Plan.Title}");
            vm.Plan.Message = $"PDF gespeichert: {dlg.FileName}";
        }
        catch (Exception ex) { vm.Plan.Message = "PDF konnte nicht erstellt werden: " + ex.Message; }
    }

    private void Print_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not PostingViewModel vm) return;
        vm.Printer.Print(() => new PlanGridView { IsPrint = true, DataContext = vm.Plan }, $"Dienstplan {vm.Plan.Title}");
    }
}
