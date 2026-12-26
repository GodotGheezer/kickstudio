using System.Globalization;
using KickStudio.Core.Assets;

namespace KickStudio.Core.Basic;

/// <summary>Turns <see cref="KsbValue"/>s into 6502 code: a byte ends up in A, 16 bits in A (low) and X (high).</summary>
internal sealed partial class KsbGenerator(KsbCode code, KsbRuntime runtime)
{
    private static readonly Dictionary<int, string> HardwareNames = HardwareSource.All
        .Where(l => l.Address >= 0xd000)
        .GroupBy(l => l.Address)
        .ToDictionary(g => g.Key, g => g.First().Name);

    private int _temporaries;
    private int _labels;

    /// <summary>How many two-byte places the program needs for parts of expressions.</summary>
    public int TemporariesNeeded { get; private set; }

    public string NewLabel(string purpose) => string.Create(CultureInfo.InvariantCulture, $"line_{code.SourceLine}_{purpose}{++_labels}");

    /// <summary>
    /// Something an instruction can use directly, one byte at a time. <paramref name="Setup"/> loads the index register, if
    /// one is needed, and leaves A, X and the carry alone.
    /// </summary>
    private readonly record struct Operand(string Low, string High, string? Setup = null)
    {
        public bool HighIsZero => High == "#0";
    }

    public static string Hex(int address) => string.Create(CultureInfo.InvariantCulture, $"${address:x4}");

    public static string AddressName(int address) => HardwareNames.GetValueOrDefault(address) ?? Hex(address);

    // ----- Operands -----

    private static bool IsSimple(KsbValue value) => value is KsbConstantValue or KsbVariableValue { Variable.IsWhole: true }
        || (value is KsbItemValue { Variable: { Count: <= 256 } v } item && (item.Index is KsbConstantValue || IsByteVariable(item.Index)) && (v.IsByte || v.IsSplit));

    private static bool IsByteVariable(KsbValue value) => value is KsbVariableValue { Variable.IsByte: true };

    /// <summary>A constant, variable or array item that needs no working out, as an operand.</summary>
    private static Operand Direct(KsbValue value)
    {
        switch (value)
        {
            case KsbConstantValue c:
                return new Operand(KsbCode.Byte(c.Value), KsbCode.Byte(c.Value >> 8));
            case KsbVariableValue { Variable: var v }:
                return new Operand(v.Label, v.IsByte ? "#0" : v.Label + " + 1");
            default:
                var item = (KsbItemValue)value;
                var (low, high) = ItemLabels(item.Variable);
                if (item.Index is KsbConstantValue { Value: var n })
                {
                    var offset = n == 0 ? string.Empty : string.Create(CultureInfo.InvariantCulture, $" + {n}");
                    return new Operand(low + offset, high is null ? "#0" : high + offset);
                }

                var index = ((KsbVariableValue)item.Index).Variable.Label;
                return new Operand(low + ", y", high is null ? "#0" : high + ", y", "ldy " + index);
        }
    }

    private static (string Low, string? High) ItemLabels(KsbVariable v) => v.IsByte ? (v.Label, null) : (v.Label + "_lo", v.Label + "_hi");

    /// <summary>An operand for any value. What needs working out is worked out now and kept until <see cref="Release"/>.</summary>
    private Operand Prepare(KsbValue value)
    {
        if (IsSimple(value))
        {
            return Direct(value);
        }

        var place = Reserve();
        if (value.FitsByte)
        {
            Byte(value);
            code.Add($"sta {place}");
            return new Operand(place, "#0");
        }

        Word(value);
        code.Add($"sta {place}", $"stx {place} + 1");
        return new Operand(place, place + " + 1");
    }

    /// <summary>The same, when only the low byte counts.</summary>
    private Operand PrepareByte(KsbValue value)
    {
        if (IsSimple(value))
        {
            return Direct(value);
        }

        var place = Reserve();
        Byte(value);
        code.Add($"sta {place}");
        return new Operand(place, "#0");
    }

    private string Reserve()
    {
        var place = string.Create(CultureInfo.InvariantCulture, $"tmp{_temporaries++}");
        TemporariesNeeded = Math.Max(TemporariesNeeded, _temporaries);
        return place;
    }

