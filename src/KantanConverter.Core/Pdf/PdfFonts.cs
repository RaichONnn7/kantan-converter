using System.Buffers.Binary;
using PdfSharp.Drawing;
using PdfSharp.Fonts;
using PdfSharp.Pdf;

namespace KantanConverter.Core.Pdf;

/// <summary>
/// Fonts for text drawn into PDFs (page numbers, watermarks). Uses a Japanese system font so Japanese text works;
/// only the glyphs used are embedded (subset, Unicode encoding).
/// PDFsharp cannot read .ttc collections, so the first font of the collection is extracted into a plain .ttf.
/// </summary>
public static class PdfFonts
{
    public const string FamilyName = "KantanJapanese";

    /// <summary>Tried in order; all ship with Japanese Windows 10/11.</summary>
    static readonly string[] Candidates = ["YuGothM.ttc", "YuGothR.ttc", "meiryo.ttc", "msgothic.ttc"];

    static readonly Lazy<byte[]?> FontData = new(LoadFont);
    static readonly object InitLock = new();
    static bool _initialized;

    /// <summary>True when a Japanese font was found on this PC.</summary>
    public static bool IsAvailable => FontData.Value is not null;

    /// <summary>A font for drawing; registers the resolver on first use.</summary>
    /// <exception cref="InvalidOperationException">No Japanese system font was found.</exception>
    public static XFont Create(double size, XFontStyleEx style = XFontStyleEx.Regular)
    {
        EnsureResolver();
        if (!IsAvailable) throw new InvalidOperationException("No Japanese font found.");
        return new XFont(FamilyName, size, style, new XPdfFontOptions(PdfFontEncoding.Unicode));
    }

    static void EnsureResolver()
    {
        lock (InitLock)
        {
            if (_initialized) return;
            // PDFsharp allows setting the resolver once per process
            GlobalFontSettings.FontResolver ??= new Resolver();
            _initialized = true;
        }
    }

    static byte[]? LoadFont()
    {
        var fontsDir = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
        foreach (var name in Candidates)
        {
            var path = Path.Combine(fontsDir, name);
            if (!File.Exists(path)) continue;
            try
            {
                return ExtractFromCollection(File.ReadAllBytes(path), 0);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentOutOfRangeException)
            {
                // try the next one
            }
        }
        return null;
    }

    /// <summary>
    /// Builds a standalone .ttf from font <paramref name="index"/> of a TrueType collection (.ttc).
    /// A plain .ttf/.otf is returned unchanged.
    /// </summary>
    public static byte[] ExtractFromCollection(byte[] data, int index)
    {
        if (data.Length < 12) throw new InvalidDataException("Font file too short.");
        if (!data.AsSpan(0, 4).SequenceEqual("ttcf"u8)) return data;

        var numFonts = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(8));
        if (index < 0 || index >= numFonts) throw new ArgumentOutOfRangeException(nameof(index));
        var tableDir = (int)BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(12 + 4 * index));
        var numTables = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(tableDir + 4));

        var headerSize = 12 + 16 * numTables;
        var records = new (int Record, int Offset, int Length)[numTables];
        var total = headerSize;
        for (var i = 0; i < numTables; i++)
        {
            var rec = tableDir + 12 + 16 * i;
            var offset = (int)BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(rec + 8));
            var length = (int)BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(rec + 12));
            if (offset < 0 || length < 0 || offset + length > data.Length) throw new InvalidDataException("Bad table record.");
            records[i] = (rec, offset, length);
            total += (length + 3) & ~3;
        }

        var output = new byte[total];
        data.AsSpan(tableDir, headerSize).CopyTo(output); // offset table + records, offsets fixed below
        var position = headerSize;
        for (var i = 0; i < numTables; i++)
        {
            var (_, offset, length) = records[i];
            data.AsSpan(offset, length).CopyTo(output.AsSpan(position));
            BinaryPrimitives.WriteUInt32BigEndian(output.AsSpan(12 + 16 * i + 8), (uint)position);
            position += (length + 3) & ~3;
        }
        return output;
    }

    sealed class Resolver : IFontResolver
    {
        public FontResolverInfo? ResolveTypeface(string familyName, bool bold, bool italic) =>
            familyName == FamilyName
                ? new FontResolverInfo(FamilyName, bold, italic) // bold / italic are simulated
                : null;

        public byte[]? GetFont(string faceName) => faceName == FamilyName ? FontData.Value : null;
    }
}
