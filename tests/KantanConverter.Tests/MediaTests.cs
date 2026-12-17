using System.Diagnostics;
using ImageMagick;
using KantanConverter.Core.Conversion;
using KantanConverter.Core.Converters.Media;
using KantanConverter.Core.Formats;
using KantanConverter.Core.Media;
using KantanConverter.Core.Output;

namespace KantanConverter.Tests;

/// <summary>The ffmpeg.exe placed in the repository's tools\ffmpeg (null when absent: those tests are skipped).</summary>
public static class FFmpegSamples
{
    public static readonly FFmpegTool? Tool = Find();

    public const string SkipReason = "tools/ffmpeg/ffmpeg.exe がありません（LGPL 版を手動で置くとテストされます）。";

    static FFmpegTool? Find()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var path = Path.Combine(dir.FullName, "tools", "ffmpeg", "ffmpeg.exe");
            if (File.Exists(path)) return new FFmpegTool(path);
        }
        return null;
    }

    // Fixed samples in tests/samples/media (see the README there). They are files rather than generated with
    // ffmpeg's test sources, because the app's ffmpeg build leaves out the lavfi device and the mpeg4 encoder.
    static readonly string MediaDir = FindMediaDir();

    static string FindMediaDir()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var path = Path.Combine(dir.FullName, "tests", "samples", "media");
            if (Directory.Exists(path)) return path;
        }
        throw new DirectoryNotFoundException("tests/samples/media");
    }

    /// <summary>Copies the sample <paramref name="sample"/> into <paramref name="dir"/> as <paramref name="name"/>.</summary>
    static string Copy(TempDir dir, string sample, string name)
    {
        var path = dir.File(name);
        File.Copy(Path.Combine(MediaDir, sample), path);
        return path;
    }

    /// <summary>320x240 mpeg4 video, 2 s, with an aac (or flac, in mkv) 440 Hz tone; long: 60 s, 160x120.</summary>
    public static string Video(TempDir dir, string name = "clip.mp4", bool long_ = false, string audio = "aac") =>
        Copy(dir, long_ ? "long.mp4" : audio == "flac" ? "clip-flac.mkv" : "clip.mp4", name);

    /// <summary>160x120 mpeg4 video, 1 s, no audio.</summary>
    public static string SilentVideo(TempDir dir) => Copy(dir, "silent.mp4", "silent.mp4");

    /// <summary>2 s 440 Hz tone, 16-bit pcm.</summary>
    public static string Wav(TempDir dir) => Copy(dir, "tone.wav", "tone.wav");
}

public class FFmpegParsingTests
{
    [Fact]
    public void Gpl_and_nonfree_builds_are_refused()
    {
        const string lgpl = "ffmpeg version n7.1\nbuilt with gcc\nconfiguration: --prefix=/ffbuild --enable-version3 --disable-debug\nlibavutil 59\n";
        const string gpl = "ffmpeg version 7.1\nconfiguration: --enable-gpl --enable-libx264\n";
        const string nonfree = "ffmpeg version 7.1\nconfiguration: --enable-nonfree --enable-libfdk-aac\n";

        Assert.False(FFmpegTool.IsGplOrNonFree(lgpl));
        Assert.True(FFmpegTool.IsGplOrNonFree(gpl));
        Assert.True(FFmpegTool.IsGplOrNonFree(nonfree));
    }

    [Fact]
    public void Encoder_list_is_parsed()
    {
        const string output = """
            Encoders:
             V..... = Video
             A..... = Audio
             ------
             V....D gif                  GIF (Graphics Interchange Format)
             V....D h264_mf              H264 via MediaFoundation (codec h264)
             A....D aac                  AAC (Advanced Audio Coding)
             A....D libmp3lame           libmp3lame MP3 (MPEG audio layer 3) (codec mp3)
            """;

        var encoders = FFmpegTool.ParseEncoders(output.Replace("\r", ""));

        Assert.Equal(["aac", "gif", "h264_mf", "libmp3lame"], encoders.Order());
    }

    [Fact]
    public void Missing_ffmpeg_makes_converters_unavailable_with_a_reason()
    {
        var tool = new FFmpegTool(@"C:\nowhere\ffmpeg.exe");
        var converter = new MediaConverter(MediaRecipe.VideoToMp3, tool);

        Assert.Equal(FFmpegStatus.Missing, tool.Status);
        Assert.Contains("ffmpeg.exe", converter.UnavailableReason);
    }

