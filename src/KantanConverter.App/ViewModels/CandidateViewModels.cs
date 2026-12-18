using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using KantanConverter.App.Localization;
using KantanConverter.Core.Conversion;
using KantanConverter.Core.Formats;

namespace KantanConverter.App.ViewModels;

/// <summary>A conversion card the user can pick.</summary>
public sealed partial class CandidateCardViewModel : ObservableObject
{
    readonly Action<CandidateCardViewModel> _onSelected;

    /// <param name="groupFiles">All files the card was offered for; those it can't take are explained in <see cref="SkipText"/>.</param>
    public CandidateCardViewModel(Candidate candidate, IReadOnlyList<InputFile> groupFiles, Action<CandidateCardViewModel> onSelected)
    {
        Candidate = candidate;
        _onSelected = onSelected;
        var converter = candidate.Converter;
        var outLabel = FormatIds.ToLabel(converter.OutputFormat);

        Title = converter.DisplayName;
        IsCombine = converter.Mode == OutputMode.Combine;
        ModeText = Strings.Get(IsCombine ? "Mode_Combine" : "Mode_Individual");
        Description = Strings.Format(IsCombine ? "Desc_Combine" : "Desc_Individual", candidate.ApplicableFiles.Count, outLabel);
        SkipText = BuildSkipText(candidate, groupFiles, outLabel);
        UnavailableReason = converter.UnavailableReason ?? "";
        Note = converter.Note ?? "";

        // picture of what happens: the input formats (at most 3; individual: at most 2 pairs) and the output
        var limit = IsCombine ? 3 : 2;
        var formats = candidate.ApplicableFiles.Select(f => f.Format.Format).Distinct().ToList();
        var shown = Enumerable.Range(0, Math.Min(candidate.ApplicableFiles.Count, limit))
            .Select(i => formats[i % formats.Count]) // one format but several files: repeat it
            .Select(FileChip.For)
            .ToList();
        InputChips = shown;
        MoreInputs = candidate.ApplicableFiles.Count > shown.Count;
        OutputChip = FileChip.For(converter.OutputFormat);
    }

    /// <summary>Input files drawn on the card (individual: each gets its own arrow and output).</summary>
    public IReadOnlyList<FileChip> InputChips { get; }

    /// <summary>More files than drawn: a "…" follows.</summary>
    public bool MoreInputs { get; }

    public FileChip OutputChip { get; }

    public Candidate Candidate { get; }
    public string Title { get; }
    public bool IsCombine { get; }
    public string ModeText { get; }
    public string Description { get; }

    /// <summary>Why some files are left out, or empty.</summary>
    public string SkipText { get; }

    /// <summary>Why this card can't be picked on this PC (e.g. ffmpeg.exe missing), or empty.</summary>
    public string UnavailableReason { get; }

    public bool IsAvailable => UnavailableReason.Length == 0;

    /// <summary>A short note from the converter (e.g. compression works best on photos), or empty.</summary>
    public string Note { get; }

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    partial void OnIsSelectedChanged(bool value)
    {
        if (value) _onSelected(this);
    }

    static string BuildSkipText(Candidate candidate, IReadOnlyList<InputFile> groupFiles, string outLabel)
    {
        var applicable = candidate.ApplicableFiles.ToHashSet();
        var lines = groupFiles
            .Where(f => !applicable.Contains(f))
            .GroupBy(f => f.Format.Format)
            .Select(g => g.Key == candidate.Converter.OutputFormat
                ? Strings.Format("Skip_SameFormat", outLabel, g.Count())
                : Strings.Format("Skip_Unsupported", FormatIds.ToLabel(g.Key), outLabel, g.Count()));
        return string.Join(Environment.NewLine, lines);
    }
}

/// <summary>A small file picture on a card: the format label in the color of its kind.</summary>
public sealed record FileChip(string Label, string Color)
{
    public static FileChip For(string format) => new(FormatIds.ToLabel(format), format switch
    {
        FormatIds.Pdf => "#DC2626",
        FormatIds.Mp4 or FormatIds.Mov or FormatIds.Mkv or FormatIds.WebM or FormatIds.Avi => "#7C3AED",
        FormatIds.Mp3 or FormatIds.Wav or FormatIds.M4a or FormatIds.Flac or FormatIds.Ogg => "#15803D",
        _ => "#2563EB", // images
    });
}

/// <summary>Dropped files of one kind and their cards.</summary>
public sealed class CandidateGroupViewModel
{
    public CandidateGroupViewModel(CandidateGroup group, Action<CandidateCardViewModel> onSelected)
    {
        Kind = group.Kind;
        Header = Strings.Format("Group_Header", KindLabel(group.Kind), group.Files.Count);
        Cards = new(group.Candidates.Select(c => new CandidateCardViewModel(c, group.Files, onSelected)));
        if (Cards.Count == 0)
        {
            Notice = group.Kind == FileKind.Unknown
                ? Strings.Format("Group_UnknownFiles", string.Join("、", group.Files.Take(5).Select(f => Path.GetFileName(f.Path))) + (group.Files.Count > 5 ? " …" : ""))
                : Strings.Get("Group_NoCandidates");
        }
    }

    public FileKind Kind { get; }
    public string Header { get; }
    public ObservableCollection<CandidateCardViewModel> Cards { get; }

    /// <summary>Shown instead of cards when there are none.</summary>
    public string Notice { get; } = "";

    public static string KindLabel(FileKind kind) => Strings.Get("Kind_" + kind);
}
