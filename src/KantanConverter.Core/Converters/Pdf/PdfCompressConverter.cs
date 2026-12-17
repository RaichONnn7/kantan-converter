using ImageMagick;
using KantanConverter.Core.Conversion;
using KantanConverter.Core.Pages;
using KantanConverter.Core.Resources;
using PdfSharp.Pdf;
using PdfSharp.Pdf.Advanced;
using PdfSharp.Pdf.IO;

namespace KantanConverter.Core.Converters.Pdf;

public enum PdfCompressLevel
{
    /// <summary>Long side 2000 px, JPG quality 80.</summary>
    Standard,
    /// <summary>Long side 1200 px, JPG quality 65.</summary>
    Strong,
}

public sealed record PdfCompressOptions : ConverterOptions
{
    public PdfCompressLevel Level { get; init; } = PdfCompressLevel.Standard;
}

/// <summary>
/// Shrinks and re-compresses the images embedded in a PDF (JPEG, and 8-bit RGB / gray Flate images).
/// Other images (CMYK, indexed, masks, unusual filters) are kept as they are; so is any image that would not get smaller.
/// Text-only PDFs barely change; the card says so.
/// </summary>
public sealed class PdfCompressConverter : PdfToolConverter
{
    public override string Id => "pdf-compress";
    public override string DisplayName => Messages.Get("Converter_PdfCompress");
    public override string? Note => Messages.Get("Note_PdfCompress");
    public override ConverterOptions CreateDefaultOptions() => new PdfCompressOptions();

    public static (int MaxSide, int Quality) Settings(PdfCompressLevel level) =>
        level == PdfCompressLevel.Strong ? (1200, 65) : (2000, 80);

    protected override async Task RunAsync(PdfToolContext context, CancellationToken cancellationToken)
    {
        var options = context.Request.Options as PdfCompressOptions ?? new PdfCompressOptions();
        var (maxSide, quality) = Settings(options.Level);
        var path = await context.WriteAsync(".pdf", temp =>
        {
            using var doc = PdfBuilder.OpenPdf(context.Input.Path, PdfDocumentOpenMode.Modify);
            var images = doc.Internals.GetAllObjects().OfType<PdfDictionary>()
                .Where(d => d.Elements.GetName("/Subtype") == "/Image" && d.Stream is not null).ToList();
            for (var i = 0; i < images.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                TryRecompress(images[i], maxSide, quality);
                context.Progress?.Report((i + 1.0) / images.Count * 0.9);
            }
            doc.Options.CompressContentStreams = true;
            doc.Save(temp);
        }, cancellationToken, context.BaseName + "_comp");

        if (new FileInfo(path).Length >= new FileInfo(context.Input.Path).Length)
            context.Warnings.Add(Messages.Format("Warning_CompressNoGain", context.FileName));
    }

    /// <summary>Replaces the image stream with a smaller JPEG when that is safe and smaller. Returns true if replaced.</summary>
    public static bool TryRecompress(PdfDictionary image, int maxSide, int quality)
    {
        var e = image.Elements;
        if (e.GetBoolean("/ImageMask") || e.ContainsKey("/Decode") || e["/Mask"] is PdfArray) return false;
        if (e.GetInteger("/BitsPerComponent") != 8) return false;
        var width = e.GetInteger("/Width");
        var height = e.GetInteger("/Height");
        if (width <= 0 || height <= 0) return false;

        var channels = Channels(e);
        if (channels is not (1 or 3)) return false;

        var filter = e["/Filter"] switch
        {
            PdfName n => n.Value,
            PdfArray { Elements.Count: 1 } a => (a.Elements[0] as PdfName)?.Value,
            _ => null,
        };
        var original = image.Stream!.Value;

        MagickImage? decoded = null;
        try
        {
            if (filter == "/DCTDecode")
            {
                decoded = new MagickImage(original, new MagickReadSettings { Format = MagickFormat.Jpeg });
                if (decoded.ColorSpace == ColorSpace.CMYK) return false;
            }
            else if (filter == "/FlateDecode")
            {
                // a PNG predictor left in place shows up as a length mismatch: such images are kept as they are
                if (!image.Stream.TryUncompress()) return false;
                var raw = image.Stream.Value;
                if (raw.Length != width * height * channels) return false;
                decoded = new MagickImage(ToNetpbm(raw, width, height, channels));
            }
            else
            {
                return false;
            }

            var longSide = Math.Max(width, height);
            if (longSide > maxSide)
            {
                var scale = (double)maxSide / longSide;
                decoded.Resize((uint)Math.Max(1, Math.Round(width * scale)), (uint)Math.Max(1, Math.Round(height * scale)));
            }
            decoded.Quality = (uint)quality;
            if (channels == 1) decoded.ColorType = ColorType.Grayscale;
            var jpeg = decoded.ToByteArray(MagickFormat.Jpeg);

            if (jpeg.Length >= original.Length * 0.95)
            {
                if (filter == "/FlateDecode") image.Stream.Value = original; // TryUnfilter replaced it: put it back
                return false;
            }

            image.Stream.Value = jpeg;
            e.SetName("/Filter", "/DCTDecode");
            e.Remove("/DecodeParms");
            e.SetInteger("/Width", (int)decoded.Width);
            e.SetInteger("/Height", (int)decoded.Height);
            e.SetInteger("/Length", jpeg.Length);
            return true;
        }
        catch (MagickException)
        {
            return false; // keep the image as it is
        }
        finally
        {
            decoded?.Dispose();
        }
    }

    /// <summary>Wraps raw 8-bit pixels as PPM (RGB) / PGM (gray) so Magick.NET can read them.</summary>
    static byte[] ToNetpbm(byte[] raw, int width, int height, int channels)
    {
        var header = System.Text.Encoding.ASCII.GetBytes($"{(channels == 3 ? "P6" : "P5")}\n{width} {height}\n255\n");
        return [.. header, .. raw];
    }

    static int Channels(PdfDictionary.DictionaryElements e)
    {
        var cs = e["/ColorSpace"];
        if (cs is PdfReference r) cs = r.Value;
        return cs switch
        {
            PdfName { Value: "/DeviceRGB" or "/CalRGB" } => 3,
            PdfName { Value: "/DeviceGray" or "/CalGray" } => 1,
            PdfArray { Elements.Count: >= 2 } a when (a.Elements[0] as PdfName)?.Value == "/ICCBased" => IccChannels(a.Elements[1]),
            PdfArray { Elements.Count: >= 1 } a when (a.Elements[0] as PdfName)?.Value is "/CalRGB" => 3,
            PdfArray { Elements.Count: >= 1 } a when (a.Elements[0] as PdfName)?.Value is "/CalGray" => 1,
            _ => 0,
        };
    }

    static int IccChannels(PdfItem item)
    {
        var dict = (item as PdfReference)?.Value as PdfDictionary ?? item as PdfDictionary;
        return dict?.Elements.GetInteger("/N") ?? 0;
    }
}
