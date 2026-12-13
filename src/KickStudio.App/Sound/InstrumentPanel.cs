using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using KickStudio.Core.Sound;

namespace KickStudio.App.Sound;

/// <summary>Shared helpers for the sound editors.</summary>
internal static class SoundUi
{
    public static NumericUpDown Number(int min, int max, double width = 90) =>
        new() { Minimum = min, Maximum = max, Increment = 1, FormatString = "0", Width = Math.Max(width, 115) };

    public static Control Labelled(string label, Control control, string? tip = null)
    {
        var panel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            Margin = new Thickness(0, 2, 12, 2),
            Children = { new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center }, control },
        };
        if (tip is not null)
        {
            ToolTip.SetTip(panel, tip);
        }

        return panel;
    }

    public static TextBlock Heading(string text) => new() { Text = text, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 10, 0, 2) };

    public static Button Button(string text, string tip, Action action)
    {
        var b = new Button { Content = text, Margin = new Thickness(0, 2, 6, 2) };
        ToolTip.SetTip(b, tip);
        b.Click += (_, _) => action();
        return b;
    }

    public static int Value(NumericUpDown n) => (int)(n.Value ?? 0);

    // Envelope times from the SID data sheet: attack in ms; decay and release take three times as long.
    public static readonly int[] AttackMs = [2, 8, 16, 24, 38, 56, 68, 80, 100, 250, 500, 800, 1000, 3000, 5000, 8000];

    public static string Ms(int ms) => ms >= 1000 ? (ms / 1000.0).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + " s" : ms + " ms";
}

/// <summary>
/// Edits one <see cref="Instrument"/>: envelope, wave program, pulse sweep, filter and vibrato. The editors that own the
/// instrument get <see cref="Changing"/> (to save an undo step) before each change and <see cref="Changed"/> after.
/// </summary>
public sealed class InstrumentPanel : UserControl
{
    private static readonly (string Name, SidWave Wave)[] Waves =
    [
        ("Triangle", SidWave.Triangle), ("Saw", SidWave.Saw), ("Pulse", SidWave.Pulse), ("Noise", SidWave.Noise),
        ("Tri+Saw", SidWave.Triangle | SidWave.Saw), ("Tri+Pulse", SidWave.Triangle | SidWave.Pulse),
        ("Saw+Pulse", SidWave.Saw | SidWave.Pulse), ("Tri+Saw+Pulse", SidWave.Triangle | SidWave.Saw | SidWave.Pulse),
        ("Silent", SidWave.None),
    ];

    private static readonly (string Name, SidFilter Filter)[] Filters =
    [
        ("Off", SidFilter.None), ("Low pass", SidFilter.LowPass), ("Band pass", SidFilter.BandPass), ("High pass", SidFilter.HighPass),
        ("Notch (low+high)", SidFilter.LowPass | SidFilter.HighPass), ("Low+band", SidFilter.LowPass | SidFilter.BandPass),
    ];

    private readonly TextBox _name = new() { Width = 160 };
    private readonly ComboBox _preset = new() { PlaceholderText = "Preset...", Width = 120 };
    private readonly NumericUpDown _attack = SoundUi.Number(0, 15, 70), _decay = SoundUi.Number(0, 15, 70), _sustain = SoundUi.Number(0, 15, 70), _release = SoundUi.Number(0, 15, 70);
    private readonly TextBlock _envelopeInfo = new() { Opacity = 0.7, VerticalAlignment = VerticalAlignment.Center };
    private readonly StackPanel _steps = new() { Spacing = 2 };
    private readonly NumericUpDown _loop = SoundUi.Number(0, Instrument.MaxWaveSteps, 80);
    private readonly NumericUpDown _pwStart = SoundUi.Number(0, 4095, 130), _pwSpeed = SoundUi.Number(-127, 127, 90), _pwLow = SoundUi.Number(128, 3967, 130), _pwHigh = SoundUi.Number(128, 3967, 130);
    private readonly ComboBox _filter = new() { ItemsSource = Filters.Select(f => f.Name).ToArray(), Width = 150 };
    private readonly NumericUpDown _resonance = SoundUi.Number(0, 15, 70), _cutoff = SoundUi.Number(0, 255, 90), _cutoffSpeed = SoundUi.Number(-127, 127, 90);
    private readonly NumericUpDown _vibDelay = SoundUi.Number(0, 255, 80), _vibSpeed = SoundUi.Number(1, 255, 80), _vibDepth = SoundUi.Number(0, 255, 80);
    private Instrument? _target;
    private bool _updating;

