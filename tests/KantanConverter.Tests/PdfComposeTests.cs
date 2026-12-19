using ImageMagick;
using KantanConverter.Core.Conversion;
using KantanConverter.Core.Converters.Pdf;
using KantanConverter.Core.Formats;
using KantanConverter.Core.Output;
using KantanConverter.Core.Pages;

namespace KantanConverter.Tests;

public class PdfComposeTests
{
    static CancellationToken Ct => TestContext.Current.CancellationToken;

    static IConverter Converter(string id) => ConverterRegistry.CreateDefault().All.Single(c => c.Id == id);

    static async Task<string> Run(string converterId, IReadOnlyList<InputFile> inputs, PdfBuildOptions? options = null)
    {
        var result = await Converter(converterId).ConvertAsync(
            new ConversionRequest(inputs, null, options ?? new PdfBuildOptions(), new OutputPathResolver()), null, Ct);
        return Assert.Single(result.OutputPaths);
    }

    [Fact]
    public async Task Images_become_pages_at_their_original_size()
    {
        using var dir = new TempDir();
        var a = await Samples.InputAsync(Samples.CreateImage(dir, "a.png", MagickFormat.Png));
        var b = await Samples.InputAsync(Samples.CreateImage(dir, "b.bmp", MagickFormat.Bmp));

        var output = await Run("images-to-pdf", [a, b]);

        Assert.Equal(dir.File("a.pdf"), output);
        var pages = PdfSamples.Read(output);
        Assert.Equal(2, pages.Count);
        // 64×48 px without resolution info → 96 dpi → 48×36 pt
        Assert.All(pages, p => { Assert.Equal(48, p.Width, 0); Assert.Equal(36, p.Height, 0); });
    }

    [Fact]
    public async Task A4_fits_the_image_and_follows_its_orientation()
    {
        using var dir = new TempDir();
        var wide = await Samples.InputAsync(Samples.CreateImage(dir, "wide.png", MagickFormat.Png));

        var output = await Run("images-to-pdf", [wide], new PdfBuildOptions { PageSize = PdfPageSize.A4 });

        var page = Assert.Single(PdfSamples.Read(output));
        Assert.Equal(841.9, page.Width, 0);
        Assert.Equal(595.3, page.Height, 0);
    }

    [Fact]
    public async Task Jpeg_is_embedded_without_recompression()
    {
        using var dir = new TempDir();
        var jpg = await Samples.InputAsync(Samples.CreateImage(dir, "photo.jpg", MagickFormat.Jpeg));
        var png = await Samples.InputAsync(Samples.CreateImage(dir, "art.png", MagickFormat.Png));

        var pages = PdfSamples.Read(await Run("images-to-pdf", [jpg, png]));

        Assert.Equal(["/DCTDecode"], pages[0].ImageFilters);
        Assert.DoesNotContain("/DCTDecode", pages[1].ImageFilters);
    }

    [Fact]
    public async Task Exif_rotation_of_a_jpeg_goes_to_the_page_rotation()
    {
        using var dir = new TempDir();
        var path = dir.File("rotated.jpg");
        using (var image = new MagickImage(MagickColors.Red, 60, 20))
        {
            var exif = new ExifProfile();
            exif.SetValue(ExifTag.Orientation, (ushort)6);
            image.SetProfile(exif);
            image.Orientation = Orientation.RightTop;
            image.Write(path, MagickFormat.Jpeg);
        }

        var page = Assert.Single(PdfSamples.Read(await Run("images-to-pdf", [await Samples.InputAsync(path)])));

        Assert.Equal(90, page.Rotate);
        Assert.Equal(["/DCTDecode"], page.ImageFilters); // still passed through
    }

    [Fact]
    public async Task Pages_follow_the_edited_order_and_rotation()
    {
        using var dir = new TempDir();
        var first = await Samples.InputAsync(PdfSamples.Create(dir, "one.pdf", pages: 3, firstWidth: 101));
        var second = await Samples.InputAsync(PdfSamples.Create(dir, "two.pdf", pages: 2, firstWidth: 201));
        var list = new PageList();
        list.Reset(await PageFactory.CreateAsync([first, second], Ct));
        var items = list.Items;
        list.MoveTo([items[4].Id], 0);        // two.pdf p2 first
        list.Remove([items[1].Id]);          // drop one.pdf p2
        list.Rotate([items[0].Id], 90);       // rotate one.pdf p1

        var output = await Run("pdf-edit", [first, second],
            new PdfBuildOptions { Pages = list.Items, FileName = "まとめ" });

        Assert.Equal(dir.File("まとめ.pdf"), output);
        var pages = PdfSamples.Read(output);
        Assert.Equal([202, 101, 103, 201], pages.Select(p => p.Width));
        Assert.Equal([0, 90, 0, 0], pages.Select(p => p.Rotate));
    }

