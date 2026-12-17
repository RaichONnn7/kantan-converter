namespace KantanConverter.Core.Output;

/// <summary>
/// Tracks the files (and folder) one conversion has written, so a failure or cancel part-way through
/// removes them instead of leaving half a set behind. Inputs are never touched.
/// </summary>
public sealed class OutputSet
{
    readonly List<string> _files = [];
    string? _createdFolder;

    public IReadOnlyList<string> Files => _files;

    public void Add(string path) => _files.Add(path);

    /// <summary>Creates <paramref name="path"/> and remembers it for cleanup.</summary>
    public void CreateFolder(string path)
    {
        Directory.CreateDirectory(path);
        _createdFolder = path;
    }

    /// <summary>Deletes everything written so far (best effort).</summary>
    public void Rollback()
    {
        foreach (var file in _files)
        {
            try { File.Delete(file); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        _files.Clear();
        if (_createdFolder is null) return;
        try
        {
            if (!Directory.EnumerateFileSystemEntries(_createdFolder).Any()) Directory.Delete(_createdFolder);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
