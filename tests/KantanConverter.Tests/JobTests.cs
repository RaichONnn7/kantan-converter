using KantanConverter.Core.Conversion;
using KantanConverter.Core.Jobs;

namespace KantanConverter.Tests;

public class JobPlannerTests
{
    [Fact]
    public void Individual_gives_one_job_per_applicable_file()
    {
        var converter = new FakeConverter("x");
        var files = new[] { FakeConverter.Input("a.png"), FakeConverter.Input("b.png"), FakeConverter.Input("c.png") };

        var jobs = JobPlanner.Plan(new Candidate(converter, files), outputDirectory: null);

        Assert.Equal(3, jobs.Count);
        Assert.Equal(files, jobs.Select(j => Assert.Single(j.Inputs)));
        Assert.All(jobs, j => Assert.Equal(JobStatus.Waiting, j.Status));
    }

    [Fact]
    public void Combine_gives_a_single_job_with_all_files()
    {
        var converter = new FakeConverter("x", OutputMode.Combine);
        var files = new[] { FakeConverter.Input("a.png"), FakeConverter.Input("b.png") };

        var job = Assert.Single(JobPlanner.Plan(new Candidate(converter, files), @"C:\out"));

        Assert.Equal(files, job.Inputs);
        Assert.Equal(@"C:\out", job.OutputDirectory);
    }

    [Fact]
    public void No_applicable_files_gives_no_jobs()
    {
        Assert.Empty(JobPlanner.Plan(new Candidate(new FakeConverter("x"), []), null));
    }
}

public class BatchRunnerTests
{
    static CancellationToken Ct => TestContext.Current.CancellationToken;

    static IReadOnlyList<ConversionJob> Jobs(FakeConverter converter, int count) =>
        JobPlanner.Plan(new Candidate(converter, Enumerable.Range(0, count).Select(i => FakeConverter.Input($"f{i}.png")).ToList()), null);

    [Fact]
    public async Task Failures_do_not_stop_the_batch_and_are_summarized()
    {
        var converter = new FakeConverter("x")
        {
            Behavior = (r, _) => r.Inputs[0].Path == "f1.png"
                ? throw new ConversionException("画像を読み込めませんでした: f1.png")
                : Task.FromResult(new ConversionResult([r.Inputs[0].Path + ".out"], [])),
        };
        var jobs = Jobs(converter, 4);

        var summary = await new BatchRunner(cpuLimit: 2).RunAsync(jobs, Ct);

        Assert.Equal(3, summary.Succeeded);
        Assert.Equal(1, summary.Failed);
        Assert.Equal(0, summary.Cancelled);
        var failed = Assert.Single(summary.Failures);
        Assert.Equal("f1.png", failed.Inputs[0].Path);
        Assert.Equal("画像を読み込めませんでした: f1.png", failed.ErrorMessage);
        Assert.Equal(["f0.png.out"], jobs[0].OutputPaths);
        Assert.Equal(1.0, jobs[0].Progress);
    }

    [Fact]
    public async Task Unexpected_exceptions_become_japanese_failures()
    {
        var converter = new FakeConverter("x") { Behavior = (_, _) => throw new InvalidOperationException("boom") };
        var jobs = Jobs(converter, 1);

        var summary = await new BatchRunner().RunAsync(jobs, Ct);

        var job = Assert.Single(summary.Failures);
        Assert.Contains("予期しないエラー", job.ErrorMessage);
        Assert.Contains("boom", job.ErrorMessage);
        Assert.IsType<InvalidOperationException>(job.Error);
    }

    [Theory]
    [InlineData(ConverterResource.Cpu, 3)]
    [InlineData(ConverterResource.FFmpeg, 2)]
    public async Task Respects_the_concurrency_limit(ConverterResource resource, int limit)
    {
        var converter = new FakeConverter("x", resource: resource)
        {
            Behavior = async (r, ct) => { await Task.Delay(30, ct); return new ConversionResult([], []); },
        };

        await new BatchRunner(cpuLimit: 3, ffmpegLimit: 2).RunAsync(Jobs(converter, 12), Ct);

        Assert.Equal(limit, converter.MaxConcurrent);
    }

    [Fact]
    public async Task Jobs_start_in_order()
    {
        var converter = new FakeConverter("x");

        await new BatchRunner(cpuLimit: 1).RunAsync(Jobs(converter, 5), Ct);

        Assert.Equal(["f0.png", "f1.png", "f2.png", "f3.png", "f4.png"], converter.Started);
    }

    [Fact]
    public async Task Cancel_stops_running_jobs_and_marks_waiting_ones()
    {
        using var cts = new CancellationTokenSource();
        var started = new TaskCompletionSource();
        var converter = new FakeConverter("x")
        {
            Behavior = async (r, ct) =>
            {
                started.TrySetResult();
                await Task.Delay(Timeout.Infinite, ct);
                return new ConversionResult([], []);
            },
        };
        var jobs = Jobs(converter, 5);

        var run = new BatchRunner(cpuLimit: 1).RunAsync(jobs, cts.Token);
        await started.Task.WaitAsync(Ct);
        cts.Cancel();
        var summary = await run.WaitAsync(TimeSpan.FromSeconds(5), Ct);

        Assert.Equal(5, summary.Cancelled);
        Assert.All(jobs, j => Assert.Equal(JobStatus.Cancelled, j.Status));
        Assert.Single(converter.Started); // the 4 waiting jobs never started
    }

    [Fact]
    public async Task Changed_event_reports_progress_and_final_state()
    {
        var converter = new FakeConverter("x");
        var job = Assert.Single(Jobs(converter, 1));
        var seen = new List<JobStatus>();
        job.Changed += (_, _) => { lock (seen) seen.Add(job.Status); };

        await new BatchRunner().RunAsync([job], Ct);

        Assert.Equal(JobStatus.Running, seen[0]);
        Assert.Equal(JobStatus.Succeeded, seen[^1]);
    }
}
