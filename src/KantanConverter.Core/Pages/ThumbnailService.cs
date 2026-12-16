using System.Runtime.InteropServices.WindowsRuntime;
using ImageMagick;
using KantanConverter.Core.Conversion;
using KantanConverter.Core.Formats;
using KantanConverter.Core.Resources;
using Windows.Data.Pdf;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Streams;
using WinPdfDocument = Windows.Data.Pdf.PdfDocument;

namespace KantanConverter.Core.Pages;

/// <summary>
/// Renders small PNG previews of pages: PDF pages with Windows.Data.Pdf, images with Magick.NET.
/// Results are cached (LRU). Returns PNG bytes so Core stays free of WPF types. Thread-safe.
/// </summary>
public sealed class ThumbnailService : IDisposable
{
    readonly int _cacheCapacity;
    readonly SemaphoreSlim _gate;
    readonly object _cacheLock = new();
    readonly Dictionary<(string Path, int Page, int Width), LinkedListNode<((string, int, int) Key, byte[] Png)>> _cache = [];
    readonly LinkedList<((string, int, int) Key, byte[] Png)> _lru = new();
    readonly Dictionary<string, Task<WinPdfDocument>> _pdfs = new(StringComparer.OrdinalIgnoreCase);

    /// <param name="maxParallel">Renders at the same time.</param>
    /// <param name="cacheCapacity">Thumbnails kept in memory.</param>
    public ThumbnailService(int maxParallel = 3, int cacheCapacity = 400)
    {
        _gate = new SemaphoreSlim(maxParallel);
        _cacheCapacity = cacheCapacity;
    }

    /// <summary>PNG bytes of the page, <paramref name="width"/> pixels wide (height keeps the aspect ratio).</summary>
    public async Task<byte[]> GetAsync(PageSource source, int width, CancellationToken cancellationToken = default)
    {
        var key = (source.Path, source is PdfPageSource p ? p.PageIndex : -1, width);
        lock (_cacheLock)
        {
            if (_cache.TryGetValue(key, out var hit))
            {
                _lru.Remove(hit);
                _lru.AddFirst(hit);
                return hit.Value.Png;
            }
        }

        await _gate.WaitAsync(cancellationToken);
        byte[] png;
        try
        {
            png = source switch
            {
                PdfPageSource pdf => await RenderPdfAsync(pdf, width, cancellationToken),
                ImagePageSource image => await Task.Run(() => RenderImage(image, width), cancellationToken),
                _ => throw new ArgumentException("Unknown page source.", nameof(source)),
            };
        }
        finally
        {
            _gate.Release();
        }

        lock (_cacheLock)
        {
            if (!_cache.ContainsKey(key))
            {
                _cache[key] = _lru.AddFirst((key, png));
                while (_lru.Count > _cacheCapacity)
                {
                    _cache.Remove(_lru.Last!.Value.Key);
                    _lru.RemoveLast();
                }
            }
        }
        return png;
    }

    async Task<byte[]> RenderPdfAsync(PdfPageSource source, int width, CancellationToken ct)
    {
        try
        {
            var doc = await OpenPdfAsync(source.Path);
            if (source.PageIndex >= doc.PageCount) throw new ConversionException(Messages.Format("Error_PdfRead", source.FileName));
            using var page = doc.GetPage((uint)source.PageIndex);
            using var stream = new InMemoryRandomAccessStream();
            var options = new PdfPageRenderOptions
            {
                DestinationWidth = (uint)width,
                BitmapEncoderId = BitmapEncoder.PngEncoderId,
            };
            await page.RenderToStreamAsync(stream, options).AsTask(ct);
            var bytes = new byte[stream.Size];
            stream.Seek(0);
            await stream.ReadAsync(bytes.AsBuffer(), (uint)bytes.Length, InputStreamOptions.None).AsTask(ct);
            return bytes;
        }
        catch (Exception e) when (e is not (OperationCanceledException or ConversionException))
        {
            lock (_cacheLock) _pdfs.Remove(source.Path); // retry opening next time
            throw new ConversionException(Messages.Format("Error_Thumbnail", source.FileName), e);
        }
    }

    Task<WinPdfDocument> OpenPdfAsync(string path)
    {
        lock (_cacheLock)
        {
            if (!_pdfs.TryGetValue(path, out var task))
                _pdfs[path] = task = LoadPdfAsync(path);
            return task;
        }
    }

    static async Task<WinPdfDocument> LoadPdfAsync(string path)
    {
        var file = await StorageFile.GetFileFromPathAsync(Path.GetFullPath(path));
        return await WinPdfDocument.LoadFromFileAsync(file);
    }

    static byte[] RenderImage(ImagePageSource source, int width)
    {
        var format = source.Format switch
        {
            FormatIds.Png => MagickFormat.Png,
            FormatIds.Jpeg => MagickFormat.Jpeg,
            FormatIds.WebP => MagickFormat.WebP,
            FormatIds.Bmp => MagickFormat.Bmp,
            FormatIds.Heic => MagickFormat.Heic,
            FormatIds.Gif => MagickFormat.Gif,
            _ => throw new ConversionException(Messages.Format("Error_UnsupportedInput", source.FileName)),
        };
        var settings = new MagickReadSettings { Format = format, FrameIndex = 0, FrameCount = 1 };
        // lets the JPEG decoder skip most of the work for big photos
        settings.SetDefine(MagickFormat.Jpeg, "size", $"{width * 2}x{width * 2}");
        try
        {
            using var image = new MagickImage(source.Path, settings);
            image.AutoOrient();
            image.Thumbnail((uint)width, (uint)(width * 4));
            return image.ToByteArray(MagickFormat.Png);
        }
        catch (MagickException e)
        {
            throw new ConversionException(Messages.Format("Error_Thumbnail", source.FileName), e);
        }
    }

    /// <summary>Releases the open PDF documents (WinRT objects) now instead of leaving them to finalizers at process exit.</summary>
    public void Dispose()
    {
        List<Task<WinPdfDocument>> docs;
        lock (_cacheLock)
        {
            docs = [.. _pdfs.Values];
            _pdfs.Clear();
            _cache.Clear();
            _lru.Clear();
        }
        foreach (var task in docs)
            if (task.IsCompletedSuccessfully && task.Result is WinRT.IWinRTObject winrt) winrt.NativeObject.Dispose();
        _gate.Dispose();
    }
}
