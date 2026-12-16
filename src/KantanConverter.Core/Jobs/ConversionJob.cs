using KantanConverter.Core.Conversion;

namespace KantanConverter.Core.Jobs;

public enum JobStatus
{
    Waiting,
    Running,
    Succeeded,
    Failed,
    Cancelled,
}

/// <summary>
/// One unit of work in a batch: one input for Individual converters, all inputs for Combine converters.
/// State is updated from worker threads; <see cref="Changed"/> is raised on the thread that made the change.
/// </summary>
public sealed class ConversionJob
{
    readonly object _lock = new();

    public ConversionJob(IConverter converter, IReadOnlyList<InputFile> inputs, ConverterOptions options, string? outputDirectory)
    {
        if (inputs.Count == 0) throw new ArgumentException("A job needs at least one input.", nameof(inputs));
        if (converter.Mode == OutputMode.Individual && inputs.Count != 1)
            throw new ArgumentException("Individual converters take exactly one input per job.", nameof(inputs));
        Converter = converter;
        Inputs = inputs;
        Options = options;
        OutputDirectory = outputDirectory;
    }

    public IConverter Converter { get; }
    public IReadOnlyList<InputFile> Inputs { get; }
    public ConverterOptions Options { get; }
    public string? OutputDirectory { get; }

    public JobStatus Status { get; private set; } = JobStatus.Waiting;

    /// <summary>0..1.</summary>
    public double Progress { get; private set; }

    public IReadOnlyList<string> OutputPaths { get; private set; } = [];
    public IReadOnlyList<string> Warnings { get; private set; } = [];

    /// <summary>Localized reason when <see cref="Status"/> is Failed.</summary>
    public string? ErrorMessage { get; private set; }

    /// <summary>The exception behind a failure, kept for diagnostics.</summary>
    public Exception? Error { get; private set; }

    public bool IsFinished => Status is JobStatus.Succeeded or JobStatus.Failed or JobStatus.Cancelled;

    /// <summary>Raised after any state or progress change.</summary>
    public event EventHandler? Changed;

    internal void MarkRunning() => Update(() => { Status = JobStatus.Running; Progress = 0; });

    internal void ReportProgress(double value) => Update(() => Progress = Math.Clamp(value, 0, 1));

    internal void MarkSucceeded(ConversionResult result) => Update(() =>
    {
        Status = JobStatus.Succeeded;
        Progress = 1;
        OutputPaths = result.OutputPaths;
        Warnings = result.Warnings;
    });

    internal void MarkFailed(string message, Exception error) => Update(() =>
    {
        Status = JobStatus.Failed;
        ErrorMessage = message;
        Error = error;
    });

    internal void MarkCancelled() => Update(() => Status = JobStatus.Cancelled);

    void Update(Action change)
    {
        lock (_lock)
        {
            if (IsFinished) return; // final states never change
            change();
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