    private void Set(Operand operand)
    {
        if (operand.Setup is not null)
        {
            code.Add(operand.Setup);
        }
    }

    // ----- Values -----

    /// <summary>Puts the low byte of a value in A.</summary>
    public void Byte(KsbValue value)
    {
        if (IsSimple(value))
        {
            var operand = Direct(value);
            Set(operand);
            code.Add($"lda {operand.Low}");
            return;
        }

        var mark = (_temporaries, _numbers, _texts);
        switch (value)
        {
            case KsbPeekValue peek:
                Peek(peek.Address);
                break;
            case KsbRoutineValue routine:
                routine.Load(this);
                break;
            case KsbItemValue item:
                Item(item);
                break;
            case KsbFunctionValue { Function: KsbFunction.Not } f:
                Byte(f.Operand);
                code.Add("eor #$ff");
                break;
            case KsbFunctionValue { Function: KsbFunction.Negate } f:
                Byte(f.Operand);
                code.Add("eor #$ff", "clc", "adc #1");
                break;
            case KsbOperationValue { Operator: KsbOperator.Add or KsbOperator.Subtract or KsbOperator.And or KsbOperator.Or } o:
                var (left, right) = Order(o);
                var other = PrepareByte(right);
                Byte(left);
                Set(other);
                code.Add(o.Operator switch
                {
                    KsbOperator.Add => ["clc", $"adc {other.Low}"],
                    KsbOperator.Subtract => ["sec", $"sbc {other.Low}"],
                    KsbOperator.And => [$"and {other.Low}"],
                    _ => (string[])[$"ora {other.Low}"],
                });
                break;
            case KsbOperationValue { Operator: KsbOperator.Multiply } o:
                MultiplyByte(o);
                break;
            case KsbOperationValue { Operator: KsbOperator.Divide } o when o.Left.FitsByte && o.Right.FitsByte:
                DivideBytes(o);
                break;
            default:
                WorkOutWord(value);
                break;
        }

        (_temporaries, _numbers, _texts) = mark;
    }

    /// <summary>Puts a value in A (low) and X (high).</summary>
    public void Word(KsbValue value)
    {
        if (IsSimple(value))
        {
            var operand = Direct(value);
            Set(operand);
            code.Add($"lda {operand.Low}", $"ldx {operand.High}");
        }
        else if (value.FitsByte)
        {
            Byte(value);
            code.Add("ldx #0");
        }
        else
        {
            var mark = (_temporaries, _numbers, _texts);
            WorkOutWord(value);
            (_temporaries, _numbers, _texts) = mark;
        }
    }

    private void WorkOutWord(KsbValue value)
    {
        switch (value)
        {
            case KsbItemValue item:
                Item(item);
                break;
            case KsbRoutineValue routine:
                routine.Load(this);
                break;
            case KsbFunctionValue f:
                Function(f);
                break;
            case KsbToWhole whole:
                Number(whole.Operand);
                code.Add($"jsr {runtime.Use("rt_num_whole")}");
                break;
            case KsbBitsValue:
            case KsbTestValue:
            case KsbOperationValue { IsComparison: true }:
            case KsbOperationValue { IsTruth: true } o when !o.ReadsMemory:
                var no = NewLabel("no");
                var end = NewLabel("end");
                Branch(value, false, no);
                code.Add("lda #$ff");
                code.Branch("bne", end);
                code.Label(no);
                code.Add("lda #0");
                code.Label(end);
                code.Add("tax");
                break;
            case KsbOperationValue { Operator: KsbOperator.Multiply } o:
                MultiplyWord(o);
                break;
            case KsbOperationValue { Operator: KsbOperator.Divide } o:
                DivideWords(o);
                break;
            case KsbOperationValue o:
                var (left, right) = Order(o);
                var other = Prepare(right);
                Word(left);
                Set(other);
                Combine(o.Operator, other);
                break;
            default:
                throw new InvalidOperationException($"No code for {value}.");
        }
    }

    /// <summary>For operators that work either way round, the side that needs no working out goes second.</summary>
    private static (KsbValue Left, KsbValue Right) Order(KsbOperationValue o) =>
        o.Operator != KsbOperator.Subtract && IsSimple(o.Left) && !IsSimple(o.Right) ? (o.Right, o.Left) : (o.Left, o.Right);

