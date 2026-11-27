using Velopack;

namespace Pepout.App;

public static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        // Muss als Erstes laufen: verarbeitet Installer-/Update-Hooks von Velopack.
        VelopackApp.Build().Run();

        var app = new App();
        app.InitializeComponent();
        app.Run();
    }
}
