using System.Text;
using ImageMagick;
using KantanConverter.Core.Conversion;
using KantanConverter.Core.Converters.Pdf;
using KantanConverter.Core.Formats;
using KantanConverter.Core.Output;
using KantanConverter.Core.Pdf;
using PdfSharp.Drawing;
using PdfSharp.Pdf;

namespace KantanConverter.Tests;

public class PdfToolTests
{
    static CancellationToken Ct => TestContext.Current.CancellationToken;

    static async Task<ConversionResult> Run(IConverter converter, string path, ConverterOptions? options = null) =>
        await converter.ConvertAsync(
            new ConversionRequest([await Samples.InputAsync(path)], null, options ?? converter.CreateDefaultOptions(), new OutputPathResolver()),
            null, Ct);

    static string[] Names(IEnumerable<string> paths) => paths.Select(Path.GetFileName).ToArray()!;

    // ---- split ----

    [Fact]
    public async Task Split_each_page()
    {
        using var dir = new TempDir();
        var pdf = PdfSamples.Create(dir, "doc.pdf", pages: 3, firstWidth: 100);
        var before = Samples.Hash(pdf);

        var result = await Run(new PdfSplitConverter(), pdf);

        Assert.Equal(["doc_1.pdf", "doc_2.pdf", "doc_3.pdf"], Names(result.OutputPaths));
        Assert.Equal([100, 101, 102], result.OutputPaths.Select(p => Assert.Single(PdfSamples.Read(p)).Width));
        Assert.Equal(before, Samples.Hash(pdf));
    }

    [Fact]
    public async Task Split_by_ranges_with_full_width_input()
    {
        using var dir = new TempDir();
        var pdf = PdfSamples.Create(dir, "doc.pdf", pages: 5, firstWidth: 100);

        var result = await Run(new PdfSplitConverter(), pdf, new PdfSplitOptions { Mode = PdfSplitMode.Ranges, Ranges = "１－２、４ , 5-" });

        Assert.Equal(["doc_1-2.pdf", "doc_4.pdf", "doc_5.pdf"], Names(result.OutputPaths));
        Assert.Equal([100, 101], PdfSamples.Read(result.OutputPaths[0]).Select(p => p.Width));
    }

    [Fact]
    public void Split_every_n_pages()
    {
        var parts = PdfSplitConverter.Plan(new PdfSplitOptions { Mode = PdfSplitMode.EveryN, PagesPerFile = 2 }, 5);
        Assert.Equal([(1, 2), (3, 4), (5, 5)], parts);
    }

    [Theory]
    [InlineData("abc", "正しくありません")]
    [InlineData("3-1", "正しくありません")]
    [InlineData("", "正しくありません")]
    [InlineData("2,9", "9 ページ目はありません")]
    public void Bad_ranges_give_clear_errors(string ranges, string expected)
    {
        var e = Assert.Throws<ConversionException>(() => PdfSplitConverter.ParseRanges(ranges, 5));
        Assert.Contains(expected, e.Message);
    }

    [Fact]
    public async Task Failed_split_leaves_nothing_behind()
    {
        using var dir = new TempDir();
        var pdf = PdfSamples.Create(dir, "doc.pdf", pages: 3, firstWidth: 100);

        await Assert.ThrowsAsync<ConversionException>(() =>
            Run(new PdfSplitConverter(), pdf, new PdfSplitOptions { Mode = PdfSplitMode.Ranges, Ranges = "1,7" }));

        Assert.Equal(["doc.pdf"], Names(Directory.GetFiles(dir.Path)));
    }

    [Fact]
    public async Task Password_pdf_gives_a_clear_error()
    {
        using var dir = new TempDir();
        var pdf = PdfSamples.Create(dir, "secret.pdf", pages: 1, firstWidth: 100, userPassword: "pw");

        var e = await Assert.ThrowsAsync<ConversionException>(() => Run(new PdfSplitConverter(), pdf));

        Assert.Contains("パスワード", e.Message);
    }

    // ---- compress ----

    static string PdfWithPhoto(TempDir dir, MagickFormat format, int width = 3000, int height = 2000)
    {
        var photo = dir.File(format == MagickFormat.Jpeg ? "photo.jpg" : "photo.png");
        using (var image = new MagickImage("plasma:", (uint)width, (uint)height))
        {
            image.Quality = 95;
            image.Write(photo, format);
        }
        var path = dir.File("photos.pdf");
        using var doc = new PdfDocument();
        var page = doc.AddPage();
        page.Width = XUnit.FromPoint(width * 0.24);
        page.Height = XUnit.FromPoint(height * 0.24);
        using (var g = XGraphics.FromPdfPage(page))
        using (var x = XImage.FromFile(photo))
            g.DrawImage(x, 0, 0, page.Width.Point, page.Height.Point);
        doc.Save(path);
        File.Delete(photo);
        return path;
    }

