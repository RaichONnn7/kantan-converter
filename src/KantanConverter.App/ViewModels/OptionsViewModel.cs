using CommunityToolkit.Mvvm.ComponentModel;
using KantanConverter.App.Localization;
using KantanConverter.Core.Conversion;
using KantanConverter.Core.Converters.Image;
using KantanConverter.Core.Converters.Media;
using KantanConverter.Core.Converters.Pdf;
using KantanConverter.Core.Formats;
using KantanConverter.Core.Pages;
using KantanConverter.Core.Settings;

namespace KantanConverter.App.ViewModels;

/// <summary>A choice in a combo box: what the user reads and the value it stands for.</summary>
public sealed record Choice(string Label, object Value)
{
    // the closed combo box shows the item itself, not DisplayMemberPath: let it read the label
    public override string ToString() => Label;
}

/// <summary>
/// Editable options. With a converter: only the sections that converter uses (card options, this run only).
/// Without one: every section (the settings screen, saved as defaults).
/// </summary>
public sealed partial class OptionsViewModel : ObservableObject
{
    public OptionsViewModel(AppSettings settings, IConverter? converter = null)
    {
        Load(settings);
        var all = converter is null;
        var options = converter?.CreateDefaultOptions();
        var output = converter?.OutputFormat;
        var recipe = (converter as MediaConverter)?.Recipe;

        ShowJpegQuality = all || options is ImageConvertOptions && output == FormatIds.Jpeg;
        ShowWebPQuality = all || options is ImageConvertOptions && output == FormatIds.WebP;
        ShowMp3 = all || recipe is MediaRecipe.VideoToMp3 or MediaRecipe.AudioToMp3;
        ShowAac = all || recipe is MediaRecipe.VideoToM4a or MediaRecipe.AudioToM4a;
        ShowGif = all || recipe is MediaRecipe.VideoToGif;
        ShowMp4 = all || recipe is MediaRecipe.GifToMp4;
        // the page editor has its own page-size choice; only the one-image-per-PDF card needs it here
        ShowPageSize = all || options is PdfBuildOptions && converter is not IPageListConverter;
        ShowImageLayout = all; // the page editor has its own choice
        ShowDpi = all || options is PdfToImageOptions;
        ShowPdfJpegQuality = all || options is PdfToImageOptions && output == FormatIds.Jpeg;
        ShowSplit = all || options is PdfSplitOptions;
        ShowCompress = all || options is PdfCompressOptions;
        ShowPageNumber = all || options is PageNumberOptions;
        ShowWatermark = all || options is WatermarkOptions;
        HasAny = ShowJpegQuality || ShowWebPQuality || ShowMp3 || ShowAac || ShowGif || ShowMp4 || ShowPageSize
            || ShowImageLayout || ShowDpi || ShowSplit || ShowCompress || ShowPageNumber || ShowWatermark;
    }

    // ---- which sections are shown ----
    public bool ShowJpegQuality { get; }
    public bool ShowWebPQuality { get; }
    public bool ShowMp3 { get; }
    public bool ShowAac { get; }
    public bool ShowGif { get; }
    public bool ShowMp4 { get; }
    public bool ShowPageSize { get; }
    public bool ShowImageLayout { get; }
    public bool ShowDpi { get; }
    public bool ShowPdfJpegQuality { get; }
    public bool ShowSplit { get; }
    public bool ShowCompress { get; }
    public bool ShowPageNumber { get; }
    public bool ShowWatermark { get; }
    public bool HasAny { get; }

    // ---- choices ----
    public static IReadOnlyList<int> Bitrates { get; } = [128, 160, 192, 256, 320];
    public static IReadOnlyList<int> GifWidths { get; } = [320, 480, 640, 800];
    public static IReadOnlyList<int> GifFpsChoices { get; } = [5, 10, 15, 20];
    public static IReadOnlyList<int> Mp4Bitrates { get; } = [1000, 2000, 4000, 8000];
    public static IReadOnlyList<int> DpiChoices { get; } = [72, 96, 150, 200, 300, 600];

    /// <summary>Images on one page ("1 枚", "2 枚"…).</summary>
    public static IReadOnlyList<Choice> ImagesPerPageChoices { get; } =
        PdfLayout.ImagesPerPageChoices.Select(n => new Choice(Strings.Format("Editor_PerPageItem", n), n)).ToList();

    public static IReadOnlyList<Choice> SplitModes { get; } =
    [
        new(Strings.Get("Opt_SplitEach"), PdfSplitMode.EachPage),
        new(Strings.Get("Opt_SplitRanges"), PdfSplitMode.Ranges),
        new(Strings.Get("Opt_SplitEveryN"), PdfSplitMode.EveryN),
    ];

    public static IReadOnlyList<Choice> Positions { get; } =
    [
        new(Strings.Get("Opt_PosBottomCenter"), PageNumberPosition.BottomCenter),
        new(Strings.Get("Opt_PosBottomRight"), PageNumberPosition.BottomRight),
        new(Strings.Get("Opt_PosTopRight"), PageNumberPosition.TopRight),
    ];

    public static IReadOnlyList<Choice> NumberStyles { get; } =
    [
        new("1", PageNumberStyle.Number),
        new("1 / 10", PageNumberStyle.NumberOfTotal),
    ];

