using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using KantanConverter.App.Localization;

namespace KantanConverter.App;

public partial class App : Application
{
    public App()
    {
        // Last resort: show the error instead of crashing silently. Expected failures are handled per job.
        DispatcherUnhandledException += OnUnhandledException;
        // design rule: no rounded corners, including the window frame Windows 11 rounds by default
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler(SquareCorners));
    }

    static void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        MessageBox.Show(Strings.Format("Error_Unexpected", e.Exception.Message), Strings.Get("Error_Title"),
            MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
    }

    const int DwmwaWindowCornerPreference = 33;
    const int DwmwcpDoNotRound = 1;

    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    static void SquareCorners(object sender, RoutedEventArgs e)
    {
        if (sender is not Window window) return;
        var preference = DwmwcpDoNotRound;
        // fails harmlessly on Windows 10, whose frames are square anyway
        _ = DwmSetWindowAttribute(new WindowInteropHelper(window).Handle, DwmwaWindowCornerPreference, ref preference, sizeof(int));
    }
}
