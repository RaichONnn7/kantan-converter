using ImageMagick;
using KantanConverter.Core.Conversion;
using KantanConverter.Core.Formats;
using KantanConverter.Core.Resources;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;

namespace KantanConverter.Core.Pages;

/// <summary>Page size for image pages. PDF pages always keep their own size.</summary>
public enum PdfPageSize
{
    /// <summary>The image's size at its resolution (96 dpi when the file has none).</summary>
    Original,

    /// <summary>Fit inside A4 with a 10 mm margin; portrait or landscape follows the image.</summary>
    A4,
}

/// <summary>Paper orientation when several images share an A4 page.</summary>
public enum PdfOrientation
{
    Portrait,
    Landscape,
}

/// <summary>
/// How image pages are laid out: their page size, and how many images go on one page.
/// More than one image per page always uses A4 in <see cref="Orientation"/>; PDF pages stay one per page.
/// </summary>
public sealed record PdfLayout(PdfPageSize PageSize = PdfPageSize.Original, int ImagesPerPage = 1,
    PdfOrientation Orientation = PdfOrientation.Portrait)
{
    /// <summary>The choices offered for <see cref="ImagesPerPage"/>.</summary>
    public static readonly IReadOnlyList<int> ImagesPerPageChoices = [1, 2, 4, 6, 9];

    /// <summary>A value from <see cref="ImagesPerPageChoices"/>; anything else becomes 1.</summary>
    public static int NormalizeImagesPerPage(int value) => ImagesPerPageChoices.Contains(value) ? value : 1;

    /// <summary>Columns × rows for <paramref name="imagesPerPage"/> (2 → stacked on portrait, side by side on landscape).</summary>
    public static (int Columns, int Rows) Grid(int imagesPerPage, PdfOrientation orientation)
    {
        var (shortSide, longSide) = imagesPerPage switch
        {
            2 => (1, 2),
            4 => (2, 2),
            6 => (2, 3),
            9 => (3, 3),
            _ => (1, 1),
        };
        return orientation == PdfOrientation.Portrait ? (shortSide, longSide) : (longSide, shortSide);
    }

    /// <summary>Pages the PDF will have: runs of images fill pages of <see cref="ImagesPerPage"/>; a PDF page ends the run.</summary>
    public int CountPages(IEnumerable<PageItem> pages)
    {
        var perPage = NormalizeImagesPerPage(ImagesPerPage);
        int count = 0, slot = 0;
        foreach (var page in pages)
        {
            if (page.Source is ImagePageSource && perPage > 1)
            {
                if (slot == 0) count++;
                slot = (slot + 1) % perPage;
            }
            else
            {
                count++;
                slot = 0;
            }
        }
        return count;
    }
}

/// <summary>Builds a PDF from a page list with PDFsharp, and reads PDF page counts.</summary>
public static class PdfBuilder
{
    const double A4ShortPt = 595.28;
    const double A4LongPt = 841.89;
    const double MarginPt = 28.35;      // 10 mm
    const double GapPt = 14.17;         // 5 mm between images sharing a page
    const double MaxPagePt = 14400;     // PDF viewers' practical limit (200 in)
    const double FallbackDpi = 96;
    const int ReencodeJpegQuality = 90;

    static readonly Dictionary<string, MagickFormat> MagickFormats = new()
    {
        [FormatIds.Png] = MagickFormat.Png,
        [FormatIds.Jpeg] = MagickFormat.Jpeg,
        [FormatIds.WebP] = MagickFormat.WebP,
        [FormatIds.Bmp] = MagickFormat.Bmp,
        [FormatIds.Heic] = MagickFormat.Heic,
        [FormatIds.Gif] = MagickFormat.Gif,
    };

    /// <summary>Image formats that can become PDF pages.</summary>
    public static bool IsSupportedImage(string format) => MagickFormats.ContainsKey(format);

    /// <summary>Number of pages in a PDF. Throws <see cref="ConversionException"/> for protected or broken files.</summary>
    public static int CountPages(string path)
    {
        using var doc = OpenPdf(path);
        return doc.PageCount;
    }

