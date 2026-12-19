using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using KantanConverter.App.Localization;
using KantanConverter.Core.Conversion;
using KantanConverter.Core.Formats;
using KantanConverter.Core.Inputs;
using KantanConverter.Core.Jobs;
using KantanConverter.Core.Converters.Pdf;
using KantanConverter.Core.Pages;
using KantanConverter.Core.Settings;
using Microsoft.Win32;

namespace KantanConverter.App.ViewModels;

public enum HomeState
{
    Empty,
    Detecting,
    Candidates,
    Editing,
    Running,
    Done,
    Settings,
}

/// <summary>Home screen: drop → candidates → (page editor) → batch run → progress / result.</summary>
public sealed partial class HomeViewModel : ObservableObject
{
    readonly ConverterRegistry _registry;
    readonly SettingsStore _store;
    AppSettings _settings;
    HomeState _stateBeforeSettings;
    readonly ThumbnailService _thumbnails = new();
    readonly List<string> _droppedPaths = [];
    CancellationTokenSource? _collectCts;
    CancellationTokenSource? _runCts;
    Task? _runTask;

    public HomeViewModel(ConverterRegistry registry, SettingsStore store, Action<string, string> showText)
    {
        _registry = registry;
        About = new AboutViewModel(showText);
        _store = store;
        _settings = store.Load(out var settingsWarning);
        State = HomeState.Empty;
        IncludeSubfolders = true;
        UseSourceFolder = true;
        EmptyNotice = settingsWarning ?? "";
        SettingsMessage = "";
        FileSummary = "";
        ProgressText = "";
        ResultText = "";
        DoneTitle = "";
    }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(OpenSettingsCommand))]
    public partial HomeState State { get; private set; }
    [ObservableProperty] public partial bool IsDragOver { get; set; }

    /// <summary>Shown on the empty screen, e.g. after a drop that held no files.</summary>
    [ObservableProperty] public partial string EmptyNotice { get; private set; }

    // --- candidates ---
    [ObservableProperty] public partial string FileSummary { get; private set; }
    [ObservableProperty] public partial bool HasFolders { get; private set; }
    [ObservableProperty] public partial bool IncludeSubfolders { get; set; }
    public ObservableCollection<CandidateGroupViewModel> Groups { get; } = [];
    public ObservableCollection<CandidateCardViewModel> CrossKindCards { get; } = [];
    [ObservableProperty] public partial bool HasCrossKind { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RunConversionCommand))]
    public partial CandidateCardViewModel? SelectedCard { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RunConversionCommand))]
    public partial bool UseSourceFolder { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RunConversionCommand))]
    public partial string? OutputFolder { get; private set; }

    // --- page editor ---
    [ObservableProperty] public partial PageEditorViewModel? Editor { get; private set; }

    // --- options ---
    /// <summary>Options of the selected card, for this run only (starts from the saved settings).</summary>
    [ObservableProperty] public partial OptionsViewModel? CardOptions { get; private set; }

    /// <summary>The settings screen's editor (defaults saved to settings.json).</summary>
    [ObservableProperty] public partial OptionsViewModel? SettingsEditor { get; private set; }
    [ObservableProperty] public partial string SettingsMessage { get; private set; }

    /// <summary>Version and third-party licenses, shown on the settings screen.</summary>
    public AboutViewModel About { get; }

    // --- running / done ---
    public ObservableCollection<JobItemViewModel> Jobs { get; } = [];
    [ObservableProperty] public partial double OverallProgress { get; private set; }
    [ObservableProperty] public partial string ProgressText { get; private set; }
    [ObservableProperty] public partial string ResultText { get; private set; }

    /// <summary>"Finished", or "Stopped" when the user cancelled.</summary>
    [ObservableProperty] public partial string DoneTitle { get; private set; }
    public ObservableCollection<JobItemViewModel> Failures { get; } = [];
    [ObservableProperty] public partial bool HasFailures { get; private set; }

    public bool CanAcceptDrop => State is not (HomeState.Running or HomeState.Detecting or HomeState.Settings);

    partial void OnStateChanged(HomeState value) => OnPropertyChanged(nameof(CanAcceptDrop));

    /// <summary>Adds dropped or picked paths. On the result screen a new drop starts over.</summary>
    public async Task AddPathsAsync(IEnumerable<string> paths)
    {
        if (!CanAcceptDrop) return;
        if (State == HomeState.Editing && Editor is not null)
        {
            await Editor.AddPathsAsync(paths);
            return;
        }
        if (State == HomeState.Done) ClearAll();
        foreach (var p in paths)
            if (!_droppedPaths.Contains(p, StringComparer.OrdinalIgnoreCase)) _droppedPaths.Add(p);
        await CollectAsync();
    }

    partial void OnIncludeSubfoldersChanged(bool value)
    {
        if (State == HomeState.Candidates && HasFolders) _ = CollectAsync();
    }

    async Task CollectAsync()
    {
        _collectCts?.Cancel();
        var cts = _collectCts = new CancellationTokenSource();
        State = HomeState.Detecting;
        try
        {
            var files = await InputCollector.CollectAsync(_droppedPaths, IncludeSubfolders, cts.Token);
            if (cts.IsCancellationRequested) return;
            HasFolders = InputCollector.ContainsFolder(_droppedPaths);
            if (files.Count == 0)
            {
                ClearAll();
                EmptyNotice = Strings.Get("Drop_NothingFound");
                return;
            }
            ShowCandidates(files);
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            // a newer collection replaced this one
        }
        catch (Exception e)
        {
            ClearAll();
            ShowError(Strings.Format("Error_Collect", e.Message));
        }
    }

    void ShowCandidates(IReadOnlyList<InputFile> files)
    {
        var set = _registry.GetCandidates(files);
        SelectedCard = null;
        CardOptions = null;
        Groups.Clear();
        foreach (var g in set.Groups) Groups.Add(new CandidateGroupViewModel(g, OnCardSelected));
        CrossKindCards.Clear();
        foreach (var c in set.CrossKind) CrossKindCards.Add(new CandidateCardViewModel(c, files, OnCardSelected));
        HasCrossKind = CrossKindCards.Count > 0;

        var parts = set.Groups.Select(g => Strings.Format("Summary_Kind", CandidateGroupViewModel.KindLabel(g.Kind), g.Files.Count));
        FileSummary = Strings.Format("Summary_Total", files.Count) + "（" + string.Join("、", parts) + "）";
        EmptyNotice = "";
        State = HomeState.Candidates;
    }

    void OnCardSelected(CandidateCardViewModel card)
    {
        foreach (var other in Groups.SelectMany(g => g.Cards).Concat(CrossKindCards))
            if (other != card) other.IsSelected = false;
        SelectedCard = card;
        var options = new OptionsViewModel(_settings, card.Candidate.Converter);
        CardOptions = options.HasAny ? options : null;
    }

    [RelayCommand]
    async Task PickFilesAsync()
    {
        var dialog = new OpenFileDialog { Multiselect = true, Title = Strings.Get("Drop_Pick") };
        if (dialog.ShowDialog() == true) await AddPathsAsync(dialog.FileNames);
    }

    [RelayCommand]
    void ChooseOutputFolder()
    {
        var dialog = new OpenFolderDialog { Title = Strings.Get("Output_Choose") };
        if (dialog.ShowDialog() != true) return;
        OutputFolder = dialog.FolderName;
        UseSourceFolder = false;
    }

    bool CanRunConversion() => SelectedCard is not null && (UseSourceFolder || !string.IsNullOrEmpty(OutputFolder));

    string? ChosenOutputFolder => UseSourceFolder ? null : OutputFolder;

    [RelayCommand(CanExecute = nameof(CanRunConversion))]
    async Task RunConversionAsync()
    {
        var candidate = SelectedCard!.Candidate;
        if (candidate.Converter is IPageListConverter)
        {
            await OpenEditorAsync(candidate);
            return;
        }
        await RunJobsAsync(JobPlanner.Plan(candidate, ChosenOutputFolder, CardOptions?.BuildFor(candidate.Converter)));
    }

    async Task OpenEditorAsync(Candidate candidate)
    {
        Editor = new PageEditorViewModel(candidate.Converter, _thumbnails, CreateFromEditorAsync, CloseEditor)
        {
            UseA4 = _settings.ImagePdfPageSize == PdfPageSize.A4,
            ImagesPerPage = _settings.ImagesPerPage,
            Landscape = _settings.ImagePdfOrientation == PdfOrientation.Landscape,
        };
        State = HomeState.Editing;
        await Editor.LoadAsync(candidate.ApplicableFiles);
    }

    Task CreateFromEditorAsync(IConverter converter, IReadOnlyList<InputFile> inputs, PdfBuildOptions options)
    {
        CloseEditor(keepState: true);
        return RunJobsAsync([new ConversionJob(converter, inputs, options, ChosenOutputFolder)]);
    }

    void CloseEditor() => CloseEditor(keepState: false);

    void CloseEditor(bool keepState)
    {
        Editor?.ReleaseThumbnails();
        Editor = null;
        if (!keepState) State = HomeState.Candidates;
    }

    // --- settings screen ---

    bool CanOpenSettings() => State is HomeState.Empty or HomeState.Candidates or HomeState.Done;

    [RelayCommand(CanExecute = nameof(CanOpenSettings))]
    void OpenSettings()
    {
        _stateBeforeSettings = State;
        SettingsEditor = new OptionsViewModel(_settings);
        SettingsMessage = "";
        State = HomeState.Settings;
    }

    [RelayCommand]
    void SaveSettings()
    {
        try
        {
            var settings = SettingsEditor!.ToSettings().Normalize();
            _store.Save(settings);
            _settings = settings;
            CloseSettings();
        }
        catch (ConversionException e)
        {
            SettingsMessage = e.Message;
        }
    }

    [RelayCommand]
    void ResetSettings()
    {
        SettingsEditor?.Load(new AppSettings());
        SettingsMessage = Strings.Get("Settings_ResetDone");
    }

    [RelayCommand]
    void CloseSettings()
    {
        SettingsEditor = null;
        State = _stateBeforeSettings;
        // a card picked before opening the settings gets the new defaults
        if (SelectedCard is { } card) OnCardSelected(card);
    }

    async Task RunJobsAsync(IReadOnlyList<ConversionJob> jobs)
    {
        Jobs.Clear();
        Failures.Clear();
        HasFailures = false;
        foreach (var job in jobs) Jobs.Add(new JobItemViewModel(job, UpdateOverall));
        UpdateOverall();
        State = HomeState.Running;

        using var cts = _runCts = new CancellationTokenSource();
        var run = new BatchRunner().RunAsync(jobs, cts.Token);
        _runTask = run;
        var summary = await run;
        _runCts = null;
        _runTask = null;

        // job events are dispatched; let pending row updates land before summarizing
        await Application.Current.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.Background);
        UpdateOverall();
        foreach (var item in Jobs.Where(j => j.Job.Status == JobStatus.Failed)) Failures.Add(item);
        HasFailures = Failures.Count > 0;
        DoneTitle = Strings.Get(summary.Cancelled > 0 ? "Done_TitleCancelled" : "Done_Title");
        ResultText = summary.Cancelled > 0
            ? Strings.Format("Done_CountsCancelled", summary.Succeeded, summary.Failed, summary.Cancelled)
            : Strings.Format("Done_Counts", summary.Succeeded, summary.Failed);
        State = HomeState.Done;
    }

    void UpdateOverall()
    {
        if (Jobs.Count == 0) { OverallProgress = 0; ProgressText = ""; return; }
        OverallProgress = Jobs.Average(j => j.Completion) * 100;
        ProgressText = Strings.Format("Running_Count", Jobs.Count(j => j.Job.IsFinished), Jobs.Count);
    }

    [RelayCommand]
    void CancelAll() => _runCts?.Cancel();

    /// <summary>True while a batch is converting (closing the window then needs a confirmation).</summary>
    public bool IsRunning => _runTask is { IsCompleted: false };

    /// <summary>Cancels the batch and waits until every job has stopped and cleaned up its partial output.</summary>
    public async Task StopAndWaitAsync()
    {
        if (_runTask is not { } run) return;
        _runCts?.Cancel();
        try { await run; }
        catch (OperationCanceledException) { }
    }

    [RelayCommand]
    void OpenOutput()
    {
        var first = Jobs.SelectMany(j => j.Job.OutputPaths).FirstOrDefault(File.Exists);
        try
        {
            if (first is not null)
                Process.Start("explorer.exe", $"/select,\"{first}\"");
            else if (!UseSourceFolder && OutputFolder is not null)
                Process.Start("explorer.exe", $"\"{OutputFolder}\"");
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            ShowError(Strings.Format("Error_OpenOutput", e.Message));
        }
    }

    [RelayCommand]
    void StartOver()
    {
        ClearAll();
    }

    void ClearAll()
    {
        _collectCts?.Cancel();
        CloseEditor(keepState: true);
        _droppedPaths.Clear();
        Groups.Clear();
        CrossKindCards.Clear();
        HasCrossKind = false;
        SelectedCard = null;
        CardOptions = null;
        HasFolders = false;
        Jobs.Clear();
        Failures.Clear();
        HasFailures = false;
        EmptyNotice = "";
        State = HomeState.Empty;
    }

    static void ShowError(string message) =>
        MessageBox.Show(message, Strings.Get("Error_Title"), MessageBoxButton.OK, MessageBoxImage.Error);
}
