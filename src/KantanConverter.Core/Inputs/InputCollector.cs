using KantanConverter.Core.Conversion;
using KantanConverter.Core.Formats;

namespace KantanConverter.Core.Inputs;

/// <summary>Turns dropped paths (files and folders) into detected input files.</summary>
public static class InputCollector
{
    /// <summary>True if any path is a folder (the UI then shows the "include subfolders" option).</summary>
    public static bool ContainsFolder(IEnumerable<string> paths) => paths.Any(Directory.Exists);

    /// <summary>
    /// Expands folders into their files, removes duplicates, and detects each file's format.
    /// Files keep the drop order; files found in a folder are sorted by path.
    /// Hidden/system files, inaccessible folders and this app's temp files are skipped.
    /// </summary>
    public static async Task<IReadOnlyList<InputFile>> CollectAsync(
        IEnumerable<string> paths, bool includeSubfolders, CancellationToken cancellationToken = default)
    {
        var files = await Task.Run(() => Expand(paths, includeSubfolders, cancellationToken), cancellationToken);

        var results = new InputFile[files.Count];
        await Parallel.ForAsync(0, files.Count,
            new ParallelOptions { MaxDegreeOfParallelism = 8, CancellationToken = cancellationToken },
            async (i, ct) => results[i] = new InputFile(files[i], await FormatDetector.DetectAsync(files[i], ct)));
        return results;
    }

    static List<string> Expand(IEnumerable<string> paths, bool includeSubfolders, CancellationToken ct)
    {
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = includeSubfolders,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.Hidden | FileAttributes.System,
        };
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<string>();

        void Add(string file)
        {
            var full = Path.GetFullPath(file);
            if (IsOwnTempFile(full) || !seen.Add(full)) return;
            result.Add(full);
        }

        foreach (var path in paths)
        {
            ct.ThrowIfCancellationRequested();
            if (File.Exists(path))
            {
                Add(path);
            }
            else if (Directory.Exists(path))
            {
                foreach (var file in Directory.EnumerateFiles(path, "*", options).Order(StringComparer.OrdinalIgnoreCase))
                {
                    ct.ThrowIfCancellationRequested();
                    Add(file);
                }
            }
        }
        return result;
    }

    // written by SafeFileWriter while a conversion runs
    static bool IsOwnTempFile(string path)
    {
        var name = Path.GetFileName(path);
        return name.StartsWith(".kantan-", StringComparison.Ordinal) && name.EndsWith(".tmp", StringComparison.Ordinal);
    }
}
