using System.Windows;

namespace KantanConverter.App.Views;

/// <summary>
/// A mark shown before a button's text: a Segoe MDL2 Assets glyph (built into Windows), e.g. "&#xE768;" for "run".
/// The button template in App.xaml draws it; buttons without one look as before.
/// </summary>
public static class ButtonIcon
{
    public static readonly DependencyProperty GlyphProperty = DependencyProperty.RegisterAttached(
        "Glyph", typeof(string), typeof(ButtonIcon), new FrameworkPropertyMetadata(""));

    public static string GetGlyph(DependencyObject element) => (string)element.GetValue(GlyphProperty);
    public static void SetGlyph(DependencyObject element, string value) => element.SetValue(GlyphProperty, value);
}
