using System.Windows;

namespace DesktopPet;

public partial class App : Application
{
    public App()
    {
        // A desktop pet should never crash mid-demo: log and keep going.
        DispatcherUnhandledException += (_, e) =>
        {
            Log.Write($"Unhandled UI exception: {e.Exception}");
            e.Handled = true;
        };
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Log.Write($"Unobserved task exception: {e.Exception}");
            e.SetObserved();
        };
    }
}