    // ---- values ----
    [ObservableProperty] public partial int JpegQuality { get; set; }
    [ObservableProperty] public partial int WebPQuality { get; set; }
    [ObservableProperty] public partial int Mp3Bitrate { get; set; }
    [ObservableProperty] public partial int AacBitrate { get; set; }
    [ObservableProperty] public partial int GifWidth { get; set; }
    [ObservableProperty] public partial int GifFps { get; set; }
    [ObservableProperty] public partial int Mp4Bitrate { get; set; }
    [ObservableProperty] public partial bool UseA4 { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsMultiPerPage))]
    public partial int ImagesPerPage { get; set; }

    [ObservableProperty] public partial bool Landscape { get; set; }
    public bool IsMultiPerPage => ImagesPerPage > 1;
    [ObservableProperty] public partial int Dpi { get; set; }
    [ObservableProperty] public partial int PdfJpegQuality { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRanges), nameof(IsEveryN))]
    public partial PdfSplitMode SplitMode { get; set; }

    [ObservableProperty] public partial string SplitRanges { get; set; }
    [ObservableProperty] public partial int PagesPerFile { get; set; }
    [ObservableProperty] public partial bool CompressStrong { get; set; }
    [ObservableProperty] public partial PageNumberPosition NumberPosition { get; set; }
    [ObservableProperty] public partial PageNumberStyle NumberStyle { get; set; }
    [ObservableProperty] public partial string WatermarkText { get; set; }
    [ObservableProperty] public partial int WatermarkOpacityPercent { get; set; }

    public bool IsRanges => SplitMode == PdfSplitMode.Ranges;
    public bool IsEveryN => SplitMode == PdfSplitMode.EveryN;

    // settings this view doesn't edit (e.g. watermark angle) are carried over from here
    AppSettings _base = new();

    /// <summary>Puts every value back to <paramref name="settings"/>.</summary>
    public void Load(AppSettings settings)
    {
        _base = settings;
        JpegQuality = settings.Image.JpegQuality;
        WebPQuality = settings.Image.WebPQuality;
        Mp3Bitrate = settings.Media.Mp3BitrateKbps;
        AacBitrate = settings.Media.AacBitrateKbps;
        GifWidth = settings.Media.GifWidth;
        GifFps = settings.Media.GifFps;
        Mp4Bitrate = settings.Media.Mp4BitrateKbps;
        UseA4 = settings.ImagePdfPageSize == PdfPageSize.A4;
        ImagesPerPage = settings.ImagesPerPage;
        Landscape = settings.ImagePdfOrientation == PdfOrientation.Landscape;
        Dpi = settings.PdfToImage.Dpi;
        PdfJpegQuality = settings.PdfToImage.JpegQuality;
        SplitMode = settings.Split.Mode;
        SplitRanges = settings.Split.Ranges;
        PagesPerFile = settings.Split.PagesPerFile;
        CompressStrong = settings.Compress.Level == PdfCompressLevel.Strong;
        NumberPosition = settings.PageNumber.Position;
        NumberStyle = settings.PageNumber.Style;
        WatermarkText = settings.Watermark.Text;
        WatermarkOpacityPercent = (int)Math.Round(settings.Watermark.Opacity * 100);
    }

    /// <summary>The values as settings (out-of-range input is clamped).</summary>
    public AppSettings ToSettings()
    {
        var settings = Normalized();
        // Normalize puts the default text in place of an empty watermark; for a run keep it empty,
        // so the conversion says "enter the watermark text" instead of silently stamping the default
        return string.IsNullOrWhiteSpace(WatermarkText)
            ? settings with { Watermark = settings.Watermark with { Text = "" } }
            : settings;
    }

    AppSettings Normalized() => (_base with
    {
        Image = _base.Image with { JpegQuality = JpegQuality, WebPQuality = WebPQuality },
        Media = _base.Media with
        {
            Mp3BitrateKbps = Mp3Bitrate,
            AacBitrateKbps = AacBitrate,
            GifWidth = GifWidth,
            GifFps = GifFps,
            Mp4BitrateKbps = Mp4Bitrate,
        },
        ImagePdfPageSize = UseA4 ? PdfPageSize.A4 : PdfPageSize.Original,
        ImagesPerPage = ImagesPerPage,
        ImagePdfOrientation = Landscape ? PdfOrientation.Landscape : PdfOrientation.Portrait,
        PdfToImage = _base.PdfToImage with { Dpi = Dpi, JpegQuality = PdfJpegQuality },
        Split = _base.Split with { Mode = SplitMode, Ranges = SplitRanges ?? "", PagesPerFile = PagesPerFile },
        Compress = _base.Compress with { Level = CompressStrong ? PdfCompressLevel.Strong : PdfCompressLevel.Standard },
        PageNumber = _base.PageNumber with { Position = NumberPosition, Style = NumberStyle },
        Watermark = _base.Watermark with { Text = WatermarkText ?? "", Opacity = WatermarkOpacityPercent / 100.0 },
    }).Normalize();

    /// <summary>Options for one run of <paramref name="converter"/>.</summary>
    public ConverterOptions BuildFor(IConverter converter) => ToSettings().OptionsFor(converter);
}
