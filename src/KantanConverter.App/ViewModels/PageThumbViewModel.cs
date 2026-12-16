using System.Windows.Media;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using KantanConverter.App.Localization;
using KantanConverter.Core.Conversion;
using KantanConverter.Core.Pages;

namespace KantanConverter.App.ViewModels;

/// <summary>
/// One page tile. Its thumbnail is rendered only while the tile is on screen (<see cref="SetVisible"/>)
/// and released when it scrolls away; the Core service caches the bytes, so coming back is cheap.
/// </summary>
public sealed partial class PageThumbViewModel : ObservableObject
{
    public const int ThumbnailWidth = 220;

    readonly ThumbnailService _thumbs;
    readonly Action _onSelectionChanged;
    CancellationTokenSource? _loading;

    public PageThumbViewModel(PageItem item, ThumbnailService thumbs, Action onSelectionChanged)
    {
        _thumbs = thumbs;
        _onSelectionChanged = onSelectionChanged;
        Id = item.Id;
        Source = item.Source;
        Label = item.Source is PdfPageSource pdf
            ? Strings.Format("Editor_PageLabel", pdf.FileName, pdf.PageIndex + 1)
            : item.Source.FileName;
        Rotation = item.Rotation;
    }

    public Guid Id { get; }
    public PageSource Source { get; }
    public string Label { get; }

    [ObservableProperty] public partial int Rotation { get; private set; }
    [ObservableProperty] public partial int Number { get; private set; }
    [ObservableProperty] public partial bool IsSelected { get; set; }
    [ObservableProperty] public partial ImageSource? Thumbnail { get; private set; }
    [ObservableProperty] public partial bool HasError { get; private set; }

    partial void OnIsSelectedChanged(bool value) => _onSelectionChanged();

    internal void Update(PageItem item, int number)
    {
        Rotation = item.Rotation;
        Number = number;
    }

    /// <summary>Called by the view as tiles enter or leave the viewport.</summary>
    public void SetVisible(bool visible)
    {
        if (visible)
        {
            if (Thumbnail is null && _loading is null && !HasError) _ = LoadAsync();
        }
        else
        {
            _loading?.Cancel();
            _loading = null;
            Thumbnail = null;
        }
    }

    async Task LoadAsync()
    {
        var cts = _loading = new CancellationTokenSource();
        try
        {
            var png = await _thumbs.GetAsync(Source, ThumbnailWidth, cts.Token);
            if (!cts.IsCancellationRequested) Thumbnail = ToBitmap(png);
        }
        catch (OperationCanceledException)
        {
            // scrolled away
        }
        catch (ConversionException)
        {
            HasError = true; // tile shows "cannot display"; building the PDF reports the real error
        }
        finally
        {
            if (_loading == cts) _loading = null;
            cts.Dispose();
        }
    }

    internal static BitmapImage ToBitmap(byte[] png)
    {
        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.StreamSource = new MemoryStream(png);
        bitmap.EndInit();
        bitmap.Freeze();
        return bitmap;
    }
}
