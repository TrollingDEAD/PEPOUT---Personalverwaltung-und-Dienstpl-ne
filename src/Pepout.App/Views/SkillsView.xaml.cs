using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using Pepout.App.ViewModels;

namespace Pepout.App.Views;

public partial class SkillsView : UserControl
{
    private SkillsViewModel? _vm;

    public SkillsView()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            if (_vm is not null) _vm.Rebuilt -= BuildColumns;
            _vm = DataContext as SkillsViewModel;
            if (_vm is not null) { _vm.Rebuilt += BuildColumns; BuildColumns(); }
        };
        Unloaded += (_, _) => { if (_vm is not null) _vm.Rebuilt -= BuildColumns; };
    }

    /// <summary>Eine Spalte je Fähigkeit mit Häkchen.</summary>
    private void BuildColumns()
    {
        if (_vm is null) return;
        Matrix.Columns.Clear();
        Matrix.Columns.Add(new DataGridTextColumn { Header = "Person", Binding = new Binding("Employee.DisplayName"), Width = 210 });
        Matrix.Columns.Add(new DataGridTextColumn { Header = "Abteilung", Binding = new Binding("Department"), Width = 150 });

        foreach (var skill in _vm.Skills)
        {
            var id = skill.Id;
            var box = new FrameworkElementFactory(typeof(CheckBox));
            box.SetBinding(CheckBox.IsCheckedProperty, new Binding($"Has[{id}]") { Mode = BindingMode.OneWay });
            box.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
            box.AddHandler(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, new RoutedEventHandler(async (s, _) =>
            {
                if (s is CheckBox cb && cb.DataContext is SkillRow row) await _vm.ToggleAsync(row, id, cb.IsChecked == true);
            }));
            Matrix.Columns.Add(new DataGridTemplateColumn
            {
                Header = skill.Name,
                CellTemplate = new DataTemplate { VisualTree = box },
                IsReadOnly = false,
            });
        }
    }
}
