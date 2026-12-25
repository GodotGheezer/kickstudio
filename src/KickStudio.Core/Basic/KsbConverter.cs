using System.Globalization;
using KickStudio.Core.Assets;
using KickStudio.Core.Build;

namespace KickStudio.Core.Basic;

/// <summary>Converts a KickStudio BASIC (.ksb) program to Kick Assembler source.</summary>
public sealed class KsbConverter
{
    /// <summary>The first address the program can't use: BASIC's ROM covers the memory from here.</summary>
    private const int EndOfMemory = 0xa000;

    private readonly string _path;
    private readonly string[] _lines;
    private readonly List<Diagnostic> _diagnostics;
    private readonly KsbCode _code = new();
    private readonly KsbRuntime _runtime = new();
    private readonly KsbGenerator _generator;
    private readonly KsbNames _names;
    private readonly Dictionary<string, KsbSpan> _labels = new(StringComparer.Ordinal);
    private readonly List<(byte[] Bytes, string Label)> _texts = [];
    private readonly List<(string Label, bool IsByte)> _limits = [];
    private readonly List<KsbTarget> _restores = [];
    private int _commentedLine;
    private bool _forExport;

    private KsbConverter(KsbSource source, string text, string path, List<Diagnostic> diagnostics)
    {
        _path = path;
        _lines = text.Split('\n').Select(l => l.TrimEnd('\r')).ToArray();
        _diagnostics = diagnostics;
        _generator = new KsbGenerator(_code, _runtime);
        _names = new KsbNames(source, path, diagnostics);
    }

    /// <param name="Output">The converted program, or null when there are errors.</param>
    /// <param name="Diagnostics">Errors and warnings, at their place in the .ksb file.</param>
    public sealed record Result(KsbOutput? Output, IReadOnlyList<Diagnostic> Diagnostics);

    /// <param name="text">The program.</param>
    /// <param name="path">Its file, for the diagnostics.</param>
    /// <param name="forExport">True for a copy to go on working with, instead of a file in the build folder.</param>
    public static Result Convert(string text, string path, bool forExport = false)
    {
        var diagnostics = new List<Diagnostic>();
        var source = KsbParser.Parse(text, path, diagnostics);
        var converter = new KsbConverter(source, text, path, diagnostics) { _forExport = forExport };
        converter.Write(source);
        var hasErrors = diagnostics.Any(d => d.Severity == DiagnosticSeverity.Error);
        return new Result(hasErrors ? null : converter._code.ToOutput(), [.. diagnostics.OrderBy(d => d.Line).ThenBy(d => d.Column)]);
    }

    private void Write(KsbSource source)
    {
        FindLabels(source.Statements);

        _code.Text($"// Made by KickStudio from {Path.GetFileName(_path)}.{(_forExport ? string.Empty : " Every build writes this file again.")}");
        _code.Text($"#import \"{HardwareSource.FileName}\"");
        _code.Text(string.Empty);
        _code.Source(KsbRuntime.ZeroPage);
        foreach (var (name, value) in _names.Constants)
        {
            _code.Text(string.Create(CultureInfo.InvariantCulture, $".const const_{KsbNames.LabelPart(name)} = {value}"));
        }

        _code.Text(string.Empty);
        _code.Text("BasicUpstart2(start)");
        _code.Label("start");
        _code.Add("tsx", "stx rt_stack", $"jsr {_runtime.Use("rt_clear")}");
        if (_data.Count > 0)
        {
            Restore("data_start");
        }

        Write(source.Statements);

        _code.SourceLine = 0;
        _code.Text(string.Empty);
        _code.Text("        // The end of the program: back to READY.");
        _code.Label("rt_end");
        _code.Add("ldx rt_stack", "txs", "rts");
        foreach (var target in _restores)
        {
            CheckTarget(target);
        }

        WriteData();
        foreach (var routine in _runtime.Source())
        {
            _code.Text(string.Empty);
            _code.Source(routine);
        }

        if (_texts.Count > 0)
        {
            _code.Text(string.Empty);
        }

        foreach (var (bytes, label) in _texts)
        {
            _code.Label(label);
            _code.Source("        .byte " + string.Join(", ", bytes.Append((byte)0).Select(b => string.Create(CultureInfo.InvariantCulture, $"${b:x2}"))));
        }

        WriteVariables();
    }

