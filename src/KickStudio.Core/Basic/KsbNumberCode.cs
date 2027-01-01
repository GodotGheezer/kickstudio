using System.Globalization;

namespace KickStudio.Core.Basic;

/// <summary>
/// The code for decimal numbers and text. The current decimal number is in the ROM's own place for it. Texts are put
/// together in rt_texts, whose places are numbered.
/// </summary>
internal sealed partial class KsbGenerator
{
    private readonly Dictionary<string, (string Label, byte[] Bytes, double Value)> _numberConstants = new(StringComparer.Ordinal);
    private readonly Dictionary<(int Part, string Key), (string Label, byte[] Bytes)> _textConstants = [];
    private int _numbers;
    private int _texts;

    /// <summary>How many places the program needs for decimal numbers that have to wait.</summary>
    public int NumbersNeeded { get; private set; }

    /// <summary>How many texts the program puts together at the same time.</summary>
    public int TextsNeeded { get; private set; }

    /// <summary>The part that the code is in, whose fixed texts are in memory with it. It is below zero for code that always is.</summary>
    public int Part { get; set; } = -1;

    /// <summary>The fixed texts of a part.</summary>
    public IEnumerable<string> TextConstants(int part) => _textConstants.Where(t => t.Key.Part == part).Select(t => t.Value)
        .Select(t => string.Create(CultureInfo.InvariantCulture, $"{t.Label}: .byte {t.Bytes.Length}, <({t.Label} + 3), >({t.Label} + 3){(t.Bytes.Length > 0 ? ", " : string.Empty)}{Join(t.Bytes)}"));

    private static string Join(byte[] bytes) => string.Join(", ", bytes.Select(b => string.Create(CultureInfo.InvariantCulture, $"${b:x2}")));

    /// <summary>The fixed decimal numbers and the texts that are always in memory.</summary>
    public IEnumerable<string> Constants()
    {
        foreach (var (label, bytes, value) in _numberConstants.Values)
        {
            yield return string.Create(CultureInfo.InvariantCulture, $"{label}: .byte {Join(bytes)}   // {value}");
        }

        foreach (var text in TextConstants(-1))
        {
            yield return text;
        }
    }

    /// <summary>
    /// Keeps the places in use so far for whoever calls the code that follows. The formula of DEF FN is worked out in the
    /// middle of other calculations.
    /// </summary>
    public void KeepTemporaries() => (_temporaries, _numbers, _texts) = (TemporariesNeeded, NumbersNeeded, TextsNeeded);

    private void LoadAddress(string place) => code.Add($"lda #<({place})", $"ldy #>({place})");

    // ----- Decimal numbers -----

    public string NumberConstant(double value)
    {
        var bytes = KsbDecimal.ToBytes(value);
        var key = System.Convert.ToHexString(bytes);
        if (!_numberConstants.TryGetValue(key, out var constant))
        {
            _numberConstants[key] = constant = (string.Create(CultureInfo.InvariantCulture, $"number_{_numberConstants.Count + 1}"), bytes, value);
        }

        return constant.Label;
    }

    /// <summary>Where the five bytes of a number are, if that is known without working anything out.</summary>
    private string? NumberPlace(KsbValue value) => value is KsbDecimalConstant c ? NumberConstant(c.Value) : FixedPlace(value);

    private static string? FixedPlace(KsbValue value) => value switch
    {
        KsbVariableValue { Variable: var v } => v.Label,
        KsbItemValue { Index: KsbConstantValue { Value: var n } } item => n == 0 ? item.Variable.Label
            : string.Create(CultureInfo.InvariantCulture, $"{item.Variable.Label} + {n * item.Variable.ItemSize}"),
        _ => null,
    };

    private string ReserveNumber()
    {
        var place = string.Create(CultureInfo.InvariantCulture, $"num{_numbers++}");
        NumbersNeeded = Math.Max(NumbersNeeded, _numbers);
        return place;
    }

    /// <summary>Makes a decimal value the current number.</summary>
    public void Number(KsbValue value)
    {
        if (NumberPlace(value) is { } known)
        {
            LoadAddress(known);
            code.Add($"jsr {runtime.Use("rt_num_load")}");
            return;
        }

        var mark = (_temporaries, _numbers, _texts);
        switch (value)
        {
            case KsbToDecimal whole:
                Word(whole.Operand);
                code.Add($"jsr {runtime.Use(whole.Operand.IsSigned ? "rt_num_from_integer" : "rt_num_from_word")}");
                break;
            case KsbItemValue item:
                ItemAddress(item);
                code.Add("lda rt_ptr", "ldy rt_ptr + 1", $"jsr {runtime.Use("rt_num_load")}");
                break;
            case KsbDecimalOperation o:
                var swap = o.WorksEitherWay && NumberPlace(o.Left) is null && NumberPlace(o.Right) is not null;
                Pair(swap ? o.Right : o.Left, swap ? o.Left : o.Right, o.Routine);
                break;
            case KsbDecimalRoutine routine:
                routine.Load(this);
                break;
            default:
                throw new InvalidOperationException($"No code for {value}.");
        }

        (_temporaries, _numbers, _texts) = mark;
    }

