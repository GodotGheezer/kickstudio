using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using KickStudio.Core.Sound;

namespace KickStudio.App.Sound;

/// <summary>
/// The tracker's pattern view: three voices side by side, each showing one pattern. Rows read note, instrument and
/// command, like "C-4 01 A20". Type notes on the computer keyboard as on a piano (Z-M and Q-U rows, two octaves).
/// </summary>
public sealed class PatternGrid : Control
{
    public const int Fields = 6; // note, instrument hi, instrument lo, command, param hi, param lo
    private const double RowHeight = 18;
    private const double LeftMargin = 34;
    private const int CharsPerVoice = 13; // "C-4 01 A20   "

    // Piano layout: the lower row is the current octave, the upper row one octave up.
    private static readonly Dictionary<Key, int> PianoKeys = new()
    {
        [Key.Z] = 0, [Key.S] = 1, [Key.X] = 2, [Key.D] = 3, [Key.C] = 4, [Key.V] = 5, [Key.G] = 6, [Key.B] = 7, [Key.H] = 8, [Key.N] = 9, [Key.J] = 10, [Key.M] = 11,
        [Key.OemComma] = 12, [Key.L] = 13, [Key.OemPeriod] = 14,
        [Key.Q] = 12, [Key.D2] = 13, [Key.W] = 14, [Key.D3] = 15, [Key.E] = 16, [Key.R] = 17, [Key.D5] = 18, [Key.T] = 19, [Key.D6] = 20, [Key.Y] = 21, [Key.D7] = 22, [Key.U] = 23,
        [Key.I] = 24, [Key.D9] = 25, [Key.O] = 26, [Key.D0] = 27, [Key.P] = 28,
    };

    private readonly Typeface _typeface = new("Cascadia Mono, Consolas, Menlo, DejaVu Sans Mono, monospace");
    private double _charWidth = 8;
    private Song? _song;

    public PatternGrid()
    {
        Focusable = true;
        ClipToBounds = true;
    }

    /// <summary>Which pattern each voice column shows.</summary>
    public int[] Patterns { get; } = [0, 1, 2];

    /// <summary>The row each voice is playing (-1 when not playing that pattern).</summary>
    public int[] PlayRows { get; } = [-1, -1, -1];

    public int CursorRow { get; private set; }

    public int CursorVoice { get; private set; }

    public int CursorField { get; private set; }

    public int Octave { get; set; } = 4;

    /// <summary>Rows the cursor moves down after a note or value is typed.</summary>
    public int Step { get; set; } = 1;

    /// <summary>The instrument written with each typed note.</summary>
    public int Instrument { get; set; }

    /// <summary>Changes a row: (voice, row, change). The owner records undo and applies it.</summary>
    public Action<int, int, Action<PatternRow>>? EditRow { get; set; }

    /// <summary>Inserts (true) or deletes (false) a row in a voice's pattern at a row.</summary>
    public Action<int, int, bool>? InsertDelete { get; set; }

    /// <summary>Plays a note on a voice while the key is held (voice, note); Release lets it go.</summary>
    public Action<int, int>? Jam { get; set; }

    public Action<int>? Release { get; set; }

    /// <summary>Raised when the cursor moves to another voice or row.</summary>
    public event Action? CursorMoved;

    public Song? Song
    {
        get => _song;
        set
        {
            _song = value;
            Refresh();
        }
    }

    public Pattern? PatternOf(int voice) =>
        _song is not null && Patterns[voice] >= 0 && Patterns[voice] < _song.Patterns.Count ? _song.Patterns[Patterns[voice]] : null;

    public void Refresh()
    {
        ClampCursor();
        InvalidateMeasure();
        InvalidateVisual();
    }

    public void SetCursor(int voice, int row, int field = -1)
    {
        CursorVoice = Math.Clamp(voice, 0, 2);
        CursorRow = row;
        if (field >= 0)
        {
            CursorField = Math.Clamp(field, 0, Fields - 1);
        }

        ClampCursor();
        InvalidateVisual();
        this.BringIntoView(new Rect(0, (CursorRow * RowHeight) + RowHeight - 40, Math.Max(1, Bounds.Width), RowHeight + 80));
        CursorMoved?.Invoke();
    }

    private int MaxRows => Enumerable.Range(0, 3).Select(v => PatternOf(v)?.Rows.Count ?? 0).DefaultIfEmpty(0).Max();

    private void ClampCursor()
    {
        var rows = PatternOf(CursorVoice)?.Rows.Count ?? 1;
        CursorRow = Math.Clamp(CursorRow, 0, Math.Max(0, rows - 1));
    }

