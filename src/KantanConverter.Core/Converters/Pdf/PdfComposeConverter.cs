using KantanConverter.Core.Conversion;
using KantanConverter.Core.Formats;
using KantanConverter.Core.Output;
using KantanConverter.Core.Pages;
using KantanConverter.Core.Resources;

namespace KantanConverter.Core.Converters.Pdf;

/// <summary>Options for building a PDF from pages.</summary>
public sealed record PdfBuildOptions : ConverterOptions
{
    public PdfPageSize PageSize { get; init; } = PdfPageSize.Original;

    /// <summary>Images on one page (1, 2, 4, 6 or 9). More than 1: A4 in <see cref="Orientation"/>.</summary>
    public int ImagesPerPage { get; init; } = 1;

    public PdfOrientation Orientation { get; init; } = PdfOrientation.Portrait;

    public PdfLayout Layout => new(PageSize, ImagesPerPage, Orientation);

    /// <summary>Pages as arranged in the page editor. Null: every page of the inputs, in order.</summary>
    public IReadOnlyList<PageItem>? Pages { get; init; }

    /// <summary>Output name without extension. Null: the first input's name.</summary>
    public string? FileName { get; init; }
}

/// <summary>Marker: choosing this converter opens the page editor before running.</summary>
public interface IPageListConverter : IConverter;

/// <summary>
/// Builds PDFs from images and PDF pages: combined into one file (page editor) or one PDF per image.
/// </summary>
public sealed class PdfComposeConverter : IConverter
{
    readonly string _displayKey;

    PdfComposeConverter(string id, string displayKey, IReadOnlySet<FileKind> kinds, OutputMode mode)
    {
        Id = id;
        _displayKey = displayKey;
        InputKinds = kinds;
        Mode = mode;
    }

    /// <summary>The PDF converters the app ships.</summary>
    public static IEnumerable<IConverter> CreateAll() =>
    [
        new PageListConverter("images-to-pdf", "Converter_ImagesToPdf", [FileKind.Image]),
        new PdfComposeConverter("image-to-pdf", "Converter_ImageToPdf", new HashSet<FileKind> { FileKind.Image }, OutputMode.Individual),
        new PageListConverter("pdf-edit", "Converter_PdfEdit", [FileKind.Pdf]),
        new PageListConverter("all-to-pdf", "Converter_AllToPdf", [FileKind.Image, FileKind.Pdf]),
    ];

    public string Id { get; }
    public string DisplayName => Messages.Get(_displayKey);
    public IReadOnlySet<FileKind> InputKinds { get; }
    public string OutputFormat => FormatIds.Pdf;
    public OutputMode Mode { get; }
    public ConverterResource Resource => ConverterResource.Cpu;

    public bool CanAccept(DetectedFormat format) => InputKinds.Contains(format.Kind) && PageFactory.CanUse(format);

    public ConverterOptions CreateDefaultOptions() => new PdfBuildOptions();

    public Task<ConversionResult> ConvertAsync(ConversionRequest request, IProgress<double>? progress, CancellationToken cancellationToken) =>
        Compose(this, request, progress, cancellationToken);

    internal static async Task<ConversionResult> Compose(IConverter converter, ConversionRequest request,
        IProgress<double>? progress, CancellationToken cancellationToken)
    {
        if (request.Inputs.Count == 0) throw new ArgumentException("No inputs.", nameof(request));
        foreach (var input in request.Inputs)
            if (!converter.CanAccept(input.Format))
                throw new ConversionException(Messages.Format("Error_UnsupportedInput", Path.GetFileName(input.Path)));

        var options = request.Options as PdfBuildOptions ?? new PdfBuildOptions();
        var pages = options.Pages ?? await PageFactory.CreateAsync(request.Inputs, cancellationToken);
        progress?.Report(0.02);

        var output = await SafeFileWriter.WriteAsync(
            request.PathResolver, request.Inputs[0].Path, ".pdf", request.OutputDirectory,
            (temp, ct) => Task.Run(() => PdfBuilder.Build(pages, temp, options.Layout, progress, ct), ct),
            cancellationToken,
            baseName: SanitizeFileName(options.FileName) ?? DefaultName(converter, request.Inputs[0].Path));

        progress?.Report(1);
        return new ConversionResult([output], []);
    }

    /// <summary>
    /// Default output name (no extension): "name_edit" for PDF merge / page edit, so it shows what was done;
    /// null (the first input's name) for images → PDF, which already changes the file type.
    /// </summary>
    public static string? DefaultName(IConverter converter, string firstInput) =>
        converter.Id == "pdf-edit" ? Path.GetFileNameWithoutExtension(firstInput) + "_edit" : null;

    /// <summary>Removes characters Windows forbids and a trailing ".pdf". Empty → null (use the default).</summary>
    public static string? SanitizeFileName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        var invalid = Path.GetInvalidFileNameChars();
        var clean = new string(name.Where(c => !invalid.Contains(c)).ToArray()).Trim().TrimEnd('.');
        if (clean.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)) clean = clean[..^4].TrimEnd();
        return clean.Length == 0 ? null : clean;
    }

    /// <summary>Combine converters that open the page editor.</summary>
    sealed class PageListConverter(string id, string displayKey, HashSet<FileKind> kinds) : IPageListConverter
    {
        public string Id => id;
        public string DisplayName => Messages.Get(displayKey);
        public IReadOnlySet<FileKind> InputKinds => kinds;
        public string OutputFormat => FormatIds.Pdf;
        public OutputMode Mode => OutputMode.Combine;
        public ConverterResource Resource => ConverterResource.Cpu;
        public bool CanAccept(DetectedFormat format) => kinds.Contains(format.Kind) && PageFactory.CanUse(format);
        public ConverterOptions CreateDefaultOptions() => new PdfBuildOptions();

        public Task<ConversionResult> ConvertAsync(ConversionRequest request, IProgress<double>? progress, CancellationToken cancellationToken) =>
            Compose(this, request, progress, cancellationToken);
    }
}
