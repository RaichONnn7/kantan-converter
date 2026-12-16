using System.Buffers.Binary;
using System.Text;

namespace KantanConverter.Core.Formats;

/// <summary>
/// Detects a file's format from its leading bytes, never from its extension.
/// </summary>
public static class FormatDetector
{
    /// <summary>Bytes read from the start of the file. PDF allows its header anywhere in the first 1024 bytes.</summary>
    public const int HeaderSize = 1024;

    static readonly HashSet<string> HeicBrands = ["heic", "heix", "heim", "heis", "hevc", "hevx", "mif1", "msf1"];
    static readonly HashSet<string> AvifBrands = ["avif", "avis"];
    static readonly HashSet<string> AudioMp4Brands = ["M4A ", "M4B ", "M4P ", "F4A "];

    /// <summary>
    /// Reads the head of <paramref name="path"/> and detects its format.
    /// Missing, unreadable or empty files give <see cref="DetectedFormat.Unknown"/>.
    /// </summary>
    public static async Task<DetectedFormat> DetectAsync(string path, CancellationToken cancellationToken = default)
    {
        var buffer = new byte[HeaderSize];
        try
        {
            await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete, bufferSize: 4096, useAsync: true);
            var read = await stream.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, cancellationToken);
            var format = Detect(buffer.AsSpan(0, read));
            if (format.Format == FormatIds.Gif)
            {
                stream.Position = 0;
                format = format with { IsAnimated = await Task.Run(() => GifInspector.HasMultipleFrames(stream), cancellationToken) };
            }
            return format;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return DetectedFormat.Unknown;
        }
    }

    /// <summary>Detects the format from the first bytes of a file.</summary>
    public static DetectedFormat Detect(ReadOnlySpan<byte> h)
    {
        // --- images ---
        if (StartsWith(h, [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A])) return new(FileKind.Image, FormatIds.Png);
        if (StartsWith(h, [0xFF, 0xD8, 0xFF])) return new(FileKind.Image, FormatIds.Jpeg);
        if (StartsWith(h, "GIF87a"u8) || StartsWith(h, "GIF89a"u8)) return new(FileKind.Image, FormatIds.Gif);
        if (IsBmp(h)) return new(FileKind.Image, FormatIds.Bmp);

        // --- RIFF containers: WebP / WAV / AVI ---
        if (h.Length >= 12 && StartsWith(h, "RIFF"u8))
        {
            var form = h.Slice(8, 4);
            if (form.SequenceEqual("WEBP"u8)) return new(FileKind.Image, FormatIds.WebP);
            if (form.SequenceEqual("WAVE"u8)) return new(FileKind.Audio, FormatIds.Wav);
            if (form.SequenceEqual("AVI "u8)) return new(FileKind.Video, FormatIds.Avi);
        }

        // --- ISO base media (ftyp box): HEIC / M4A / MOV / MP4 ---
        if (h.Length >= 12 && h.Slice(4, 4).SequenceEqual("ftyp"u8)) return DetectFtyp(h);

        // --- other audio / video ---
        if (StartsWith(h, [0x1A, 0x45, 0xDF, 0xA3]))
            return new(FileKind.Video, h.IndexOf("webm"u8) >= 0 ? FormatIds.WebM : FormatIds.Mkv);
        if (StartsWith(h, "fLaC"u8)) return new(FileKind.Audio, FormatIds.Flac);
        if (StartsWith(h, "OggS"u8)) return new(FileKind.Audio, FormatIds.Ogg);
        if (StartsWith(h, "ID3"u8)) return new(FileKind.Audio, FormatIds.Mp3);

        // --- PDF: "%PDF-" may follow some leading junk within the first 1024 bytes ---
        if (h.IndexOf("%PDF-"u8) >= 0) return new(FileKind.Pdf, FormatIds.Pdf);

        // --- MP3 without ID3 tag: MPEG audio layer III frame header ---
        if (IsMp3Frame(h)) return new(FileKind.Audio, FormatIds.Mp3);

        return DetectedFormat.Unknown;
    }

    static DetectedFormat DetectFtyp(ReadOnlySpan<byte> h)
    {
        var boxSize = (int)Math.Min(BinaryPrimitives.ReadUInt32BigEndian(h), (uint)h.Length);
        var brands = new List<string> { Encoding.ASCII.GetString(h.Slice(8, 4)) };
        // compatible brands start after major brand (4) + minor version (4)
        for (var i = 16; i + 4 <= boxSize; i += 4) brands.Add(Encoding.ASCII.GetString(h.Slice(i, 4)));

        // AVIF also carries "mif1"; it is not a supported input, so check it first.
        if (brands.Exists(AvifBrands.Contains)) return DetectedFormat.Unknown;
        if (brands.Exists(HeicBrands.Contains)) return new(FileKind.Image, FormatIds.Heic);
        if (AudioMp4Brands.Contains(brands[0])) return new(FileKind.Audio, FormatIds.M4a);
        if (brands[0] == "qt  ") return new(FileKind.Video, FormatIds.Mov);
        return new(FileKind.Video, FormatIds.Mp4);
    }

    static bool IsBmp(ReadOnlySpan<byte> h)
    {
        // "BM" alone is too weak (text files may start with it): also require zero reserved fields
        // and a known DIB header size.
        if (h.Length < 18 || h[0] != (byte)'B' || h[1] != (byte)'M') return false;
        if (BinaryPrimitives.ReadUInt32LittleEndian(h.Slice(6, 4)) != 0) return false;
        var dibSize = BinaryPrimitives.ReadUInt32LittleEndian(h.Slice(14, 4));
        return dibSize is 12 or 40 or 52 or 56 or 64 or 108 or 124;
    }

    static bool IsMp3Frame(ReadOnlySpan<byte> h)
    {
        if (h.Length < 4 || h[0] != 0xFF || (h[1] & 0xE0) != 0xE0) return false;
        var version = (h[1] >> 3) & 0b11;   // 01 = reserved
        var layer = (h[1] >> 1) & 0b11;     // 01 = layer III
        var bitrate = h[2] >> 4;            // 0000 = free, 1111 = bad
        var sampleRate = (h[2] >> 2) & 0b11; // 11 = reserved
        return version != 0b01 && layer == 0b01 && bitrate is not (0 or 0xF) && sampleRate != 0b11;
    }

    static bool StartsWith(ReadOnlySpan<byte> h, ReadOnlySpan<byte> prefix) => h.StartsWith(prefix);
}
