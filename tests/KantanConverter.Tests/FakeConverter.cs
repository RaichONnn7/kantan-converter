using KantanConverter.Core.Conversion;
using KantanConverter.Core.Formats;

namespace KantanConverter.Tests;

/// <summary>
/// Test converter: runs <see cref="Behavior"/> per call and tracks how many calls run at the same time.
/// </summary>
public sealed class FakeConverter(string id, OutputMode mode = OutputMode.Individual, ConverterResource resource = ConverterResource.Cpu)
    : IConverter
{
    int _running;
    int _maxRunning;
    readonly List<string> _started = [];

    /// <summary>Per-call work. Default: wait 20 ms (cancellable) and succeed.</summary>
    public Func<ConversionRequest, CancellationToken, Task<ConversionResult>> Behavior { get; set; } =
        async (r, ct) => { await Task.Delay(20, ct); return new ConversionResult([r.Inputs[0].Path + ".out"], []); };

    public int MaxConcurrent => Volatile.Read(ref _maxRunning);

    /// <summary>First input of each call, in start order.</summary>
    public IReadOnlyList<string> Started { get { lock (_started) return _started.ToList(); } }

    public string Id => id;
    public string DisplayName => id;
    public IReadOnlySet<FileKind> InputKinds { get; } = new HashSet<FileKind> { FileKind.Image };
    public string OutputFormat => FormatIds.Png;
    public OutputMode Mode => mode;
    public ConverterResource Resource => resource;
    public bool CanAccept(DetectedFormat format) => format.Kind == FileKind.Image;
    public ConverterOptions CreateDefaultOptions() => NoOptions.Instance;

    public async Task<ConversionResult> ConvertAsync(ConversionRequest request, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        lock (_started) _started.Add(request.Inputs[0].Path);
        var now = Interlocked.Increment(ref _running);
        int seen;
        while ((seen = Volatile.Read(ref _maxRunning)) < now && Interlocked.CompareExchange(ref _maxRunning, now, seen) != seen) { }
        try
        {
            progress?.Report(0.5);
            return await Behavior(request, cancellationToken);
        }
        finally
        {
            Interlocked.Decrement(ref _running);
        }
    }

    public static InputFile Input(string name) => new(name, new DetectedFormat(FileKind.Image, FormatIds.Png));
}
