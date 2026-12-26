using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using KickStudio.Core.Settings;

namespace KickStudio.App.Views;

/// <summary>Help > About: the version (with its commit), so testers can say which build they ran.</summary>
public sealed class AboutWindow : Window
{
    /// <summary>The version, such as "1.0.0 (ba62e8d)".</summary>
    public static string VersionText
    {
        get
        {
            var info = typeof(AboutWindow).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "unknown";
            var plus = info.IndexOf('+', StringComparison.Ordinal);
            return plus < 0 ? info : $"{info[..plus]} ({info[(plus + 1)..Math.Min(info.Length, plus + 8)]})";
        }
    }

    public AboutWindow()
    {
        Title = "About KickStudio";
        Width = 460;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var copy = new Button { Content = "Copy Version" };
        copy.Click += async (_, _) =>
        {
            if (Clipboard is { } clipboard)
            {
                await clipboard.SetTextAsync("KickStudio " + VersionText);
            }
        };
        var ok = new Button { Content = "OK", IsDefault = true, IsCancel = true };
        ok.Click += (_, _) => Close();

        Content = new StackPanel
        {
            Margin = new Thickness(20),
            Spacing = 8,
            Children =
            {
                new TextBlock { Text = "KickStudio", FontSize = 22, FontWeight = FontWeight.Bold },
                new TextBlock { Text = "Version " + VersionText },
                new TextBlock { Text = "A Commodore 64 IDE for Kick Assembler. Free software under the GNU GPL, version 3 or later.", TextWrapping = TextWrapping.Wrap },
                new TextBlock { Text = "Kick Assembler (by Mads Nielsen) and VICE are separate programs that KickStudio finds or downloads.", TextWrapping = TextWrapping.Wrap },
                new TextBlock { Text = "The licenses of the libraries in KickStudio, such as Avalonia and SDL, are in the licenses folder of the download.", TextWrapping = TextWrapping.Wrap },
                new TextBlock { Text = "Settings and the crash log: " + AppSettings.DataDirectory, TextWrapping = TextWrapping.Wrap, Foreground = Brushes.Gray },
                new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8, Children = { copy, ok } },
            },
        };
    }
}