    private void Combine(KsbOperator op, Operand other)
    {
        switch (op)
        {
            case KsbOperator.Add when other.HighIsZero:
                code.Add("clc", $"adc {other.Low}", "bcc !+", "inx");
                code.Label("!");
                break;
            case KsbOperator.Subtract when other.HighIsZero:
                code.Add("sec", $"sbc {other.Low}", "bcs !+", "dex");
                code.Label("!");
                break;
            default:
                var (first, next) = op switch
                {
                    KsbOperator.Add => ("clc", "adc"),
                    KsbOperator.Subtract => ("sec", "sbc"),
                    KsbOperator.And => (null, "and"),
                    _ => (null, "ora"),
                };
                if (first is not null)
                {
                    code.Add(first);
                }

                code.Add($"{next} {other.Low}", "sta rt_t", "txa", $"{next} {other.High}", "tax", "lda rt_t");
                break;
        }
    }

    private void Function(KsbFunctionValue f)
    {
        Word(f.Operand);
        switch (f.Function)
        {
            case KsbFunction.Not:
                code.Add("eor #$ff", "tay", "txa", "eor #$ff", "tax", "tya");
                break;
            case KsbFunction.Negate:
                code.Add($"jsr {runtime.Use("rt_negate")}");
                break;
            case KsbFunction.Absolute:
                code.Add("cpx #$80", "bcc !+", $"jsr {runtime.Use("rt_negate")}");
                code.Label("!");
                break;
            default:
                var below = NewLabel("below");
                var end = NewLabel("end");
                if (f.Operand.IsSigned)
                {
                    code.Add("cpx #$80");
                    code.Branch("bcs", below);
                }

                code.Add("stx rt_t", "ora rt_t", "ldx #0", "cmp #0");
                code.Branch("beq", end);
                code.Add("lda #1");
                if (f.Operand.IsSigned)
                {
                    code.Branch("bne", end);
                    code.Label(below);
                    code.Add("lda #$ff", "tax");
                }

                code.Label(end);
                break;
        }
    }

    // ----- Multiplying and dividing -----

    /// <summary>The value and the fixed number it is multiplied by, if there is one.</summary>
    private static (KsbValue Value, int? Factor) Factor(KsbOperationValue o) => o.Right is KsbConstantValue r ? (o.Left, r.Value)
        : o.Left is KsbConstantValue l ? (o.Right, l.Value)
        : (o.Left, null);

    /// <summary>Whether a few shifts and additions beat the general routine.</summary>
    private static bool IsQuick(int factor) => factor > 0 && (int.IsPow2(factor) || (factor < 1024 && int.PopCount(factor) <= 3));

    private void MultiplyByte(KsbOperationValue o)
    {
        var (value, factor) = Factor(o);
        if (factor is { } n && ((n & 0xff) == 0 || IsQuick(n & 0xff)))
        {
            n &= 0xff;
            Byte(value);
            if (n == 0)
            {
                code.Add("lda #0");
                return;
            }

            if (!int.IsPow2(n))
            {
                code.Add("sta rt_a");
            }

            for (var bit = int.Log2(n) - 1; bit >= 0; bit--)
            {
                code.Add("asl");
                if ((n >> bit & 1) != 0)
                {
                    code.Add("clc", "adc rt_a");
                }
            }

            return;
        }

        var (left, right) = Order(o);
        var other = PrepareByte(right);
        Byte(left);
        Set(other);
        code.Add("sta rt_a", $"lda {other.Low}", "sta rt_b", $"jsr {runtime.Use("rt_mul8")}");
    }

