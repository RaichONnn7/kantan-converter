using System.Globalization;
using System.Resources;
using System.Windows.Markup;

namespace KantanConverter.App.Localization;

/// <summary>UI strings from Strings.resx (Japanese is neutral; add Strings.en.resx for English).</summary>
public static class Strings
{
    static readonly ResourceManager Manager = new("KantanConverter.App.Localization.Strings", typeof(Strings).Assembly);

    public static string Get(string key) =>
        Manager.GetString(key, CultureInfo.CurrentUICulture)
        ?? throw new InvalidOperationException($"Missing resource string '{key}'.");

    public static string Format(string key, params object[] args) =>
        string.Format(CultureInfo.CurrentCulture, Get(key), args);
}

/// <summary>XAML: <c>Text="{loc:Str Drop_Title}"</c>.</summary>
[MarkupExtensionReturnType(typeof(string))]
public sealed class StrExtension : MarkupExtension
{
    public StrExtension() { }
    public StrExtension(string key) => Key = key;

    [ConstructorArgument("key")]
    public string Key { get; set; } = "";

    public override object ProvideValue(IServiceProvider serviceProvider) => Strings.Get(Key);
}
