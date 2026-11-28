using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Pepout.App.Services;

namespace Pepout.App;

/// <summary>Strg+K: schnell zu Seiten, Personen und Wochen springen oder Aktionen starten.</summary>
public class CommandPaletteWindow : Window
{
    private readonly CommandPaletteService _service;
    private readonly TextBox _query = new() { FontSize = 16, Padding = new Thickness(12, 10, 12, 10), Margin = new Thickness(0, 0, 0, 8) };
    private readonly ListBox _list = new() { BorderThickness = new Thickness(0), Background = System.Windows.Media.Brushes.Transparent, MaxHeight = 420 };
    private IReadOnlyList<PaletteItem> _all = [];
    private IReadOnlyList<PaletteItem> _shown = [];

    public CommandPaletteWindow(CommandPaletteService service)
    {
        _service = service;
        Title = "Befehlspalette";
        Width = 620; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize;
        WindowStyle = WindowStyle.None; AllowsTransparency = false; ShowInTaskbar = false; Topmost = true;
        WindowStartupLocation = WindowStartupLocation.Manual;
        SetResourceReference(BackgroundProperty, "ApplicationBackgroundBrush");
        SetResourceReference(ForegroundProperty, "TextFillColorPrimaryBrush");
        BorderThickness = new Thickness(1);
        SetResourceReference(BorderBrushProperty, "ControlStrokeColorDefaultBrush");

        var hint = new TextBlock { Text = "Seite, Person, „KW 24“ oder Datum eintippen · Enter öffnet · Esc schließt", FontSize = 11.5, Opacity = 0.55, Margin = new Thickness(2, 6, 0, 0) };
        Content = new StackPanel { Margin = new Thickness(14), Children = { _query, _list, hint } };
        _list.ItemTemplate = ItemTemplate();

        Loaded += async (_, _) =>
        {
            var owner = Application.Current.MainWindow;
            if (owner is not null) { Left = owner.Left + (owner.ActualWidth - Width) / 2; Top = owner.Top + 110; }
            _all = await _service.AllAsync();
            Refresh();
            _query.Focus();
        };
        Deactivated += (_, _) => { if (IsVisible) Close(); };
        _query.TextChanged += (_, _) => Refresh();
        _query.PreviewKeyDown += OnKey;
        _list.MouseDoubleClick += async (_, _) => await RunSelected();
    }

    private static DataTemplate ItemTemplate()
    {
        var panel = new FrameworkElementFactory(typeof(StackPanel));
        panel.SetValue(Control.PaddingProperty, new Thickness(4, 4, 4, 4));
        var title = new FrameworkElementFactory(typeof(TextBlock));
        title.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding(nameof(PaletteItem.Title)));
        title.SetValue(TextBlock.FontSizeProperty, 14.0);
        title.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
        var sub = new FrameworkElementFactory(typeof(TextBlock));
        sub.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding(nameof(PaletteItem.Subtitle)));
        sub.SetValue(TextBlock.FontSizeProperty, 11.5);
        sub.SetValue(UIElement.OpacityProperty, 0.6);
        panel.AppendChild(title);
        panel.AppendChild(sub);
        return new DataTemplate { VisualTree = panel };
    }

    private void Refresh()
    {
        var q = _query.Text;
        var items = new List<PaletteItem>(_service.Dynamic(q));
        items.AddRange(CommandPaletteService.Filter(_all, q));
        _shown = items;
        _list.ItemsSource = items;
        if (items.Count > 0) _list.SelectedIndex = 0;
    }

    private async void OnKey(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape: Close(); e.Handled = true; break;
            case Key.Down: Move(1); e.Handled = true; break;
            case Key.Up: Move(-1); e.Handled = true; break;
            case Key.Enter: e.Handled = true; await RunSelected(); break;
        }
    }

    private void Move(int delta)
    {
        if (_shown.Count == 0) return;
        _list.SelectedIndex = Math.Clamp(_list.SelectedIndex + delta, 0, _shown.Count - 1);
        _list.ScrollIntoView(_list.SelectedItem);
    }

    private async Task RunSelected()
    {
        if (_list.SelectedItem is not PaletteItem item) return;
        Close();
        await item.Run();
    }
}
