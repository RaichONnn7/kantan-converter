using KantanConverter.Core.Formats;
using KantanConverter.Core.Output;

namespace KantanConverter.Core.Conversion;

/// <summary>A dropped file and its detected format.</summary>
public sealed record InputFile(string Path, DetectedFormat Format);

/// <summary>Base type for converter options. Each converter defines its own record.</summary>
public abstract record ConverterOptions;

/// <summary>Used by converters that have no options.</summary>
public sealed record NoOptions : ConverterOptions
{
    public static readonly NoOptions Instance = new();
}

/// <summary>Input for one <see cref="IConverter.ConvertAsync"/> call.</summary>
/// <param name="Inputs">One file for <see cref="OutputMode.Individual"/>, all files for <see cref="OutputMode.Combine"/>.</param>
/// <param name="OutputDirectory">Where to write. Null means the folder of the (first) input.</param>
/// <param name="Options">Must be the type returned by <see cref="IConverter.CreateDefaultOptions"/>.</param>
/// <param name="PathResolver">Shared across a batch so parallel jobs never pick the same output name.</param>
public sealed record ConversionRequest(
    IReadOnlyList<InputFile> Inputs,
    string? OutputDirectory,
    ConverterOptions Options,
    OutputPathResolver PathResolver);

/// <summary>Outcome of a successful conversion.</summary>
/// <param name="OutputPaths">Files written.</param>
/// <param name="Warnings">Localized notes for the user (e.g. "only the first frame was used").</param>
public sealed record ConversionResult(IReadOnlyList<string> OutputPaths, IReadOnlyList<string> Warnings);

/// <summary>A failure the user should see. <see cref="Exception.Message"/> is localized and user-facing.</summary>
public sealed class ConversionException : Exception
{
    public ConversionException(string message) : base(message) { }
    public ConversionException(string message, Exception inner) : base(message, inner) { }
}
