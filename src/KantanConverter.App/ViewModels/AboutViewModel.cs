using System.Reflection;
using CommunityToolkit.Mvvm.Input;
using KantanConverter.App.Localization;

namespace KantanConverter.App.ViewModels;

/// <summary>A bundled third-party component and the files under licenses\ that hold its license text.</summary>
public sealed record ThirdPartyComponent(string Name, string License, params string[] Files);

/// <summary>"About this app": version and the third-party licenses shipped in the licenses folder.</summary>
public sealed partial class AboutViewModel
{
    public AboutViewModel(Action<string, string> showText)
    {
        _showText = showText;
        var version = Assembly.GetEntryAssembly()?.GetName().Version ?? new Version(0, 0);
        VersionText = Strings.Format("About_Version", version.ToString(4));
    }

    readonly Action<string, string> _showText;

    public string VersionText { get; }

    /// <summary>licenses\ next to the exe (copied there at build and publish time).</summary>
    public static string LicenseFolder => Path.Combine(AppContext.BaseDirectory, "licenses");

    public static IReadOnlyList<ThirdPartyComponent> Components { get; } =
    [
        new("FFmpeg（LAME・dav1d・zlib を含む）", "LGPL 3.0 ほか", "FFmpeg-NOTICE.txt", "FFmpeg-LGPL-3.0.txt",
            "LAME-LGPL-2.0.txt", "dav1d-BSD-2.txt", "zlib-License.txt"),
        new("Magick.NET / ImageMagick", "Apache 2.0 / ImageMagick License ほか", "Magick.NET-Notice.txt", "Apache-2.0.txt"),
        new("PDFsharp", "MIT", "PDFsharp-MIT.txt"),
        new("CommunityToolkit.Mvvm", "MIT", "CommunityToolkit.Mvvm-License.md", "CommunityToolkit.Mvvm-ThirdPartyNotices.txt"),
        new(".NET", "MIT / Microsoft .NET Library", "dotnet-MIT.txt", "dotnet-LICENSE.txt", "dotnet-ThirdPartyNotices.txt",
            "Microsoft.Extensions-ThirdPartyNotices.txt"),
        new("Windows SDK for .NET", "Microsoft", "Windows-SDK-NET-NOTICE.txt"),
    ];

    [RelayCommand]
    void ShowLicense(ThirdPartyComponent component)
    {
        var parts = component.Files.Select(file =>
        {
            var path = Path.Combine(LicenseFolder, file);
            try
            {
                return $"==== {file} ====\n\n{File.ReadAllText(path)}";
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return $"==== {file} ====\n\n{Strings.Format("About_LicenseMissing", path)}";
            }
        });
        _showText(component.Name, string.Join("\n\n", parts));
    }
}
