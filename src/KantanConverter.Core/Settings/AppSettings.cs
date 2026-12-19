using KantanConverter.Core.Conversion;
using KantanConverter.Core.Converters.Image;
using KantanConverter.Core.Converters.Media;
using KantanConverter.Core.Converters.Pdf;
using KantanConverter.Core.Pages;

namespace KantanConverter.Core.Settings;

/// <summary>
/// The user's default options, saved as %AppData%\KantanConverter\settings.json.
/// Each conversion starts from these; the card options change them for one run only.
/// </summary>
public sealed record AppSettings
{
    public ImageConvertOptions Image { get; init; } = new();
    public MediaOptions Media { get; init; } = new();

    /// <summary>Page size for images → PDF (the page editor and the single-image PDF card).</summary>
    public PdfPageSize ImagePdfPageSize { get; init; } = PdfPageSize.Original;

    /// <summary>Images on one page when images are combined into one PDF (1, 2, 4, 6 or 9).</summary>
    public int ImagesPerPage { get; init; } = 1;

    /// <summary>A4 orientation when <see cref="ImagesPerPage"/> is more than 1.</summary>
    public PdfOrientation ImagePdfOrientation { get; init; } = PdfOrientation.Portrait;

    public PdfToImageOptions PdfToImage { get; init; } = new();
    public PdfSplitOptions Split { get; init; } = new();
    public PdfCompressOptions Compress { get; init; } = new();
    public PageNumberOptions PageNumber { get; init; } = new();
    public WatermarkOptions Watermark { get; init; } = new();

    /// <summary>Options for a run of <paramref name="converter"/>, starting from these settings.</summary>
    public ConverterOptions OptionsFor(IConverter converter) => converter.CreateDefaultOptions() switch
    {
        ImageConvertOptions => Image,
        MediaOptions => Media,
        PdfBuildOptions b when converter is IPageListConverter => b with { PageSize = ImagePdfPageSize, ImagesPerPage = ImagesPerPage, Orientation = ImagePdfOrientation },
        PdfBuildOptions b => b with { PageSize = ImagePdfPageSize }, // one image per file: one per page
        PdfToImageOptions => PdfToImage,
        PdfSplitOptions => Split,
        PdfCompressOptions => Compress,
        PageNumberOptions => PageNumber,
        WatermarkOptions => Watermark,
        var other => other,
    };

    /// <summary>Brings out-of-range values (e.g. from a hand-edited file) back into range.</summary>
    public AppSettings Normalize() => this with
    {
        Image = (Image ?? new()) with
        {
            JpegQuality = Math.Clamp(Image?.JpegQuality ?? 90, 1, 100),
            WebPQuality = Math.Clamp(Image?.WebPQuality ?? 90, 1, 100),
        },
        Media = (Media ?? new()) with
        {
            Mp3BitrateKbps = Math.Clamp(Media?.Mp3BitrateKbps ?? 192, 32, 320),
            AacBitrateKbps = Math.Clamp(Media?.AacBitrateKbps ?? 192, 32, 320),
            GifWidth = Math.Clamp(Media?.GifWidth ?? 480, 32, 1920),
            GifFps = Math.Clamp(Media?.GifFps ?? 10, 1, 30),
            Mp4BitrateKbps = Math.Clamp(Media?.Mp4BitrateKbps ?? 2000, 100, 20000),
        },
        ImagePdfPageSize = Enum.IsDefined(ImagePdfPageSize) ? ImagePdfPageSize : PdfPageSize.Original,
        ImagesPerPage = PdfLayout.NormalizeImagesPerPage(ImagesPerPage),
        ImagePdfOrientation = Enum.IsDefined(ImagePdfOrientation) ? ImagePdfOrientation : PdfOrientation.Portrait,
        PdfToImage = (PdfToImage ?? new()) with
        {
            Dpi = Math.Clamp(PdfToImage?.Dpi ?? 150, 30, 1200),
            JpegQuality = Math.Clamp(PdfToImage?.JpegQuality ?? 90, 1, 100),
        },
        Split = (Split ?? new()) with
        {
            Mode = Enum.IsDefined(Split?.Mode ?? PdfSplitMode.EachPage) ? Split!.Mode : PdfSplitMode.EachPage,
            Ranges = Split?.Ranges ?? "",
            PagesPerFile = Math.Clamp(Split?.PagesPerFile ?? 2, 1, 10000),
        },
        Compress = Compress is { } c && Enum.IsDefined(c.Level) ? c : new(),
        PageNumber = PageNumber is { } p && Enum.IsDefined(p.Position) && Enum.IsDefined(p.Style) ? p : new(),
        Watermark = (Watermark ?? new()) with
        {
            Text = string.IsNullOrWhiteSpace(Watermark?.Text) ? new WatermarkOptions().Text : Watermark.Text.Trim(),
            Opacity = Math.Clamp(Watermark?.Opacity ?? 0.3, 0.05, 1),
            Angle = Math.Clamp(Watermark?.Angle ?? 45, -90, 90),
        },
    };
}
