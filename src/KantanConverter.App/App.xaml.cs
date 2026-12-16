using System.Windows;
using System.Windows.Threading;
using KantanConverter.App.Localization;

namespace KantanConverter.App;

public partial class App : Application
{
    public App()
    {
        // Last resort: show the error instead of crashing silently. Expected failures are handled per job.
        DispatcherUnhandledException += OnUnhandledException;
    }

    static void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        MessageBox.Show(Strings.Format("Error_Unexpected", e.Exception.Message), Strings.Get("Error_Title"),
            MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
    }
}