    /// <summary>Calls a routine that works with two numbers: the left one's address in A and Y, and the right one as the current number.</summary>
    private void Pair(KsbValue left, KsbValue right, string routine)
    {
        var place = NumberPlace(left);
        if (place is null)
        {
            place = ReserveNumber();
            Number(left);
            SaveNumber(place);
        }

        Number(right);
        LoadAddress(place);
        code.Add($"jsr {runtime.Use(routine)}");
    }

    public void CompareNumbers(KsbValue left, KsbValue right) => Pair(left, right, "rt_num_compare");

    /// <summary>Stores the current number.</summary>
    public void SaveNumber(string place)
    {
        LoadAddress(place);
        code.Add($"jsr {runtime.Use("rt_num_store")}");
    }

    private void StoreNumber(KsbValue target, KsbValue value)
    {
        if (FixedPlace(target) is { } place)
        {
            Number(value);
            SaveNumber(place);
            return;
        }

        // Working out the index could need the place of the current number, so it comes first.
        var item = (KsbItemValue)target;
        var index = Prepare(item.Index);
        Number(value);
        ItemAddress(item, index);
        code.Add("lda rt_ptr", "ldy rt_ptr + 1", $"jsr {runtime.Use("rt_num_store")}");
    }

    /// <summary>The end of a loop with a decimal variable. As in V2, the variable ends up one step past the last value.</summary>
    /// <param name="loop">The loop variable.</param>
    /// <param name="step">How much is added each time, if that is fixed.</param>
    /// <param name="stepPlace">Where the step is.</param>
    /// <param name="limitPlace">Where the last value is.</param>
    /// <param name="start">The label of the loop's first line.</param>
    public void NextNumber(KsbVariable loop, double? step, string stepPlace, string limitPlace, string start)
    {
        LoadAddress(stepPlace);
        code.Add($"jsr {runtime.Use("rt_num_load")}");
        LoadAddress(loop.Label);
        code.Add($"jsr {runtime.Use("rt_num_add")}");
        SaveNumber(loop.Label);
        LoadAddress(limitPlace);
        code.Add($"jsr {runtime.Use("rt_num_compare")}");
        if (step is > 0)
        {
            code.Branch("bpl", start);
            return;
        }

        var up = NewLabel("up");
        var done = NewLabel("done");
        if (step is null)
        {
            code.Add($"ldx {stepPlace} + 1");
            code.Branch("bpl", up);
        }

        code.Add("cmp #1");
        code.Branch("bne", start);
        if (step is null)
        {
            code.Branch("beq", done);
            code.Label(up);
            code.Add("cmp #255");
            code.Branch("bne", start);
            code.Label(done);
        }
    }

    // ----- Text -----

    public string TextConstant(byte[] bytes)
    {
        var key = System.Convert.ToHexString(bytes);
        if (!_textConstants.TryGetValue((-1, key), out var constant) && !_textConstants.TryGetValue((Part, key), out constant))
        {
            _textConstants[(Part, key)] = constant = (string.Create(CultureInfo.InvariantCulture, $"string_{_textConstants.Count + 1}"), bytes);
        }

        return constant.Label;
    }

    private string? TextPlace(KsbValue value) => value is KsbTextConstant c ? TextConstant(c.Bytes) : FixedPlace(value);

    private static string PlaceOf(int place) => string.Create(CultureInfo.InvariantCulture, $"rt_texts + {3 * place}");

    private int ReserveText()
    {
        var place = _texts++;
        TextsNeeded = Math.Max(TextsNeeded, _texts);
        code.Add($"ldx #{3 * place}", $"jsr {runtime.Use("rt_text_new")}");
        return place;
    }

    /// <summary>The place of any text. What needs putting together is put together now.</summary>
    public string PrepareText(KsbValue value)
    {
        if (TextPlace(value) is { } known)
        {
            return known;
        }

        var place = ReserveText();
        AppendText(value, place);
        return PlaceOf(place);
    }

    /// <summary>Puts the address of a text's length and place in A and Y.</summary>
    private void TextAddress(KsbValue value)
    {
        if (value is KsbItemValue item && FixedPlace(value) is null)
        {
            ItemAddress(item);
            code.Add("lda rt_ptr", "ldy rt_ptr + 1");
        }
        else
        {
            LoadAddress(PrepareText(value));
        }
    }

    /// <summary>Runs code that needs the place of a text, which stays there meanwhile.</summary>
    public void WithText(KsbValue text, Action<string> use)
    {
        var mark = (_temporaries, _numbers, _texts);
        use(PrepareText(text));
        (_temporaries, _numbers, _texts) = mark;
    }