    public InstrumentPanel()
    {
        _preset.ItemsSource = Instrument.PresetNames;
        var envelope = new WrapPanel
        {
            Children =
            {
                SoundUi.Labelled("Attack", _attack, "How fast the note rises to full volume (0 = 2 ms, 15 = 8 s)."),
                SoundUi.Labelled("Decay", _decay, "How fast it then falls to the sustain level (0 = 6 ms, 15 = 24 s)."),
                SoundUi.Labelled("Sustain", _sustain, "The level held while the gate is on (0 = silent, 15 = full)."),
                SoundUi.Labelled("Release", _release, "How fast it fades after the gate goes off (0 = 6 ms, 15 = 24 s)."),
                _envelopeInfo,
            },
        };
        var steps = new StackPanel
        {
            Children =
            {
                _steps,
                new WrapPanel
                {
                    Children =
                    {
                        SoundUi.Button("Add step", "Add a frame to the wave program", () => Apply(i => i.Wave.Add((i.Wave.LastOrDefault() ?? new WaveStep()).Clone()), rebuild: true)),
                        SoundUi.Labelled("Loop to step", _loop, "After the last step the program jumps back to this step. 0 stays on the last step."),
                    },
                },
            },
        };
        Content = new StackPanel
        {
            Margin = new Thickness(8),
            Children =
            {
                new WrapPanel { Children = { SoundUi.Labelled("Name", _name), _preset } },
                SoundUi.Heading("Envelope (ADSR)"),
                envelope,
                SoundUi.Heading("Wave program (one step per frame)"),
                new TextBlock { Text = "Each frame plays the next step: its waveform, and a note relative to the played note (or a fixed note). Drums use a noise step then falling pulse notes; a looped 0, 4, 7 makes a chord.", TextWrapping = TextWrapping.Wrap, Opacity = 0.7, MaxWidth = 620, HorizontalAlignment = HorizontalAlignment.Left },
                steps,
                SoundUi.Heading("Pulse width (for pulse waves)"),
                new WrapPanel
                {
                    Children =
                    {
                        SoundUi.Labelled("Start", _pwStart, "0-4095. 2048 is a square wave; near 0 or 4095 is thin."),
                        SoundUi.Labelled("Sweep", _pwSpeed, "Added every frame, bouncing between low and high. 0 keeps the width still."),
                        SoundUi.Labelled("Low", _pwLow),
                        SoundUi.Labelled("High", _pwHigh),
                    },
                },
                SoundUi.Heading("Filter (one filter for all three voices)"),
                new WrapPanel
                {
                    Children =
                    {
                        SoundUi.Labelled("Type", _filter, "The SID has one filter. The latest note with a filtered instrument sets it for every filtered voice."),
                        SoundUi.Labelled("Resonance", _resonance),
                        SoundUi.Labelled("Cutoff", _cutoff, "0-255 ($d416). Low values let only low frequencies through a low pass."),
                        SoundUi.Labelled("Sweep", _cutoffSpeed, "Added to the cutoff every frame, stopping at 0 and 255."),
                    },
                },
                SoundUi.Heading("Vibrato"),
                new WrapPanel
                {
                    Children =
                    {
                        SoundUi.Labelled("Delay", _vibDelay, "Frames before the vibrato starts."),
                        SoundUi.Labelled("Speed", _vibSpeed, "Frames per half wave: smaller is faster."),
                        SoundUi.Labelled("Depth", _vibDepth, "Pitch change per frame. 0 turns vibrato off."),
                    },
                },
            },
        };

        _name.LostFocus += (_, _) => Apply(i => i.Name = _name.Text ?? "");
        _preset.SelectionChanged += (_, _) =>
        {
            if (!_updating && _preset.SelectedItem is string preset)
            {
                var p = Instrument.Preset(preset);
                Apply(i =>
                {
                    var name = i.Name;
                    CopyInto(p, i);
                    i.Name = name;
                }, rebuild: true);
                _updating = true;
                _preset.SelectedIndex = -1;
                _updating = false;
            }
        };
        foreach (var n in new[] { _attack, _decay, _sustain, _release })
        {
            n.ValueChanged += (_, _) => Apply(i =>
            {
                i.AttackDecay = (byte)((SoundUi.Value(_attack) << 4) | SoundUi.Value(_decay));
                i.SustainRelease = (byte)((SoundUi.Value(_sustain) << 4) | SoundUi.Value(_release));
            });
        }

        _loop.ValueChanged += (_, _) => Apply(i => i.WaveLoop = SoundUi.Value(_loop) - 1, rebuild: true);
        _pwStart.ValueChanged += (_, _) => Apply(i => i.PulseStart = SoundUi.Value(_pwStart));
        _pwSpeed.ValueChanged += (_, _) => Apply(i => i.PulseSpeed = SoundUi.Value(_pwSpeed));
        _pwLow.ValueChanged += (_, _) => Apply(i => i.PulseLow = SoundUi.Value(_pwLow));
        _pwHigh.ValueChanged += (_, _) => Apply(i => i.PulseHigh = SoundUi.Value(_pwHigh));
        _filter.SelectionChanged += (_, _) => Apply(i => i.Filter = _filter.SelectedIndex < 0 ? SidFilter.None : Filters[_filter.SelectedIndex].Filter);
        _resonance.ValueChanged += (_, _) => Apply(i => i.Resonance = SoundUi.Value(_resonance));
        _cutoff.ValueChanged += (_, _) => Apply(i => i.Cutoff = SoundUi.Value(_cutoff));
        _cutoffSpeed.ValueChanged += (_, _) => Apply(i => i.CutoffSpeed = SoundUi.Value(_cutoffSpeed));
        _vibDelay.ValueChanged += (_, _) => Apply(i => i.VibratoDelay = SoundUi.Value(_vibDelay));
        _vibSpeed.ValueChanged += (_, _) => Apply(i => i.VibratoSpeed = SoundUi.Value(_vibSpeed));
        _vibDepth.ValueChanged += (_, _) => Apply(i => i.VibratoDepth = SoundUi.Value(_vibDepth));
    }

