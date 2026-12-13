using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using KickStudio.App.Views;

namespace KickStudio.App.Help;

/// <summary>Help > Contents (F1): the help pages, with a contents list, search, links and Back.</summary>
public sealed class HelpWindow : Window
{
    private static HelpWindow? open;

    private readonly TextBox _search = new() { PlaceholderText = "Search the help", Margin = new Thickness(8, 8, 8, 4) };
    private readonly ListBox _contents = new();
    private readonly ScrollViewer _scroller = new() { HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
    private readonly Button _back = new() { Content = "← Back", IsEnabled = false };
    private readonly TextBlock _pageTitle = new() { VerticalAlignment = VerticalAlignment.Center, Opacity = 0.7 };
    private readonly Stack<string> _history = new();
    private bool _navigating;

    public HelpWindow()
    {
        Title = "KickStudio Help";
        Width = 1000;
        Height = 760;
        MinWidth = 600;
        MinHeight = 400;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        _contents.ItemsSource = HelpPages.All;
        _contents.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<HelpPage>((p, _) => new TextBlock { Text = p?.Title, TextWrapping = TextWrapping.Wrap });
        _contents.SelectionChanged += (_, _) =>
        {
            if (!_navigating && _contents.SelectedItem is HelpPage page)
            {
                Navigate(page.Name);
            }
        };
        _search.TextChanged += (_, _) =>
        {
            _navigating = true;
            _contents.ItemsSource = HelpPages.Search(_search.Text).ToList();
            _contents.SelectedItem = (_contents.ItemsSource as List<HelpPage>)?.FirstOrDefault(p => p.Name == CurrentPage);
            _navigating = false;
        };
        _search.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && _contents.ItemsSource is List<HelpPage> { Count: > 0 } found)
            {
                Navigate(found[0].Name);
                e.Handled = true;
            }
        };
        _back.Click += (_, _) => GoBack();

        var left = new DockPanel { Width = 240 };
        DockPanel.SetDock(_search, Dock.Top);
        left.Children.Add(_search);
        left.Children.Add(_contents);

        var toolbar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Margin = new Thickness(16, 8) };
        toolbar.Children.Add(_back);
        toolbar.Children.Add(_pageTitle);
        var right = new DockPanel();
        DockPanel.SetDock(toolbar, Dock.Top);
        right.Children.Add(toolbar);
        right.Children.Add(_scroller);

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("240,4,*") };
        Grid.SetColumn(left, 0);
        var splitter = new GridSplitter { ResizeDirection = GridResizeDirection.Columns };
        Grid.SetColumn(splitter, 1);
        Grid.SetColumn(right, 2);
        grid.Children.Add(left);
        grid.Children.Add(splitter);
        grid.Children.Add(right);
        Content = grid;

        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.Escape), Command = new RelayCommand(Close) });
        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.Left, KeyModifiers.Alt), Command = new RelayCommand(GoBack) });
        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.F, KeyModifiers.Control), Command = new RelayCommand(() => _search.Focus()) });
        Navigate("index.md");
        _history.Clear();
        _back.IsEnabled = false;
    }

    /// <summary>The page on show, such as "sprites.md".</summary>
    public string CurrentPage { get; private set; } = string.Empty;

    /// <summary>Shows the help at a page (and an optional #anchor), reusing the open help window.</summary>
    public static HelpWindow Open(Window? owner, string page = "index.md")
    {
        if (open is null)
        {
            open = new HelpWindow();
            open.Closed += (_, _) => open = null;
            open.Navigate(page);
            open._history.Clear();
            open._back.IsEnabled = false;
            if (owner is not null)
            {
                open.Show(owner);
            }
            else
            {
                open.Show();
            }
        }
        else
        {
            open.Navigate(page);
            open.Activate();
        }

        return open;
    }

    /// <summary>Goes to "page.md", "page.md#anchor" or "#anchor" on the current page.</summary>
    public void Navigate(string target)
    {
        var hash = target.IndexOf('#', StringComparison.Ordinal);
        var name = hash < 0 ? target : target[..hash];
        var anchor = hash < 0 ? null : target[(hash + 1)..];
        if (name.Length == 0)
        {
            name = CurrentPage;
        }

        var page = HelpPages.Find(name);
        if (page is null)
        {
            return;
        }

        if (page.Name != CurrentPage)
        {
            if (CurrentPage.Length > 0)
            {
                _history.Push(CurrentPage);
            }

            var rendered = MarkdownRenderer.Render(page.Markdown, Navigate);
            _anchors = rendered.Anchors;
            _scroller.Content = new Border { Padding = new Thickness(24, 4, 32, 32), MaxWidth = 900, HorizontalAlignment = HorizontalAlignment.Left, Child = rendered.Content };
            _scroller.Offset = default;
            CurrentPage = page.Name;
            _pageTitle.Text = page.Title;
            _back.IsEnabled = _history.Count > 0;
            _navigating = true;
            _contents.SelectedItem = (_contents.ItemsSource as IEnumerable<HelpPage>)?.FirstOrDefault(p => p.Name == page.Name);
            _navigating = false;
        }

        if (anchor is not null && _anchors.TryGetValue(anchor, out var heading))
        {
            // Wait for layout, then scroll the heading to the top.
            Dispatcher.UIThread.Post(() =>
            {
                if (heading.TranslatePoint(default, (Visual)_scroller.Content!) is { } at)
                {
                    _scroller.Offset = new Vector(0, at.Y);
                }
            }, DispatcherPriority.Background);
        }
    }

    private IReadOnlyDictionary<string, Control> _anchors = new Dictionary<string, Control>();

    private void GoBack()
    {
        if (_history.Count == 0)
        {
            return;
        }

        var previous = _history.Pop();
        var count = _history.Count;
        Navigate(previous);

        // Navigate pushed the page we left; going back shouldn't.
        while (_history.Count > count)
        {
            _history.Pop();
        }

        _back.IsEnabled = _history.Count > 0;
    }
}
