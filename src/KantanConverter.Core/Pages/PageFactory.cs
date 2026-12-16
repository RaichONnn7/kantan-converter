using KantanConverter.Core.Conversion;
using KantanConverter.Core.Formats;

namespace KantanConverter.Core.Pages;

/// <summary>Turns input files into pages: one per image, one per PDF page.</summary>
public static class PageFactory
{
    /// <summary>True if the file can become one or more pages.</summary>
    public static bool CanUse(DetectedFormat format) =>
        format.Kind == FileKind.Pdf || (format.Kind == FileKind.Image && PdfBuilder.IsSupportedImage(format.Format));

    /// <summary>
    /// Pages for the given files, in order. Files that can't be pages are skipped.
    /// Throws <see cref="ConversionException"/> for a protected or broken PDF.
    /// </summary>
    public static Task<IReadOnlyList<PageItem>> CreateAsync(IEnumerable<InputFile> files, CancellationToken cancellationToken = default) =>
        Task.Run<IReadOnlyList<PageItem>>(() =>
        {
            var pages = new List<PageItem>();
            foreach (var file in files)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!CanUse(file.Format)) continue;
                if (file.Format.Kind == FileKind.Pdf)
                {
                    var count = PdfBuilder.CountPages(file.Path);
                    for (var i = 0; i < count; i++) pages.Add(PageItem.From(new PdfPageSource(file.Path, i)));
                }
                else
                {
                    pages.Add(PageItem.From(new ImagePageSource(file.Path, file.Format.Format)));
                }
            }
            return pages;
        }, cancellationToken);
}
