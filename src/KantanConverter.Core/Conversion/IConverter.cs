using KantanConverter.Core.Formats;

namespace KantanConverter.Core.Conversion;

/// <summary>How inputs map to outputs.</summary>
public enum OutputMode
{
    /// <summary>Each input becomes its own output file. ConvertAsync receives exactly one input.</summary>
    Individual,

    /// <summary>All inputs become one output file. ConvertAsync receives every input at once.</summary>
    Combine,
}

/// <summary>What a converter mainly uses; the batch runner limits concurrency per resource.</summary>
public enum ConverterResource
{
    /// <summary>In-process CPU work (Magick.NET, PDFsharp). Runs in parallel by core count.</summary>
    Cpu,

    /// <summary>An external ffmpeg.exe process. At most 2 at a time.</summary>
    FFmpeg,
}

/// <summary>One conversion (e.g. "image → PNG"). Every conversion in the app implements this.</summary>
public interface IConverter
{
    /// <summary>Stable id, e.g. "image-to-png".</summary>
    string Id { get; }

    /// <summary>Localized name shown on candidate cards.</summary>
    string DisplayName { get; }

    /// <summary>Kinds this converter takes. More than one kind means it can mix them (e.g. images + PDF → one PDF).</summary>
    IReadOnlySet<FileKind> InputKinds { get; }

    /// <summary>Output format id (see <see cref="FormatIds"/>).</summary>
    string OutputFormat { get; }

    OutputMode Mode { get; }

    ConverterResource Resource { get; }

    /// <summary>
    /// Why this converter cannot run on this PC right now (e.g. ffmpeg.exe is missing), or null when it can.
    /// The UI still shows the card, disabled, with this text.
    /// </summary>
    string? UnavailableReason => null;

    /// <summary>A short note shown on the card (e.g. "text-only PDFs shrink little"), or null.</summary>
    string? Note => null;

    /// <summary>True if this converter can take a file of this format.</summary>
    bool CanAccept(DetectedFormat format);

    /// <summary>Options with default values; the UI edits a copy and passes it back in the request.</summary>
    ConverterOptions CreateDefaultOptions();

    /// <summary>
    /// Runs the conversion. Never overwrites an input. Failures that a user can act on are thrown as
    /// <see cref="ConversionException"/> with a localized message.
    /// </summary>
    Task<ConversionResult> ConvertAsync(ConversionRequest request, IProgress<double>? progress, CancellationToken cancellationToken);
}
