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
        var filters = new List<string>();
        Collect(page.Resources.Elements.GetDictionary("/XObject"), filters, depth: 0);
        return filters;
    }

    static void Collect(PdfDictionary? xobjects, List<string> filters, int depth)
    {
        if (xobjects is null || depth > 3) return;
        foreach (var key in xobjects.Elements.Keys)
        {
            if (xobjects.Elements.GetReference(key)?.Value is not PdfDictionary x) continue;
            var subtype = x.Elements.GetName("/Subtype");
            if (subtype == "/Image") filters.Add(x.Elements.GetName("/Filter"));
            // PDFsharp draws images inside a form XObject on some pages: look deeper too
            else if (subtype == "/Form")
                Collect(x.Elements.GetDictionary("/Resources")?.Elements.GetDictionary("/XObject"), filters, depth + 1);
        }
    }
}
