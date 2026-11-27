using System.Diagnostics;
using System.Windows;

namespace DesktopPet;

public partial class App : Application
{
    public App()
    {
        // A desktop pet should never crash mid-demo: log and keep going.
        DispatcherUnhandledException += (_, e) =>
        {
            Debug.WriteLine($"Unhandled UI exception: {e.Exception}");
            e.Handled = true;
        };
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Debug.WriteLine($"Unobserved task exception: {e.Exception}");
            e.SetObserved();
        };
    }
}
