using ImageMagick;
using KantanConverter.Core.Conversion;
using KantanConverter.Core.Formats;
using KantanConverter.Core.Pdf;
using KantanConverter.Core.Resources;

namespace KantanConverter.Core.Converters.Pdf;

public sealed record PdfToImageOptions : ConverterOptions
{
    public int Dpi { get; init; } = 150;
    public int JpegQuality { get; init; } = 90;
}

/// <summary>
/// Renders each page to PNG / JPG with Windows.Data.Pdf. One page: name.png; two: name_001.png, name_002.png
/// in the output folder; more than two: the same names inside a new folder "name".
/// </summary>
public sealed class PdfToImageConverter : PdfToolConverter
{
    /// <summary>More pages than this go into their own folder.</summary>
    public const int FolderThreshold = 2;

    /// <summary>Longest side in pixels; bigger pages are rendered smaller (with a warning).</summary>
    public const int MaxSidePixels = 10000;

    public PdfToImageConverter(string outputFormat)
    {
        if (outputFormat is not (FormatIds.Png or FormatIds.Jpeg))
            throw new ArgumentException($"Unsupported output format '{outputFormat}'.", nameof(outputFormat));
        OutputFormat = outputFormat;
    }

    public override string Id => "pdf-to-" + OutputFormat;
    public override string DisplayName => Messages.Format("Converter_PdfToImage", FormatIds.ToLabel(OutputFormat));
    public override string OutputFormat { get; }
    public override string? Note => Messages.Get("Note_PdfToImage");
    public override ConverterOptions CreateDefaultOptions() => new PdfToImageOptions();

    protected override async Task RunAsync(PdfToolContext context, CancellationToken cancellationToken)
    {
        var options = context.Request.Options as PdfToImageOptions ?? new PdfToImageOptions();
        var dpi = Math.Clamp(options.Dpi, 30, 1200);
        var extension = FormatIds.ToExtension(OutputFormat);

        Windows.Data.Pdf.PdfDocument doc;
        try
        {
            doc = await WinPdfRenderer.LoadAsync(context.Input.Path);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            var key = WinPdfRenderer.IsPasswordError(e) ? "Error_PdfPassword" : "Error_PdfRead";
            throw new ConversionException(Messages.Format(key, context.FileName), e);
        }

        var count = (int)doc.PageCount;
        if (count == 0) throw new ConversionException(Messages.Format("Error_PdfRead", context.FileName));

        string? folder = null;
        if (count > FolderThreshold)
        {
            var root = context.Request.OutputDirectory ?? Path.GetDirectoryName(Path.GetFullPath(context.Input.Path))!;
            folder = context.Request.PathResolver.Reserve(context.Input.Path, "", root);
            try
            {
                context.Outputs.CreateFolder(folder);
            }
            finally
            {
                context.Request.PathResolver.Release(folder);
            }
        }
        var digits = Math.Max(3, count.ToString(System.Globalization.CultureInfo.InvariantCulture).Length);

        for (var i = 0; i < count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (widthPt, heightPt) = WinPdfRenderer.PageSizePoints(doc, i);
            var width = widthPt * dpi / 72;
            var longSide = Math.Max(width, heightPt * dpi / 72);
            if (longSide > MaxSidePixels)
            {
                width *= MaxSidePixels / longSide;
                context.Warnings.Add(Messages.Format("Warning_PageTooLarge", context.FileName, i + 1));
            }

            byte[] png;
            try
            {
                png = await WinPdfRenderer.RenderPngAsync(doc, i, (uint)Math.Max(1, Math.Round(width)), cancellationToken);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                throw new ConversionException(Messages.Format("Error_PdfRender", context.FileName, i + 1), e);
            }

            var name = count == 1 ? context.BaseName : $"{context.BaseName}_{(i + 1).ToString("D" + digits, System.Globalization.CultureInfo.InvariantCulture)}";
            await context.WriteAsync(extension, temp => Save(png, temp, dpi, options), cancellationToken, name, folder);
            context.Progress?.Report((i + 1.0) / count);
        }
    }

    void Save(byte[] png, string path, int dpi, PdfToImageOptions options)
    {
        if (OutputFormat == FormatIds.Png)
        {
            File.WriteAllBytes(path, png);
            return;
        }
        using var image = new MagickImage(png);
        image.BackgroundColor = MagickColors.White;
        image.Alpha(AlphaAction.Remove);
        image.Density = new Density(dpi, dpi, DensityUnit.PixelsPerInch);
        image.Quality = (uint)Math.Clamp(options.JpegQuality, 1, 100);
        image.Write(path, MagickFormat.Jpeg);
    }
}
