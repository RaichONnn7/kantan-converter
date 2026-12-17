using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace KantanConverter.App.Views;

/// <summary>Read-only text (license texts). Closes with Esc.</summary>
public sealed class TextWindow : Window
{
    public TextWindow(string title, string text)
    {
        Title = title;
        Width = 820;
        Height = 680;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Content = new TextBox
        {
            Text = text,
            IsReadOnly = true,
            TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            FontFamily = new FontFamily("Consolas, Yu Gothic UI"),
            FontSize = 13,
            Padding = new Thickness(12),
            BorderThickness = new Thickness(0),
        };
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
    }
}
