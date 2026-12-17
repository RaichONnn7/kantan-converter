using KantanConverter.Core.Conversion;
using KantanConverter.Core.Formats;

namespace KantanConverter.Tests;

public class ConverterRegistryTests
{
    static InputFile F(string name, FileKind kind, string format) => new(name, new DetectedFormat(kind, format));

    static IEnumerable<string> Ids(IEnumerable<IConverter> converters) => converters.Select(c => c.Id).Order();

    [Fact]
    public void Png_is_offered_every_other_image_format()
    {
        var registry = ConverterRegistry.CreateDefault();

        var ids = Ids(registry.GetFor(new DetectedFormat(FileKind.Image, FormatIds.Png)));

        Assert.Equal(["image-to-bmp", "image-to-jpeg", "image-to-pdf", "image-to-webp", "images-to-pdf"], ids);
    }

    [Fact]
    public void Pdf_is_offered_the_page_editor()
    {
        var registry = ConverterRegistry.CreateDefault();

        var ids = Ids(registry.GetFor(new DetectedFormat(FileKind.Pdf, FormatIds.Pdf)));

        Assert.Contains("pdf-edit", ids); // full list: PdfToolTests.Pdf_group_offers_the_tools
    }

    [Fact]
    public void Images_and_pdf_together_offer_one_combined_pdf()
    {
        var set = ConverterRegistry.CreateDefault().GetCandidates(
            [F("a.png", FileKind.Image, FormatIds.Png), F("b.pdf", FileKind.Pdf, FormatIds.Pdf)]);

        Assert.Equal("all-to-pdf", Assert.Single(set.CrossKind).Converter.Id);
    }

    [Fact]
    public void Heic_is_offered_only_jpg_and_png()
    {
        var registry = ConverterRegistry.CreateDefault();

        var ids = Ids(registry.GetFor(new DetectedFormat(FileKind.Image, FormatIds.Heic)));

        Assert.Equal(["image-to-jpeg", "image-to-pdf", "image-to-png", "images-to-pdf"], ids);
    }

    [Fact]
    public void Unknown_files_get_no_converters()
    {
        Assert.Empty(ConverterRegistry.CreateDefault().GetFor(DetectedFormat.Unknown));
    }

    [Fact]
    public void Groups_files_by_kind_and_lists_applicable_files_per_candidate()
    {
        var registry = ConverterRegistry.CreateDefault();
        var png = F("a.png", FileKind.Image, FormatIds.Png);
        var heic = F("b.heic", FileKind.Image, FormatIds.Heic);
        var junk = F("c.xyz", FileKind.Unknown, FormatIds.Unknown);

        var set = registry.GetCandidates([png, heic, junk]);

        Assert.Equal([FileKind.Image, FileKind.Unknown], set.Groups.Select(g => g.Kind));
        Assert.Empty(set.Groups[1].Candidates);
        var image = set.Groups[0];
        Assert.Equal([png, heic], image.Files);
        // WebP is offered, but only for the PNG (HEIC → WebP is not supported)
        var webp = image.Candidates.Single(c => c.Converter.Id == "image-to-webp");
        Assert.Equal([png], webp.ApplicableFiles);
        var jpeg = image.Candidates.Single(c => c.Converter.Id == "image-to-jpeg");
        Assert.Equal([png, heic], jpeg.ApplicableFiles);
        Assert.Empty(set.CrossKind);
    }

    [Fact]
    public void Cross_kind_converters_appear_only_when_kinds_are_mixed()
    {
        var registry = new ConverterRegistry();
        registry.Register(new FakeAllToPdf());
        var png = F("a.png", FileKind.Image, FormatIds.Png);
        var pdf = F("b.pdf", FileKind.Pdf, FormatIds.Pdf);

        Assert.Empty(registry.GetCandidates([png]).CrossKind);
        var mixed = registry.GetCandidates([png, pdf]).CrossKind;
        Assert.Equal("all-to-pdf", Assert.Single(mixed).Converter.Id);
        Assert.Equal([png, pdf], mixed[0].ApplicableFiles);
    }

    [Fact]
    public void Duplicate_ids_are_rejected()
    {
        var registry = new ConverterRegistry();
        registry.Register(new FakeAllToPdf());
        Assert.Throws<InvalidOperationException>(() => registry.Register(new FakeAllToPdf()));
    }

    /// <summary>Stand-in for the stage-3 "images + PDF → one PDF" converter.</summary>
    sealed class FakeAllToPdf : IConverter
    {
        public string Id => "all-to-pdf";
        public string DisplayName => "すべてを1つの PDF にまとめる";
        public IReadOnlySet<FileKind> InputKinds { get; } = new HashSet<FileKind> { FileKind.Image, FileKind.Pdf };
        public string OutputFormat => FormatIds.Pdf;
        public OutputMode Mode => OutputMode.Combine;
        public ConverterResource Resource => ConverterResource.Cpu;
        public bool CanAccept(DetectedFormat format) => InputKinds.Contains(format.Kind);
        public ConverterOptions CreateDefaultOptions() => NoOptions.Instance;
        public Task<ConversionResult> ConvertAsync(ConversionRequest request, IProgress<double>? progress, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