    private void MultiplyWord(KsbOperationValue o)
    {
        var (value, factor) = Factor(o);
        if (factor == 0)
        {
            Byte(value);
            code.Add("lda #0", "tax");
            return;
        }

        if (factor is { } n && IsQuick(n))
        {
            var bits = int.Log2(n);
            if (int.IsPow2(n) && bits >= 8)
            {
                Byte(value);
                for (var i = 8; i < bits; i++)
                {
                    code.Add("asl");
                }

                code.Add("tax", "lda #0");
                return;
            }

            // The number so far is in A and rt_t.
            Word(value);
            code.Add("stx rt_t");
            if (!int.IsPow2(n))
            {
                code.Add("sta rt_a", "stx rt_a + 1");
            }

            for (var bit = bits - 1; bit >= 0; bit--)
            {
                code.Add("asl", "rol rt_t");
                if ((n >> bit & 1) != 0)
                {
                    code.Add("clc", "adc rt_a");
                    if (value.FitsByte)
                    {
                        code.Add("bcc !+", "inc rt_t");
                        code.Label("!");
                    }
                    else
                    {
                        code.Add("tay", "lda rt_t", "adc rt_a + 1", "sta rt_t", "tya");
                    }
                }
            }

            code.Add("ldx rt_t");
            return;
        }

        var (left, right) = Order(o);
        var bytes = left.FitsByte && right.FitsByte;
        var other = Prepare(right);
        LoadPair(left, other, bytes);
        code.Add($"jsr {runtime.Use(bytes ? "rt_mul8" : "rt_mul16")}");
    }

    /// <summary>Puts two numbers in rt_a and rt_b.</summary>
    private void LoadPair(KsbValue left, Operand right, bool bytes)
    {
        if (bytes)
        {
            Byte(left);
            Set(right);
            code.Add("sta rt_a", $"lda {right.Low}", "sta rt_b");
        }
        else
        {
            Word(left);
            Set(right);
            code.Add("sta rt_a", "stx rt_a + 1", $"lda {right.Low}", "sta rt_b", $"lda {right.High}", "sta rt_b + 1");
        }
    }

    private void DivideBytes(KsbOperationValue o)
    {
        if (o.Right is KsbConstantValue { Value: var n } && int.IsPow2(n))
        {
            Byte(o.Left);
            for (var i = int.Log2(n); i > 0; i--)
            {
                code.Add("lsr");
            }

            return;
        }

        LoadPair(o.Left, Prepare(o.Right), bytes: true);
        code.Add($"jsr {runtime.Use("rt_div8")}");
    }

    private void DivideWords(KsbOperationValue o)
    {
        if (!o.Left.IsSigned && o.Right is KsbConstantValue { Value: > 0 and var n } && int.IsPow2(n))
        {
            var bits = int.Log2(n);
            Word(o.Left);
            if (bits >= 8)
            {
                code.Add("txa");
                for (var i = 8; i < bits; i++)
                {
                    code.Add("lsr");
                }

                code.Add("ldx #0");
                return;
            }

            code.Add("stx rt_t");
            for (var i = 0; i < bits; i++)
            {
                code.Add("lsr rt_t", "ror");
            }

            code.Add("ldx rt_t");
            return;
        }

        LoadPair(o.Left, Prepare(o.Right), bytes: false);
        code.Add($"jsr {runtime.Use(o.Left.IsSigned || o.Right.IsSigned ? "rt_div16_signed" : "rt_div16")}");
    }

    // ----- Memory and arrays -----

    /// <summary>A fixed address plus a byte, which an index register can do.</summary>
    private static bool IsIndexed(KsbValue address, out int start, out KsbValue index)
    {
        (start, index) = address switch
        {
            KsbOperationValue { Operator: KsbOperator.Add, Left: KsbConstantValue c } o => (c.Value, o.Right),
            KsbOperationValue { Operator: KsbOperator.Add, Right: KsbConstantValue c } o => (c.Value, o.Left),
            _ => (0, address),
        };
        return start >= 0 && index.FitsByte && start + index.Maximum <= 0xffff;
    }

    private void Peek(KsbValue address)
    {
        if (address is KsbConstantValue c)
        {
            code.Add($"lda {AddressName(c.Value)}");
        }
        else if (IsIndexed(address, out var start, out var index))
        {
            Index(index);
            code.Add($"lda {AddressName(start)}, y");
        }
        else
        {
            Word(address);
            code.Add("sta rt_ptr", "stx rt_ptr + 1", "ldy #0", "lda (rt_ptr), y");
        }
    }

    /// <summary>Puts a byte in Y.</summary>
    private void Index(KsbValue index)
    {
        if (index is KsbConstantValue or KsbVariableValue { Variable.IsWhole: true })
        {
            code.Add($"ldy {Direct(index).Low}");
        }
        else
        {
            Byte(index);
            code.Add("tay");
        }
    }