    [Fact]
    public async Task Missing_ffmpeg_fails_with_the_reason()
    {
        using var dir = new TempDir();
        var path = dir.File("a.mp4");
        File.WriteAllBytes(path, [0, 0, 0, 0x18, (byte)'f', (byte)'t', (byte)'y', (byte)'p', (byte)'i', (byte)'s', (byte)'o', (byte)'m']);
        var converter = new MediaConverter(MediaRecipe.VideoToMp3, new FFmpegTool(dir.File("ffmpeg.exe")));
        var input = await Samples.InputAsync(path);

        var e = await Assert.ThrowsAsync<ConversionException>(() => converter.ConvertAsync(
            new ConversionRequest([input], null, new MediaOptions(), new OutputPathResolver()),
            null, TestContext.Current.CancellationToken));

        Assert.Contains("ffmpeg.exe", e.Message);
    }

    [Fact]
    public void Probe_output_is_parsed()
    {
        const string video = """
            Input #0, mov,mp4,m4a,3gp,3g2,mj2, from 'clip.mp4':
              Duration: 01:02:03.50, start: 0.000000, bitrate: 1234 kb/s
              Stream #0:0[0x1](und): Video: h264 (High) (avc1 / 0x31637661), yuv420p, 1920x1080, 30 fps
              Stream #0:1[0x2](eng): Audio: aac (LC) (mp4a / 0x6134706D), 48000 Hz, stereo, fltp, 128 kb/s (default)
            At least one output file must be specified
            """;
        const string mp3WithCover = """
            Input #0, mp3, from 'song.mp3':
              Duration: 00:03:00.00, start: 0.025057, bitrate: 192 kb/s
              Stream #0:0: Audio: mp3 (mp3float), 44100 Hz, stereo, fltp, 192 kb/s
              Stream #0:1: Video: mjpeg (Baseline), yuvj420p(pc), 500x500, 90k tbr (attached pic)
            """;

        var v = FFmpegRunner.ParseProbe(video)!;
        var a = FFmpegRunner.ParseProbe(mp3WithCover)!;

        Assert.Equal(new TimeSpan(0, 1, 2, 3, 500), v.Duration);
        Assert.Equal("aac", v.AudioCodec);
        Assert.True(v.HasVideo);
        Assert.Equal("mp3", a.AudioCodec);
        Assert.False(a.HasVideo); // cover art is not a video
        Assert.Null(FFmpegRunner.ParseProbe("broken.mp4: Invalid data found when processing input"));
    }

    [Theory]
    [InlineData("out_time_us=2500000", 2.5)]
    [InlineData("out_time_ms=1000000", 1.0)]
    [InlineData("frame=12", null)]
    [InlineData("out_time_us=N/A", null)]
    public void Progress_lines_are_parsed(string line, double? seconds)
    {
        Assert.Equal(seconds, FFmpegRunner.ParseProgressLine(line)?.TotalSeconds);
    }

    static readonly FFmpegTool NoTool = new(@"C:\nowhere\ffmpeg.exe");

    [Fact]
    public void M4a_copies_aac_and_encodes_anything_else()
    {
        var converter = new MediaConverter(MediaRecipe.VideoToM4a, NoTool);

        var copy = converter.BuildArgs("in.mp4", "out.tmp", new MediaInfo(null, "aac", true), new MediaOptions());
        var encode = converter.BuildArgs("in.webm", "out.tmp", new MediaInfo(null, "opus", true), new MediaOptions());

        Assert.Contains("copy", copy);
        Assert.Contains("aac", encode);
        Assert.Contains("192k", encode);
        Assert.All((IReadOnlyList<string>[])[copy, encode], args => Assert.Equal(["-f", "ipod", "out.tmp"], args.TakeLast(3)));
    }

    [Fact]
    public void Arguments_use_defaults_from_the_spec_and_never_overwrite()
    {
        var info = new MediaInfo(TimeSpan.FromSeconds(3), "aac", true);
        var mp3 = new MediaConverter(MediaRecipe.VideoToMp3, NoTool).BuildArgs("in", "out", info, new MediaOptions());
        var gif = new MediaConverter(MediaRecipe.VideoToGif, NoTool).BuildArgs("in", "out", info, new MediaOptions());
        var mp4 = new MediaConverter(MediaRecipe.GifToMp4, NoTool).BuildArgs("in", "out", info, new MediaOptions());

        Assert.Equal("-n", mp3[0]);
        Assert.Contains("192k", mp3);
        Assert.Contains("libmp3lame", mp3);
        Assert.Contains(gif, a => a.StartsWith("fps=10,scale='min(480,iw)'", StringComparison.Ordinal));
        Assert.Contains("h264_mf", mp4);
        Assert.DoesNotContain(mp4, a => a.Contains("x264", StringComparison.Ordinal));
    }
}

public class MediaCandidateTests
{
    static readonly ConverterRegistry Registry = ConverterRegistry.CreateDefault(new FFmpegTool(@"C:\nowhere\ffmpeg.exe"));

