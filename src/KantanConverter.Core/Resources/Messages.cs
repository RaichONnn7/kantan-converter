using System.Globalization;
using System.Resources;

namespace KantanConverter.Core.Resources;

/// <summary>Access to Messages.resx (Japanese is the neutral language; add Messages.en.resx for English).</summary>
internal static class Messages
{
    static readonly ResourceManager Manager = new("KantanConverter.Core.Resources.Messages", typeof(Messages).Assembly);

    public static string Get(string key) =>
        Manager.GetString(key, CultureInfo.CurrentUICulture)
        ?? throw new InvalidOperationException($"Missing resource string '{key}'.");

    public static string Format(string key, params object[] args) =>
        string.Format(CultureInfo.CurrentCulture, Get(key), args);
}
