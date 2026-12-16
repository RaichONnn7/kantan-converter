using System.Security.Cryptography;
using ImageMagick;
using ImageMagick.Drawing;
using KantanConverter.Core.Conversion;
using KantanConverter.Core.Formats;

namespace KantanConverter.Tests;

/// <summary>A temp folder deleted after the test.</summary>
public sealed class TempDir : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "kantan-tests", Guid.NewGuid().ToString("N"));

    public TempDir() => Directory.CreateDirectory(Path);

    public string File(string name) => System.IO.Path.Combine(Path, name);

    public void Dispose()
    {
        try { Directory.Delete(Path, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}

public static class Samples
{
    public const int Width = 64;
    public const int Height = 48;

    /// <summary>
    /// Writes a 64×48 test image: left half opaque red, right half fully transparent (where the format allows).
    /// </summary>
    public static string CreateImage(TempDir dir, string fileName, MagickFormat format)
    {
        using var image = new MagickImage(MagickColors.Transparent, Width, Height);
        image.Draw(new Drawables().FillColor(MagickColors.Red).Rectangle(0, 0, Width / 2 - 1, Height - 1));
        var path = dir.File(fileName);
        image.Write(path, format);
        return path;
    }

    /// <summary>Writes a 3-frame animated GIF.</summary>
    public static string CreateAnimatedGif(TempDir dir, string fileName)
    {
        using var frames = new MagickImageCollection();
        foreach (var color in new[] { MagickColors.Red, MagickColors.Green, MagickColors.Blue })
            frames.Add(new MagickImage(color, Width, Height) { AnimationDelay = 10 });
        var path = dir.File(fileName);
        frames.Write(path, MagickFormat.Gif);
        return path;
    }

    /// <summary>Path of a hand-made sample in tests/samples, or null if absent.</summary>
    public static string? FindSample(string pattern)
    {
        var dir = System.IO.Path.Combine(AppContext.BaseDirectory, "samples");
        return Directory.Exists(dir) ? Directory.EnumerateFiles(dir, pattern).FirstOrDefault() : null;
    }

    public static async Task<InputFile> InputAsync(string path) => new(path, await FormatDetector.DetectAsync(path));

    public static string Hash(string path) => Convert.ToHexString(SHA256.HashData(System.IO.File.ReadAllBytes(path)));
}
