using KantanConverter.Core.Conversion;
using KantanConverter.Core.Resources;

namespace KantanConverter.Core.Output;

/// <summary>
/// Writes an output through a temp file in the target folder, then moves it into place, so a failed or
/// cancelled conversion never leaves a half-written file under the final name.
/// </summary>
public static class SafeFileWriter
{
    /// <summary>
    /// Reserves an output name, lets <paramref name="write"/> fill a temp path, then moves it to the reserved name.
    /// </summary>
    /// <param name="baseName">Output name without extension; null uses the source's name.</param>
    /// <returns>The final output path.</returns>
    public static async Task<string> WriteAsync(
        OutputPathResolver resolver, string sourcePath, string extension, string? outputDirectory,
        Func<string, CancellationToken, Task> write, CancellationToken cancellationToken, string? baseName = null)
    {
        var finalPath = resolver.Reserve(sourcePath, extension, outputDirectory, baseName);
        var tempPath = Path.Combine(Path.GetDirectoryName(finalPath)!, $".kantan-{Guid.NewGuid():N}.tmp");
        try
        {
            // check the folder is writable first: converters (ImageMagick, ffmpeg) report a denied write
            // only as their own generic error, which would hide the real reason from the user
            using (File.Create(tempPath, 1, FileOptions.DeleteOnClose)) { }
            await write(tempPath, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                File.Move(tempPath, finalPath, overwrite: false);
            }
            catch (IOException e) when (File.Exists(finalPath))
            {
                // another program created the same name after we reserved it
                throw new ConversionException(Messages.Format("Error_NameConflict", finalPath), e);
            }
            return finalPath;
        }
        catch (UnauthorizedAccessException e)
        {
            throw new ConversionException(Messages.Format("Error_Access", Path.GetDirectoryName(finalPath)!), e);
        }
        catch (IOException e)
        {
            throw new ConversionException(Messages.Format("Error_Write", Path.GetFileName(finalPath), e.Message), e);
        }
        finally
        {
            TryDelete(tempPath);
            resolver.Release(finalPath);
        }
    }

    static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (IOException) { /* best effort: a leftover temp file is harmless and hidden-named */ }
        catch (UnauthorizedAccessException) { }
    }
}