    public void Poke(KsbValue address, KsbValue value)
    {
        var mark = (_temporaries, _numbers, _texts);
        if (address is KsbConstantValue c)
        {
            Byte(value);
            code.Add($"sta {AddressName(c.Value)}");
        }
        else if (IsIndexed(address, out var start, out var index))
        {
            var place = PrepareByte(index);
            if (place.Setup is not null)
            {
                Byte(index);
                code.Add($"sta {(place = new Operand(Reserve(), "#0")).Low}");
            }

            Byte(value);
            code.Add($"ldy {place.Low}", $"sta {AddressName(start)}, y");
        }
        else
        {
            var operand = PrepareByte(value);
            Word(address);
            code.Add("sta rt_ptr", "stx rt_ptr + 1");
            Set(operand);
            code.Add($"lda {operand.Low}", "ldy #0", "sta (rt_ptr), y");
        }

        (_temporaries, _numbers, _texts) = mark;
    }

    /// <summary>Loads an array item whose index has to be worked out first. A WORD ends up in A and X.</summary>
    private void Item(KsbItemValue item)
    {
        var v = item.Variable;
        if (v.IsByte || v.IsSplit)
        {
            if (v.Count <= 256)
            {
                Index(item.Index);
                var (low, high) = ItemLabels(v);
                code.Add($"lda {low}, y");
                if (high is not null)
                {
                    code.Add($"ldx {high}, y");
                }

                return;
            }

            ItemAddress(item);
            code.Add("ldy #0", "lda (rt_ptr), y");
            return;
        }

        ItemAddress(item);
        code.Add("ldy #1", "lda (rt_ptr), y", "tax", "dey", "lda (rt_ptr), y");
    }

    /// <summary>Puts the address of an array item in rt_ptr.</summary>
    /// <param name="item">The item.</param>
    /// <param name="index">Where its index is when that has been worked out already.</param>
    private void ItemAddress(KsbItemValue item, Operand? index = null)
    {
        var label = item.Variable.Label;
        if (index is { } known)
        {
            Set(known);
            code.Add($"lda {known.Low}", $"ldx {known.High}");
        }
        else
        {
            Word(item.Index);
        }

        switch (item.Variable.ItemSize)
        {
            case 2:
                code.Add("stx rt_t", "asl", "rol rt_t", "ldx rt_t");
                break;
            case 3:
                code.Add($"jsr {runtime.Use("rt_times_3")}");
                break;
            case 5:
                code.Add($"jsr {runtime.Use("rt_times_5")}");
                break;
        }

        code.Add("clc", $"adc #<{label}", "sta rt_ptr", "txa", $"adc #>{label}", "sta rt_ptr + 1");
    }

    /// <summary>Stores a value in a variable or an array item of the same kind.</summary>
    public void Store(KsbValue target, KsbValue value)
    {
        var mark = (_temporaries, _numbers, _texts);
        var v = target is KsbItemValue i ? i.Variable : ((KsbVariableValue)target).Variable;
        if (v.IsText)
        {
            StoreText(target, value);
        }
        else if (v.IsDecimal)
        {
            StoreNumber(target, value);
        }
        else
        {
            StoreWhole(target, v, value);
        }

        (_temporaries, _numbers, _texts) = mark;
    }

    private void StoreWhole(KsbValue target, KsbVariable v, KsbValue value)
    {
        if (IsSimple(target))
        {
            if (StepByOne(target, v, value))
            {
                return;
            }

            var place = Direct(target);
            if (value is KsbConstantValue c && !v.IsByte && (c.Value & 0xff) == (c.Value >> 8 & 0xff))
            {
                Set(place);
                code.Add($"lda {KsbCode.Byte(c.Value)}", $"sta {place.Low}", $"sta {place.High}");
                return;
            }

            Load(value, v);
            Set(place);
            code.Add($"sta {place.Low}");
            if (!v.IsByte)
            {
                // STX has no form with Y as the index.
                code.Add(place.Setup is null ? [$"stx {place.High}"] : ["txa", $"sta {place.High}"]);
            }

            return;
        }

        var item = (KsbItemValue)target;
        if (v.Count <= 256)
        {
            var index = Reserve();
            Byte(item.Index);
            code.Add($"sta {index}");
            Load(value, v);
            code.Add($"ldy {index}");
            var (low, high) = ItemLabels(v);
            code.Add($"sta {low}, y");
            if (high is not null)
            {
                code.Add("txa", $"sta {high}, y");
            }

            return;
        }

        var operand = v.IsByte ? PrepareByte(value) : Prepare(value);
        ItemAddress(item);
        Set(operand);
        if (v.IsByte)
        {
            code.Add($"lda {operand.Low}", "ldy #0", "sta (rt_ptr), y");
        }
        else
        {
            // LDX has a form with Y as the index, and so has LDA.
            code.Add($"ldx {operand.High}", $"lda {operand.Low}", "ldy #0", "sta (rt_ptr), y", "iny", "txa", "sta (rt_ptr), y");
        }
    }

    private void Load(KsbValue value, KsbVariable v)
    {
        if (v.IsByte)
        {
            Byte(value);
        }
        else
        {
            Word(value);
        }
    }

    /// <summary>X = X + 1 and X = X - 1 are single instructions.</summary>
    private bool StepByOne(KsbValue target, KsbVariable v, KsbValue value)
    {
        if (value is not KsbOperationValue { Operator: KsbOperator.Add or KsbOperator.Subtract, Right: KsbConstantValue { Value: 1 } } o
            || o.Left != target || Direct(target) is not { Setup: null } place)
        {
            return false;
        }

        if (o.Operator == KsbOperator.Add)
        {
            code.Add($"inc {place.Low}");
            if (!v.IsByte)
            {
                code.Add("bne !+", $"inc {place.High}");
                code.Label("!");
            }
        }
        else
        {
            if (!v.IsByte)
            {
                code.Add($"lda {place.Low}", "bne !+", $"dec {place.High}");
                code.Label("!");
            }

            code.Add($"dec {place.Low}");
        }

        return true;
    }

    // ----- Conditions -----

    /// <summary>Goes to a label when a condition is true, or when it is false.</summary>
    public void Branch(KsbValue condition, bool when, string label)
    {
        var mark = (_temporaries, _numbers, _texts);
        switch (condition)
        {
            case KsbConstantValue c:
                if (c.Value != 0 == when)
                {
                    code.Add($"jmp {label}");
                }

                break;
            case KsbFunctionValue { Function: KsbFunction.Not, Operand: { IsTruth: true } operand }:
                Branch(operand, !when, label);
                break;
            case KsbOperationValue { Operator: KsbOperator.And or KsbOperator.Or, IsTruth: true, Right.ReadsMemory: false } o:
                // The right side doesn't matter once the left side decides it.
                if (o.Operator == KsbOperator.And != when)
                {
                    Branch(o.Left, when, label);
                    Branch(o.Right, when, label);
                }
                else
                {
                    var skip = NewLabel("skip");
                    Branch(o.Left, !when, skip);
                    Branch(o.Right, when, label);
                    code.Label(skip);
                }

                break;
            case KsbOperationValue { IsComparison: true } o:
                Compare(o, when, label);
                break;
            case KsbBitsValue bits:
                bits.Load(this);
                code.Branch(bits.TrueWhenZero == when ? "beq" : "bne", label);
                break;
            case KsbTestValue test:
                test.Load(this);
                code.Branch((test.Operator, when) switch
                {
                    (KsbOperator.Equal, true) or (KsbOperator.NotEqual, false) => "beq",
                    (KsbOperator.Equal, false) or (KsbOperator.NotEqual, true) => "bne",
                    (KsbOperator.Less, true) or (KsbOperator.GreaterOrEqual, false) => "bmi",
                    _ => "bpl",
                }, label);
                break;
            case { Kind: KsbKind.Decimal }:
                // The first byte of a decimal number is only zero for zero.
                if (NumberPlace(condition) is { } place)
                {
                    code.Add($"lda {place}");
                }
                else
                {
                    Number(condition);
                    code.Add("lda FAC_EXPONENT");
                }

                code.Branch(when ? "bne" : "beq", label);
                break;
            default:
                if (condition.FitsByte)
                {
                    Byte(condition);
                    if (!SetsZeroFlag(condition))
                    {
                        code.Add("cmp #0");
                    }
                }
                else
                {
                    Word(condition);
                    code.Add("stx rt_t", "ora rt_t");
                }

                code.Branch(when ? "bne" : "beq", label);
                break;
        }

        (_temporaries, _numbers, _texts) = mark;
    }

    /// <summary>Whether loading the value ends with an instruction that sets the zero flag from A.</summary>
    private static bool SetsZeroFlag(KsbValue value) => IsSimple(value)
        || value is KsbPeekValue
        || value is KsbOperationValue { Operator: KsbOperator.Add or KsbOperator.Subtract or KsbOperator.And or KsbOperator.Or };

    private void Compare(KsbOperationValue o, bool when, string label)
    {
        var (op, left, right) = (o.Operator, o.Left, o.Right);
        if (!when)
        {
            op = op switch
            {
                KsbOperator.Equal => KsbOperator.NotEqual,
                KsbOperator.NotEqual => KsbOperator.Equal,
                KsbOperator.Less => KsbOperator.GreaterOrEqual,
                KsbOperator.LessOrEqual => KsbOperator.Greater,
                KsbOperator.Greater => KsbOperator.LessOrEqual,
                _ => KsbOperator.Less,
            };
        }

        // The CPU has "less" and "not less", so the other two become one of those.
        if (op is KsbOperator.Greater or KsbOperator.LessOrEqual && right is KsbConstantValue { Value: var n } && n < Math.Max(left.Maximum, 255))
        {
            right = new KsbConstantValue(n + 1);
            op = op == KsbOperator.Greater ? KsbOperator.GreaterOrEqual : KsbOperator.Less;
        }
        else if (op is KsbOperator.Greater or KsbOperator.LessOrEqual || (op is KsbOperator.Equal or KsbOperator.NotEqual && IsSimple(left) && !IsSimple(right)))
        {
            (left, right) = (right, left);
            op = op switch
            {
                KsbOperator.Greater => KsbOperator.Less,
                KsbOperator.LessOrEqual => KsbOperator.GreaterOrEqual,
                _ => op,
            };
        }

        var other = Prepare(right);
        if (left.FitsByte && right.FitsByte)
        {
            Byte(left);
            Set(other);
            if (other.Low != "#0" || op is KsbOperator.Less or KsbOperator.GreaterOrEqual || !SetsZeroFlag(left))
            {
                code.Add($"cmp {other.Low}");
            }

            code.Branch(op switch
            {
                KsbOperator.Equal => "beq",
                KsbOperator.NotEqual => "bne",
                KsbOperator.Less => "bcc",
                _ => "bcs",
            }, label);
            return;
        }

        Word(left);
        Set(other);
        if (op is KsbOperator.Equal or KsbOperator.NotEqual)
        {
            // CPX has no form with Y as the index.
            code.Add($"cmp {other.Low}");
            if (op == KsbOperator.Equal)
            {
                code.Add("bne !+");
            }
            else
            {
                code.Branch("bne", label);
            }

            code.Add("txa", $"cmp {other.High}");
            code.Branch(op == KsbOperator.Equal ? "beq" : "bne", label);
            if (op == KsbOperator.Equal)
            {
                code.Label("!");
            }

            return;
        }

        code.Add($"cmp {other.Low}", "txa", $"sbc {other.High}");
        if (left.IsSigned || right.IsSigned)
        {
            code.Add("bvc !+", "eor #$80");
            code.Label("!");
            code.Branch(op == KsbOperator.Less ? "bmi" : "bpl", label);
        }
        else
        {
            code.Branch(op == KsbOperator.Less ? "bcc" : "bcs", label);
        }
    }

    // ----- Game commands -----

    /// <summary>
    /// Works out several numbers and then loads each into a place in zero page. What needs working out comes first, because
    /// that can use the same places.
    /// </summary>
    /// <param name="values">The numbers, with where the low byte goes, and the high byte if it counts.</param>
    public void Pass(params IReadOnlyList<(KsbValue Value, string Low, string? High)> values)
    {
        var mark = (_temporaries, _numbers, _texts);
        var operands = values.Select(v => v.High is null ? PrepareByte(v.Value) : Prepare(v.Value)).ToList();
        for (var i = 0; i < operands.Count; i++)
        {
            Set(operands[i]);
            code.Add($"lda {operands[i].Low}", $"sta {values[i].Low}");
            if (values[i].High is { } high)
            {
                code.Add($"lda {operands[i].High}", $"sta {high}");
            }
        }

        (_temporaries, _numbers, _texts) = mark;
    }

    public void Add(params ReadOnlySpan<string> instructions) => code.Add(instructions);

    public string Use(string routine) => runtime.Use(routine);

    // ----- FOR -----

    /// <summary>Stores the last value of a loop, held at the limits of the loop variable's type.</summary>
    public void StoreLimit(KsbValue limit, KsbVariable loop, string label)
    {
        if (loop.IsByte)
        {
            if (limit.FitsByte)
            {
                Byte(limit);
            }
            else
            {
                var fits = NewLabel("fits");
                Word(limit);
                code.Add("cpx #0");
                code.Branch("beq", fits);
                if (limit.IsSigned)
                {
                    code.Add("cpx #$80", "lda #0");
                    code.Branch("bcs", fits);
                }

                code.Add("lda #255");
                code.Label(fits);
            }

            code.Add($"sta {label}");
            return;
        }

        Word(limit);
        if (loop.Type == KsbType.Word && limit.IsSigned)
        {
            code.Add("cpx #$80", "bcc !+", "lda #0", "tax");
            code.Label("!");
        }
        else if (loop.Type == KsbType.Integer && limit.Maximum > short.MaxValue)
        {
            code.Add("cpx #$80", "bcc !+", "lda #$ff", "ldx #$7f");
            code.Label("!");
        }

        code.Add($"sta {label}", $"stx {label} + 1");
    }

    /// <summary>
    /// The end of a loop. It looks whether another step fits before it takes one, so a loop can end at the largest or
    /// smallest number of its type.
    /// </summary>
    /// <param name="loop">The loop variable.</param>
    /// <param name="step">How much is added each time.</param>
    /// <param name="limit">The last value when it is a fixed number.</param>
    /// <param name="limitLabel">Where the last value is kept otherwise.</param>
    /// <param name="start">The label of the loop's first line.</param>
    public void Next(KsbVariable loop, int step, int? limit, string limitLabel, string start)
    {
        var v = Direct(new KsbVariableValue(loop));
        var end = limit is { } n ? Direct(new KsbConstantValue(n)) : new Operand(limitLabel, loop.IsByte ? "#0" : limitLabel + " + 1");
        var size = Math.Abs(step);
        var done = NewLabel("done");
        var (high, low) = step > 0 ? (end, v) : (v, end);
        if (loop.IsByte)
        {
            if (size > 255)
            {
                return;
            }

            if (size == 1)
            {
                code.Add($"lda {low.Low}", $"cmp {high.Low}");
                code.Branch("bcs", done);
                code.Add(step > 0 ? $"inc {v.Low}" : $"dec {v.Low}", $"jmp {start}");
                code.Label(done);
                return;
            }

            code.Add($"lda {high.Low}", "sec", $"sbc {low.Low}");
            code.Branch("bcc", done);
            code.Add($"cmp #{size}");
            code.Branch("bcc", done);
            code.Add($"lda {v.Low}");
            code.Add(step > 0 ? ["clc", $"adc #{size}"] : ["sec", $"sbc #{size}"]);
            code.Add($"sta {v.Low}", $"jmp {start}");
            code.Label(done);
            return;
        }

        if (loop.Type == KsbType.Integer)
        {
            code.Add($"lda {high.Low}", $"cmp {low.Low}", $"lda {high.High}", $"sbc {low.High}", "bvc !+", "eor #$80");
            code.Label("!");
            code.Branch("bmi", done);
        }

        // The distance left to go, against the size of a step.
        code.Add($"lda {high.Low}", "sec", $"sbc {low.Low}", "tay", $"lda {high.High}", $"sbc {low.High}");
        if (loop.Type == KsbType.Word)
        {
            code.Branch("bcc", done);
        }

        code.Add($"cpy {KsbCode.Byte(size)}", $"sbc {KsbCode.Byte(size >> 8)}");
        code.Branch("bcc", done);
        Store(new KsbVariableValue(loop), new KsbOperationValue(step > 0 ? KsbOperator.Add : KsbOperator.Subtract, new KsbVariableValue(loop), new KsbConstantValue(size), loop.Minimum, loop.Maximum));
        code.Add($"jmp {start}");
        code.Label(done);
    }
}
