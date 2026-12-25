using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using KickStudio.Core.Sound;

namespace KickStudio.App.Sound;

/// <summary>One sound the generator made, with the name it has in the list of tries.</summary>
public sealed record SoundTry(string Family, int Number, SoundEffect Effect)
{
    public string Label => $"{Family} {Number}";

    public override string ToString() => Label;
}

/// <summary>
/// The sound effects editor's generator: a button for each kind of sound, and the tries so far. Nothing goes into the bank
/// until <see cref="Add"/>. The editor plays the sounds, so it decides what else to silence.
/// </summary>
public sealed class SoundGeneratorPanel : UserControl
{
    private const int MaxTries = 50;

    private readonly ObservableCollection<SoundTry> _tries = [];
    private readonly ListBox _list = new() { MaxHeight = 90 };
    private readonly Button _play, _mutate, _mutateEffect, _add, _remove, _clear;
    private readonly Random _random;
    private readonly Dictionary<string, int> _counts = [];
    private SoundEffect? _bankEffect;
    private bool _quiet;

    public SoundGeneratorPanel(Random? random = null)
    {
        _random = random ?? new Random();
        _play = SoundUi.Button("Play", "Play the chosen try again (Space)", PlayCurrent);
        _mutate = SoundUi.Button("Mutate", "Make a variation of the chosen try. The original stays in the list.", MutateCurrent);
        _add = SoundUi.Button("Add to Bank", "Save the chosen try as a normal effect that you can edit", Add);
        _remove = SoundUi.Button("Remove", "Take the chosen try off the list (Delete). Effects in the bank stay.", Remove);
        _clear = SoundUi.Button("Clear", "Take every try off the list. Effects in the bank stay.", Clear);
        _mutateEffect = SoundUi.Button("Mutate Effect", "Make a variation of the effect chosen in the bank. The effect itself doesn't change.", MutateBankEffect);

        var kinds = new WrapPanel();
        foreach (var kind in Enum.GetValues<GeneratedSound>())
        {
            var name = SoundGenerator.Name(kind);
            kinds.Children.Add(SoundUi.Button(name, $"Make a new random sound: {name.ToLowerInvariant()}", () => Generate(kind)));
        }

        _list.ItemsSource = _tries;
        _list.ItemsPanel = new FuncTemplate<Panel?>(() => new WrapPanel());
        _list.SelectionChanged += (_, _) =>
        {
            ShowButtons();
            if (!_quiet)
            {
                PlayCurrent();
            }
        };
        _list.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Delete)
            {
                Remove();
                e.Handled = true;
            }
        };

        // Clicking the try that is already chosen doesn't change the selection, so it plays from here.
        SoundTry? pressed = null;
        _list.AddHandler(PointerPressedEvent, (_, _) => pressed = Current, RoutingStrategies.Tunnel);
        _list.Tapped += (_, _) =>
        {
            if (ReferenceEquals(pressed, Current))
            {
                PlayCurrent();
            }
        };
        Content = new StackPanel
        {
            Margin = new Thickness(8, 4, 8, 0),
            Children =
            {
                SoundUi.Heading("Generate a sound"),
                kinds,
                new WrapPanel { Orientation = Orientation.Horizontal, Children = { _play, _mutate, _add, _remove, _clear, new Separator { Width = 12 }, _mutateEffect } },
                _list,   // last, so the buttons stay put while the list grows
            },
        };
        ShowButtons();
    }

    /// <summary>A try to play.</summary>
    public event Action<SoundEffect>? PlayRequested;

    /// <summary>A copy of a try to put in the bank.</summary>
    public event Action<SoundEffect>? AddRequested;

    public IReadOnlyList<SoundTry> Tries => _tries;

    public SoundTry? Current => _list.SelectedItem as SoundTry;

    /// <summary>Tells the panel which effect is chosen in the bank.</summary>
    public void SetBankEffect(SoundEffect? effect, string? label)
    {
        _bankEffect = effect;
        _mutateEffect.Content = label is null ? "Mutate Effect" : "Mutate " + label.Replace("_", "__", StringComparison.Ordinal);
        ShowButtons();
    }

    internal void Generate(GeneratedSound kind) => AddTry(SoundGenerator.Name(kind), SoundGenerator.Generate(kind, _random));

    internal void MutateCurrent()
    {
        if (Current is { } c)
        {
            AddTry(c.Family, SoundGenerator.Mutate(c.Effect, _random));
        }
    }

    internal void MutateBankEffect()
    {
        if (_bankEffect is { } e)
        {
            AddTry(e.Name, SoundGenerator.Mutate(e, _random));
        }
    }

    internal void Select(int index) => _list.SelectedIndex = index;

    internal void PlayCurrent()
    {
        if (Current is { } c)
        {
            PlayRequested?.Invoke(c.Effect);
        }
    }

    internal void Add()
    {
        if (Current is { } c)
        {
            AddRequested?.Invoke(c.Effect.Clone());
        }
    }

    /// <summary>Takes the chosen try off the list and chooses its neighbour, without playing it.</summary>
    internal void Remove()
    {
        var at = _list.SelectedIndex;
        if (at < 0)
        {
            return;
        }

        _quiet = true;
        _tries.RemoveAt(at);
        _list.SelectedIndex = Math.Min(at, _tries.Count - 1);
        _quiet = false;
        ShowButtons();
    }

    internal void Clear()
    {
        _quiet = true;
        _tries.Clear();
        _counts.Clear();
        _quiet = false;
        ShowButtons();
    }

    private void AddTry(string family, SoundEffect effect)
    {
        _counts[family] = _counts.GetValueOrDefault(family) + 1;
        _quiet = true;
        if (_tries.Count == MaxTries)
        {
            _tries.RemoveAt(0);
        }

        _tries.Add(new SoundTry(family, _counts[family], effect));
        _list.SelectedIndex = _tries.Count - 1;
        _quiet = false;
        _list.ScrollIntoView(_tries.Count - 1);
        PlayCurrent();
    }

    private void ShowButtons()
    {
        _play.IsEnabled = _mutate.IsEnabled = _add.IsEnabled = _remove.IsEnabled = Current is not null;
        _mutateEffect.IsEnabled = _bankEffect is not null;
        _clear.IsEnabled = _tries.Count > 0;
        _list.IsVisible = _tries.Count > 0;
    }
}
