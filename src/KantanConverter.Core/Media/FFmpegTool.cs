using System.Diagnostics;
using KantanConverter.Core.Resources;

namespace KantanConverter.Core.Media;

/// <summary>State of the ffmpeg.exe the app would use.</summary>
public enum FFmpegStatus
{
    Ready,
    Missing,
    /// <summary>Built with --enable-gpl or --enable-nonfree: not allowed (see CLAUDE.md license rules).</summary>
    NotLgpl,
    /// <summary>Exists but did not start or answer.</summary>
    Broken,
}

/// <summary>
/// Locates tools\ffmpeg\ffmpeg.exe next to the app, checks once that it is an LGPL build and which encoders it has.
/// The check runs on first use and is cached; thread-safe.
/// </summary>
public sealed class FFmpegTool
{
    readonly object _lock = new();
    (FFmpegStatus Status, IReadOnlySet<string> Encoders)? _probe;

    public FFmpegTool(string path) => Path = path;

    /// <summary>tools\ffmpeg\ffmpeg.exe under the app folder.</summary>
    public static string DefaultPath => System.IO.Path.Combine(AppContext.BaseDirectory, "tools", "ffmpeg", "ffmpeg.exe");

    public static FFmpegTool Default { get; } = new(DefaultPath);

    public string Path { get; }
    public FFmpegStatus Status => Current.Status;
    public IReadOnlySet<string> Encoders => Current.Encoders;

    /// <summary>Checked once; checked again only if ffmpeg.exe was missing and has been placed since.</summary>
    (FFmpegStatus Status, IReadOnlySet<string> Encoders) Current
    {
        get
        {
            lock (_lock)
            {
                if (_probe is not { } p || (p.Status == FFmpegStatus.Missing && File.Exists(Path))) _probe = p = Probe();
                return p;
            }
        }
    }

    /// <summary>Why ffmpeg (or one of <paramref name="requiredEncoders"/>) can't be used, or null when it can.</summary>
    public string? GetUnavailableReason(params string[] requiredEncoders)
    {
        var reason = Status switch
        {
            FFmpegStatus.Missing => Messages.Get("FFmpeg_Missing"),
            FFmpegStatus.NotLgpl => Messages.Get("FFmpeg_NotLgpl"),
            FFmpegStatus.Broken => Messages.Get("FFmpeg_Broken"),
            _ => null,
        };
        if (reason is not null) return reason;
        var missing = requiredEncoders.FirstOrDefault(e => !Encoders.Contains(e));
        return missing is null ? null : Messages.Format("FFmpeg_NoEncoder", missing);
    }

    /// <summary>True when the "configuration:" line of <c>ffmpeg -version</c> allows GPL or non-free code.</summary>
    public static bool IsGplOrNonFree(string versionOutput)
    {
        var configuration = versionOutput.Split('\n').FirstOrDefault(l => l.TrimStart().StartsWith("configuration:", StringComparison.Ordinal)) ?? "";
        return configuration.Contains("--enable-gpl", StringComparison.Ordinal)
            || configuration.Contains("--enable-nonfree", StringComparison.Ordinal);
    }

    /// <summary>Encoder names from <c>ffmpeg -encoders</c> output (lines like " A....D libmp3lame   ...").</summary>
    public static IReadOnlySet<string> ParseEncoders(string encodersOutput)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        var started = false;
        foreach (var raw in encodersOutput.Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith("------", StringComparison.Ordinal)) { started = true; continue; }
            if (!started) continue;
            var parts = line.Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2 && parts[0].Length == 6) names.Add(parts[1]);
        }
        return names;
    }

    (FFmpegStatus, IReadOnlySet<string>) Probe()
    {
        var none = new HashSet<string>();
        if (!File.Exists(Path)) return (FFmpegStatus.Missing, none);
        var version = Run("-hide_banner", "-version");
        if (version is null) return (FFmpegStatus.Broken, none);
        if (IsGplOrNonFree(version)) return (FFmpegStatus.NotLgpl, none);
        var encoders = Run("-hide_banner", "-encoders");
        return encoders is null ? (FFmpegStatus.Broken, none) : (FFmpegStatus.Ready, ParseEncoders(encoders));
    }

    string? Run(params string[] args)
    {
        try
        {
            var info = new ProcessStartInfo(Path)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            foreach (var a in args) info.ArgumentList.Add(a);
            using var process = Process.Start(info)!;
            var stdout = process.StandardOutput.ReadToEndAsync();
            _ = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(15000))
            {
                process.Kill(entireProcessTree: true);
                return null;
            }
            return process.ExitCode == 0 ? stdout.Result : null;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
        {
            return null;
        }
    }
}
