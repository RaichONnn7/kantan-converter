using ImageMagick;
using KantanConverter.Core.Conversion;
using KantanConverter.Core.Converters.Image;
using KantanConverter.Core.Formats;
using KantanConverter.Core.Output;

namespace KantanConverter.Tests;

public class ImageConverterTests
{
    static CancellationToken Ct => TestContext.Current.CancellationToken;

    static Task<ConversionResult> Run(ImageConverter converter, InputFile input, ConverterOptions? options = null,
        OutputPathResolver? resolver = null, CancellationToken? ct = null) =>
        converter.ConvertAsync(
            new ConversionRequest([input], null, options ?? converter.CreateDefaultOptions(), resolver ?? new OutputPathResolver()),
            null, ct ?? Ct);

    static readonly (string Id, string File, MagickFormat Format)[] Sources =
    [
        (FormatIds.Png, "src.png", MagickFormat.Png),
        (FormatIds.Jpeg, "src.jpg", MagickFormat.Jpeg),
        (FormatIds.WebP, "src.webp", MagickFormat.WebP),
        (FormatIds.Bmp, "src.bmp", MagickFormat.Bmp),
        (FormatIds.Gif, "src.gif", MagickFormat.Gif),
    ];

    public static TheoryData<string, string> Pairs()
    {
        var data = new TheoryData<string, string>();
        foreach (var s in Sources)
            foreach (var o in ImageConverter.OutputFormats)
                if (s.Id != o) data.Add(s.Id, o);
        return data;
    }

    [Theory]
    [MemberData(nameof(Pairs))]
    public async Task Converts_between_formats_keeping_size(string from, string to)
    {
        using var dir = new TempDir();
        var src = Sources.Single(s => s.Id == from);
        var input = await Samples.InputAsync(Samples.CreateImage(dir, src.File, src.Format));

        var result = await Run(new ImageConverter(to), input);

        var output = Assert.Single(result.OutputPaths);
        Assert.Equal(dir.File("src" + FormatIds.ToExtension(to)), output);
        Assert.Equal(new DetectedFormat(FileKind.Image, to), await FormatDetector.DetectAsync(output, Ct));
        using var image = new MagickImage(output);
        Assert.Equal((uint)Samples.Width, image.Width);
        Assert.Equal((uint)Samples.Height, image.Height);
    }

    [Fact]
    public async Task Never_changes_the_source_file()
    {
        using var dir = new TempDir();
        var path = Samples.CreateImage(dir, "a.png", MagickFormat.Png);
        var before = Samples.Hash(path);

        await Run(new ImageConverter(FormatIds.Jpeg), await Samples.InputAsync(path));

        Assert.Equal(before, Samples.Hash(path));
    }

    [Fact]
    public async Task Existing_output_name_gets_a_number()
    {
        using var dir = new TempDir();
        var path = Samples.CreateImage(dir, "a.png", MagickFormat.Png);
        File.WriteAllText(dir.File("a.jpg"), "do not touch");

        var result = await Run(new ImageConverter(FormatIds.Jpeg), await Samples.InputAsync(path));

        Assert.Equal(dir.File("a (1).jpg"), result.OutputPaths[0]);
        Assert.Equal("do not touch", File.ReadAllText(dir.File("a.jpg")));
    }

    [Fact]
    public async Task Jpeg_uses_quality_option()
    {
        using var dir = new TempDir();
        var input = await Samples.InputAsync(Samples.CreateImage(dir, "a.png", MagickFormat.Png));
        var converter = new ImageConverter(FormatIds.Jpeg);

        var q90 = await Run(converter, input);
        var q50 = await Run(converter, input, new ImageConvertOptions { JpegQuality = 50 });

        using var image90 = new MagickImage(q90.OutputPaths[0]);
        using var image50 = new MagickImage(q50.OutputPaths[0]);
        Assert.Equal(90u, image90.Quality);
        Assert.Equal(50u, image50.Quality);
    }

    [Theory]
    [InlineData(FormatIds.Jpeg)]
    [InlineData(FormatIds.Bmp)]
    public async Task Transparency_becomes_white_for_formats_without_alpha(string to)
    {
        using var dir = new TempDir();
        var input = await Samples.InputAsync(Samples.CreateImage(dir, "a.png", MagickFormat.Png));

        var result = await Run(new ImageConverter(to), input);

        using var image = new MagickImage(result.OutputPaths[0]);
        using var pixels = image.GetPixels();
        var color = pixels.GetPixel(Samples.Width - 1, 0).ToColor()!; // right half was transparent
        Assert.True(color.R > 250 && color.G > 250 && color.B > 250, $"expected white, got {color}");
    }

    [Fact]
    public async Task Exif_orientation_is_applied()
    {
        using var dir = new TempDir();
        var path = dir.File("rotated.jpg");
        using (var image = new MagickImage(MagickColors.Red, 60, 20))
        {
            // phone cameras store the rotation in the EXIF Orientation tag; 6 = "rotate 90° clockwise to display"
            var exif = new ExifProfile();
            exif.SetValue(ExifTag.Orientation, (ushort)6);
            image.SetProfile(exif);
            image.Orientation = Orientation.RightTop; // ImageMagick syncs the EXIF tag from this on write
            image.Write(path, MagickFormat.Jpeg);
        }
        using (var written = new MagickImage(path))
            Assert.Equal(Orientation.RightTop, written.Orientation); // guard: the sample really carries the tag

        var result = await Run(new ImageConverter(FormatIds.Png), await Samples.InputAsync(path));

        using var output = new MagickImage(result.OutputPaths[0]);
        Assert.Equal(20u, output.Width);
        Assert.Equal(60u, output.Height);
    }

