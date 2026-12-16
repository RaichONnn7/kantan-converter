using KantanConverter.Core.Conversion;
using KantanConverter.Core.Formats;
using KantanConverter.Core.Media;
using KantanConverter.Core.Output;
using KantanConverter.Core.Resources;

namespace KantanConverter.Core.Converters.Media;

/// <summary>Options for <see cref="MediaConverter"/>.</summary>
public sealed record MediaOptions : ConverterOptions
{
    public int Mp3BitrateKbps { get; init; } = 192;

    /// <summary>Used when M4A audio has to be encoded (source is not AAC).</summary>
    public int AacBitrateKbps { get; init; } = 192;

    /// <summary>Video → GIF: maximum width (smaller videos keep their width).</summary>
    public int GifWidth { get; init; } = 480;

    public int GifFps { get; init; } = 10;

    /// <summary>Animated GIF → MP4 video bitrate.</summary>
    public int Mp4BitrateKbps { get; init; } = 2000;
}

/// <summary>The conversions done with ffmpeg.exe.</summary>
public enum MediaRecipe
{
    VideoToMp3,
    VideoToM4a,
    VideoToGif,
    AudioToMp3,
    AudioToWav,
    AudioToM4a,
    GifToMp4,
}

/// <summary>
/// One ffmpeg conversion (one input → one output). Uses only LGPL encoders: libmp3lame, the native aac encoder,
/// pcm, gif and h264_mf (Windows Media Foundation) — never x264.
/// </summary>
public sealed class MediaConverter : IConverter
{
    static readonly IReadOnlySet<FileKind> VideoKind = new HashSet<FileKind> { FileKind.Video };
    static readonly IReadOnlySet<FileKind> AudioKind = new HashSet<FileKind> { FileKind.Audio };
    static readonly IReadOnlySet<FileKind> ImageKind = new HashSet<FileKind> { FileKind.Image };

    readonly FFmpegTool _tool;

    public MediaConverter(MediaRecipe recipe, FFmpegTool tool)
    {
        Recipe = recipe;
        _tool = tool;
    }

    public static IEnumerable<MediaConverter> CreateAll(FFmpegTool tool) =>
        Enum.GetValues<MediaRecipe>().Select(r => new MediaConverter(r, tool));

    public MediaRecipe Recipe { get; }

    public string Id => Recipe switch
    {
        MediaRecipe.VideoToMp3 => "video-to-mp3",
        MediaRecipe.VideoToM4a => "video-to-m4a",
        MediaRecipe.VideoToGif => "video-to-gif",
        MediaRecipe.AudioToMp3 => "audio-to-mp3",
        MediaRecipe.AudioToWav => "audio-to-wav",
        MediaRecipe.AudioToM4a => "audio-to-m4a",
        _ => "gif-to-mp4",
    };

    public string DisplayName => Recipe switch
    {
        MediaRecipe.VideoToMp3 or MediaRecipe.VideoToM4a => Messages.Format("Converter_VideoToAudio", FormatIds.ToLabel(OutputFormat)),
        MediaRecipe.VideoToGif => Messages.Get("Converter_VideoToGif"),
        MediaRecipe.GifToMp4 => Messages.Get("Converter_GifToMp4"),
        _ => Messages.Format("Converter_ImageTo", FormatIds.ToLabel(OutputFormat)),
    };

    public IReadOnlySet<FileKind> InputKinds => Recipe switch
    {
        MediaRecipe.VideoToMp3 or MediaRecipe.VideoToM4a or MediaRecipe.VideoToGif => VideoKind,
        MediaRecipe.GifToMp4 => ImageKind,
        _ => AudioKind,
    };

    public string OutputFormat => Recipe switch
    {
        MediaRecipe.VideoToMp3 or MediaRecipe.AudioToMp3 => FormatIds.Mp3,
        MediaRecipe.VideoToM4a or MediaRecipe.AudioToM4a => FormatIds.M4a,
        MediaRecipe.AudioToWav => FormatIds.Wav,
        MediaRecipe.VideoToGif => FormatIds.Gif,
        _ => FormatIds.Mp4,
    };

    public OutputMode Mode => OutputMode.Individual;
    public ConverterResource Resource => ConverterResource.FFmpeg;

    /// <summary>Encoders this recipe needs beyond the ones every ffmpeg build has.</summary>
    string[] RequiredEncoders => Recipe switch
    {
        MediaRecipe.VideoToMp3 or MediaRecipe.AudioToMp3 => ["libmp3lame"],
        MediaRecipe.GifToMp4 => ["h264_mf"],
        _ => [],
    };

