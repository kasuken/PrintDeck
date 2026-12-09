using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Storage.Streams;
using Windows.UI;

namespace PrintDeck.Services;

/// <summary>Small UI helpers shared by the pages.</summary>
public static class Ui
{
    public static Window? MainWindow { get; set; }

    public static XamlRoot? Root => MainWindow?.Content?.XamlRoot;

    public static async Task<bool> ConfirmAsync(string title, string message, string confirm, bool destructive = false)
    {
        if (Root is null) return false;
        var dialog = new ContentDialog
        {
            Title = title,
            Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
            PrimaryButtonText = confirm,
            CloseButtonText = "Cancel",
            DefaultButton = destructive ? ContentDialogButton.Close : ContentDialogButton.Primary,
            XamlRoot = Root,
        };
        if (destructive && Application.Current.Resources["CriticalButtonStyle"] is Style s) dialog.PrimaryButtonStyle = s;
        return await dialog.ShowAsync() == ContentDialogResult.Primary;
    }

    public static async Task<BitmapImage?> ToBitmapAsync(byte[]? bytes)
    {
        if (bytes is null || bytes.Length == 0) return null;
        var image = new BitmapImage();
        using var stream = new InMemoryRandomAccessStream();
        await stream.WriteAsync(bytes.AsBuffer());
        stream.Seek(0);
        await image.SetSourceAsync(stream);
        return image;
    }

    public static Color ParseColor(string? hex, Color fallback)
    {
        if (string.IsNullOrEmpty(hex)) return fallback;
        var h = hex.TrimStart('#');
        if (h.Length < 6) return fallback;
        try
        {
            return Color.FromArgb(255,
                Convert.ToByte(h[..2], 16), Convert.ToByte(h[2..4], 16), Convert.ToByte(h[4..6], 16));
        }
        catch { return fallback; }
    }

    /// <summary>A filament color that stays visible on the current surface (white PLA on a light theme, black on dark).</summary>
    public static Color FilamentAccent(string? hex, bool darkTheme)
    {
        var accent = (Color)Application.Current.Resources["SystemAccentColor"];
        var c = ParseColor(hex, accent);
        var luminance = (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B) / 255;
        return darkTheme switch
        {
            true when luminance < 0.18 => Color.FromArgb(255, 0x6B, 0x72, 0x7A),
            false when luminance > 0.88 => Color.FromArgb(255, 0x8C, 0x93, 0x9C),
            _ => c,
        };
    }

    public static SolidColorBrush Brush(Color c) => new(c);

    public static string FormatSize(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => $"{bytes / 1024.0:0} KB",
        < 1024L * 1024 * 1024 => $"{bytes / 1024.0 / 1024:0.0} MB",
        _ => $"{bytes / 1024.0 / 1024 / 1024:0.00} GB",
    };

    public static string FormatDuration(TimeSpan t) =>
        t.TotalHours >= 1 ? $"{(int)t.TotalHours} h {t.Minutes:00} min" : $"{Math.Max(0, t.Minutes)} min";

    public static bool IsDark(FrameworkElement e) => e.ActualTheme == ElementTheme.Dark;

    public static Color Transparent => Colors.Transparent;
}