    static string[] Ids(DetectedFormat format) => Registry.GetFor(format).Select(c => c.Id).Order().ToArray();

    [Fact]
    public void Video_offers_mp3_m4a_and_gif()
    {
        Assert.Equal(["video-to-gif", "video-to-m4a", "video-to-mp3"], Ids(new DetectedFormat(FileKind.Video, FormatIds.WebM)));
    }

    [Fact]
    public void Audio_offers_the_other_audio_formats()
    {
        Assert.Equal(["audio-to-m4a", "audio-to-wav"], Ids(new DetectedFormat(FileKind.Audio, FormatIds.Mp3)));
        Assert.Equal(["audio-to-mp3", "audio-to-wav"], Ids(new DetectedFormat(FileKind.Audio, FormatIds.M4a)));
    }

    [Fact]
    public void Only_animated_gif_offers_mp4()
    {
        Assert.Contains("gif-to-mp4", Ids(new DetectedFormat(FileKind.Image, FormatIds.Gif, IsAnimated: true)));
        Assert.DoesNotContain("gif-to-mp4", Ids(new DetectedFormat(FileKind.Image, FormatIds.Gif)));
        Assert.DoesNotContain("gif-to-mp4", Ids(new DetectedFormat(FileKind.Image, FormatIds.Png)));
    }

    [Fact]
    public async Task Detector_tells_animated_gif_from_still_gif()
    {
        using var dir = new TempDir();
        var animated = await FormatDetector.DetectAsync(Samples.CreateAnimatedGif(dir, "anim.gif"), TestContext.Current.CancellationToken);
        var still = await FormatDetector.DetectAsync(Samples.CreateImage(dir, "still.gif", MagickFormat.Gif), TestContext.Current.CancellationToken);

        Assert.True(animated.IsAnimated);
        Assert.False(still.IsAnimated);
        Assert.Equal(FormatIds.Gif, still.Format);
    }

    [Fact]
    public void Truncated_gif_is_not_animated()
    {
        using var stream = new MemoryStream("GIF89a"u8.ToArray());
        Assert.False(GifInspector.HasMultipleFrames(stream));
    }
}

/// <summary>Real conversions with tools/ffmpeg/ffmpeg.exe; skipped when it is not there.</summary>
public class MediaConverterTests
{
    static CancellationToken Ct => TestContext.Current.CancellationToken;

    static async Task<ConversionResult> Run(MediaRecipe recipe, string input, IProgress<double>? progress = null, CancellationToken? ct = null)
    {
        var converter = new MediaConverter(recipe, FFmpegSamples.Tool!);
        return await converter.ConvertAsync(
            new ConversionRequest([await Samples.InputAsync(input)], null, new MediaOptions(), new OutputPathResolver()),
            progress, ct ?? Ct);
    }

    static void SkipWithoutFFmpeg(params string[] encoders)
    {
        Assert.SkipWhen(FFmpegSamples.Tool is null, FFmpegSamples.SkipReason);
        var missing = encoders.FirstOrDefault(e => !FFmpegSamples.Tool!.Encoders.Contains(e));
        Assert.SkipWhen(missing is not null, $"この ffmpeg.exe には {missing} がありません。");
    }

    [Fact]
    public void Placed_ffmpeg_is_an_lgpl_build()
    {
        SkipWithoutFFmpeg();
        Assert.Equal(FFmpegStatus.Ready, FFmpegSamples.Tool!.Status);
    }

    [Fact]
    public async Task Video_to_mp3_with_progress()
    {
        SkipWithoutFFmpeg("libmp3lame");
        using var dir = new TempDir();
        var video = FFmpegSamples.Video(dir);
        var before = Samples.Hash(video);
        var reports = new List<double>();

        var result = await Run(MediaRecipe.VideoToMp3, video, new SyncProgress(reports.Add));

        var output = Assert.Single(result.OutputPaths);
        Assert.Equal(dir.File("clip.mp3"), output);
        Assert.Equal(new DetectedFormat(FileKind.Audio, FormatIds.Mp3), await FormatDetector.DetectAsync(output, Ct));
        Assert.Equal(1, reports[^1]);
        Assert.Equal(before, Samples.Hash(video));
    }

    [Fact]
    public async Task Video_to_m4a_copies_aac_without_warning()
    {
        SkipWithoutFFmpeg();
        using var dir = new TempDir();

        var result = await Run(MediaRecipe.VideoToM4a, FFmpegSamples.Video(dir));

        Assert.Empty(result.Warnings);
        Assert.Equal(new DetectedFormat(FileKind.Audio, FormatIds.M4a), await FormatDetector.DetectAsync(result.OutputPaths[0], Ct));
    }