    [Fact]
    public async Task Animated_gif_uses_first_frame_and_warns()
    {
        using var dir = new TempDir();
        var input = await Samples.InputAsync(Samples.CreateAnimatedGif(dir, "anim.gif"));

        var result = await Run(new ImageConverter(FormatIds.Png), input);

        Assert.Contains("anim.gif", Assert.Single(result.Warnings));
        using var image = new MagickImage(result.OutputPaths[0]);
        using var pixels = image.GetPixels();
        var color = pixels.GetPixel(0, 0).ToColor()!;
        Assert.True(color.R > 250 && color.G < 5 && color.B < 5, $"expected the red first frame, got {color}");
    }

    [Fact]
    public async Task Still_gif_has_no_warning()
    {
        using var dir = new TempDir();
        var input = await Samples.InputAsync(Samples.CreateImage(dir, "still.gif", MagickFormat.Gif));

        var result = await Run(new ImageConverter(FormatIds.Png), input);

        Assert.Empty(result.Warnings);
    }

    [Fact]
    public async Task Cut_off_jpeg_converts_with_a_damage_warning()
    {
        using var dir = new TempDir();
        // big enough that half the file still holds the headers and part of the picture
        using (var picture = new MagickImage("plasma:", 640, 480))
            picture.Write(dir.File("whole.jpg"), MagickFormat.Jpeg);
        var bytes = File.ReadAllBytes(dir.File("whole.jpg"));
        var cut = dir.File("cut.jpg");
        File.WriteAllBytes(cut, bytes[..(bytes.Length / 2)]);

        var result = await Run(new ImageConverter(FormatIds.Png), await Samples.InputAsync(cut));

        Assert.Contains("cut.jpg", Assert.Single(result.Warnings));
        Assert.Contains("途中で切れて", result.Warnings[0]);
    }

    [Fact]
    public async Task Read_only_output_folder_says_so()
    {
        using var dir = new TempDir();
        var input = await Samples.InputAsync(Samples.CreateImage(dir, "a.png", MagickFormat.Png));
        var locked = Directory.CreateDirectory(dir.File("locked"));
        var security = locked.GetAccessControl();
        var me = System.Security.Principal.WindowsIdentity.GetCurrent().User!;
        var deny = new System.Security.AccessControl.FileSystemAccessRule(me,
            System.Security.AccessControl.FileSystemRights.CreateFiles, System.Security.AccessControl.AccessControlType.Deny);
        security.AddAccessRule(deny);
        locked.SetAccessControl(security);
        try
        {
            var converter = new ImageConverter(FormatIds.Jpeg);
            var e = await Assert.ThrowsAsync<ConversionException>(() => converter.ConvertAsync(
                new ConversionRequest([input], locked.FullName, converter.CreateDefaultOptions(), new OutputPathResolver()),
                null, Ct));
            Assert.Contains("権限がありません", e.Message);
            Assert.Empty(locked.GetFiles("*", SearchOption.AllDirectories));
        }
        finally
        {
            security.RemoveAccessRule(deny);
            locked.SetAccessControl(security);
        }
    }

    [Fact]
    public async Task Corrupt_file_gives_japanese_error_and_leaves_nothing()
    {
        using var dir = new TempDir();
        var path = dir.File("broken.png");
        File.WriteAllBytes(path, [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4, 5, 6, 7, 8]);

        var e = await Assert.ThrowsAsync<ConversionException>(
            () => Run(new ImageConverter(FormatIds.Jpeg), new InputFile(path, new DetectedFormat(FileKind.Image, FormatIds.Png))));

        Assert.Contains("broken.png", e.Message);
        Assert.Contains("読み込めませんでした", e.Message);
        Assert.Equal(["broken.png"], Directory.GetFiles(dir.Path).Select(Path.GetFileName));
    }

    [Fact]
    public async Task Cancelled_conversion_leaves_no_output()
    {
        using var dir = new TempDir();
        var input = await Samples.InputAsync(Samples.CreateImage(dir, "a.png", MagickFormat.Png));
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Run(new ImageConverter(FormatIds.Jpeg), input, ct: cts.Token));

        Assert.Equal(["a.png"], Directory.GetFiles(dir.Path).Select(Path.GetFileName));
    }

    [Fact]
    public async Task Rejects_unsupported_input_with_message()
    {
        using var dir = new TempDir();
        var input = await Samples.InputAsync(Samples.CreateImage(dir, "a.png", MagickFormat.Png));

        var e = await Assert.ThrowsAsync<ConversionException>(() => Run(new ImageConverter(FormatIds.Png), input));

        Assert.Contains("a.png", e.Message);
    }

    [Theory]
    [InlineData(FormatIds.Jpeg)]
    [InlineData(FormatIds.Png)]
    public async Task Heic_sample_converts(string to)
    {
        var sample = Samples.FindSample("*.heic");
        Assert.SkipWhen(sample is null, "tests/samples/ に .heic のサンプルがありません。");
        using var dir = new TempDir();
        var copy = dir.File("sample.heic");
        File.Copy(sample!, copy);
        var input = await Samples.InputAsync(copy);
        Assert.Equal(FormatIds.Heic, input.Format.Format);

        var result = await Run(new ImageConverter(to), input);

        Assert.Equal(new DetectedFormat(FileKind.Image, to), await FormatDetector.DetectAsync(result.OutputPaths[0], Ct));
    }
}
