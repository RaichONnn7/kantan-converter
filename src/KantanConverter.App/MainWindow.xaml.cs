using System.Windows;
using KantanConverter.App.ViewModels;
using KantanConverter.Core.Conversion;
using KantanConverter.Core.Media;
using KantanConverter.Core.Settings;

namespace KantanConverter.App;

public partial class MainWindow : Window
{
    readonly HomeViewModel _vm;

    public MainWindow()
    {
        _vm = new HomeViewModel(ConverterRegistry.CreateDefault(), new SettingsStore(SettingsStore.DefaultPath),
            (title, text) => new Views.TextWindow(title, text) { Owner = this }.Show());
        InitializeComponent();
        DataContext = _vm;
        // check ffmpeg.exe in the background now, so showing the first cards does not wait for it
        _ = Task.Run(() => FFmpegTool.Default.Status);
        Loaded += OnLoaded;
        Closing += OnClosing;
    }

    bool _closeConfirmed;

    // Closing mid-batch: ask, then stop the jobs and let them delete their partial files (and end ffmpeg) before closing.
    async void OnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_closeConfirmed || !_vm.IsRunning) return;
        e.Cancel = true;
        var answer = MessageBox.Show(this, Localization.Strings.Get("Close_WhileRunning"), Title,
            MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes) return;
        IsEnabled = false;
        await _vm.StopAndWaitAsync();
        _closeConfirmed = true;
        Close();
    }

    // Files passed on the command line (dropped onto the exe, "Send to", "Open with") start like a drop.
    async void OnLoaded(object sender, RoutedEventArgs e)
    {
        var args = Environment.GetCommandLineArgs().Skip(1).ToArray();
        if (args.Length > 0) await _vm.AddPathsAsync(args);
    }

    // Drag & drop is view plumbing: it only hands the dropped paths to the view model.

    void OnDragOver(object sender, DragEventArgs e)
    {
        var ok = _vm.CanAcceptDrop && e.Data.GetDataPresent(DataFormats.FileDrop);
        e.Effects = ok ? DragDropEffects.Copy : DragDropEffects.None;
        _vm.IsDragOver = ok;
        e.Handled = true;
    }

    void OnDragLeave(object sender, DragEventArgs e) => _vm.IsDragOver = false;

    async void OnDrop(object sender, DragEventArgs e)
    {
        _vm.IsDragOver = false;
        if (e.Data.GetData(DataFormats.FileDrop) is string[] paths)
            await _vm.AddPathsAsync(paths); // errors surface through App.DispatcherUnhandledException
    }
}
