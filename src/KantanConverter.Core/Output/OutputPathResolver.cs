namespace KantanConverter.Core.Output;

/// <summary>
/// Picks output file names. Never returns an existing path, an input path, or a name another job in the
/// same batch is still writing. Collisions get " (1)", " (2)", … before the extension.
/// Share one instance across a batch; it is thread-safe.
/// </summary>
public sealed class OutputPathResolver
{
    readonly object _lock = new();
    readonly HashSet<string> _reserved = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Reserves and returns a free output path. Call <see cref="Release"/> once the file is written (or abandoned).
    /// </summary>
    /// <param name="sourcePath">Input file; its folder and name are the defaults.</param>
    /// <param name="extension">Output extension, with or without the leading dot; empty for a folder.</param>
    /// <param name="outputDirectory">Folder to write to; null means the source's folder.</param>
    /// <param name="baseName">Name without extension; null means the source's name.</param>
    public string Reserve(string sourcePath, string extension, string? outputDirectory = null, string? baseName = null)
    {
        var source = Path.GetFullPath(sourcePath);
        var dir = outputDirectory ?? Path.GetDirectoryName(source)
            ?? throw new ArgumentException("Source path has no directory.", nameof(sourcePath));
        var name = baseName ?? Path.GetFileNameWithoutExtension(source);
        // empty extension: a folder name (PDF → many images)
        var ext = extension.Length == 0 || extension.StartsWith('.') ? extension : "." + extension;

        lock (_lock)
        {
            var candidate = Path.GetFullPath(Path.Combine(dir, name + ext));
            for (var i = 1; IsTaken(candidate, source); i++)
                candidate = Path.GetFullPath(Path.Combine(dir, $"{name} ({i}){ext}"));
            _reserved.Add(candidate);
            return candidate;
        }
    }

    /// <summary>Frees a name from <see cref="Reserve"/>. A written file keeps the name taken because it exists.</summary>
    public void Release(string path)
    {
        lock (_lock) _reserved.Remove(Path.GetFullPath(path));
    }

    bool IsTaken(string candidate, string source) =>
        string.Equals(candidate, source, StringComparison.OrdinalIgnoreCase)
        || _reserved.Contains(candidate)
        || File.Exists(candidate)
        || Directory.Exists(candidate);
}