    // ----- Labels and DATA -----

    private readonly List<(int Value, string? Label)> _data = [];

    private void FindLabels(List<KsbStatement> statements)
    {
        var waiting = new List<string>();
        Visit(statements);

        void Visit(List<KsbStatement> list)
        {
            foreach (var statement in list)
            {
                switch (statement)
                {
                    case KsbLabel label:
                        if (!_labels.TryAdd(label.Name, label.Span))
                        {
                            _names.Error($"There is a {(char.IsAsciiDigit(label.Name[0]) ? "line" : "label")} {label.Name} already, on line {_labels[label.Name].Line} of the file.", label.Span);
                        }

                        waiting.Add(label.Name);
                        break;
                    case KsbData data:
                        foreach (var item in data.Items)
                        {
                            var value = _names.Constant(item, "DATA needs fixed numbers for now.") ?? 0;
                            _data.Add((value, null));
                            if (waiting.Count > 0)
                            {
                                foreach (var label in waiting)
                                {
                                    _dataLabels[label] = _data.Count - 1;
                                }

                                waiting.Clear();
                            }
                        }

                        break;
                    case KsbIf i:
                        Visit(i.Then);
                        Visit(i.Else ?? []);
                        break;
                    case KsbFor f:
                        Visit(f.Body);
                        break;
                    case KsbWhile w:
                        Visit(w.Body);
                        break;
                }
            }
        }
    }

    // The index of the first DATA item after each label.
    private readonly Dictionary<string, int> _dataLabels = new(StringComparer.Ordinal);

    private static string LabelOf(string name) => "lbl_" + KsbNames.LabelPart(name);

    private bool CheckTarget(KsbTarget target)
    {
        if (_labels.ContainsKey(target.Name))
        {
            return true;
        }

        _names.Error(char.IsAsciiDigit(target.Name[0]) ? $"There is no line {target.Name}." : $"There is no label {target.Name}. Write {target.Name.ToLowerInvariant()}: at the start of a line to make one.", target.Span);
        return false;
    }

    private void Restore(string label) => _code.Add($"lda #<{label}", "sta rt_data", $"lda #>{label}", "sta rt_data + 1");

    private void WriteData()
    {
        if (_data.Count == 0)
        {
            return;
        }

        // The numbers of a program that only has bytes take one byte each.
        var bytes = _data.All(d => d.Value is >= 0 and <= 255);
        var wanted = _restores.Where(r => _dataLabels.ContainsKey(r.Name)).ToLookup(r => _dataLabels[r.Name], r => r.Name);
        _code.Text(string.Empty);
        _code.Text($".const DATA_ITEM_SIZE = {(bytes ? 1 : 2)}");
        _code.Label("data_start");
        var row = new List<int>();
        for (var i = 0; i < _data.Count; i++)
        {
            if (wanted[i].Any())
            {
                Flush();
                foreach (var name in wanted[i].Distinct())
                {
                    _code.Label("data_" + KsbNames.LabelPart(name));
                }
            }

            row.Add(_data[i].Value & (bytes ? 0xff : 0xffff));
            if (row.Count == 16)
            {
                Flush();
            }
        }

        Flush();
        _code.Label("data_end");

        void Flush()
        {
            if (row.Count > 0)
            {
                _code.Source($"        {(bytes ? ".byte" : ".word")} {string.Join(", ", row.Select(v => v.ToString(CultureInfo.InvariantCulture)))}");
                row.Clear();
            }
        }
    }

    private void WriteVariables()
    {
        _code.Text(string.Empty);
        _code.Text("// Variables. They are not part of the program file, and rt_clear sets them to zero.");
        _code.Text("* = * \"Variables\" virtual");
        _code.Label("vars_start");
        for (var i = KsbRuntime.FastTemporaries; i < _generator.TemporariesNeeded; i++)
        {
            _code.Source(string.Create(CultureInfo.InvariantCulture, $"tmp{i}: .word 0"));
        }

        foreach (var (label, isByte) in _limits)
        {
            _code.Source($"{label}: {(isByte ? ".byte" : ".word")} 0");
        }

        foreach (var v in _names.Variables)
        {
            if (v.Sizes is null)
            {
                _code.Source($"{v.Label}: {(v.IsByte ? ".byte" : ".word")} 0");
            }
            else if (v.IsSplit)
            {
                _code.Source(string.Create(CultureInfo.InvariantCulture, $"{v.Label}_lo: .fill {v.Count}, 0\n{v.Label}_hi: .fill {v.Count}, 0"));
            }
            else
            {
                _code.Source(string.Create(CultureInfo.InvariantCulture, $"{v.Label}: .fill {(v.IsByte ? v.Count : 2 * v.Count)}, 0"));
            }
        }

        _code.Label("vars_end");
        _code.Source(string.Create(CultureInfo.InvariantCulture, $".errorif vars_end > {KsbGenerator.Hex(EndOfMemory)}, \"The program and its variables are too big. They end at $\" + toHexString(vars_end) + \", and BASIC's ROM begins at {KsbGenerator.Hex(EndOfMemory)}.\""));
    }

