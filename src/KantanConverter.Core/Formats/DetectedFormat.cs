namespace KantanConverter.Core.Formats;

/// <summary>Result of format detection: the category and the concrete format id (see <see cref="FormatIds"/>).</summary>
/// <param name="IsAnimated">GIF only: true when it has more than one frame.</param>
public sealed record DetectedFormat(FileKind Kind, string Format, bool IsAnimated = false)
{
    public static readonly DetectedFormat Unknown = new(FileKind.Unknown, FormatIds.Unknown);
}

/// <summary>Concrete format ids. Lower-case, used as identifiers (not file extensions).</summary>
public static class FormatIds
{
    public const string Unknown = "unknown";

    public const string Png = "png";
    public const string Jpeg = "jpeg";
    public const string Bmp = "bmp";
    public const string WebP = "webp";
    public const string Heic = "heic";
    public const string Gif = "gif";

    public const string Pdf = "pdf";

    public const string Mp4 = "mp4";
    public const string Mov = "mov";
    public const string Mkv = "mkv";
    public const string WebM = "webm";
    public const string Avi = "avi";

    public const string Mp3 = "mp3";
    public const string Wav = "wav";
    public const string M4a = "m4a";
    public const string Flac = "flac";
    public const string Ogg = "ogg";

    /// <summary>File extension (with dot) used when writing this format.</summary>
    public static string ToExtension(string format) => format switch
    {
        Jpeg => ".jpg",
        _ => "." + format,
    };

    /// <summary>Short label shown to users, e.g. "JPG".</summary>
    public static string ToLabel(string format) => format switch
    {
        Jpeg => "JPG",
        WebP => "WebP",
        _ => format.ToUpperInvariant(),
    };
}
