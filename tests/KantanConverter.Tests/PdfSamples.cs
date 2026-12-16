using PdfSharp.Drawing;
using PdfSharp.Pdf;
using PdfSharp.Pdf.Advanced;
using PdfSharp.Pdf.IO;

namespace KantanConverter.Tests;

/// <summary>Builds and inspects test PDFs with PDFsharp.</summary>
public static class PdfSamples
{
    /// <summary>A PDF whose page i is <paramref name="firstWidth"/> + i points wide, so order can be checked.</summary>
    public static string Create(TempDir dir, string name, int pages, int firstWidth, string? userPassword = null)
    {
        using var doc = new PdfDocument();
        for (var i = 0; i < pages; i++)
        {
            var page = doc.AddPage();
            page.Width = XUnit.FromPoint(firstWidth + i);
            page.Height = XUnit.FromPoint(300);
        }
        if (userPassword is not null) doc.SecuritySettings.UserPassword = userPassword;
        var path = dir.File(name);
        doc.Save(path);
        return path;
    }

    public sealed record PageInfo(double Width, double Height, int Rotate, IReadOnlyList<string> ImageFilters);

    public static IReadOnlyList<PageInfo> Read(string path)
    {
        using var doc = PdfReader.Open(path, PdfDocumentOpenMode.Import);
        return doc.Pages.Cast<PdfPage>().Select(p => new PageInfo(
            Math.Round(p.Width.Point, 1), Math.Round(p.Height.Point, 1), p.Rotate, ImageFilters(p))).ToList();
    }

    static IReadOnlyList<string> ImageFilters(PdfPage page)
    {
        var xobjects = page.Resources.Elements.GetDictionary("/XObject");
        if (xobjects is null) return [];
        var filters = new List<string>();
        foreach (var key in xobjects.Elements.Keys)
        {
            if (xobjects.Elements.GetReference(key)?.Value is not PdfDictionary x) continue;
            // PDFsharp draws images inside a form XObject on some pages: look one level deeper too
            if (x.Elements.GetName("/Subtype") == "/Image") filters.Add(x.Elements.GetName("/Filter"));
        }
        return filters;
    }
}
