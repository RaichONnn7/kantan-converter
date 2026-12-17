using KantanConverter.Core.Conversion;
using KantanConverter.Core.Pages;
using KantanConverter.Core.Pdf;
using KantanConverter.Core.Resources;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;

namespace KantanConverter.Core.Converters.Pdf;

public enum PageNumberPosition { BottomCenter, BottomRight, TopRight }

public enum PageNumberStyle
{
    /// <summary>"1"</summary>
    Number,
    /// <summary>"1 / 10"</summary>
    NumberOfTotal,
}

public sealed record PageNumberOptions : ConverterOptions
{
    public PageNumberPosition Position { get; init; } = PageNumberPosition.BottomCenter;
    public PageNumberStyle Style { get; init; } = PageNumberStyle.NumberOfTotal;
}

public sealed record WatermarkOptions : ConverterOptions
{
    public string Text { get; init; } = "社外秘";

    /// <summary>0–1.</summary>
    public double Opacity { get; init; } = 0.3;

    /// <summary>Degrees, counter-clockwise as seen.</summary>
    public double Angle { get; init; } = 45;
}

/// <summary>Base for tools that draw on every page and save a copy (page numbers, watermark).</summary>
public abstract class PdfStampConverter : PdfToolConverter
{
    protected override async Task RunAsync(PdfToolContext context, CancellationToken cancellationToken)
    {
        Validate(context);
        if (!PdfFonts.IsAvailable) throw new ConversionException(Messages.Get("Error_NoJapaneseFont"));
        await context.WriteAsync(".pdf", temp =>
        {
            using var doc = PdfBuilder.OpenPdf(context.Input.Path, PdfDocumentOpenMode.Modify);
            for (var i = 0; i < doc.PageCount; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                using (var canvas = PageCanvas.Open(doc.Pages[i])) Draw(canvas, i, doc.PageCount, context);
                context.Progress?.Report((i + 1.0) / doc.PageCount * 0.9);
            }
            doc.Save(temp);
        }, cancellationToken, context.BaseName + Suffix);
    }

    /// <summary>Added to the output name so it shows what was done, e.g. "_pagenum".</summary>
    protected abstract string Suffix { get; }

    protected virtual void Validate(PdfToolContext context) { }

    protected abstract void Draw(PageCanvas canvas, int index, int count, PdfToolContext context);
}

/// <summary>Adds page numbers ("1 / 10" at the bottom centre by default).</summary>
public sealed class PdfPageNumberConverter : PdfStampConverter
{
    const double Margin = 22;

    public override string Id => "pdf-page-number";
    protected override string Suffix => "_pagenum";
    public override string DisplayName => Messages.Get("Converter_PdfPageNumber");
    public override ConverterOptions CreateDefaultOptions() => new PageNumberOptions();

    protected override void Draw(PageCanvas canvas, int index, int count, PdfToolContext context)
    {
        var options = context.Request.Options as PageNumberOptions ?? new PageNumberOptions();
        var text = options.Style == PageNumberStyle.Number ? $"{index + 1}" : $"{index + 1} / {count}";
        var size = Math.Clamp(Math.Min(canvas.Width, canvas.Height) / 55, 8, 14);
        var font = PdfFonts.Create(size);
        var brush = new XSolidBrush(XColor.FromArgb(255, 64, 64, 64));
        var measured = canvas.Graphics.MeasureString(text, font);

        var x = options.Position == PageNumberPosition.BottomCenter
            ? (canvas.Width - measured.Width) / 2
            : canvas.Width - Margin - measured.Width;
        var top = options.Position == PageNumberPosition.TopRight ? Margin : canvas.Height - Margin - measured.Height;
        canvas.Graphics.DrawString(text, font, brush, new XRect(x, top, measured.Width, measured.Height), XStringFormats.TopLeft);
    }
}

/// <summary>Draws large, faint, diagonal text in the middle of every page.</summary>
public sealed class PdfWatermarkConverter : PdfStampConverter
{
    public override string Id => "pdf-watermark";
    protected override string Suffix => "_watermark";
    public override string DisplayName => Messages.Get("Converter_PdfWatermark");
    public override ConverterOptions CreateDefaultOptions() => new WatermarkOptions();

    static WatermarkOptions Options(PdfToolContext context) => context.Request.Options as WatermarkOptions ?? new WatermarkOptions();

    protected override void Validate(PdfToolContext context)
    {
        if (string.IsNullOrWhiteSpace(Options(context).Text)) throw new ConversionException(Messages.Get("Error_WatermarkEmpty"));
    }

    protected override void Draw(PageCanvas canvas, int index, int count, PdfToolContext context)
    {
        var options = Options(context);
        var text = options.Text.Trim();
        var g = canvas.Graphics;

        // size the text so its rotated bounding box fills ~80% of the page
        var radians = options.Angle * Math.PI / 180;
        var (cos, sin) = (Math.Abs(Math.Cos(radians)), Math.Abs(Math.Sin(radians)));
        var probe = g.MeasureString(text, PdfFonts.Create(100, XFontStyleEx.Bold));
        var (w, h) = (probe.Width / 100, probe.Height / 100); // per point of font size
        var size = Math.Min(0.8 * canvas.Width / (w * cos + h * sin), 0.8 * canvas.Height / (w * sin + h * cos));
        size = Math.Clamp(size, 8, Math.Min(canvas.Width, canvas.Height) / 3);
        var font = PdfFonts.Create(size, XFontStyleEx.Bold);
        var alpha = (int)Math.Round(255 * Math.Clamp(options.Opacity, 0.05, 1));
        var brush = new XSolidBrush(XColor.FromArgb(alpha, 128, 128, 128));

        var state = g.Save();
        var center = new XPoint(canvas.Width / 2, canvas.Height / 2);
        g.RotateAtTransform(-options.Angle, center); // y points down, so negative = counter-clockwise as seen
        g.DrawString(text, font, brush, center, XStringFormats.Center);
        g.Restore(state);
    }
}