    private FormattedText Text(string text, IBrush brush) =>
        new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, _typeface, 13, brush);

    protected override Size MeasureOverride(Size availableSize)
    {
        _charWidth = Text("0", Brushes.White).Width;
        return new Size(LeftMargin + (3 * CharsPerVoice * _charWidth) + 20, (MaxRows + 1) * RowHeight + 4);
    }

    private double VoiceX(int voice) => LeftMargin + (voice * CharsPerVoice * _charWidth);

    private static readonly int[] FieldChar = [0, 4, 5, 7, 8, 9];

    public override void Render(DrawingContext context)
    {
        var fg = new SolidColorBrush(Color.FromRgb(0xd8, 0xd8, 0xd8));
        var dim = new SolidColorBrush(Color.FromRgb(0x70, 0x70, 0x70));
        var beat = new SolidColorBrush(Color.FromArgb(0x22, 0xff, 0xff, 0xff));
        var play = new SolidColorBrush(Color.FromArgb(0x70, 0x30, 0x90, 0x30));
        var cursorRow = new SolidColorBrush(Color.FromArgb(0x40, 0x40, 0x70, 0xd0));
        var cursorBrush = new SolidColorBrush(Color.FromRgb(0x50, 0x80, 0xe0));
        context.FillRectangle(new SolidColorBrush(Color.FromRgb(0x1b, 0x1b, 0x22)), new Rect(Bounds.Size));
        for (var v = 0; v < 3; v++)
        {
            var title = Patterns[v] >= 0 ? $"V{v + 1} pat {Patterns[v]:D2}" : $"V{v + 1} -";
            context.DrawText(Text(title, fg), new Point(VoiceX(v), 1));
        }

        var rows = MaxRows;
        for (var r = 0; r < rows; r++)
        {
            var y = (r + 1) * RowHeight;
            if (r % 4 == 0)
            {
                context.FillRectangle(beat, new Rect(0, y, Bounds.Width, RowHeight));
            }

            context.DrawText(Text(r.ToString("D2", CultureInfo.InvariantCulture), dim), new Point(4, y + 1));
            for (var v = 0; v < 3; v++)
            {
                var pattern = PatternOf(v);
                if (pattern is null || r >= pattern.Rows.Count)
                {
                    continue;
                }

                var x = VoiceX(v);
                if (PlayRows[v] == r)
                {
                    context.FillRectangle(play, new Rect(x - 4, y, (CharsPerVoice - 1) * _charWidth + 4, RowHeight));
                }

                if (v == CursorVoice && r == CursorRow)
                {
                    context.FillRectangle(cursorRow, new Rect(x - 4, y, (CharsPerVoice - 1) * _charWidth + 4, RowHeight));
                    var fx = x + (FieldChar[CursorField] * _charWidth);
                    var w = CursorField == 0 ? 3 * _charWidth : _charWidth;
                    if (IsFocused)
                    {
                        context.FillRectangle(cursorBrush, new Rect(fx, y + 1, w, RowHeight - 2));
                    }
                    else
                    {
                        context.DrawRectangle(new Pen(cursorBrush), new Rect(fx, y + 1, w, RowHeight - 2));
                    }
                }

                var row = pattern.Rows[r];
                context.DrawText(Text(RowText(row), row.IsEmpty ? dim : fg), new Point(x, y + 1));
            }
        }
    }

    public static string RowText(PatternRow row)
    {
        var note = Song.NoteName(row.Note);
        var ins = row.Instrument >= 0 && row.Note >= 0 ? row.Instrument.ToString("X2", CultureInfo.InvariantCulture) : "..";
        var cmd = row.Command != 0 ? row.Command.ToString("X1", CultureInfo.InvariantCulture) + row.Param.ToString("X2", CultureInfo.InvariantCulture) : "...";
        return $"{note} {ins} {cmd}";
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
        var p = e.GetPosition(this);
        var row = (int)(p.Y / RowHeight) - 1;
        var voice = Math.Clamp((int)((p.X - LeftMargin) / (CharsPerVoice * _charWidth)), 0, 2);
        var ch = (int)((p.X - VoiceX(voice)) / _charWidth);
        var field = ch < 4 ? 0 : ch < 7 ? (ch == 4 ? 1 : 2) : ch == 7 ? 3 : ch == 8 ? 4 : 5;
        if (row >= 0)
        {
            SetCursor(voice, row, field);
        }

        e.Handled = true;
    }

    protected override void OnGotFocus(FocusChangedEventArgs e)
    {
        base.OnGotFocus(e);
        InvalidateVisual();
    }

    protected override void OnLostFocus(FocusChangedEventArgs e)
    {
        base.OnLostFocus(e);
        InvalidateVisual();
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        base.OnKeyUp(e);
        if (CursorField == 0 && PianoKeys.ContainsKey(e.Key))
        {
            Release?.Invoke(CursorVoice);
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled)
        {
            return;
        }

        e.Handled = HandleKey(e.Key, e.KeyModifiers);
    }

    /// <summary>Handles one key, as typed in the grid. Returns whether it was used.</summary>
    internal bool HandleKey(Key key, KeyModifiers modifiers)
    {
        var pattern = PatternOf(CursorVoice);
        if (pattern is null)
        {
            return false;
        }

        var ctrl = modifiers.HasFlag(KeyModifiers.Control);
        switch (key)
        {
            case Key.Up: SetCursor(CursorVoice, CursorRow - 1); return true;
            case Key.Down: SetCursor(CursorVoice, CursorRow + 1); return true;
            case Key.PageUp: SetCursor(CursorVoice, CursorRow - 16); return true;
            case Key.PageDown: SetCursor(CursorVoice, CursorRow + 16); return true;
            case Key.Home: SetCursor(CursorVoice, 0); return true;
            case Key.End: SetCursor(CursorVoice, int.MaxValue); return true;
            case Key.Left:
                if (CursorField > 0) { SetCursor(CursorVoice, CursorRow, CursorField - 1); }
                else if (CursorVoice > 0) { SetCursor(CursorVoice - 1, CursorRow, Fields - 1); }
                return true;
            case Key.Right:
                if (CursorField < Fields - 1) { SetCursor(CursorVoice, CursorRow, CursorField + 1); }
                else if (CursorVoice < 2) { SetCursor(CursorVoice + 1, CursorRow, 0); }
                return true;
            case Key.Tab:
                SetCursor(modifiers.HasFlag(KeyModifiers.Shift) ? (CursorVoice + 2) % 3 : (CursorVoice + 1) % 3, CursorRow);
                return true;
            case Key.Insert:
                InsertDelete?.Invoke(CursorVoice, CursorRow, true);
                return true;
            case Key.Back:
                if (CursorRow > 0)
                {
                    InsertDelete?.Invoke(CursorVoice, CursorRow - 1, false);
                    SetCursor(CursorVoice, CursorRow - 1);
                }

                return true;
            case Key.Delete:
            case Key.OemPeriod when CursorField != 0:
            case Key.Decimal:
                Edit(r =>
                {
                    if (CursorField == 0) { r.Note = PatternRow.NoNote; r.Instrument = -1; }
                    else if (CursorField <= 2) { r.Instrument = -1; }
                    else { r.Command = 0; r.Param = 0; }
                });
                Advance();
                return true;
        }

        if (ctrl)
        {
            return false;
        }

        if (CursorField == 0)
        {
            if (key is Key.D1 or Key.A)
            {
                Edit(r => { r.Note = PatternRow.NoteOff; r.Instrument = -1; });
                Advance();
                return true;
            }

            if (PianoKeys.TryGetValue(key, out var offset))
            {
                var note = Math.Clamp((Octave * 12) + offset, 0, SoundTables.Notes - 1);
                var instrument = Instrument;
                Edit(r => { r.Note = note; r.Instrument = instrument; });
                Jam?.Invoke(CursorVoice, note);
                Advance();
                return true;
            }

            return false;
        }

        var digit = HexDigit(key);
        if (digit < 0)
        {
            return false;
        }

        var field = CursorField;
        Edit(r =>
        {
            switch (field)
            {
                case 1: r.Instrument = (Math.Max(0, r.Instrument) & 0x0f) | (digit << 4); break;
                case 2: r.Instrument = (Math.Max(0, r.Instrument) & 0xf0) | digit; break;
                case 3: r.Command = digit; break;
                case 4: r.Param = (r.Param & 0x0f) | (digit << 4); break;
                case 5: r.Param = (r.Param & 0xf0) | digit; break;
            }
        });
        Advance();
        return true;
    }

    private void Edit(Action<PatternRow> change) => EditRow?.Invoke(CursorVoice, CursorRow, change);

    private void Advance()
    {
        if (Step > 0)
        {
            SetCursor(CursorVoice, CursorRow + Step);
        }

        InvalidateVisual();
    }

    private static int HexDigit(Key key) => key switch
    {
        >= Key.D0 and <= Key.D9 => key - Key.D0,
        >= Key.NumPad0 and <= Key.NumPad9 => key - Key.NumPad0,
        >= Key.A and <= Key.F => 10 + (key - Key.A),
        _ => -1,
    };
}
