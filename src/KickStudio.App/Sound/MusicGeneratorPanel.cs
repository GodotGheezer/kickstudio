using Avalonia;
using Avalonia.Controls;
using KickStudio.Core.Sound;

namespace KickStudio.App.Sound;

/// <summary>The tracker's music generator: what kind of tune to make, and buttons for a whole tune or one of its parts.</summary>
public sealed class MusicGeneratorPanel : UserControl
{
    private static readonly int[] Speeds = [4, 5, 6, 7, 8, 9, 10];
    private static readonly string[] Keys = ["C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B"];

    private readonly ComboBox _mood = new() { ItemsSource = Enum.GetNames<TuneMood>(), SelectedIndex = 0, Width = 125 };
    private readonly ComboBox _key = new() { ItemsSource = Keys.Prepend("Any").ToArray(), SelectedIndex = 0, Width = 80 };
    private readonly ComboBox _tempo = new() { ItemsSource = Speeds.Select(s => $"{MusicGenerator.Bpm(s)} BPM").Prepend("Any").ToArray(), SelectedIndex = 0, Width = 105 };
    private readonly ComboBox _length = new() { ItemsSource = MusicGenerator.Lengths.Select(l => $"{l} bars").ToArray(), SelectedIndex = 1, Width = 100 };
    private readonly ComboBox _patternKind = new() { ItemsSource = new[] { "Melody", "Bass", "Drums and chords", "Drums", "Chords" }, SelectedIndex = 0, Width = 170 };
    private readonly ComboBox _instrumentKind = new() { ItemsSource = Enum.GetValues<GeneratedInstrument>().Select(InstrumentGenerator.Name).ToArray(), SelectedIndex = 0, Width = 140 };
    private readonly Button[] _parts;

    public MusicGeneratorPanel()
    {
        _parts =
        [
            Part("New Melody", TunePart.Melody, "Another melody over the same bass and drums"),
            Part("New Bass", TunePart.Bass, "Another bass line under the same melody and drums"),
            Part("New Drums", TunePart.Drums, "Other drums and chord sounds with the same melody and bass"),
        ];
        var row = new WrapPanel
        {
            Children =
            {
                SoundUi.Labelled("Mood", _mood, "Sets the scale, chords, rhythms and instruments."),
                SoundUi.Labelled("Key", _key, "The note the tune is built on."),
                SoundUi.Labelled("Tempo", _tempo, "Any picks one that suits the mood."),
                SoundUi.Labelled("Length", _length, "The tune loops after this many bars."),
                SoundUi.Button("New Tune", "Make a tune and play it. It replaces the tune you're on if that one was generated; otherwise it's added to the song. Undo brings the old one back.", () => TuneRequested?.Invoke(Settings, false)),
                SoundUi.Button("Add Tune", "Keep the tune you're on and add a new one to the song", () => TuneRequested?.Invoke(Settings, true)),
                },
        };
        row.Children.AddRange(_parts);
        var small = new WrapPanel
        {
            Children =
            {
                SoundUi.Labelled("Pattern", _patternKind, "What to write in the pattern under the cursor."),
                SoundUi.Button("Fill", "Replace the notes of the pattern under the cursor with new ones that fit the other voices. Every order step that plays this pattern changes.", () => PatternRequested?.Invoke((PatternKind)Math.Max(0, _patternKind.SelectedIndex))),
                SoundUi.Button("Vary", "Change a few notes of the pattern under the cursor", () => VaryRequested?.Invoke()),
                new Separator { Width = 12 },
                SoundUi.Labelled("Instrument", _instrumentKind, "The kind of instrument to make."),
                SoundUi.Button("Add", "Make a new instrument and add it to the song", () => InstrumentRequested?.Invoke(InstrumentKind, false)),
                SoundUi.Button("Replace", "Put a new instrument in place of the selected one. The notes that use it stay.", () => InstrumentRequested?.Invoke(InstrumentKind, true)),
                SoundUi.Button("Mutate", "Make a variation of the selected instrument, in its place", () => MutateRequested?.Invoke()),
            },
        };
        Content = new StackPanel { Margin = new Thickness(8, 4, 8, 0), Children = { row, small } };
    }

    /// <summary>A whole tune, and whether to always add it rather than replace a generated one.</summary>
    public event Action<TuneSettings, bool>? TuneRequested;

    public event Action<TunePart>? PartRequested;

    /// <summary>New notes for the pattern under the cursor.</summary>
    public event Action<PatternKind>? PatternRequested;

    public event Action? VaryRequested;

    /// <summary>A new instrument, and whether it takes the place of the selected one.</summary>
    public event Action<GeneratedInstrument, bool>? InstrumentRequested;

    public event Action? MutateRequested;

    private GeneratedInstrument InstrumentKind => (GeneratedInstrument)Math.Max(0, _instrumentKind.SelectedIndex);

    public TuneSettings Settings => new(
        (TuneMood)Math.Max(0, _mood.SelectedIndex),
        _key.SelectedIndex > 0 ? _key.SelectedIndex - 1 : null,
        _tempo.SelectedIndex > 0 ? Speeds[_tempo.SelectedIndex - 1] : null,
        MusicGenerator.Lengths[Math.Max(0, _length.SelectedIndex)]);

    /// <summary>Parts can only be made again for a generated tune, whose chords are known.</summary>
    public void SetTune(Subtune tune)
    {
        foreach (var part in _parts)
        {
            part.IsEnabled = tune.Recipe is not null;
        }
    }

    public static string Describe(TuneRecipe recipe, int speed) =>
        $"{recipe.Mood}, {Keys[recipe.Key]} {recipe.Scale.ToString().ToLowerInvariant()}, {MusicGenerator.Bpm(speed)} BPM, {recipe.Chords.Count} bars "
        + $"({recipe.Chords.Count * MusicGenerator.RowsPerBar * speed / 50} seconds)";

    private Button Part(string text, TunePart part, string tip) => SoundUi.Button(text, tip, () => PartRequested?.Invoke(part));
}
