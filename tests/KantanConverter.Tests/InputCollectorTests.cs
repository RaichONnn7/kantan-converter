using ImageMagick;
using KantanConverter.Core.Formats;
using KantanConverter.Core.Inputs;

namespace KantanConverter.Tests;

public class InputCollectorTests
{
    static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// root/a.png, root/notes.txt, root/sub/b.jpg, root/.kantan-x.tmp, root/hidden.png (hidden), plus loose.png outside.
    /// </summary>
    static (TempDir Dir, string Root, string Loose) Build()
    {
        var dir = new TempDir();
        var root = Directory.CreateDirectory(dir.File("root")).FullName;
        Directory.CreateDirectory(Path.Combine(root, "sub"));
        Samples.CreateImage(dir, Path.Combine("root", "a.png"), MagickFormat.Png);
        Samples.CreateImage(dir, Path.Combine("root", "sub", "b.jpg"), MagickFormat.Jpeg);
        File.WriteAllText(Path.Combine(root, "notes.txt"), "plain text");
        File.WriteAllText(Path.Combine(root, ".kantan-123.tmp"), "temp");
        var hidden = Samples.CreateImage(dir, Path.Combine("root", "hidden.png"), MagickFormat.Png);
        File.SetAttributes(hidden, FileAttributes.Hidden);
        var loose = Samples.CreateImage(dir, "loose.png", MagickFormat.Png);
        return (dir, root, loose);
    }

    static string[] Names(IEnumerable<KantanConverter.Core.Conversion.InputFile> files) =>
        files.Select(f => Path.GetFileName(f.Path)).ToArray();

    [Fact]
    public async Task Folder_includes_subfolders_when_asked()
    {
        var (dir, root, loose) = Build();
        using var _ = dir;

        var files = await InputCollector.CollectAsync([loose, root], includeSubfolders: true, Ct);

        Assert.Equal(["loose.png", "a.png", "notes.txt", "b.jpg"], Names(files));
        Assert.Equal(FormatIds.Png, files[0].Format.Format);
        Assert.Equal(FileKind.Unknown, files[2].Format.Kind);
        Assert.Equal(FormatIds.Jpeg, files[3].Format.Format);
    }

    [Fact]
    public async Task Folder_top_level_only_when_not_asked()
    {
        var (dir, root, _) = Build();
        using var __ = dir;

        var files = await InputCollector.CollectAsync([root], includeSubfolders: false, Ct);

        Assert.Equal(["a.png", "notes.txt"], Names(files));
    }

    [Fact]
    public async Task Duplicates_are_removed()
    {
        var (dir, root, loose) = Build();
        using var _ = dir;

        var files = await InputCollector.CollectAsync([loose, loose, Path.Combine(root, "a.png"), root], includeSubfolders: false, Ct);

        Assert.Equal(["loose.png", "a.png", "notes.txt"], Names(files));
    }

    [Fact]
    public void Detects_folders_in_a_drop()
    {
        var (dir, root, loose) = Build();
        using var _ = dir;

        Assert.True(InputCollector.ContainsFolder([loose, root]));
        Assert.False(InputCollector.ContainsFolder([loose]));
    }
}
