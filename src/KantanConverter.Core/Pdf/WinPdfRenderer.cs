using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Data.Pdf;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Streams;
using WinPdfDocument = Windows.Data.Pdf.PdfDocument;

namespace KantanConverter.Core.Pdf;

/// <summary>PDF page rendering with Windows.Data.Pdf (built into Windows). Shared by thumbnails and PDF → image.</summary>
public static class WinPdfRenderer
{
    /// <summary>HRESULT_FROM_WIN32(ERROR_WRONG_PASSWORD): returned when a PDF needs a password.</summary>
    const int WrongPassword = unchecked((int)0x8007052B);

    public static async Task<WinPdfDocument> LoadAsync(string path)
    {
        var file = await StorageFile.GetFileFromPathAsync(Path.GetFullPath(path));
        return await WinPdfDocument.LoadFromFileAsync(file);
    }

    /// <summary>True when loading failed because the PDF is password protected.</summary>
    public static bool IsPasswordError(Exception e) => e.HResult == WrongPassword;

    /// <summary>Page size in points (1/72 inch), as shown (rotation applied).</summary>
    public static (double Width, double Height) PageSizePoints(WinPdfDocument doc, int index)
    {
        using var page = doc.GetPage((uint)index);
        // Size is in DIPs (1/96 inch)
        return (page.Size.Width * 72 / 96, page.Size.Height * 72 / 96);
    }

    /// <summary>Renders one page to PNG bytes, <paramref name="width"/> pixels wide, on a white background.</summary>
    public static async Task<byte[]> RenderPngAsync(WinPdfDocument doc, int index, uint width, CancellationToken cancellationToken)
    {
        using var page = doc.GetPage((uint)index);
        using var stream = new InMemoryRandomAccessStream();
        var options = new PdfPageRenderOptions
        {
            DestinationWidth = width,
            BitmapEncoderId = BitmapEncoder.PngEncoderId,
        };
        await page.RenderToStreamAsync(stream, options).AsTask(cancellationToken);
        var bytes = new byte[stream.Size];
        stream.Seek(0);
        await stream.ReadAsync(bytes.AsBuffer(), (uint)bytes.Length, InputStreamOptions.None).AsTask(cancellationToken);
        return bytes;
    }
}