    [Fact]
    public async Task Video_to_m4a_encodes_other_audio_with_a_warning()
    {
        SkipWithoutFFmpeg();
        using var dir = new TempDir();
        var mkv = FFmpegSamples.Video(dir, "clip.mkv", audio: "flac");

        var result = await Run(MediaRecipe.VideoToM4a, mkv);

        Assert.Contains("AAC", Assert.Single(result.Warnings));
        Assert.Equal(FormatIds.M4a, (await FormatDetector.DetectAsync(result.OutputPaths[0], Ct)).Format);
    }

    [Fact]
    public async Task Video_to_gif_is_animated()
    {
        SkipWithoutFFmpeg();
        using var dir = new TempDir();

        var result = await Run(MediaRecipe.VideoToGif, FFmpegSamples.Video(dir));

        var detected = await FormatDetector.DetectAsync(result.OutputPaths[0], Ct);
        Assert.True(detected.IsAnimated);
        using var image = new MagickImageCollection(result.OutputPaths[0]);
        Assert.Equal(320u, image[0].Width); // narrower than 480: not enlarged
    }

    [Theory]
    [InlineData(MediaRecipe.AudioToMp3, FormatIds.Mp3)]
    [InlineData(MediaRecipe.AudioToM4a, FormatIds.M4a)]
    public async Task Wav_converts(MediaRecipe recipe, string expected)
    {
        SkipWithoutFFmpeg(recipe == MediaRecipe.AudioToMp3 ? ["libmp3lame"] : []);
        using var dir = new TempDir();

        var result = await Run(recipe, FFmpegSamples.Wav(dir));

        Assert.Equal(expected, (await FormatDetector.DetectAsync(result.OutputPaths[0], Ct)).Format);
    }

    [Fact]
    public async Task M4a_to_wav()
    {
        SkipWithoutFFmpeg();
        using var dir = new TempDir();
        var m4a = (await Run(MediaRecipe.AudioToM4a, FFmpegSamples.Wav(dir))).OutputPaths[0];
        File.Delete(dir.File("tone.wav"));

        var result = await Run(MediaRecipe.AudioToWav, m4a);

        Assert.Equal(dir.File("tone.wav"), result.OutputPaths[0]);
        Assert.Equal(FormatIds.Wav, (await FormatDetector.DetectAsync(result.OutputPaths[0], Ct)).Format);
    }

    [Fact]
    public async Task Animated_gif_to_mp4()
    {
        SkipWithoutFFmpeg("h264_mf");
        using var dir = new TempDir();
        var gif = Samples.CreateAnimatedGif(dir, "anim.gif");

        var result = await Run(MediaRecipe.GifToMp4, gif);

        Assert.Equal(new DetectedFormat(FileKind.Video, FormatIds.Mp4), await FormatDetector.DetectAsync(result.OutputPaths[0], Ct));
    }

    [Fact]
    public async Task Video_without_audio_gives_a_clear_error()
    {
        SkipWithoutFFmpeg("libmp3lame");
        using var dir = new TempDir();

        var e = await Assert.ThrowsAsync<ConversionException>(() => Run(MediaRecipe.VideoToMp3, FFmpegSamples.SilentVideo(dir)));

        Assert.Contains("音声", e.Message);
        Assert.Equal(["silent.mp4"], Directory.GetFiles(dir.Path).Select(Path.GetFileName));
    }

    [Fact]
    public async Task Broken_video_gives_a_clear_error()
    {
        SkipWithoutFFmpeg();
        using var dir = new TempDir();
        var path = dir.File("broken.mp4");
        File.WriteAllBytes(path, [0, 0, 0, 0x18, (byte)'f', (byte)'t', (byte)'y', (byte)'p', (byte)'i', (byte)'s', (byte)'o', (byte)'m', 1, 2, 3]);

        var e = await Assert.ThrowsAsync<ConversionException>(() => Run(MediaRecipe.VideoToGif, path));

        Assert.Contains("broken.mp4", e.Message);
    }

    [Fact]
    public async Task Cancel_stops_ffmpeg_and_leaves_no_file()
    {
        SkipWithoutFFmpeg();
        using var dir = new TempDir();
        var video = FFmpegSamples.Video(dir, "long.mp4", long_: true);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        cts.CancelAfter(TimeSpan.FromMilliseconds(500));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Run(MediaRecipe.VideoToGif, video, ct: cts.Token));

        Assert.Equal(["long.mp4"], Directory.GetFiles(dir.Path).Select(Path.GetFileName));
    }

    /// <summary>IProgress that reports on the calling thread (Progress&lt;T&gt; posts asynchronously).</summary>
    sealed class SyncProgress(Action<double> report) : IProgress<double>
    {
        public void Report(double value)
        {
            lock (this) report(value);
        }
    }
}
