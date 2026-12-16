using KantanConverter.Core.Conversion;

namespace KantanConverter.Core.Jobs;

/// <summary>Turns a chosen candidate into jobs.</summary>
public static class JobPlanner
{
    /// <summary>
    /// Individual: one job per applicable file. Combine: a single job with every applicable file.
    /// </summary>
    /// <param name="outputDirectory">Null writes next to each input.</param>
    /// <param name="options">Null uses the converter's defaults.</param>
    public static IReadOnlyList<ConversionJob> Plan(Candidate candidate, string? outputDirectory, ConverterOptions? options = null)
    {
        var converter = candidate.Converter;
        var opts = options ?? converter.CreateDefaultOptions();
        if (candidate.ApplicableFiles.Count == 0) return [];

        return converter.Mode == OutputMode.Combine
            ? [new ConversionJob(converter, candidate.ApplicableFiles, opts, outputDirectory)]
            : candidate.ApplicableFiles.Select(f => new ConversionJob(converter, [f], opts, outputDirectory)).ToList();
    }
}