    // ----- Statements -----

    private void Write(List<KsbStatement> statements)
    {
        foreach (var statement in statements)
        {
            Begin(statement.Span.Line);
            Write(statement);
        }
    }

    /// <summary>Notes which line the code that follows comes from, and shows the line above its code.</summary>
    private void Begin(int line)
    {
        _code.SourceLine = line;
        if (line > _commentedLine && line <= _lines.Length)
        {
            _commentedLine = line;
            _code.Text(string.Empty);
            _code.Text("        // " + _lines[line - 1].Trim());
        }
    }

    private void Write(KsbStatement statement)
    {
        switch (statement)
        {
            case KsbLabel label:
                _code.Label(LabelOf(label.Name));
                break;
            case KsbAssign assign:
                var target = _names.BindTarget(assign.Target);
                var value = _names.Bind(assign.Value);
                if (target is not null)
                {
                    var variable = target is KsbItemValue i ? i.Variable : ((KsbVariableValue)target).Variable;
                    CheckFits(value, variable.Minimum, variable.Maximum, $"{variable.Name} is {(variable.Type == KsbType.Integer ? "an" : "a")} {variable.TypeName}", assign.Value.Span);
                    _generator.Store(target, value);
                }

                break;
            case KsbPoke poke:
                var address = _names.Bind(poke.Address);
                var number = _names.Bind(poke.Value);
                _names.CheckAddress(address, poke.Address.Span);
                CheckFits(number, 0, 255, "POKE stores one byte", poke.Value.Span);
                _generator.Poke(address, number);
                break;
            case KsbIf i:
                WriteIf(i);
                break;
            case KsbFor f:
                WriteFor(f);
                break;
            case KsbWhile w:
                var loop = _generator.NewLabel("while");
                var end = _generator.NewLabel("wend");
                _code.Label(loop);
                _generator.Branch(_names.Bind(w.Condition), false, end);
                Write(w.Body);
                Begin(w.WendSpan.Line);
                _code.Add($"jmp {loop}");
                _code.Label(end);
                break;
            case KsbJump jump:
                if (CheckTarget(jump.Target))
                {
                    _code.Add($"{(jump.Subroutine ? "jsr" : "jmp")} {LabelOf(jump.Target.Name)}");
                }

                break;
            case KsbOn on:
                WriteOn(on);
                break;
            case KsbReturn:
                _code.Add("rts");
                break;
            case KsbEnd:
                _code.Add("jmp rt_end");
                break;
            case KsbPrint print:
                WritePrint(print);
                break;
            case KsbData:
                break;
            case KsbRead read:
                if (_data.Count == 0)
                {
                    _names.Error("READ needs DATA somewhere in the program.", read.Span);
                }

                foreach (var place in read.Targets)
                {
                    if (_names.BindTarget(place) is { } bound)
                    {
                        _code.Add($"jsr {_runtime.Use("rt_read")}");
                        _generator.Store(bound, null);
                    }
                }

                break;
            case KsbRestore restore:
                WriteRestore(restore);
                break;
            case KsbSys sys:
                var routine = _names.Bind(sys.Address);
                _names.CheckAddress(routine, sys.Address.Span);
                if (routine is KsbConstantValue c)
                {
                    _code.Add($"jsr {KsbGenerator.Hex(c.Value & 0xffff)}");
                }
                else
                {
                    _generator.Word(routine);
                    _code.Add("sta rt_ptr", "stx rt_ptr + 1", $"jsr {_runtime.Use("rt_sys")}");
                }

                break;
            case KsbWait wait:
                WriteWait(wait);
                break;
            case KsbAsm asm:
                for (var n = 0; n < asm.Lines.Count; n++)
                {
                    _code.PassThrough(asm.Lines[n], asm.FirstLine + n);
                }

                _commentedLine = Math.Max(_commentedLine, asm.FirstLine + asm.Lines.Count);
                break;
            default:
                throw new InvalidOperationException($"No code for {statement}.");
        }
    }

