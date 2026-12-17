using KantanConverter.Core.Converters.Image;
using KantanConverter.Core.Converters.Media;
using KantanConverter.Core.Converters.Pdf;
using KantanConverter.Core.Formats;
using KantanConverter.Core.Media;

namespace KantanConverter.Core.Conversion;

/// <summary>A converter offered for some of the dropped files.</summary>
/// <param name="ApplicableFiles">The files this converter will take; the rest of its group is skipped.</param>
public sealed record Candidate(IConverter Converter, IReadOnlyList<InputFile> ApplicableFiles);

/// <summary>Dropped files of one kind and the conversions offered for them.</summary>
public sealed record CandidateGroup(FileKind Kind, IReadOnlyList<InputFile> Files, IReadOnlyList<Candidate> Candidates);

/// <summary>Everything the home screen shows after a drop.</summary>
/// <param name="Groups">One group per kind, in <see cref="FileKind"/> order. Unknown files come last, as a group with no candidates.</param>
/// <param name="CrossKind">Converters that take several kinds at once (e.g. images + PDF → one PDF). Only offered when the drop mixes kinds.</param>
public sealed record CandidateSet(IReadOnlyList<CandidateGroup> Groups, IReadOnlyList<Candidate> CrossKind);

/// <summary>
/// Maps input kinds to available converters. The UI builds its candidate cards only from this.
/// </summary>
public sealed class ConverterRegistry
{
    readonly List<IConverter> _converters = [];

    public IReadOnlyList<IConverter> All => _converters;

    public void Register(IConverter converter)
    {
        if (_converters.Exists(c => c.Id == converter.Id))
            throw new InvalidOperationException($"Converter id '{converter.Id}' is already registered.");
        _converters.Add(converter);
    }

    /// <summary>Registry with every converter the app ships.</summary>
    /// <param name="ffmpeg">ffmpeg.exe to use; null uses the one next to the app.</param>
    public static ConverterRegistry CreateDefault(FFmpegTool? ffmpeg = null)
    {
        var registry = new ConverterRegistry();
        foreach (var converter in ImageConverter.CreateAll()) registry.Register(converter);
        foreach (var converter in PdfComposeConverter.CreateAll()) registry.Register(converter);
        foreach (var converter in PdfToolConverter.CreateAll()) registry.Register(converter);
        foreach (var converter in MediaConverter.CreateAll(ffmpeg ?? FFmpegTool.Default)) registry.Register(converter);
        return registry;
    }

    /// <summary>Converters for files of this format alone (cross-kind converters only appear in <see cref="GetCandidates"/>).</summary>
    public IReadOnlyList<IConverter> GetFor(DetectedFormat format) =>
        _converters.Where(c => c.InputKinds.Count == 1 && c.CanAccept(format)).ToList();

    /// <summary>Groups the dropped files by kind and lists the conversions offered for each group.</summary>
    public CandidateSet GetCandidates(IEnumerable<InputFile> files)
    {
        var list = files.ToList();

        var groups = list
            .GroupBy(f => f.Format.Kind)
            .OrderBy(g => g.Key == FileKind.Unknown) // unsupported files last
            .ThenBy(g => g.Key)
            .Select(g =>
            {
                var groupFiles = g.ToList();
                var candidates = _converters
                    .Where(c => c.InputKinds.Count == 1 && c.InputKinds.Contains(g.Key))
                    .Select(c => new Candidate(c, groupFiles.Where(f => c.CanAccept(f.Format)).ToList()))
                    .Where(c => c.ApplicableFiles.Count > 0)
                    .ToList();
                return new CandidateGroup(g.Key, groupFiles, candidates);
            })
            .ToList();

        var kinds = list.Select(f => f.Format.Kind).Where(k => k != FileKind.Unknown).ToHashSet();
        var crossKind = _converters
            .Where(c => c.InputKinds.Count > 1 && kinds.Count > 1 && kinds.IsSubsetOf(c.InputKinds))
            .Select(c => new Candidate(c, list.Where(f => c.CanAccept(f.Format)).ToList()))
            .Where(c => c.ApplicableFiles.Count > 0)
            .ToList();

        return new CandidateSet(groups, crossKind);
    }
}
