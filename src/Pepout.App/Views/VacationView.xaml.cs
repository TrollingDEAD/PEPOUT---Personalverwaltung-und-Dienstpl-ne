using System.Windows.Controls;
using System.Windows.Media;
using Pepout.App.ViewModels;

namespace Pepout.App.Views;

/// <summary>Farben der Legende über der Planung – dieselben wie im Raster.</summary>
public static class VacationLegend
{
    public static Brush Vacation => Palette.Vacation;
    public static Brush Sick => Palette.Sick;
    public static readonly Brush Block = Freeze("#66F97316");
    public static readonly Brush Off = Palette.Free;

    private static Brush Freeze(string hex)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        b.Freeze();
        return b;
    }
}

public partial class VacationView : UserControl
{
    public VacationView() => InitializeComponent();
}