    private void CheckFits(KsbValue value, int minimum, int maximum, string what, KsbSpan span)
    {
        if (value is KsbConstantValue { Value: var n } && (n < minimum || n > maximum))
        {
            var size = maximum == 255 ? 256 : 65536;
            var wrapped = ((n - minimum) % size + size) % size + minimum;
            _names.Warning($"{n} doesn't fit: {what}, so it becomes {wrapped}.", span);
        }
    }

    private void WriteIf(KsbIf statement)
    {
        var condition = _names.Bind(statement.Condition);
        if (statement is { Else: null, Then: [KsbJump { Subroutine: false } jump] } && jump.Span.Line == statement.Span.Line && _labels.ContainsKey(jump.Target.Name))
        {
            _generator.Branch(condition, true, LabelOf(jump.Target.Name));
            return;
        }

        var otherwise = _generator.NewLabel("else");
        _generator.Branch(condition, false, otherwise);
        Write(statement.Then);
        if (statement.Else is null)
        {
            _code.Label(otherwise);
            return;
        }

        // The jump over the ELSE part belongs to no line: stopping there would show a line that has run already, or never did.
        var end = _generator.NewLabel("endif");
        _code.SourceLine = 0;
        _code.Add($"jmp {end}");
        _code.Label(otherwise);
        Write(statement.Else);
        _code.Label(end);
    }

    private void WriteFor(KsbFor statement)
    {
        var target = _names.BindTarget(statement.Variable);
        var first = _names.Bind(statement.First);
        var last = _names.Bind(statement.Last);
        var step = statement.Step is null ? 1 : _names.Constant(statement.Step, "STEP needs a fixed number for now, such as 2 or -1.") ?? 1;
        if (step == 0)
        {
            _names.Error("With STEP 0 the loop would never end.", statement.Step!.Span);
        }

        if (target is not KsbVariableValue { Variable: var variable })
        {
            Write(statement.Body);
            return;
        }

        CheckLoopEnd(first, statement.First.Span);
        CheckLoopEnd(last, statement.Last.Span);
        _generator.Store(target, first);
        var start = _generator.NewLabel("for");
        var limitLabel = start + "_last";
        var limit = (last as KsbConstantValue)?.Value;
        if (limit is null)
        {
            _limits.Add((limitLabel, variable.IsByte));
            _generator.StoreLimit(last, variable, limitLabel);
        }

        _code.Label(start);
        Write(statement.Body);
        Begin(statement.NextSpan.Line);
        _generator.Next(variable, step, limit, limitLabel, start);

        void CheckLoopEnd(KsbValue value, KsbSpan span)
        {
            if (value is KsbConstantValue { Value: var n } && (n < variable.Minimum || n > variable.Maximum))
            {
                _names.Error($"{variable.Name} can't get to {n}, because {(variable.Type == KsbType.Integer ? "an INTEGER" : "a " + variable.TypeName)} goes from {variable.Minimum} to {variable.Maximum}.", span);
            }
        }
    }

    private void WriteOn(KsbOn on)
    {
        var value = _names.Bind(on.Value);
        var end = _generator.NewLabel("end");
        if (value.FitsByte)
        {
            _generator.Byte(value);
        }
        else
        {
            _generator.Word(value);
            _code.Add("cpx #0");
            _code.Branch("bne", end);
        }

        for (var i = 0; i < on.Targets.Count; i++)
        {
            var target = on.Targets[i];
            if (!CheckTarget(target))
            {
                continue;
            }

            _code.Add(string.Create(CultureInfo.InvariantCulture, $"cmp #{i + 1}"));
            if (on.Subroutine)
            {
                var next = _generator.NewLabel("next");
                _code.Branch("bne", next);
                _code.Add($"jsr {LabelOf(target.Name)}", $"jmp {end}");
                _code.Label(next);
            }
            else
            {
                _code.Branch("beq", LabelOf(target.Name));
            }
        }

        _code.Label(end);
    }