    /// <summary>Raised before a change, so the owner can save an undo step.</summary>
    public event Action? Changing;

    /// <summary>Raised after a change has been made to the instrument.</summary>
    public event Action? Changed;

    public Instrument? Target => _target;

    /// <summary>Shows an instrument. Edits change it in place.</summary>
    public void Load(Instrument? instrument)
    {
        _target = instrument;
        IsEnabled = instrument is not null;
        if (instrument is null)
        {
            return;
        }

        _updating = true;
        _name.Text = instrument.Name;
        _attack.Value = instrument.AttackDecay >> 4;
        _decay.Value = instrument.AttackDecay & 15;
        _sustain.Value = instrument.SustainRelease >> 4;
        _release.Value = instrument.SustainRelease & 15;
        _loop.Maximum = instrument.Wave.Count;
        _loop.Value = instrument.WaveLoop + 1;
        _pwStart.Value = instrument.PulseStart;
        _pwSpeed.Value = instrument.PulseSpeed;
        _pwLow.Value = instrument.PulseLow;
        _pwHigh.Value = instrument.PulseHigh;
        _filter.SelectedIndex = Math.Max(0, Array.FindIndex(Filters, f => f.Filter == instrument.Filter));
        _resonance.Value = instrument.Resonance;
        _cutoff.Value = instrument.Cutoff;
        _cutoffSpeed.Value = instrument.CutoffSpeed;
        _vibDelay.Value = instrument.VibratoDelay;
        _vibSpeed.Value = instrument.VibratoSpeed;
        _vibDepth.Value = instrument.VibratoDepth;
        _envelopeInfo.Text = EnvelopeText(instrument);
        BuildSteps(instrument);
        _updating = false;
    }

    internal static void CopyInto(Instrument from, Instrument to)
    {
        to.Name = from.Name;
        to.AttackDecay = from.AttackDecay;
        to.SustainRelease = from.SustainRelease;
        to.Wave = from.Wave.Select(w => w.Clone()).ToList();
        to.WaveLoop = from.WaveLoop;
        to.PulseStart = from.PulseStart;
        to.PulseSpeed = from.PulseSpeed;
        to.PulseLow = from.PulseLow;
        to.PulseHigh = from.PulseHigh;
        to.Filter = from.Filter;
        to.Resonance = from.Resonance;
        to.Cutoff = from.Cutoff;
        to.CutoffSpeed = from.CutoffSpeed;
        to.VibratoDelay = from.VibratoDelay;
        to.VibratoSpeed = from.VibratoSpeed;
        to.VibratoDepth = from.VibratoDepth;
    }

