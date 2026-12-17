using System.Globalization;
using System.Text;
using KantanConverter.Core.Conversion;
using KantanConverter.Core.Pages;
using KantanConverter.Core.Resources;
using PdfSharp.Pdf;

namespace KantanConverter.Core.Converters.Pdf;

public enum PdfSplitMode
{
    /// <summary>One file per page.</summary>
    EachPage,
    /// <summary>One file per range, e.g. "1-3,5".</summary>
    Ranges,
    /// <summary>One file per N pages.</summary>
    EveryN,
}

public sealed record PdfSplitOptions : ConverterOptions
{
    public PdfSplitMode Mode { get; init; } = PdfSplitMode.EachPage;

    /// <summary>For <see cref="PdfSplitMode.Ranges"/>: "1-3,5,8-" (1-based; "8-" means to the end).</summary>
    public string Ranges { get; init; } = "";

    /// <summary>For <see cref="PdfSplitMode.EveryN"/>.</summary>
    public int PagesPerFile { get; init; } = 2;
}

/// <summary>Splits a PDF into several files: name_1.pdf, name_2.pdf … or name_1-3.pdf for ranges.</summary>
public sealed class PdfSplitConverter : PdfToolConverter
{
    public override string Id => "pdf-split";
    public override string DisplayName => Messages.Get("Converter_PdfSplit");
    public override ConverterOptions CreateDefaultOptions() => new PdfSplitOptions();

    // the other split modes are chosen in the card options (stage 5b)
    public override string? Note => Messages.Get("Note_PdfSplit");

    protected override async Task RunAsync(PdfToolContext context, CancellationToken cancellationToken)
    {
        var options = context.Request.Options as PdfSplitOptions ?? new PdfSplitOptions();
        using var source = await Task.Run(() => PdfBuilder.OpenPdf(context.Input.Path), cancellationToken);
        var parts = Plan(options, source.PageCount);

        for (var i = 0; i < parts.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (first, last) = parts[i];
            var name = first == last ? $"{context.BaseName}_{first}" : $"{context.BaseName}_{first}-{last}";
            await context.WriteAsync(".pdf", temp =>
            {
                using var part = new PdfDocument();
                for (var p = first; p <= last; p++) part.AddPage(source.Pages[p - 1]);
                part.Save(temp);
            }, cancellationToken, name);
            context.Progress?.Report((i + 1.0) / parts.Count);
        }
    }

    /// <summary>The 1-based, inclusive page ranges to write.</summary>
    public static IReadOnlyList<(int First, int Last)> Plan(PdfSplitOptions options, int pageCount)
    {
        switch (options.Mode)
        {
            case PdfSplitMode.EachPage:
                return Enumerable.Range(1, pageCount).Select(p => (p, p)).ToList();
            case PdfSplitMode.EveryN:
                var n = Math.Max(1, options.PagesPerFile);
                return Enumerable.Range(0, (pageCount + n - 1) / n)
                    .Select(i => (i * n + 1, Math.Min(pageCount, (i + 1) * n))).ToList();
            default:
                return ParseRanges(options.Ranges, pageCount);
        }
    }

    /// <summary>Parses "1-3, 5, 8-" (full-width digits and separators allowed). Throws a localized error.</summary>
    public static IReadOnlyList<(int First, int Last)> ParseRanges(string text, int pageCount)
    {
        var normalized = Normalize(text);
        var result = new List<(int, int)>();
        foreach (var token in normalized.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var dash = token.IndexOf('-');
            int first, last;
            if (dash < 0)
            {
                if (!int.TryParse(token, NumberStyles.None, CultureInfo.InvariantCulture, out first)) throw BadRange(text);
                last = first;
            }
            else
            {
                var a = token[..dash].Trim();
                var b = token[(dash + 1)..].Trim();
                first = a.Length == 0 ? 1 : int.TryParse(a, NumberStyles.None, CultureInfo.InvariantCulture, out var x) ? x : throw BadRange(text);
                last = b.Length == 0 ? pageCount : int.TryParse(b, NumberStyles.None, CultureInfo.InvariantCulture, out var y) ? y : throw BadRange(text);
            }
            if (first < 1 || first > last) throw BadRange(text);
            if (last > pageCount) throw new ConversionException(Messages.Format("Error_PageOutOfRange", last, pageCount));
            result.Add((first, last));
        }
        if (result.Count == 0) throw BadRange(text);
        return result;
    }

    static ConversionException BadRange(string text) => new(Messages.Format("Error_PageRange", text.Trim()));

    static string Normalize(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var c in text.Normalize(NormalizationForm.FormKC)) // full-width digits → ASCII
        {
            sb.Append(c switch
            {
                '、' or '，' or ';' or ' ' => ',',
                '〜' or '~' or 'ー' or '−' or '–' or '—' => '-',
                _ => c,
            });
        }
        return sb.ToString();
    }
}
