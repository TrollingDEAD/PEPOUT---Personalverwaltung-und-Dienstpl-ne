using System.Printing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Pepout.App.Services;

/// <summary>Druck auf A3 quer; der Inhalt wird auf die bedruckbare Fläche skaliert.</summary>
public class PrintService
{
    public bool Print(Func<UIElement> createContent, string title, PageMediaSizeName paper = PageMediaSizeName.ISOA3, PageOrientation orientation = PageOrientation.Landscape)
    {
        var dlg = new PrintDialog();
        dlg.PrintTicket.PageMediaSize = new PageMediaSize(paper);
        dlg.PrintTicket.PageOrientation = orientation;
        if (dlg.ShowDialog() != true) return false;

        var area = new Size(dlg.PrintableAreaWidth, dlg.PrintableAreaHeight);
        var host = new Border
        {
            Width = area.Width, Height = area.Height, Background = Brushes.White, Padding = new Thickness(24),
            Child = new Viewbox { Stretch = Stretch.Uniform, Child = createContent() },
        };
        host.Measure(area);
        host.Arrange(new Rect(area));
        host.UpdateLayout();

        dlg.PrintVisual(host, title);
        return true;
    }
}
