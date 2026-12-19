using KantanConverter.Core.Conversion;
using KantanConverter.Core.Converters.Image;
using KantanConverter.Core.Converters.Media;
using KantanConverter.Core.Converters.Pdf;
using KantanConverter.Core.Pages;
using KantanConverter.Core.Settings;

namespace KantanConverter.Tests;

public class SettingsTests
{
    [Fact]
    public void Missing_file_gives_the_spec_defaults()
    {
        using var dir = new TempDir();

        var settings = new SettingsStore(dir.File("settings.json")).Load(out var warning);

        Assert.Null(warning);
        Assert.Equal(90, settings.Image.JpegQuality);
        Assert.Equal(192, settings.Media.Mp3BitrateKbps);
        Assert.Equal(480, settings.Media.GifWidth);
        Assert.Equal(10, settings.Media.GifFps);
        Assert.Equal(150, settings.PdfToImage.Dpi);
        Assert.Equal(PdfPageSize.Original, settings.ImagePdfPageSize);
        Assert.Equal("社外秘", settings.Watermark.Text);
    }

    [Fact]
    public void Save_and_load_round_trip_keeps_japanese_readable()
    {
        using var dir = new TempDir();
        var store = new SettingsStore(Path.Combine(dir.Path, "sub", "settings.json")); // folder is created on save
        var saved = new AppSettings
        {
            Image = new ImageConvertOptions { JpegQuality = 75 },
            Media = new MediaOptions { Mp3BitrateKbps = 320 },
            ImagePdfPageSize = PdfPageSize.A4,
            Split = new PdfSplitOptions { Mode = PdfSplitMode.Ranges, Ranges = "1-3" },
            PageNumber = new PageNumberOptions { Position = PageNumberPosition.TopRight },
            Watermark = new WatermarkOptions { Text = "コピー禁止", Opacity = 0.5 },
        };

        store.Save(saved);
        var loaded = store.Load(out var warning);

        Assert.Null(warning);
        Assert.Equal(saved, loaded);
        var json = File.ReadAllText(store.Path);
        Assert.Contains("コピー禁止", json);
        Assert.Contains("\"TopRight\"", json); // enums as names, so the file can be read and edited
        Assert.False(File.Exists(store.Path + ".tmp"));
    }

    [Fact]
    public void Broken_file_falls_back_to_defaults_and_is_kept()
    {
        using var dir = new TempDir();
        var path = dir.File("settings.json");
        File.WriteAllText(path, "{ this is not json");

        var settings = new SettingsStore(path).Load(out var warning);

        Assert.Equal(new AppSettings(), settings);
        Assert.Contains("壊れていた", warning);
        Assert.Equal("{ this is not json", File.ReadAllText(dir.File("settings.broken.json")));
    }

    [Fact]
    public void Out_of_range_values_are_clamped_and_unknown_keys_ignored()
    {
        using var dir = new TempDir();
        var path = dir.File("settings.json");
        File.WriteAllText(path, """
            {
              // comments and trailing commas are fine
              "Image": { "JpegQuality": 500, "WebPQuality": -3 },
              "Media": { "GifFps": 0 },
              "Watermark": { "Text": "  ", "Opacity": 7 },
              "SomethingNew": 1,
            }
            """);

        var settings = new SettingsStore(path).Load(out var warning);

        Assert.Null(warning);
        Assert.Equal(100, settings.Image.JpegQuality);
        Assert.Equal(1, settings.Image.WebPQuality);
        Assert.Equal(1, settings.Media.GifFps);
        Assert.Equal(192, settings.Media.Mp3BitrateKbps); // missing value keeps the default
        Assert.Equal("社外秘", settings.Watermark.Text);
        Assert.Equal(1, settings.Watermark.Opacity);
    }

    [Fact]
    public void Each_converter_gets_its_options_from_the_settings()
    {
        var settings = new AppSettings
        {
            Image = new ImageConvertOptions { JpegQuality = 70 },
            ImagePdfPageSize = PdfPageSize.A4,
            Compress = new PdfCompressOptions { Level = PdfCompressLevel.Strong },
        };
        var registry = ConverterRegistry.CreateDefault();
        IConverter Get(string id) => registry.All.Single(c => c.Id == id);

        Assert.Equal(70, Assert.IsType<ImageConvertOptions>(settings.OptionsFor(Get("image-to-jpeg"))).JpegQuality);
        Assert.Equal(PdfPageSize.A4, Assert.IsType<PdfBuildOptions>(settings.OptionsFor(Get("image-to-pdf"))).PageSize);
        Assert.Equal(PdfCompressLevel.Strong, Assert.IsType<PdfCompressOptions>(settings.OptionsFor(Get("pdf-compress"))).Level);
        Assert.All(registry.All, c => Assert.Equal(c.CreateDefaultOptions().GetType(), new AppSettings().OptionsFor(c).GetType()));
    }

    [Fact]
    public void Images_per_page_applies_only_when_images_are_combined()
    {
        var settings = new AppSettings { ImagesPerPage = 4, ImagePdfOrientation = PdfOrientation.Landscape };
        var registry = ConverterRegistry.CreateDefault();
        PdfBuildOptions Get(string id) => Assert.IsType<PdfBuildOptions>(settings.OptionsFor(registry.All.Single(c => c.Id == id)));

        Assert.Equal((4, PdfOrientation.Landscape), (Get("images-to-pdf").ImagesPerPage, Get("images-to-pdf").Orientation));
        Assert.Equal(1, Get("image-to-pdf").ImagesPerPage); // one image per file: one per page
        Assert.Equal(1, (settings with { ImagesPerPage = 5 }).Normalize().ImagesPerPage);
    }

    [Fact]
    public void Default_path_is_under_appdata()
    {
        Assert.EndsWith(Path.Combine("KantanConverter", "settings.json"), SettingsStore.DefaultPath);
        Assert.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), SettingsStore.DefaultPath);
    }
}