    /// <summary>Writes <paramref name="pages"/> to <paramref name="outputPath"/> as one PDF.</summary>
    public static void Build(IReadOnlyList<PageItem> pages, string outputPath, PdfLayout layout,
        IProgress<double>? progress, CancellationToken cancellationToken)
    {
        if (pages.Count == 0) throw new ConversionException(Messages.Get("Error_NoPages"));
        var perPage = PdfLayout.NormalizeImagesPerPage(layout.ImagesPerPage);
        var (columns, rows) = PdfLayout.Grid(perPage, layout.Orientation);
        // the page images are being placed on (several per page), drawn through one XGraphics:
        // opening a second XGraphics on the same page loses the images drawn through the first
        PdfPage? sheet = null;
        XGraphics? sheetGfx = null;
        var slot = 0;

        var sources = new Dictionary<string, PdfDocument>(StringComparer.OrdinalIgnoreCase);
        var keepAlive = new List<IDisposable>(); // XImage streams must live until Save
        try
        {
            using var output = new PdfDocument();
            for (var i = 0; i < pages.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var page = pages[i];
                switch (page.Source)
                {
                    case PdfPageSource pdf:
                        AddPdfPage(output, pdf, page.Rotation, sources);
                        sheetGfx?.Dispose();
                        (sheet, sheetGfx) = (null, null); // the next image starts a new page
                        break;
                    case ImagePageSource image when perPage > 1:
                        if (sheet is null || sheetGfx is null || slot == perPage)
                        {
                            sheetGfx?.Dispose();
                            sheet = AddA4Page(output, layout.Orientation == PdfOrientation.Landscape);
                            sheetGfx = XGraphics.FromPdfPage(sheet);
                            slot = 0;
                        }
                        AddImageToCell(sheet, sheetGfx, image, page.Rotation, columns, rows, slot++, keepAlive);
                        break;
                    case ImagePageSource image:
                        AddImagePage(output, image, page.Rotation, layout.PageSize, keepAlive);
                        break;
                }
                progress?.Report((i + 1) * 0.95 / pages.Count);
            }
            sheetGfx?.Dispose();
            sheetGfx = null;
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                output.Save(outputPath);
            }
            catch (Exception e) when (e is not (IOException or UnauthorizedAccessException or OperationCanceledException))
            {
                throw new ConversionException(Messages.Format("Error_PdfWrite", e.Message), e);
            }
        }
        finally
        {
            sheetGfx?.Dispose();
            foreach (var d in sources.Values) d.Dispose();
            foreach (var d in keepAlive) d.Dispose();
        }
    }

    static void AddPdfPage(PdfDocument output, PdfPageSource source, int rotation, Dictionary<string, PdfDocument> sources)
    {
        if (!sources.TryGetValue(source.Path, out var doc))
            sources[source.Path] = doc = OpenPdf(source.Path);
        if (source.PageIndex < 0 || source.PageIndex >= doc.PageCount)
            throw new ConversionException(Messages.Format("Error_PdfRead", source.FileName));
        var added = output.AddPage(doc.Pages[source.PageIndex]);
        added.Rotate = PageList.NormalizeRotation(added.Rotate + rotation);
    }

    static void AddImagePage(PdfDocument output, ImagePageSource source, int rotation, PdfPageSize pageSize, List<IDisposable> keepAlive)
    {
        var image = LoadXImage(source, keepAlive, out var wPt, out var hPt, out var exifRotation);
        var shrink = Math.Min(1, MaxPagePt / Math.Max(wPt, hPt));
        wPt *= shrink;
        hPt *= shrink;

        var page = output.AddPage();
        double x = 0, y = 0;
        if (pageSize == PdfPageSize.A4)
        {
            var landscape = wPt > hPt;
            var pw = landscape ? A4LongPt : A4ShortPt;
            var ph = landscape ? A4ShortPt : A4LongPt;
            var scale = Math.Min((pw - 2 * MarginPt) / wPt, (ph - 2 * MarginPt) / hPt);
            wPt *= scale;
            hPt *= scale;
            x = (pw - wPt) / 2;
            y = (ph - hPt) / 2;
            page.Width = XUnit.FromPoint(pw);
            page.Height = XUnit.FromPoint(ph);
        }
        else
        {
            page.Width = XUnit.FromPoint(wPt);
            page.Height = XUnit.FromPoint(hPt);
        }
        using (var gfx = XGraphics.FromPdfPage(page))
            gfx.DrawImage(image, x, y, wPt, hPt);

        // EXIF rotation of a passed-through JPEG and the user's rotation both go to the page's /Rotate.
        page.Rotate = PageList.NormalizeRotation(exifRotation + rotation);
    }

    static PdfPage AddA4Page(PdfDocument output, bool landscape)
    {
        var page = output.AddPage();
        page.Width = XUnit.FromPoint(landscape ? A4LongPt : A4ShortPt);
        page.Height = XUnit.FromPoint(landscape ? A4ShortPt : A4LongPt);
        return page;
    }

    /// <summary>
    /// Draws an image into cell <paramref name="index"/> (row by row) of a columns × rows grid inside the margins,
    /// as large as fits and centered. The image is turned by its EXIF and the user's rotation here, not by the page.
    /// </summary>
    static void AddImageToCell(PdfPage page, XGraphics gfx, ImagePageSource source, int rotation, int columns, int rows, int index,
        List<IDisposable> keepAlive)
    {
        var image = LoadXImage(source, keepAlive, out var width, out var height, out var exifRotation);
        var turn = PageList.NormalizeRotation(exifRotation + rotation);

        var cellW = (page.Width.Point - 2 * MarginPt - (columns - 1) * GapPt) / columns;
        var cellH = (page.Height.Point - 2 * MarginPt - (rows - 1) * GapPt) / rows;
        var cx = MarginPt + (index % columns) * (cellW + GapPt) + cellW / 2;
        var cy = MarginPt + (index / columns) * (cellH + GapPt) + cellH / 2;

        // size of the image as it will look once turned
        var sideways = turn is 90 or 270;
        double w = width, h = height;
        var scale = sideways ? Math.Min(cellW / h, cellH / w) : Math.Min(cellW / w, cellH / h);
        w *= scale;
        h *= scale;

        var state = gfx.Save();
        gfx.TranslateTransform(cx, cy);
        gfx.RotateTransform(turn); // clockwise, like the page /Rotate it replaces
        gfx.DrawImage(image, -w / 2, -h / 2, w, h);
        gfx.Restore(state);
    }

    /// <summary>Loads an image for drawing; its size is in points (from its resolution).</summary>
    static XImage LoadXImage(ImagePageSource source, List<IDisposable> keepAlive, out double widthPt, out double heightPt, out int exifRotation)
    {
        var (stream, width, height, dpiX, dpiY, exif) = LoadImage(source);
        keepAlive.Add(stream);
        XImage image;
        try
        {
            image = XImage.FromStream(stream);
        }
        catch (Exception e)
        {
            throw new ConversionException(Messages.Format("Error_ImageRead", source.FileName), e);
        }
        keepAlive.Add(image);
        widthPt = width * 72.0 / dpiX;
        heightPt = height * 72.0 / dpiY;
        exifRotation = exif;
        return image;
    }

    /// <summary>
    /// JPEG with a plain (or 90°-step) orientation is passed through untouched; everything else is decoded,
    /// oriented and re-encoded: HEIC / WebP as JPEG (photos), the rest as lossless PNG.
    /// </summary>
    static (MemoryStream Stream, uint Width, uint Height, double DpiX, double DpiY, int ExifRotation) LoadImage(ImagePageSource source)
    {
        if (!MagickFormats.TryGetValue(source.Format, out var format))
            throw new ConversionException(Messages.Format("Error_UnsupportedInput", source.FileName));
        var settings = new MagickReadSettings { Format = format, FrameIndex = 0, FrameCount = 1 };
        try
        {
            if (format == MagickFormat.Jpeg)
            {
                var info = new MagickImageInfo(source.Path, settings);
                var rotation = info.Orientation switch
                {
                    Orientation.Undefined or Orientation.TopLeft => 0,
                    Orientation.RightTop => 90,
                    Orientation.BottomRight => 180,
                    Orientation.LeftBottom => 270,
                    _ => -1, // mirrored: needs re-encoding
                };
                if (rotation >= 0)
                {
                    var (dx, dy) = Dpi(info.Density);
                    return (new MemoryStream(File.ReadAllBytes(source.Path)), info.Width, info.Height, dx, dy, rotation);
                }
            }

            using var image = new MagickImage(source.Path, settings);
            image.AutoOrient();
            var asJpeg = format is MagickFormat.Jpeg or MagickFormat.Heic or MagickFormat.WebP && !image.HasAlpha;
            if (asJpeg) image.Quality = ReencodeJpegQuality;
            // truecolor PNG, never a palette one: PDFsharp merges same-size palette images whose pixel indices match,
            // even when the palettes (the colors) differ
            var bytes = image.ToByteArray(asJpeg ? MagickFormat.Jpeg : image.HasAlpha ? MagickFormat.Png32 : MagickFormat.Png24);
            var (x, y) = Dpi(image.Density);
            return (new MemoryStream(bytes), image.Width, image.Height, x, y, 0);
        }
        catch (MagickException e)
        {
            throw new ConversionException(Messages.Format("Error_ImageRead", source.FileName), e);
        }
    }

    static (double X, double Y) Dpi(Density? density)
    {
        if (density is null || density.X <= 0 || density.Y <= 0 || density.Units == DensityUnit.Undefined)
            return (FallbackDpi, FallbackDpi);
        var factor = density.Units == DensityUnit.PixelsPerCentimeter ? 2.54 : 1;
        return (density.X * factor, density.Y * factor);
    }

    /// <summary>Opens a PDF; password-protected or unreadable files become a localized <see cref="ConversionException"/>.</summary>
    internal static PdfDocument OpenPdf(string path, PdfDocumentOpenMode mode = PdfDocumentOpenMode.Import)
    {
        var passwordAsked = false;
        try
        {
            // aborting the password prompt makes PdfReader return null instead of throwing
            return PdfReader.Open(path, mode, args =>
            {
                passwordAsked = true;
                args.Abort = true;
            }) ?? throw new ConversionException(Messages.Format(passwordAsked ? "Error_PdfPassword" : "Error_PdfRead", Path.GetFileName(path)));
        }
        catch (ConversionException)
        {
            throw;
        }
        catch (Exception e) when (e is not (OperationCanceledException or UnauthorizedAccessException or FileNotFoundException))
        {
            var key = passwordAsked ? "Error_PdfPassword" : "Error_PdfRead";
            throw new ConversionException(Messages.Format(key, Path.GetFileName(path)), e);
        }
    }
}
