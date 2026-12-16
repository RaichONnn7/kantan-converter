using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using KantanConverter.Core.Conversion;
using KantanConverter.Core.Resources;

namespace KantanConverter.Core.Media;

/// <summary>What ffmpeg reports about an input file.</summary>
/// <param name="Duration">Null when unknown (e.g. "Duration: N/A").</param>
/// <param name="AudioCodec">Codec of the first audio stream, e.g. "aac"; null when there is no audio.</param>
/// <param name="HasVideo">True when there is a video stream that is not just cover art.</param>
public sealed record MediaInfo(TimeSpan? Duration, string? AudioCodec, bool HasVideo)
{
    public bool HasAudio => AudioCodec is not null;
}

/// <summary>Runs ffmpeg.exe as a child process: probing, conversion with progress, cancellation.</summary>
public static partial class FFmpegRunner
{
    const int ErrorTailLines = 6;

    /// <summary>Reads stream info from <c>ffmpeg -i input</c> (stderr). Throws a localized error if ffmpeg cannot read the file.</summary>
    public static async Task<MediaInfo> ProbeAsync(FFmpegTool tool, string input, CancellationToken cancellationToken)
    {
        var (_, stderr) = await RunAsync(tool, ["-hide_banner", "-nostdin", "-i", input], null, null, cancellationToken);
        var info = ParseProbe(stderr);
        if (info is null)
            throw new ConversionException(Messages.Format("Error_MediaRead", Path.GetFileName(input)));
        return info;
    }

    /// <summary>Parses the stream listing ffmpeg prints for an input. Null when no stream was found.</summary>
    public static MediaInfo? ParseProbe(string stderr)
    {
        TimeSpan? duration = null;
        var d = DurationRegex().Match(stderr);
        if (d.Success) duration = ParseClock(d.Groups[1].Value);

        string? audio = null;
        var hasVideo = false;
        var anyStream = false;
        foreach (Match m in StreamRegex().Matches(stderr))
        {
            anyStream = true;
            var type = m.Groups[1].Value;
            var codec = m.Groups[2].Value;
            var rest = m.Groups[3].Value;
            if (type == "Audio") audio ??= codec;
            // album art in mp3 / m4a shows up as a video stream marked "(attached pic)"
            else if (type == "Video" && !rest.Contains("(attached pic)", StringComparison.Ordinal)) hasVideo = true;
        }
        return anyStream ? new MediaInfo(duration, audio, hasVideo) : null;
    }

    /// <summary>
    /// Runs a conversion. <paramref name="args"/> must not include progress options; they are added here.
    /// Throws a localized <see cref="ConversionException"/> when ffmpeg fails.
    /// </summary>
    public static async Task ConvertAsync(FFmpegTool tool, IReadOnlyList<string> args, string inputName, TimeSpan? duration,
        IProgress<double>? progress, CancellationToken cancellationToken)
    {
        List<string> full = ["-hide_banner", "-nostats", "-loglevel", "error", "-progress", "pipe:1", .. args];
        void OnLine(string line)
        {
            if (progress is null || duration is not { TotalSeconds: > 0 } total) return;
            var p = ParseProgressLine(line);
            if (p is { } position) progress.Report(Math.Clamp(position.TotalSeconds / total.TotalSeconds, 0, 1));
        }

        var (exitCode, stderr) = await RunAsync(tool, full, OnLine, progress, cancellationToken);
        if (exitCode != 0)
            throw new ConversionException(Messages.Format("Error_FFmpegFailed", inputName, Tail(stderr)));
    }

    /// <summary>Position from a "-progress" line ("out_time_us=1234567"), or null for other lines.</summary>
    public static TimeSpan? ParseProgressLine(string line)
    {
        // out_time_ms is in microseconds too (long-standing ffmpeg quirk); prefer out_time_us when present
        foreach (var key in (string[])["out_time_us=", "out_time_ms="])
        {
            if (line.StartsWith(key, StringComparison.Ordinal)
                && long.TryParse(line.AsSpan(key.Length), NumberStyles.Integer, CultureInfo.InvariantCulture, out var us) && us >= 0)
                return TimeSpan.FromMicroseconds(us);
        }
        return null;
    }

    /// <summary>"HH:MM:SS.ff" where hours may exceed 24.</summary>
    static TimeSpan? ParseClock(string text)
    {
        var parts = text.Split(':');
        return parts.Length == 3
            && int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var h)
            && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var m)
            && double.TryParse(parts[2], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var s)
            ? TimeSpan.FromHours(h) + TimeSpan.FromMinutes(m) + TimeSpan.FromSeconds(s)
            : null;
    }

    static string Tail(string stderr)
    {
        var lines = stderr.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return string.Join(" / ", lines.TakeLast(ErrorTailLines));
    }

    static async Task<(int ExitCode, string Stderr)> RunAsync(FFmpegTool tool, IEnumerable<string> args,
        Action<string>? onStdoutLine, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        var info = new ProcessStartInfo(tool.Path)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var a in args) info.ArgumentList.Add(a);

        Process process;
        try
        {
            process = Process.Start(info) ?? throw new InvalidOperationException();
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            throw new ConversionException(Messages.Get("FFmpeg_Broken"), e);
        }

        using (process)
        {
            var stderr = new StringBuilder();
            var stderrTask = Task.Run(async () =>
            {
                string? line;
                while ((line = await process.StandardError.ReadLineAsync()) is not null)
                    lock (stderr) stderr.AppendLine(line);
            }, CancellationToken.None);
            var stdoutTask = Task.Run(async () =>
            {
                string? line;
                while ((line = await process.StandardOutput.ReadLineAsync()) is not null) onStdoutLine?.Invoke(line);
            }, CancellationToken.None);

            using (cancellationToken.Register(() => Stop(process)))
            {
                await process.WaitForExitAsync(CancellationToken.None);
                await Task.WhenAll(stderrTask, stdoutTask);
            }
            cancellationToken.ThrowIfCancellationRequested();
            if (process.ExitCode == 0) progress?.Report(1);
            lock (stderr) return (process.ExitCode, stderr.ToString());
        }
    }

    /// <summary>Asks ffmpeg to quit ("q"), then kills it if it doesn't within a few seconds.</summary>
    static void Stop(Process process)
    {
        try
        {
            if (process.HasExited) return;
            process.StandardInput.Write('q');
            process.StandardInput.Flush();
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or ObjectDisposedException)
        {
            // stdin already closed: fall through to kill
        }
        _ = Task.Run(async () =>
        {
            await Task.Delay(3000);
            try
            {
                if (!process.HasExited) process.Kill(entireProcessTree: true);
            }
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        });
    }

    [GeneratedRegex(@"Duration:\s*(\d+:\d{2}:\d{2}(?:\.\d+)?)")]
    private static partial Regex DurationRegex();

    [GeneratedRegex(@"Stream #\d+:\d+[^:]*:\s*(Video|Audio):\s*([A-Za-z0-9_]+)([^\r\n]*)")]
    private static partial Regex StreamRegex();
}
