using System.Windows;

namespace Pepout.App;

public partial class SheetPickerWindow : Wpf.Ui.Controls.FluentWindow
{
    public IReadOnlyList<string> Selected { get; private set; } = [];

    public SheetPickerWindow(IEnumerable<string> sheets, string? preselect)
    {
        InitializeComponent();
        foreach (var s in sheets) List.Items.Add(s);
        if (preselect is not null && List.Items.Contains(preselect))
        {
            List.SelectedItem = preselect;
            List.ScrollIntoView(preselect);
        }
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        Selected = List.SelectedItems.Cast<string>().ToList();
        DialogResult = Selected.Count > 0;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
