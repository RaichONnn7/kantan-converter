using PdfSharp.Drawing;
using PdfSharp.Pdf;

namespace KantanConverter.Core.Pdf;

/// <summary>
/// Draws on a PDF page in "as seen" coordinates: origin at the top-left of the visible area (CropBox),
/// y pointing down, with the page's /Rotate already applied, so text comes out upright for the reader.
/// </summary>
public sealed class PageCanvas : IDisposable
{
    PageCanvas(XGraphics graphics, double width, double height)
    {
        Graphics = graphics;
        Width = width;
        Height = height;
    }

    public XGraphics Graphics { get; }

    /// <summary>Visible width / height in points, as seen (after rotation).</summary>
    public double Width { get; }
    public double Height { get; }

    public static PageCanvas Open(PdfPage page)
    {
        var media = page.MediaBox;
        var crop = page.Elements.GetRectangle("/CropBox");
        if (crop.IsZero) crop = media;
        var rotation = ((page.Rotate % 360) + 360) % 360;

        // PDFsharp treats a page with /Rotate 90 or 270 as "landscape" and swaps its own width / height;
        // the rotation is handled below instead, so let it see the unrotated page.
        page.Orientation = PdfSharp.PageOrientation.Portrait;
        var graphics = XGraphics.FromPdfPage(page, XGraphicsPdfPageOptions.Append);

        double w = crop.Width, h = crop.Height;
        // visual (vx, vy, y down) → user space relative to the crop box (ux, uy, y up):
        // ux = a·vx + b·vy + c, uy = d·vx + e·vy + f
        var (a, b, c, d, e, f) = rotation switch
        {
            90 => (0.0, 1.0, 0.0, 1.0, 0.0, 0.0),
            180 => (-1.0, 0.0, w, 0.0, 1.0, 0.0),
            270 => (0.0, -1.0, w, -1.0, 0.0, h),
            _ => (1.0, 0.0, 0.0, 0.0, -1.0, h),
        };
        // user space → XGraphics space (origin at the MediaBox top-left, y down)
        var matrix = new XMatrix(a, -d, b, -e, c + crop.X1 - media.X1, media.Y2 - crop.Y1 - f);
        graphics.MultiplyTransform(matrix);

        return rotation is 90 or 270 ? new PageCanvas(graphics, h, w) : new PageCanvas(graphics, w, h);
    }

    public void Dispose() => Graphics.Dispose();
}
