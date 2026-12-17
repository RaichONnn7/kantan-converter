using KantanConverter.Core.Conversion;
using KantanConverter.Core.Formats;
using KantanConverter.Core.Output;
using KantanConverter.Core.Resources;

namespace KantanConverter.Core.Converters.Pdf;

/// <summary>
/// Base for "one PDF in → one or more files out" tools (split, compress, page numbers, watermark, PDF → image).
/// Handles input checks and removes partial output when a run fails or is cancelled.
/// </summary>
public abstract class PdfToolConverter : IConverter
{
    static readonly IReadOnlySet<FileKind> Kinds = new HashSet<FileKind> { FileKind.Pdf };

    public abstract string Id { get; }
    public abstract string DisplayName { get; }
    public IReadOnlySet<FileKind> InputKinds => Kinds;
    public virtual string OutputFormat => FormatIds.Pdf;
    public OutputMode Mode => OutputMode.Individual;
    public ConverterResource Resource => ConverterResource.Cpu;
    public virtual string? Note => null;

    public bool CanAccept(DetectedFormat format) => format.Kind == FileKind.Pdf;

    public abstract ConverterOptions CreateDefaultOptions();

    public async Task<ConversionResult> ConvertAsync(ConversionRequest request, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        if (request.Inputs.Count != 1)
            throw new ArgumentException("Individual converters take exactly one input.", nameof(request));
        var input = request.Inputs[0];
        var fileName = Path.GetFileName(input.Path);
        if (!CanAccept(input.Format)) throw new ConversionException(Messages.Format("Error_UnsupportedInput", fileName));
        if (!File.Exists(input.Path)) throw new ConversionException(Messages.Format("Error_InputNotFound", input.Path));

        progress?.Report(0);
        var outputs = new OutputSet();
        var warnings = new List<string>();
        try
        {
            await RunAsync(new PdfToolContext(input, fileName, request, outputs, warnings, progress), cancellationToken);
        }
        catch
        {
            outputs.Rollback();
            throw;
        }
        progress?.Report(1);
        return new ConversionResult([.. outputs.Files], warnings);
    }

    protected abstract Task RunAsync(PdfToolContext context, CancellationToken cancellationToken);

    /// <summary>Every PDF tool, in the order its cards are shown.</summary>
    public static IEnumerable<IConverter> CreateAll() =>
    [
        new PdfToImageConverter(FormatIds.Png),
        new PdfToImageConverter(FormatIds.Jpeg),
        new PdfSplitConverter(),
        new PdfCompressConverter(),
        new PdfPageNumberConverter(),
        new PdfWatermarkConverter(),
    ];
}

/// <summary>What a PDF tool run needs: the input, where to write, and where to report.</summary>
public sealed record PdfToolContext(
    InputFile Input, string FileName, ConversionRequest Request, OutputSet Outputs, List<string> Warnings, IProgress<double>? Progress)
{
    /// <summary>Writes one output through a temp file and records it for rollback.</summary>
    public async Task<string> WriteAsync(string extension, Func<string, CancellationToken, Task> write, CancellationToken cancellationToken,
        string? baseName = null, string? folder = null)
    {
        var path = await SafeFileWriter.WriteAsync(Request.PathResolver, Input.Path, extension, folder ?? Request.OutputDirectory,
            write, cancellationToken, baseName);
        Outputs.Add(path);
        return path;
    }

    /// <summary>Writes one output synchronously on a worker thread.</summary>
    public Task<string> WriteAsync(string extension, Action<string> write, CancellationToken cancellationToken,
        string? baseName = null, string? folder = null) =>
        WriteAsync(extension, (temp, ct) => Task.Run(() => write(temp), ct), cancellationToken, baseName, folder);

    public string BaseName => Path.GetFileNameWithoutExtension(Input.Path);
}