    [Fact]
    public async Task Mixed_images_and_pdf_pages()
    {
        using var dir = new TempDir();
        var image = await Samples.InputAsync(Samples.CreateImage(dir, "a.png", MagickFormat.Png));
        var pdf = await Samples.InputAsync(PdfSamples.Create(dir, "b.pdf", pages: 2, firstWidth: 300));

        var pages = PdfSamples.Read(await Run("all-to-pdf", [image, pdf]));

        Assert.Equal([48, 300, 301], pages.Select(p => p.Width));
    }

    static async Task<List<InputFile>> Images(TempDir dir, int count)
    {
        var inputs = new List<InputFile>();
        for (var i = 0; i < count; i++)
        {
            // different pixels: PDFsharp stores identical images only once
            var path = dir.File($"img{i}.png");
            using (var image = new MagickImage(new MagickColor((byte)(40 * i), 100, 200), 64, 48))
                image.Write(path, MagickFormat.Png);
            inputs.Add(await Samples.InputAsync(path));
        }
        return inputs;
    }

    [Fact]
    public async Task Same_size_flat_images_each_keep_their_own_picture()
    {
        using var dir = new TempDir();
        var images = await Images(dir, 3); // same size, one color each: Magick would write palette PNGs

        var output = await Run("images-to-pdf", images);

        using var doc = PdfSharp.Pdf.IO.PdfReader.Open(output, PdfSharp.Pdf.IO.PdfDocumentOpenMode.Import);
        var imageRefs = doc.Pages.Cast<PdfSharp.Pdf.PdfPage>()
            .Select(p => p.Resources.Elements.GetDictionary("/XObject")!)
            .Select(x => x.Elements.GetReference(x.Elements.Keys.Single())!.ObjectNumber);
        Assert.Equal(3, imageRefs.Distinct().Count()); // PDFsharp once merged them into the first one
    }

    [Fact]
    public async Task Four_images_per_page_fill_a4_portrait_pages()
    {
        using var dir = new TempDir();
        var images = await Images(dir, 5);

        var pages = PdfSamples.Read(await Run("images-to-pdf", images, new PdfBuildOptions { ImagesPerPage = 4 }));

        Assert.Equal(2, pages.Count);
        Assert.All(pages, p => { Assert.Equal(595.3, p.Width, 0); Assert.Equal(841.9, p.Height, 0); });
        Assert.Equal([4, 1], pages.Select(p => p.ImageFilters.Count));
    }

    [Fact]
    public async Task Landscape_puts_two_images_on_an_a4_landscape_page()
    {
        using var dir = new TempDir();
        var images = await Images(dir, 2);

        var page = Assert.Single(PdfSamples.Read(await Run("images-to-pdf", images,
            new PdfBuildOptions { ImagesPerPage = 2, Orientation = PdfOrientation.Landscape })));

        Assert.Equal(841.9, page.Width, 0);
        Assert.Equal(595.3, page.Height, 0);
        Assert.Equal(2, page.ImageFilters.Count);
    }

    [Fact]
    public async Task A_pdf_page_ends_a_run_of_images()
    {
        using var dir = new TempDir();
        var images = await Images(dir, 3);
        var pdf = await Samples.InputAsync(PdfSamples.Create(dir, "b.pdf", pages: 2, firstWidth: 300));
        var list = new PageList();
        list.Reset(await PageFactory.CreateAsync([images[0], images[1], pdf, images[2]], Ct));
        var options = new PdfBuildOptions { Pages = list.Items, ImagesPerPage = 4 };

        var pages = PdfSamples.Read(await Run("all-to-pdf", [images[0], images[1], pdf, images[2]], options));

        Assert.Equal([595.3, 300, 301, 595.3], pages.Select(p => p.Width));
        Assert.Equal([2, 0, 0, 1], pages.Select(p => p.ImageFilters.Count));
        Assert.Equal(4, options.Layout.CountPages(list.Items));
    }

    [Fact]
    public async Task Rotation_is_drawn_inside_the_cell_not_on_the_page()
    {
        using var dir = new TempDir();
        var images = await Images(dir, 2);
        var list = new PageList();
        list.Reset(await PageFactory.CreateAsync(images, Ct));
        list.Rotate([list.Items[0].Id], 90);

        var page = Assert.Single(PdfSamples.Read(await Run("images-to-pdf", images,
            new PdfBuildOptions { Pages = list.Items, ImagesPerPage = 2 })));

        Assert.Equal(0, page.Rotate); // the other image on the page must not turn with it
    }

    [Theory]
    [InlineData(2, PdfOrientation.Portrait, 1, 2)]
    [InlineData(2, PdfOrientation.Landscape, 2, 1)]
    [InlineData(4, PdfOrientation.Portrait, 2, 2)]
    [InlineData(6, PdfOrientation.Portrait, 2, 3)]
    [InlineData(6, PdfOrientation.Landscape, 3, 2)]
    [InlineData(9, PdfOrientation.Landscape, 3, 3)]
    public void Grid_follows_the_count_and_orientation(int perPage, PdfOrientation orientation, int columns, int rows)
    {
        Assert.Equal((columns, rows), PdfLayout.Grid(perPage, orientation));
    }

