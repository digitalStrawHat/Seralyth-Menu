using System.Windows;

namespace ShutdownAnimator;

public partial class App : Application
{
    private void Application_Startup(object sender, StartupEventArgs e)
    {
        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        LoadingWindow loadingWindow = new();
        loadingWindow.ShowDialog();

        MainWindow mainWindow = new();
        MainWindow = mainWindow;
        ShutdownMode = ShutdownMode.OnMainWindowClose;
        mainWindow.Show();
    }
}