    [Theory]
    [InlineData(MagickFormat.Jpeg)]
    [InlineData(MagickFormat.Png)]
    public async Task Compress_shrinks_photos(MagickFormat format)
    {
        using var dir = new TempDir();
        var pdf = PdfWithPhoto(dir, format);
        var before = new FileInfo(pdf).Length;

        var result = await Run(new PdfCompressConverter(), pdf);

        var output = Assert.Single(result.OutputPaths);
        Assert.Equal("photos_comp.pdf", Path.GetFileName(output));
        Assert.True(new FileInfo(output).Length < before * 0.8, $"{new FileInfo(output).Length} vs {before}");
        Assert.Empty(result.Warnings);
        Assert.Equal(["/DCTDecode"], Assert.Single(PdfSamples.Read(output)).ImageFilters);
        Assert.Single(PdfSamples.Read(output)); // still one page
    }

    [Fact]
    public async Task Strong_compression_is_smaller_than_standard()
    {
        using var dir = new TempDir();
        var pdf = PdfWithPhoto(dir, MagickFormat.Jpeg);

        var standard = (await Run(new PdfCompressConverter(), pdf)).OutputPaths[0];
        var strong = (await Run(new PdfCompressConverter(), pdf, new PdfCompressOptions { Level = PdfCompressLevel.Strong })).OutputPaths[0];

        Assert.True(new FileInfo(strong).Length < new FileInfo(standard).Length);
    }

    [Fact]
    public async Task Text_only_pdf_warns_that_it_did_not_shrink()
    {
        using var dir = new TempDir();
        var pdf = PdfSamples.Create(dir, "text.pdf", pages: 2, firstWidth: 300);

        var result = await Run(new PdfCompressConverter(), pdf);

        Assert.Contains("小さくなりませんでした", Assert.Single(result.Warnings));
    }

    // ---- page numbers / watermark ----

    [Fact]
    public async Task Page_numbers_embed_a_japanese_font_subset()
    {
        Assert.SkipUnless(PdfFonts.IsAvailable, "日本語フォントがありません。");
        using var dir = new TempDir();
        var pdf = PdfSamples.Create(dir, "doc.pdf", pages: 3, firstWidth: 300);

        var output = Assert.Single((await Run(new PdfPageNumberConverter(), pdf)).OutputPaths);

        Assert.Equal(dir.File("doc_pagenum.pdf"), output);
        Assert.Equal(3, PdfSamples.Read(output).Count);
        var text = Encoding.Latin1.GetString(File.ReadAllBytes(output));
        Assert.Contains("/FontFile2", text);
        Assert.True(new FileInfo(output).Length < 300_000, "font must be subset, not the whole Yu Gothic");
    }

    [Fact]
    public async Task Watermark_is_translucent_and_keeps_rotation()
    {
        Assert.SkipUnless(PdfFonts.IsAvailable, "日本語フォントがありません。");
        using var dir = new TempDir();
        var pdf = CreateRotatedPdf(dir);

        var output = Assert.Single((await Run(new PdfWatermarkConverter(), pdf)).OutputPaths);

        Assert.Equal(dir.File("rotated_watermark.pdf"), output);
        var text = Encoding.Latin1.GetString(File.ReadAllBytes(output));
        Assert.Matches(@"/ca 0\.(29|30)", text); // 30% opacity (alpha 76/255)
        Assert.Equal([0, 90, 180, 270], PdfSamples.Read(output).Select(p => p.Rotate));
    }

    [Fact]
    public async Task Empty_watermark_is_rejected()
    {
        using var dir = new TempDir();
        var pdf = PdfSamples.Create(dir, "doc.pdf", pages: 1, firstWidth: 300);

        var e = await Assert.ThrowsAsync<ConversionException>(() => Run(new PdfWatermarkConverter(), pdf, new WatermarkOptions { Text = "  " }));

        Assert.Contains("透かしの文字", e.Message);
        Assert.Equal(["doc.pdf"], Names(Directory.GetFiles(dir.Path)));
    }

    [Fact]
    public void Ttc_collection_is_split_into_a_ttf()
    {
        var ttc = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), "YuGothM.ttc");
        Assert.SkipUnless(File.Exists(ttc), "YuGothM.ttc がありません。");

        var ttf = PdfFonts.ExtractFromCollection(File.ReadAllBytes(ttc), 0);

        Assert.Equal([0x00, 0x01, 0x00, 0x00], ttf[..4]);
        // a sane table directory: sfnt version 1.0 and a plausible table count
        var tables = (ttf[4] << 8) | ttf[5];
        Assert.InRange(tables, 8, 64);
    }

    [Fact]
    public void Pdf_group_offers_the_tools()
    {
        var ids = ConverterRegistry.CreateDefault().GetFor(new DetectedFormat(FileKind.Pdf, FormatIds.Pdf)).Select(c => c.Id).Order();
        Assert.Equal(["pdf-compress", "pdf-edit", "pdf-page-number", "pdf-split", "pdf-to-jpeg", "pdf-to-png", "pdf-watermark"], ids);
    }

    /// <summary>Four pages: /Rotate 0, 90, 180, 270; the 90° one also has a CropBox. Each shows "TOP" at its top edge.</summary>
    internal static string CreateRotatedPdf(TempDir dir)
    {
        var path = dir.File("rotated.pdf");
        using var doc = new PdfDocument();
        foreach (var rotate in new[] { 0, 90, 180, 270 })
        {
            var page = doc.AddPage();
            page.Width = XUnit.FromPoint(400);
            page.Height = XUnit.FromPoint(600);
            using (var g = XGraphics.FromPdfPage(page))
            {
                g.DrawRectangle(new XPen(XColors.Blue, 4), 10, 10, 380, 580);
                g.DrawLine(new XPen(XColors.Red, 6), 10, 10, 390, 10); // red = top edge of the unrotated page
            }
            page.Rotate = rotate;
            if (rotate == 90) page.Elements.SetRectangle("/CropBox", new PdfRectangle(new XPoint(50, 50), new XPoint(350, 550)));
        }
        doc.Save(path);
        return path;
    }
}