    [Theory]
    [InlineData(4, 4)]
    [InlineData(5, 1)]
    [InlineData(0, 1)]
    public void Images_per_page_outside_the_choices_becomes_one(int value, int expected)
    {
        Assert.Equal(expected, PdfLayout.NormalizeImagesPerPage(value));
    }

    [Fact]
    public async Task Individual_image_to_pdf_makes_one_file_per_image()
    {
        using var dir = new TempDir();
        var image = await Samples.InputAsync(Samples.CreateImage(dir, "a.webp", MagickFormat.WebP));

        var output = await Run("image-to-pdf", [image]);

        Assert.Equal(dir.File("a.pdf"), output);
        Assert.Single(PdfSamples.Read(output));
    }

    [Fact]
    public async Task Sources_are_not_modified()
    {
        using var dir = new TempDir();
        var pdf = await Samples.InputAsync(PdfSamples.Create(dir, "a.pdf", pages: 2, firstWidth: 100));
        var before = Samples.Hash(pdf.Path);

        var output = await Run("pdf-edit", [pdf]);

        Assert.Equal(dir.File("a_edit.pdf"), output); // shows what was done; never the source name
        Assert.Equal(before, Samples.Hash(pdf.Path));
    }

    [Fact]
    public async Task Password_protected_pdf_gives_a_clear_error()
    {
        using var dir = new TempDir();
        var pdf = await Samples.InputAsync(PdfSamples.Create(dir, "secret.pdf", pages: 1, firstWidth: 100, userPassword: "pw"));

        var e = await Assert.ThrowsAsync<ConversionException>(() => Run("pdf-edit", [pdf]));

        Assert.Contains("パスワード", e.Message);
        Assert.Contains("secret.pdf", e.Message);
    }

    [Fact]
    public async Task Broken_pdf_gives_a_clear_error_and_no_output()
    {
        using var dir = new TempDir();
        var path = dir.File("broken.pdf");
        File.WriteAllText(path, "%PDF-1.4 this is not really a pdf");

        var e = await Assert.ThrowsAsync<ConversionException>(
            () => Run("pdf-edit", [new InputFile(path, new DetectedFormat(FileKind.Pdf, FormatIds.Pdf))]));

        Assert.Contains("broken.pdf", e.Message);
        Assert.Equal(["broken.pdf"], Directory.GetFiles(dir.Path).Select(Path.GetFileName));
    }

    [Fact]
    public async Task Empty_page_list_is_rejected()
    {
        using var dir = new TempDir();
        var image = await Samples.InputAsync(Samples.CreateImage(dir, "a.png", MagickFormat.Png));

        var e = await Assert.ThrowsAsync<ConversionException>(() => Run("images-to-pdf", [image], new PdfBuildOptions { Pages = [] }));

        Assert.Contains("ページ", e.Message);
    }

    [Theory]
    [InlineData("まとめ", "まとめ")]
    [InlineData("a/b:c?.pdf", "abc")]
    [InlineData("  report.PDF ", "report")]
    [InlineData("  ", null)]
    [InlineData("...", null)]
    public void Sanitizes_file_names(string input, string? expected)
    {
        Assert.Equal(expected, PdfComposeConverter.SanitizeFileName(input));
    }
}

public class ThumbnailServiceTests
{
    static CancellationToken Ct => TestContext.Current.CancellationToken;
    static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47];

    [Fact]
    public async Task Renders_images_as_png()
    {
        using var dir = new TempDir();
        var jpg = Samples.CreateImage(dir, "b.jpg", MagickFormat.Jpeg);
        using var service = new ThumbnailService();

        var image = await service.GetAsync(new ImagePageSource(jpg, FormatIds.Jpeg), 120, Ct);

        Assert.Equal(PngSignature, image[..4]);
        using var rendered = new MagickImage(image);
        Assert.Equal(120u, rendered.Width);
    }

    /// <summary>
    /// Runs only when asked (<c>dotnet test -- --explicit only</c>): Windows.Data.Pdf renders on the GPU, and with
    /// some drivers (seen with AMD atidxx64.dll) the test process then crashes at exit (0xC0000005) even though
    /// every test passed. The app itself exits normally; PDF thumbnails are also checked through the UI.
    /// </summary>
    [Fact(Explicit = true)]
    public async Task Renders_pdf_pages_as_png()
    {
        using var dir = new TempDir();
        var pdf = PdfSamples.Create(dir, "a.pdf", pages: 2, firstWidth: 200);
        using var service = new ThumbnailService();

        var page = await service.GetAsync(new PdfPageSource(pdf, 1), 120, Ct);

        Assert.Equal(PngSignature, page[..4]);
        using var rendered = new MagickImage(page);
        Assert.Equal(120u, rendered.Width);
    }

    [Fact]
    public async Task Results_are_cached()
    {
        using var dir = new TempDir();
        var png = Samples.CreateImage(dir, "a.png", MagickFormat.Png);
        using var service = new ThumbnailService();
        var source = new ImagePageSource(png, FormatIds.Png);

        var first = await service.GetAsync(source, 100, Ct);
        var second = await service.GetAsync(source, 100, Ct);

        Assert.Same(first, second);
    }
}
