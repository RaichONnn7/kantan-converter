using ImageMagick;
using KantanConverter.Core.Conversion;
using KantanConverter.Core.Formats;
using KantanConverter.Core.Output;
using KantanConverter.Core.Resources;

namespace KantanConverter.Core.Converters.Image;

/// <summary>Options for <see cref="ImageConverter"/>.</summary>
public sealed record ImageConvertOptions : ConverterOptions
{
    /// <summary>JPG quality, 1–100.</summary>
    public int JpegQuality { get; init; } = 90;

    /// <summary>WebP quality, 1–100.</summary>
    public int WebPQuality { get; init; } = 90;
}

/// <summary>
/// Converts one still image to PNG / JPG / WebP / BMP with Magick.NET.
/// HEIC is accepted only for JPG / PNG output. Animated GIF uses its first frame and reports a warning.
/// </summary>
public sealed class ImageConverter : IConverter
{
    /// <summary>Formats that can be written.</summary>
    public static readonly IReadOnlyList<string> OutputFormats = [FormatIds.Png, FormatIds.Jpeg, FormatIds.WebP, FormatIds.Bmp];

    static readonly Dictionary<string, MagickFormat> MagickFormats = new()
    {
        [FormatIds.Png] = MagickFormat.Png,
        [FormatIds.Jpeg] = MagickFormat.Jpeg,
        [FormatIds.WebP] = MagickFormat.WebP,
        [FormatIds.Bmp] = MagickFormat.Bmp,
        [FormatIds.Heic] = MagickFormat.Heic,
        [FormatIds.Gif] = MagickFormat.Gif,
    };

    static readonly IReadOnlySet<FileKind> Kinds = new HashSet<FileKind> { FileKind.Image };

    public ImageConverter(string outputFormat)
    {
        if (!OutputFormats.Contains(outputFormat))
            throw new ArgumentException($"Unsupported output format '{outputFormat}'.", nameof(outputFormat));
        OutputFormat = outputFormat;
    }

    /// <summary>One converter per output format.</summary>
    public static IEnumerable<ImageConverter> CreateAll() => OutputFormats.Select(f => new ImageConverter(f));

    public string Id => "image-to-" + OutputFormat;
    public string DisplayName => Messages.Format("Converter_ImageTo", FormatIds.ToLabel(OutputFormat));
    public IReadOnlySet<FileKind> InputKinds => Kinds;
    public string OutputFormat { get; }
    public OutputMode Mode => OutputMode.Individual;
    public ConverterResource Resource => ConverterResource.Cpu;

    public bool CanAccept(DetectedFormat format) =>
        format.Kind == FileKind.Image
        && MagickFormats.ContainsKey(format.Format)
        && format.Format != OutputFormat // same format would only re-encode
        && (format.Format != FormatIds.Heic || OutputFormat is FormatIds.Jpeg or FormatIds.Png);

    public ConverterOptions CreateDefaultOptions() => new ImageConvertOptions();

    public async Task<ConversionResult> ConvertAsync(ConversionRequest request, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        if (request.Inputs.Count != 1)
            throw new ArgumentException("Individual converters take exactly one input.", nameof(request));
        var input = request.Inputs[0];
        var options = request.Options as ImageConvertOptions ?? new ImageConvertOptions();
        var fileName = Path.GetFileName(input.Path);

        if (!CanAccept(input.Format)) throw new ConversionException(Messages.Format("Error_UnsupportedInput", fileName));
        if (!File.Exists(input.Path)) throw new ConversionException(Messages.Format("Error_InputNotFound", input.Path));

        cancellationToken.ThrowIfCancellationRequested();
        progress?.Report(0);

        var warnings = new List<string>();
        // Decoding is CPU-bound; keep it off the caller's (UI) thread.
        using var image = await Task.Run(() => Load(input, fileName, warnings), cancellationToken);
        progress?.Report(0.5);

        Prepare(image, options);

        var outputPath = await SafeFileWriter.WriteAsync(
            request.PathResolver, input.Path, FormatIds.ToExtension(OutputFormat), request.OutputDirectory,
            (temp, ct) => Task.Run(() => Save(image, temp, fileName), ct),
            cancellationToken);

        progress?.Report(1);
        return new ConversionResult([outputPath], warnings);
    }

    MagickImage Load(InputFile input, string fileName, List<string> warnings)
    {
        // Read with the detected format forced, so ImageMagick never picks another coder from the content.
        var settings = new MagickReadSettings { Format = MagickFormats[input.Format.Format] };
        try
        {
            if (input.Format.Format == FormatIds.Gif)
            {
                using var frames = new MagickImageCollection();
                frames.Ping(input.Path, settings);
                if (frames.Count > 1) warnings.Add(Messages.Format("Warning_AnimatedFirstFrame", fileName));
                settings.FrameIndex = 0;
                settings.FrameCount = 1;
            }
            var image = new MagickImage();
            // a cut-off or damaged file still decodes (missing part filled in), with only a warning: pass it on
            var damaged = false;
            image.Warning += (_, e) => damaged |= e.Exception is MagickCorruptImageWarningException;
            image.Read(input.Path, settings);
            if (damaged) warnings.Add(Messages.Format("Warning_ImageDamaged", fileName));
            image.AutoOrient(); // apply EXIF rotation (phone photos), then the tag is reset
            return image;
        }
        catch (MagickException e)
        {
            throw new ConversionException(Messages.Format("Error_ImageRead", fileName), e);
        }
    }

    void Prepare(MagickImage image, ImageConvertOptions options)
    {
        // JPG has no transparency and BMP alpha is poorly supported: flatten onto white.
        if (OutputFormat is FormatIds.Jpeg or FormatIds.Bmp && image.HasAlpha)
        {
            image.BackgroundColor = MagickColors.White;
            image.Alpha(AlphaAction.Remove);
        }
        image.Quality = OutputFormat switch
        {
            FormatIds.Jpeg => (uint)Math.Clamp(options.JpegQuality, 1, 100),
            FormatIds.WebP => (uint)Math.Clamp(options.WebPQuality, 1, 100),
            _ => image.Quality,
        };
    }

    void Save(MagickImage image, string path, string fileName)
    {
        try
        {
            image.Write(path, MagickFormats[OutputFormat]);
        }
        catch (MagickException e)
        {
            throw new ConversionException(Messages.Format("Error_ImageWrite", fileName, FormatIds.ToLabel(OutputFormat)), e);
        }
    }
}
