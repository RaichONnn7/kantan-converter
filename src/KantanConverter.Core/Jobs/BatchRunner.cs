using System.Collections.Concurrent;
using KantanConverter.Core.Conversion;
using KantanConverter.Core.Output;
using KantanConverter.Core.Resources;

namespace KantanConverter.Core.Jobs;

/// <summary>Counts and failures after a batch.</summary>
public sealed record BatchSummary(int Succeeded, int Failed, int Cancelled, IReadOnlyList<ConversionJob> Failures)
{
    public IReadOnlyList<ConversionJob> WithWarnings { get; init; } = [];
}

/// <summary>
/// Runs jobs with a concurrency limit per <see cref="ConverterResource"/>, in the given order.
/// A failed job never stops the others. Cancellation stops running jobs and marks waiting ones as cancelled.
/// </summary>
public sealed class BatchRunner
{
    /// <summary>Default CPU parallelism: half the cores (Magick.NET already uses several threads per image).</summary>
    public static int DefaultCpuLimit => Math.Max(1, Environment.ProcessorCount / 2);

    public const int DefaultFFmpegLimit = 2;

    readonly Dictionary<ConverterResource, int> _limits;

    public BatchRunner(int? cpuLimit = null, int ffmpegLimit = DefaultFFmpegLimit)
    {
        _limits = new()
        {
            [ConverterResource.Cpu] = Math.Max(1, cpuLimit ?? DefaultCpuLimit),
            [ConverterResource.FFmpeg] = Math.Max(1, ffmpegLimit),
        };
    }

    public async Task<BatchSummary> RunAsync(IReadOnlyList<ConversionJob> jobs, CancellationToken cancellationToken)
    {
        // one resolver per batch, so parallel jobs never pick the same output name
        var resolver = new OutputPathResolver();

        var workers = jobs
            .GroupBy(j => j.Converter.Resource)
            .SelectMany(group =>
            {
                var queue = new ConcurrentQueue<ConversionJob>(group);
                var count = Math.Min(_limits[group.Key], queue.Count);
                return Enumerable.Range(0, count).Select(_ => Task.Run(() => WorkAsync(queue, resolver, cancellationToken)));
            })
            .ToList();
        await Task.WhenAll(workers);

        foreach (var job in jobs.Where(j => !j.IsFinished)) job.MarkCancelled();

        return new BatchSummary(
            jobs.Count(j => j.Status == JobStatus.Succeeded),
            jobs.Count(j => j.Status == JobStatus.Failed),
            jobs.Count(j => j.Status == JobStatus.Cancelled),
            jobs.Where(j => j.Status == JobStatus.Failed).ToList())
        {
            WithWarnings = jobs.Where(j => j.Warnings.Count > 0).ToList(),
        };
    }

    static async Task WorkAsync(ConcurrentQueue<ConversionJob> queue, OutputPathResolver resolver, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && queue.TryDequeue(out var job))
            await RunOneAsync(job, resolver, ct);
    }

    static async Task RunOneAsync(ConversionJob job, OutputPathResolver resolver, CancellationToken ct)
    {
        job.MarkRunning();
        try
        {
            var request = new ConversionRequest(job.Inputs, job.OutputDirectory, job.Options, resolver);
            var result = await job.Converter.ConvertAsync(request, new JobProgress(job), ct);
            job.MarkSucceeded(result);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            job.MarkCancelled();
        }
        catch (ConversionException e)
        {
            job.MarkFailed(e.Message, e);
        }
        catch (Exception e)
        {
            // not swallowed: the job shows it as a failure with the original message
            job.MarkFailed(Messages.Format("Error_Unexpected", e.Message), e);
        }
    }

    /// <summary>Reports progress straight to the job (no SynchronizationContext hop, unlike Progress&lt;T&gt;).</summary>
    sealed class JobProgress(ConversionJob job) : IProgress<double>
    {
        public void Report(double value) => job.ReportProgress(value);
    }
}