    private void WriteRestore(KsbRestore restore)
    {
        if (restore.Target is not { } target)
        {
            if (_data.Count > 0)
            {
                Restore("data_start");
            }

            return;
        }

        if (!CheckTarget(target))
        {
            return;
        }

        if (!_dataLabels.ContainsKey(target.Name))
        {
            _names.Error($"There is no DATA after {target.Name.ToLowerInvariant()}.", target.Span);
            return;
        }

        _restores.Add(target);
        Restore("data_" + KsbNames.LabelPart(target.Name));
    }

    private void WriteWait(KsbWait wait)
    {
        var address = _names.Bind(wait.Address);
        _names.CheckAddress(address, wait.Address.Span);
        KsbValue value = new KsbPeekValue(address);
        var mask = _names.Bind(wait.Mask);
        var flip = wait.Flip is null ? null : _names.Bind(wait.Flip);
        var loop = _generator.NewLabel("wait");
        _code.Label(loop);

        // (PEEK EOR flip) AND mask, with the EOR made from AND, OR and NOT of the language when it isn't a fixed number.
        if (flip is KsbConstantValue c)
        {
            _generator.Byte(value);
            _code.Add($"eor {KsbCode.Byte(c.Value)}", "sta rt_r");
            _generator.Byte(mask);
            _code.Add("and rt_r");
        }
        else if (flip is not null)
        {
            _names.Error("The third number of WAIT has to be a fixed number for now.", wait.Flip!.Span);
        }
        else
        {
            _generator.Byte(mask);
            _code.Add("sta rt_r");
            _generator.Byte(value);
            _code.Add("and rt_r");
        }

        _code.Branch("beq", loop);
    }

    // ----- PRINT -----

    private void WritePrint(KsbPrint print)
    {
        // Text, fixed numbers and the end of the line that follow each other are printed in one go.
        var text = new List<byte>();
        foreach (var item in print.Items)
        {
            switch (item)
            {
                case null:
                    Flush();
                    _code.Add($"jsr {_runtime.Use("rt_comma")}");
                    break;
                case KsbText t:
                    text.AddRange(t.Bytes.Where(b => b != 0));
                    break;
                case KsbCall { Name: "CHR$" } call:
                    var code = _names.Bind(call.Arguments[0]);
                    CheckFits(code, 0, 255, "CHR$ takes one byte", call.Arguments[0].Span);
                    if (code is KsbConstantValue { Value: > 0 and <= 255 } fixedCode)
                    {
                        text.Add((byte)fixedCode.Value);
                        break;
                    }

                    Flush();
                    _generator.Byte(code);
                    _code.Add("jsr KERNAL_CHROUT");
                    break;
                case KsbCall { Name: "TAB" or "SPC" } call:
                    var count = _names.Bind(call.Arguments[0]);
                    CheckFits(count, 0, 255, $"{call.Name} takes one byte", call.Arguments[0].Span);
                    Flush();
                    _generator.Byte(count);
                    _code.Add($"jsr {_runtime.Use(call.Name == "TAB" ? "rt_tab" : "rt_right")}");
                    break;
                default:
                    var value = _names.Bind(item);
                    if (value is KsbConstantValue c)
                    {
                        text.AddRange($"{(c.Value < 0 ? "" : " ")}{c.Value.ToString(CultureInfo.InvariantCulture)}".Select(d => (byte)d));
                        text.Add(29);
                        break;
                    }

                    Flush();
                    _generator.Word(value);
                    _code.Add($"jsr {_runtime.Use(value.IsSigned ? "rt_print_integer" : "rt_print_word")}");
                    break;
            }
        }

        if (print.NewLine)
        {
            text.Add(13);
        }

        Flush();

        void Flush()
        {
            if (text.Count == 1)
            {
                _code.Add($"lda #{text[0]}", "jsr KERNAL_CHROUT");
            }
            else if (text.Count > 1)
            {
                var label = _texts.Find(t => t.Bytes.AsSpan().SequenceEqual(text.ToArray())).Label;
                if (label is null)
                {
                    label = string.Create(CultureInfo.InvariantCulture, $"text_{_texts.Count + 1}");
                    _texts.Add(([.. text], label));
                }

                _code.Add($"lda #<{label}", $"ldy #>{label}", $"jsr {_runtime.Use("rt_print")}");
            }

            text.Clear();
        }
    }
}
