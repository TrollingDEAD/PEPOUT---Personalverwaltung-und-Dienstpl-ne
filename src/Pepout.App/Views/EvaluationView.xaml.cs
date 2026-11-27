using System.Windows.Controls;
using Pepout.App.ViewModels;

namespace Pepout.App.Views;

public partial class EvaluationView : UserControl
{
    public EvaluationView()
    {
        InitializeComponent();
        // Klick auf eine Wochensäule wählt diese Woche für die Tagesaufteilung.
        Chart.ItemClicked += i => (DataContext as EvaluationViewModel)?.SelectWeek(i);
    }
}