/// <summary>
/// PDF → image uses Windows.Data.Pdf (GPU). Run only when asked (<c>dotnet test -- --explicit only</c>):
/// with some GPU drivers the test process crashes at exit after GPU rendering (see ThumbnailServiceTests).
/// </summary>
public class PdfToImageTests
{
    static CancellationToken Ct => TestContext.Current.CancellationToken;

    static async Task<ConversionResult> Run(string format, string path, ConverterOptions? options = null) =>
        await new PdfToImageConverter(format).ConvertAsync(
            new ConversionRequest([await Samples.InputAsync(path)], null, options ?? new PdfToImageOptions(), new OutputPathResolver()),
            null, Ct);

    [Fact(Explicit = true)]
    public async Task One_page_png_at_150_dpi()
    {
        using var dir = new TempDir();
        var pdf = PdfSamples.Create(dir, "one.pdf", pages: 1, firstWidth: 144); // 2 inch wide

        var output = Assert.Single((await Run(FormatIds.Png, pdf)).OutputPaths);

        Assert.Equal(dir.File("one.png"), output);
        using var image = new MagickImage(output);
        Assert.Equal(300u, image.Width);
    }

    [Fact(Explicit = true)]
    public async Task Two_pages_are_numbered_jpgs_next_to_the_pdf()
    {
        using var dir = new TempDir();
        var pdf = PdfSamples.Create(dir, "doc.pdf", pages: 2, firstWidth: 200);

        var result = await Run(FormatIds.Jpeg, pdf);

        Assert.Equal([dir.File("doc_001.jpg"), dir.File("doc_002.jpg")], result.OutputPaths);
        foreach (var p in result.OutputPaths) Assert.Equal(FormatIds.Jpeg, (await FormatDetector.DetectAsync(p, Ct)).Format);
    }

    [Fact(Explicit = true)]
    public async Task More_than_two_pages_go_into_a_folder()
    {
        using var dir = new TempDir();
        var pdf = PdfSamples.Create(dir, "big.pdf", pages: 12, firstWidth: 100);
        Directory.CreateDirectory(dir.File("big")); // name taken: expect "big (1)"

        var result = await Run(FormatIds.Png, pdf, new PdfToImageOptions { Dpi = 72 });

        Assert.Equal(12, result.OutputPaths.Count);
        Assert.All(result.OutputPaths, p => Assert.Equal(dir.File("big (1)"), Path.GetDirectoryName(p)));
        Assert.Equal("big_012.png", Path.GetFileName(result.OutputPaths[^1]));
    }

    /// <summary>
    /// Writes page numbers and a watermark onto rotated / cropped pages and renders them to
    /// %TEMP%\kantan-visual for a person to look at: text must read upright, numbers at the visible bottom.
    /// </summary>
    [Fact(Explicit = true)]
    public async Task Visual_check_of_stamps_on_rotated_pages()
    {
        var outDir = Path.Combine(Path.GetTempPath(), "kantan-visual");
        Directory.CreateDirectory(outDir);
        foreach (var f in Directory.GetFiles(outDir)) File.Delete(f);
        using var dir = new TempDir();
        var pdf = PdfToolTests.CreateRotatedPdf(dir);
        var resolver = new OutputPathResolver();

        var numbered = (await new PdfPageNumberConverter().ConvertAsync(new ConversionRequest(
            [await Samples.InputAsync(pdf)], null, new PageNumberOptions(), resolver), null, Ct)).OutputPaths[0];
        var stamped = (await new PdfWatermarkConverter().ConvertAsync(new ConversionRequest(
            [await Samples.InputAsync(numbered)], null, new WatermarkOptions(), resolver), null, Ct)).OutputPaths[0];

        var images = await Run(FormatIds.Png, stamped, new PdfToImageOptions { Dpi = 50 });
        foreach (var p in images.OutputPaths) File.Copy(p, Path.Combine(outDir, Path.GetFileName(p)), true);
        Assert.Equal(4, images.OutputPaths.Count);
    }
}
