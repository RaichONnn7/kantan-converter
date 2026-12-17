using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using KantanConverter.App.Localization;
using KantanConverter.Core.Conversion;
using KantanConverter.Core.Jobs;

namespace KantanConverter.App.ViewModels;

/// <summary>One row in the progress list. Mirrors a <see cref="ConversionJob"/> on the UI thread.</summary>
public sealed partial class JobItemViewModel : ObservableObject
{
    readonly Action _onChanged;
    int _refreshQueued;

    public JobItemViewModel(ConversionJob job, Action onChanged)
    {
        Job = job;
        _onChanged = onChanged;
        Name = job.Converter.Mode == OutputMode.Combine
            ? Strings.Format("Job_Combine", job.Inputs.Count)
            : Path.GetFileName(job.Inputs[0].Path);
        StatusText = "";
        Message = "";
        OutputText = "";
        Refresh();
        job.Changed += OnJobChanged;
    }

    public ConversionJob Job { get; }
    public string Name { get; }

    [ObservableProperty] public partial JobStatus Status { get; private set; }
    [ObservableProperty] public partial string StatusText { get; private set; }
    [ObservableProperty] public partial double Progress { get; private set; }
    [ObservableProperty] public partial string Message { get; private set; }

    /// <summary>"→ name" per output file, shown one line each.</summary>
    [ObservableProperty] public partial string OutputText { get; private set; }

    /// <summary>0..1, finished jobs count as done.</summary>
    public double Completion => Job.IsFinished ? 1 : Job.Progress;

    void OnJobChanged(object? sender, EventArgs e)
    {
        // coalesce bursts of progress events into one UI update
        if (Interlocked.Exchange(ref _refreshQueued, 1) == 1) return;
        Application.Current.Dispatcher.InvokeAsync(() =>
        {
            Volatile.Write(ref _refreshQueued, 0);
            Refresh();
            _onChanged();
        });
    }

    void Refresh()
    {
        Status = Job.Status;
        StatusText = Strings.Get("Status_" + Job.Status);
        Progress = Job.Progress * 100;
        // output names are one line each (trimmed in the view); errors and warnings wrap
        OutputText = Job.Status == JobStatus.Succeeded
            ? string.Join(Environment.NewLine, Job.OutputPaths.Select(p => Strings.Format("Job_Output", Path.GetFileName(p))))
            : "";
        Message = Job.Status switch
        {
            JobStatus.Failed => Job.ErrorMessage ?? "",
            JobStatus.Succeeded => string.Join(Environment.NewLine, Job.Warnings),
            _ => "",
        };
    }
}