    public string? UnavailableReason => _tool.GetUnavailableReason(RequiredEncoders);

    public bool CanAccept(DetectedFormat format) => Recipe switch
    {
        MediaRecipe.GifToMp4 => format.Format == FormatIds.Gif && format.IsAnimated,
        _ => InputKinds.Contains(format.Kind) && format.Format != OutputFormat,
    };

    public ConverterOptions CreateDefaultOptions() => new MediaOptions();

    public async Task<ConversionResult> ConvertAsync(ConversionRequest request, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        if (request.Inputs.Count != 1)
            throw new ArgumentException("Individual converters take exactly one input.", nameof(request));
        var input = request.Inputs[0];
        var options = request.Options as MediaOptions ?? new MediaOptions();
        var fileName = Path.GetFileName(input.Path);

        if (UnavailableReason is { } reason) throw new ConversionException(reason);
        if (!CanAccept(input.Format)) throw new ConversionException(Messages.Format("Error_UnsupportedInput", fileName));
        if (!File.Exists(input.Path)) throw new ConversionException(Messages.Format("Error_InputNotFound", input.Path));

        progress?.Report(0);
        var info = await FFmpegRunner.ProbeAsync(_tool, input.Path, cancellationToken);
        if (NeedsAudio && !info.HasAudio) throw new ConversionException(Messages.Format("Error_NoAudio", fileName));
        if (NeedsVideo && !info.HasVideo) throw new ConversionException(Messages.Format("Error_NoVideo", fileName));

        var warnings = new List<string>();
        if (Recipe == MediaRecipe.VideoToM4a && !IsAac(info))
            warnings.Add(Messages.Format("Warning_M4aReencoded", fileName, info.AudioCodec!));

        var outputPath = await SafeFileWriter.WriteAsync(
            request.PathResolver, input.Path, FormatIds.ToExtension(OutputFormat), request.OutputDirectory,
            (temp, ct) => FFmpegRunner.ConvertAsync(_tool, BuildArgs(input.Path, temp, info, options), fileName, info.Duration, progress, ct),
            cancellationToken);

        progress?.Report(1);
        return new ConversionResult([outputPath], warnings);
    }

    bool NeedsAudio => InputKinds == AudioKind || Recipe is MediaRecipe.VideoToMp3 or MediaRecipe.VideoToM4a;
    bool NeedsVideo => Recipe is MediaRecipe.VideoToGif or MediaRecipe.GifToMp4;

    static bool IsAac(MediaInfo info) => info.AudioCodec == "aac";

    /// <summary>
    /// ffmpeg arguments after the global ones. The output is a temp name without a meaningful extension,
    /// so the container is always given with -f; -n makes ffmpeg refuse to overwrite anything.
    /// </summary>
    public IReadOnlyList<string> BuildArgs(string input, string output, MediaInfo info, MediaOptions options)
    {
        List<string> args = ["-n", "-i", input, "-map_metadata", "0"];
        switch (Recipe)
        {
            case MediaRecipe.VideoToMp3:
            case MediaRecipe.AudioToMp3:
                args.AddRange(["-vn", "-c:a", "libmp3lame", "-b:a", $"{options.Mp3BitrateKbps}k", "-f", "mp3"]);
                break;
            case MediaRecipe.VideoToM4a:
            case MediaRecipe.AudioToM4a:
                args.Add("-vn");
                args.AddRange(IsAac(info) ? ["-c:a", "copy"] : ["-c:a", "aac", "-b:a", $"{options.AacBitrateKbps}k"]);
                args.AddRange(["-f", "ipod"]);
                break;
            case MediaRecipe.AudioToWav:
                args.AddRange(["-vn", "-c:a", "pcm_s16le", "-f", "wav"]);
                break;
            case MediaRecipe.VideoToGif:
                args.AddRange(["-an", "-vf",
                    $"fps={options.GifFps},scale='min({options.GifWidth},iw)':-1:flags=lanczos,split[a][b];[a]palettegen[p];[b][p]paletteuse",
                    "-loop", "0", "-f", "gif"]);
                break;
            case MediaRecipe.GifToMp4:
                // H.264 in yuv420p needs even width and height
                args.AddRange(["-an", "-vf", "scale=trunc(iw/2)*2:trunc(ih/2)*2,format=yuv420p",
                    "-c:v", "h264_mf", "-b:v", $"{options.Mp4BitrateKbps}k", "-movflags", "+faststart", "-f", "mp4"]);
                break;
        }
        args.Add(output);
        return args;
    }
}
