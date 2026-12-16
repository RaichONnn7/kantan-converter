using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using KantanConverter.App.Localization;
using KantanConverter.App.ViewModels;
using KantanConverter.Core.Conversion;
using KantanConverter.Core.Pages;

namespace KantanConverter.App.Views;

/// <summary>Large view of one page. Closes with Esc or a click.</summary>
public sealed class PreviewWindow : Window
{
    const int PreviewWidth = 1400;

    readonly Image _image = new() { Stretch = Stretch.Uniform, Margin = new Thickness(16) };
    readonly TextBlock _status = new()
    {
        Foreground = Brushes.White,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
        Text = Strings.Get("Editor_Loading"),
    };

    public PreviewWindow(ThumbnailService thumbnails, PageSource source, int rotation, string title)
    {
        Title = title;
        Width = 900;
        Height = 760;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.FromRgb(0x2B, 0x2F, 0x36));
        _image.LayoutTransform = new RotateTransform(rotation);
        RenderOptions.SetBitmapScalingMode(_image, BitmapScalingMode.HighQuality);
        Content = new Grid { Children = { _image, _status } };
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        MouseLeftButtonUp += (_, _) => Close();
        Loaded += async (_, _) => await LoadAsync(thumbnails, source);
    }

    async Task LoadAsync(ThumbnailService thumbnails, PageSource source)
    {
        try
        {
            _image.Source = PageThumbViewModel.ToBitmap(await thumbnails.GetAsync(source, PreviewWidth));
            _status.Visibility = Visibility.Collapsed;
        }
        catch (ConversionException e)
        {
            _status.Text = e.Message;
        }
    }
}
