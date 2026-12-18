using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace KickStudio.App.Views;

/// <summary>Small dialogs for the project file list: type a new name, or pick one of a few buttons.</summary>
public static class FileDialogs
{
    /// <summary>Asks for a new name. Returns null when cancelled.</summary>
    public static async Task<string?> AskNameAsync(Window owner, string title, string message, string initial, int selectLength)
    {
        string? result = null;
        var window = NewWindow(title);
        var box = new TextBox { Text = initial, MinWidth = 360 };
        var ok = new Button { Content = "Rename", IsDefault = true };
        var cancel = new Button { Content = "Cancel", IsCancel = true };
        ok.Click += (_, _) =>
        {
            result = box.Text;
            window.Close();
        };
        cancel.Click += (_, _) => window.Close();
        window.Content = new StackPanel
        {
            Margin = new Thickness(20),
            Spacing = 10,
            Children =
            {
                new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
                box,
                Buttons(ok, cancel),
            },
        };
        window.Opened += (_, _) =>
        {
            box.Focus();
            box.SelectionStart = 0;
            box.SelectionEnd = Math.Clamp(selectLength, 0, initial.Length);
        };
        await window.ShowDialog(owner);
        return result;
    }

    /// <summary>Shows a message with buttons. Returns the index of the button pressed, or -1 when closed.</summary>
    public static async Task<int> ChooseAsync(Window owner, string title, string message, string? details, params string[] buttons)
    {
        var result = -1;
        var window = NewWindow(title);
        var row = new List<Button>();
        for (var i = 0; i < buttons.Length; i++)
        {
            var index = i;
            var button = new Button { Content = buttons[i], IsDefault = i == 0, IsCancel = i == buttons.Length - 1 };
            button.Click += (_, _) =>
            {
                result = index == buttons.Length - 1 ? -1 : index;
                window.Close();
            };
            row.Add(button);
        }

        var panel = new StackPanel { Margin = new Thickness(20), Spacing = 10 };
        panel.Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, FontWeight = FontWeight.SemiBold });
        if (!string.IsNullOrEmpty(details))
        {
            panel.Children.Add(new ScrollViewer
            {
                MaxHeight = 260,
                Content = new SelectableTextBlock { Text = details, TextWrapping = TextWrapping.Wrap },
            });
        }

        panel.Children.Add(Buttons([.. row]));
        window.Content = panel;
        window.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                window.Close();
            }
        };
        await window.ShowDialog(owner);
        return result;
    }

    private static Window NewWindow(string title) => new()
    {
        Title = title,
        Width = 480,
        SizeToContent = SizeToContent.Height,
        CanResize = false,
        WindowStartupLocation = WindowStartupLocation.CenterOwner,
        ShowInTaskbar = false,
    };

    private static StackPanel Buttons(params Button[] buttons)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8 };
        foreach (var button in buttons)
        {
            row.Children.Add(button);
        }

        return row;
    }
}
