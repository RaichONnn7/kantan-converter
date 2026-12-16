using KantanConverter.Core.Output;

namespace KantanConverter.Tests;

public class OutputPathResolverTests
{
    [Fact]
    public void Uses_source_folder_and_name_by_default()
    {
        using var dir = new TempDir();
        var source = dir.File("photo.png");
        File.WriteAllText(source, "x");

        var path = new OutputPathResolver().Reserve(source, ".jpg");

        Assert.Equal(dir.File("photo.jpg"), path);
    }

    [Fact]
    public void Adds_number_when_name_exists()
    {
        using var dir = new TempDir();
        var source = dir.File("photo.png");
        File.WriteAllText(source, "x");
        File.WriteAllText(dir.File("photo.jpg"), "x");
        File.WriteAllText(dir.File("photo (1).jpg"), "x");

        var path = new OutputPathResolver().Reserve(source, "jpg");

        Assert.Equal(dir.File("photo (2).jpg"), path);
    }

    [Fact]
    public void Never_returns_the_source_path()
    {
        using var dir = new TempDir();
        var source = dir.File("photo.png");
        File.WriteAllText(source, "x");

        var path = new OutputPathResolver().Reserve(source, ".PNG");

        Assert.Equal(dir.File("photo (1).PNG"), path);
    }

    [Fact]
    public void Reserved_names_are_not_handed_out_twice_until_released()
    {
        using var dir = new TempDir();
        var source = dir.File("photo.png");
        File.WriteAllText(source, "x");
        var resolver = new OutputPathResolver();

        var first = resolver.Reserve(source, ".jpg");
        var second = resolver.Reserve(source, ".jpg");
        resolver.Release(first);
        var third = resolver.Reserve(source, ".jpg");

        Assert.Equal(dir.File("photo.jpg"), first);
        Assert.Equal(dir.File("photo (1).jpg"), second);
        Assert.Equal(first, third);
    }

    [Fact]
    public void Parallel_reservations_are_all_distinct()
    {
        using var dir = new TempDir();
        var source = dir.File("photo.png");
        File.WriteAllText(source, "x");
        var resolver = new OutputPathResolver();

        var paths = new string[200];
        Parallel.For(0, paths.Length, i => paths[i] = resolver.Reserve(source, ".jpg"));

        Assert.Equal(paths.Length, paths.Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    [Fact]
    public void Honors_output_directory_and_base_name()
    {
        using var dir = new TempDir();
        var outDir = Directory.CreateDirectory(dir.File("out")).FullName;
        var source = dir.File("photo.png");

        var path = new OutputPathResolver().Reserve(source, ".pdf", outDir, "まとめ");

        Assert.Equal(Path.Combine(outDir, "まとめ.pdf"), path);
    }
}
