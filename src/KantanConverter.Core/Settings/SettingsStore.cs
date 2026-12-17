using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using KantanConverter.Core.Resources;

namespace KantanConverter.Core.Settings;

/// <summary>Reads and writes <see cref="AppSettings"/> as JSON (System.Text.Json, part of .NET).</summary>
public sealed class SettingsStore
{
    static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, // keep Japanese readable in the file
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public SettingsStore(string path) => Path = path;

    /// <summary>%AppData%\KantanConverter\settings.json</summary>
    public static string DefaultPath => System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "KantanConverter", "settings.json");

    public string Path { get; }

    /// <summary>
    /// Loads the settings. A missing file gives the defaults. A broken file also gives the defaults, is kept as
    /// "settings.broken.json" for reference, and <paramref name="warning"/> says so.
    /// </summary>
    public AppSettings Load(out string? warning)
    {
        warning = null;
        if (!File.Exists(Path)) return new AppSettings();
        try
        {
            var settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(Path), Json)
                ?? throw new JsonException("null");
            return settings.Normalize();
        }
        catch (Exception e) when (e is JsonException or NotSupportedException or ArgumentException)
        {
            var backup = System.IO.Path.ChangeExtension(Path, ".broken.json");
            try { File.Copy(Path, backup, overwrite: true); }
            catch (Exception copy) when (copy is IOException or UnauthorizedAccessException) { }
            warning = Messages.Format("Warning_SettingsBroken", backup);
            return new AppSettings();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            warning = Messages.Format("Warning_SettingsUnreadable", Path);
            return new AppSettings();
        }
    }

    /// <summary>Saves through a temp file so a crash never leaves a half-written settings file.</summary>
    /// <exception cref="Conversion.ConversionException">The folder can't be written.</exception>
    public void Save(AppSettings settings)
    {
        var dir = System.IO.Path.GetDirectoryName(Path)!;
        var temp = Path + ".tmp";
        try
        {
            Directory.CreateDirectory(dir);
            File.WriteAllText(temp, JsonSerializer.Serialize(settings.Normalize(), Json));
            File.Move(temp, Path, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            try { File.Delete(temp); } catch (Exception d) when (d is IOException or UnauthorizedAccessException) { }
            throw new Conversion.ConversionException(Messages.Format("Error_SettingsSave", Path), e);
        }
    }
}