    private static string EnvelopeText(Instrument i) =>
        $"attack {SoundUi.Ms(SoundUi.AttackMs[i.AttackDecay >> 4])}, decay {SoundUi.Ms(SoundUi.AttackMs[i.AttackDecay & 15] * 3)}, release {SoundUi.Ms(SoundUi.AttackMs[i.SustainRelease & 15] * 3)}";

    private void Apply(Action<Instrument> change, bool rebuild = false)
    {
        if (_updating || _target is null)
        {
            return;
        }

        Changing?.Invoke();
        change(_target);
        _target.Normalize();
        _envelopeInfo.Text = EnvelopeText(_target);
        if (rebuild)
        {
            Load(_target);
        }

        Changed?.Invoke();
    }

    private void BuildSteps(Instrument instrument)
    {
        _steps.Children.Clear();
        for (var s = 0; s < instrument.Wave.Count; s++)
        {
            var index = s;
            var step = instrument.Wave[s];
            var baseWave = step.Wave & (SidWave.Triangle | SidWave.Saw | SidWave.Pulse | SidWave.Noise);
            var wave = new ComboBox { ItemsSource = Waves.Select(w => w.Name).ToArray(), Width = 130, SelectedIndex = Math.Max(0, Array.FindIndex(Waves, w => w.Wave == baseWave)) };
            var ring = new CheckBox { Content = "Ring", IsChecked = step.Wave.HasFlag(SidWave.Ring) };
            var sync = new CheckBox { Content = "Sync", IsChecked = step.Wave.HasFlag(SidWave.Sync) };
            var absolute = new CheckBox { Content = "Fixed", IsChecked = step.Absolute };
            var note = SoundUi.Number(step.Absolute ? 0 : -64, step.Absolute ? SoundTables.Notes - 1 : 63, 90);
            note.Value = step.Note;
            var noteName = new TextBlock { Text = step.Absolute ? Song.NoteName(step.Note) : (step.Note >= 0 ? "+" : "") + step.Note, Width = 40, VerticalAlignment = VerticalAlignment.Center, Opacity = 0.7 };
            ToolTip.SetTip(ring, "Ring modulation with the previous voice (triangle only): bell and metallic sounds.");
            ToolTip.SetTip(sync, "Hard sync to the previous voice.");
            ToolTip.SetTip(absolute, "Play a fixed note (for drums) instead of semitones above the played note.");
            var remove = new Button { Content = "x", IsEnabled = instrument.Wave.Count > 1 };
            ToolTip.SetTip(remove, "Remove this step");
            void Set() => Apply(i =>
            {
                var w = Waves[Math.Max(0, wave.SelectedIndex)].Wave;
                if (ring.IsChecked == true) { w |= SidWave.Ring; }
                if (sync.IsChecked == true) { w |= SidWave.Sync; }
                var st = i.Wave[index];
                var wasAbsolute = st.Absolute;
                st.Wave = w;
                st.Absolute = absolute.IsChecked == true;
                st.Note = st.Absolute == wasAbsolute ? SoundUi.Value(note) : st.Absolute ? 48 : 0;
            }, rebuild: absolute.IsChecked != step.Absolute);
            wave.SelectionChanged += (_, _) => Set();
            ring.IsCheckedChanged += (_, _) => Set();
            sync.IsCheckedChanged += (_, _) => Set();
            absolute.IsCheckedChanged += (_, _) => Set();
            note.ValueChanged += (_, _) =>
            {
                Set();
                noteName.Text = absolute.IsChecked == true ? Song.NoteName(SoundUi.Value(note)) : (SoundUi.Value(note) >= 0 ? "+" : "") + SoundUi.Value(note);
            };
            remove.Click += (_, _) => Apply(i => i.Wave.RemoveAt(index), rebuild: true);
            var loopMark = instrument.WaveLoop == s ? " <- loop" : "";
            _steps.Children.Add(new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 6,
                Children =
                {
                    new TextBlock { Text = (s + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), Width = 22, VerticalAlignment = VerticalAlignment.Center },
                    wave, ring, sync, note, noteName, absolute, remove,
                    new TextBlock { Text = loopMark, VerticalAlignment = VerticalAlignment.Center, Opacity = 0.7 },
                },
            });
        }
    }
}