    /// <summary>Loads a value to where its kind goes: A, A and X, or the current number.</summary>
    public void Load(KsbValue value)
    {
        if (value.Kind == KsbKind.Decimal)
        {
            Number(value);
        }
        else if (value.FitsByte)
        {
            Byte(value);
        }
        else
        {
            Word(value);
        }
    }

    /// <summary>Calls a routine that takes a text's address in A and Y.</summary>
    public void UseText(KsbValue text, string routine)
    {
        var mark = (_temporaries, _numbers, _texts);
        TextAddress(text);
        code.Add($"jsr {runtime.Use(routine)}");
        (_temporaries, _numbers, _texts) = mark;
    }

    /// <summary>Adds a text to the one being put together at a place.</summary>
    private void AppendText(KsbValue value, int place)
    {
        var mark = (_temporaries, _numbers, _texts);
        switch (value)
        {
            case KsbTextConstant { Bytes.Length: 0 }:
                break;
            case KsbJoinValue join:
                foreach (var part in join.Parts)
                {
                    AppendText(part, place);
                }

                break;
            case KsbTextRoutine routine:
                routine.Load(this, place);
                break;
            default:
                TextAddress(value);
                code.Add($"ldx #{3 * place}", $"jsr {runtime.Use("rt_text_append")}");
                break;
        }

        (_temporaries, _numbers, _texts) = mark;
    }

    /// <summary>Adds the text that a routine left in rt_raw.</summary>
    public void AppendRaw(int place)
    {
        LoadAddress("rt_raw");
        code.Add($"ldx #{3 * place}", $"jsr {runtime.Use("rt_text_append")}");
        runtime.Use("rt_raw");
    }

    /// <summary>Adds the character in A.</summary>
    public void AppendCharacter(int place) => code.Add($"ldx #{3 * place}", $"jsr {runtime.Use("rt_text_character")}");

    /// <summary>Adds the character in A, unless it is zero.</summary>
    public void AppendKey(int place) => code.Add($"ldx #{3 * place}", $"jsr {runtime.Use("rt_text_key")}");

    /// <summary>Adds a part of a text, for LEFT$, RIGHT$ and MID$.</summary>
    public void AppendPart(KsbValue text, string routine, int place, params IReadOnlyList<(KsbValue Value, string Low, string? High)> numbers)
    {
        var source = PrepareText(text);
        Pass(numbers);
        LoadAddress(source);
        code.Add($"ldx #{3 * place}", $"jsr {runtime.Use(routine)}");
    }

    public void CompareTexts(KsbValue left, KsbValue right)
    {
        var mark = (_temporaries, _numbers, _texts);
        var (first, second) = (PrepareText(left), PrepareText(right));
        code.Add($"lda #<({first})", "sta rt_a", $"lda #>({first})", "sta rt_a + 1");
        LoadAddress(second);
        code.Add($"jsr {runtime.Use("rt_text_compare")}");
        (_temporaries, _numbers, _texts) = mark;
    }

    private void StoreText(KsbValue target, KsbValue value)
    {
        runtime.Use("rt_text_new");
        var place = 0;
        var isConstant = value is KsbTextConstant;
        if (!isConstant)
        {
            place = ReserveText();
            AppendText(value, place);
        }

        if (FixedPlace(target) is { } known)
        {
            LoadAddress(known);
        }
        else
        {
            ItemAddress((KsbItemValue)target);
            code.Add("lda rt_ptr", "ldy rt_ptr + 1");
        }

        if (value is KsbTextConstant c)
        {
            // The variable gets the text in the program itself. One in a part would go away with it, so that is copied.
            var label = TextConstant(c.Bytes);
            code.Add("sta rt_ptr", "sty rt_ptr + 1", $"lda #<{label}", $"ldy #>{label}");
            if (_textConstants.ContainsKey((-1, System.Convert.ToHexString(c.Bytes))))
            {
                code.Add($"jsr {runtime.Use("rt_text_set")}");
            }
            else
            {
                TextsNeeded = Math.Max(TextsNeeded, _texts + 1);
                code.Add($"ldx #{3 * _texts}", $"jsr {runtime.Use("rt_text_copy")}");
            }
        }
        else
        {
            code.Add($"ldx #{3 * place}", $"jsr {runtime.Use("rt_text_assign")}");
        }
    }

    // ----- PRINT -----

    /// <summary>Prints any value except a fixed whole number.</summary>
    public void Print(KsbValue value)
    {
        switch (value)
        {
            case KsbJoinValue join:
                foreach (var part in join.Parts)
                {
                    Print(part);
                }

                break;
            case { Kind: KsbKind.Text }:
                UseText(value, "rt_text_print");
                break;
            case { Kind: KsbKind.Decimal }:
                Number(value);
                code.Add($"jsr {runtime.Use("rt_num_print")}");
                break;
            default:
                Word(value);
                code.Add($"jsr {runtime.Use(value.IsSigned ? "rt_print_integer" : "rt_print_word")}");
                break;
        }
    }
}
