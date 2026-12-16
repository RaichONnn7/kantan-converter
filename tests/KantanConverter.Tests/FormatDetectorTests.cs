using System.Text;
using ImageMagick;
using KantanConverter.Core.Formats;

namespace KantanConverter.Tests;

public class FormatDetectorTests
{
    static byte[] B(params object[] parts)
    {
        var bytes = new List<byte>();
        foreach (var p in parts)
        {
            switch (p)
            {
                case string s: bytes.AddRange(Encoding.ASCII.GetBytes(s)); break;
                case byte[] b: bytes.AddRange(b); break;
                case int i: bytes.Add((byte)i); break;
            }
        }
        return [.. bytes, .. new byte[32]]; // pad so length checks pass
    }

    static byte[] Ftyp(string major, params string[] compatible)
    {
        var size = 16 + 4 * compatible.Length;
        return B(new byte[] { 0, 0, 0, (byte)size }, "ftyp", major, new byte[4], string.Concat(compatible));
    }

    static byte[] Bmp() =>
        B("BM", new byte[4], new byte[4] /* reserved */, new byte[4], new byte[] { 40, 0, 0, 0 } /* BITMAPINFOHEADER */);

    public static TheoryData<byte[], FileKind, string> Cases => new()
    {
        { B(0x89, "PNG", 0x0D, 0x0A, 0x1A, 0x0A), FileKind.Image, FormatIds.Png },
        { B(0xFF, 0xD8, 0xFF, 0xE0), FileKind.Image, FormatIds.Jpeg },
        { B("GIF89a"), FileKind.Image, FormatIds.Gif },
        { B("GIF87a"), FileKind.Image, FormatIds.Gif },
        { Bmp(), FileKind.Image, FormatIds.Bmp },
        { B("RIFF", new byte[4], "WEBP"), FileKind.Image, FormatIds.WebP },
        { Ftyp("heic", "mif1", "heic"), FileKind.Image, FormatIds.Heic },
        { Ftyp("mif1", "mif1", "heic"), FileKind.Image, FormatIds.Heic },
        { B("%PDF-1.7"), FileKind.Pdf, FormatIds.Pdf },
        { B("\r\n\r\n%PDF-1.4"), FileKind.Pdf, FormatIds.Pdf },
        { Ftyp("isom", "isom", "mp41"), FileKind.Video, FormatIds.Mp4 },
        { Ftyp("qt  ", "qt  "), FileKind.Video, FormatIds.Mov },
        { B(0x1A, 0x45, 0xDF, 0xA3, "....webm"), FileKind.Video, FormatIds.WebM },
        { B(0x1A, 0x45, 0xDF, 0xA3, "....matroska"), FileKind.Video, FormatIds.Mkv },
        { B("RIFF", new byte[4], "AVI "), FileKind.Video, FormatIds.Avi },
        { B("ID3", 4, 0), FileKind.Audio, FormatIds.Mp3 },
        { B(0xFF, 0xFB, 0x90, 0x64), FileKind.Audio, FormatIds.Mp3 },
        { B("RIFF", new byte[4], "WAVE"), FileKind.Audio, FormatIds.Wav },
        { Ftyp("M4A ", "M4A ", "mp42", "isom"), FileKind.Audio, FormatIds.M4a },
        { B("fLaC"), FileKind.Audio, FormatIds.Flac },
        { B("OggS"), FileKind.Audio, FormatIds.Ogg },
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public void Detects_by_leading_bytes(byte[] header, FileKind kind, string format)
    {
        Assert.Equal(new DetectedFormat(kind, format), FormatDetector.Detect(header));
    }

    public static TheoryData<byte[]> UnknownCases => new()
    {
        Array.Empty<byte>(),
        new byte[] { 0x89, 0x50 },                       // truncated PNG
        Encoding.ASCII.GetBytes("BMW is a car brand, this is a text file."),
        Encoding.ASCII.GetBytes("hello world, plain text"),
        Ftyp("avif", "mif1", "avif"),                    // AVIF is not supported
    };

    [Theory]
    [MemberData(nameof(UnknownCases))]
    public void Unrecognized_data_is_unknown(byte[] header)
    {
        Assert.Equal(DetectedFormat.Unknown, FormatDetector.Detect(header));
    }

    [Fact]
    public async Task Ignores_the_file_extension()
    {
        using var dir = new TempDir();
        var path = Samples.CreateImage(dir, "really-a-png.jpg", MagickFormat.Png);

        var result = await FormatDetector.DetectAsync(path, TestContext.Current.CancellationToken);

        Assert.Equal(new DetectedFormat(FileKind.Image, FormatIds.Png), result);
    }

    [Fact]
    public async Task Empty_and_missing_files_are_unknown()
    {
        using var dir = new TempDir();
        var empty = dir.File("empty.png");
        File.WriteAllBytes(empty, []);
        var ct = TestContext.Current.CancellationToken;

        Assert.Equal(DetectedFormat.Unknown, await FormatDetector.DetectAsync(empty, ct));
        Assert.Equal(DetectedFormat.Unknown, await FormatDetector.DetectAsync(dir.File("missing.png"), ct));
    }
}
