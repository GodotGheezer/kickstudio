using System.Globalization;
using KickStudio.Core.Assets;
using KickStudio.Core.Build;

namespace KickStudio.Core.Basic;

/// <summary>Converts a KickStudio BASIC (.ksb) program to Kick Assembler source.</summary>
public sealed class KsbConverter
{
    /// <summary>The first address the program can't use: the VIC-II, SID and CIA registers are here.</summary>
    public const int EndOfMemory = 0xd000;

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

    private readonly KsbAssets _assets;
    private readonly KsbGame _game;
    private readonly HashSet<KsbInclude> _used = [];

    // Routines that show a picture or draw a map, and tables, each with its label.
    private readonly Dictionary<string, Func<string>> _drawings = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _macroSizes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<int>> _tables = new(StringComparer.Ordinal);

    private KsbConverter(KsbSource source, string text, string path, KsbAssets assets, List<Diagnostic> diagnostics)
    {
        _path = path;
        _lines = text.Split('\n').Select(l => l.TrimEnd('\r')).ToArray();
        _diagnostics = diagnostics;
        _generator = new KsbGenerator(_code, _runtime);
        _names = new KsbNames(source, path, diagnostics);
        _assets = assets;
        _game = _names.Game;
    }

    /// <param name="Output">The converted program, or null when there are errors.</param>
    /// <param name="Diagnostics">Errors and warnings, at their place in the .ksb file.</param>
    public sealed record Result(KsbOutput? Output, IReadOnlyList<Diagnostic> Diagnostics);

    /// <param name="text">The program.</param>
    /// <param name="path">Its file, for the diagnostics.</param>
    /// <param name="assets">The assets that commands can use.</param>
    /// <param name="forExport">True for a copy to go on working with, instead of a file in the build folder.</param>
    public static Result Convert(string text, string path, KsbAssets? assets = null, bool forExport = false)
    {
        var diagnostics = new List<Diagnostic>();
        var source = KsbParser.Parse(text, path, diagnostics);
        var converter = new KsbConverter(source, text, path, assets ?? KsbAssets.None, diagnostics) { _forExport = forExport };
        converter.Write(source);
        var hasErrors = diagnostics.Any(d => d.Severity == DiagnosticSeverity.Error);
        return new Result(hasErrors ? null : converter.Assemble(source), [.. diagnostics.OrderBy(d => d.Line).ThenBy(d => d.Column)]);
    }

    private void Write(KsbSource source)
    {
        FindLabels(source.Statements);
        if (_data.Count > 0)
        {
            Restore("data_start");
        }

        Write(source.Statements);
        _code.SourceLine = 0;
        foreach (var target in _restores)
        {
            CheckTarget(target);
        }
    }

    private KsbOutput Assemble(KsbSource source)
    {
        // What every program does first and last depends on what the rest of it uses. These parts stay low in memory, because
        // BASIC's ROM is there while they run.
        var start = new KsbCode();
        start.Label("start");
        start.Add("tsx", "stx rt_stack");
        start.Source("        lda #$36                // BASIC's ROM makes room for more memory");
        start.Add("sta CPU_PORT", $"jsr {_runtime.Use("rt_clear")}");
        start.Source(_game.Start());
        start.Add("jmp program");
        start.Text(string.Empty);
        start.Text("        // The end of the program: back to READY.");
        start.Source(_game.End());

        var program = new KsbCode();
        program.Text(string.Empty);
        program.Label("program");
        program.Append(_code);
        program.Add("jmp rt_end");

        var support = new KsbCode();
        support.Text(string.Empty);
        support.Source(_game.Routines());
        WriteData(support);
        foreach (var part in _drawings.Values.Select(d => d()).Concat(_runtime.Source()))
        {
            support.Text(string.Empty);
            support.Source(part);
        }

        if (_texts.Count > 0 || _tables.Count > 0)
        {
            support.Text(string.Empty);
        }

        foreach (var (bytes, label) in _texts)
        {
            support.Label(label);
            support.Source("        .byte " + string.Join(", ", bytes.Append((byte)0).Select(b => string.Create(CultureInfo.InvariantCulture, $"${b:x2}"))));
        }

        foreach (var (label, bytes) in _tables)
        {
            support.Source($"{label}: .byte {string.Join(", ", bytes.Select(b => b.ToString(CultureInfo.InvariantCulture)))}");
        }

        var output = new KsbCode();
        output.Text($"// Made by KickStudio from {Path.GetFileName(_path)}.{(_forExport ? string.Empty : " Every build writes this file again.")}");
        output.Text($"#import \"{HardwareSource.FileName}\"");
        output.Text(string.Empty);
        output.Source(KsbRuntime.ZeroPage);
        foreach (var (name, value) in _names.Constants)
        {
            output.Text(string.Create(CultureInfo.InvariantCulture, $".const const_{KsbNames.LabelPart(name)} = {value}"));
        }

        output.Text(string.Empty);
        output.Text("BasicUpstart2(start)");
        // The show and draw macros only show as a call in the code, so their size is added.
        new KsbLayout(UsedIncludes(source), start, (program, program.EstimatedSize), (support, support.EstimatedSize + _macroSizes.Values.Sum()), Variables()).Write(output);
        return output.ToOutput();
    }

    /// <summary>The assets that commands use, and those whose names an ASM block mentions.</summary>
    private List<KsbInclude> UsedIncludes(KsbSource source)
    {
        var assembly = string.Join('\n', AsmBlocks(source.Statements).SelectMany(b => b.Lines));
        return [.. _assets.Includes.Where(i => _used.Contains(i)
            || (assembly.Length > 0 && System.Text.RegularExpressions.Regex.IsMatch(assembly, $@"(?<!\w){System.Text.RegularExpressions.Regex.Escape(i.Label)}(?![a-z0-9])", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant)))];
    }

    private static IEnumerable<KsbAsm> AsmBlocks(IEnumerable<KsbStatement> statements) => statements.SelectMany(s => s switch
    {
        KsbAsm asm => [asm],
        KsbIf i => AsmBlocks(i.Then.Concat(i.Else ?? [])),
        KsbFor f => AsmBlocks(f.Body),
        KsbWhile w => AsmBlocks(w.Body),
        _ => Enumerable.Empty<KsbAsm>(),
    });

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

    private void WriteData(KsbCode code)
    {
        if (_data.Count == 0)
        {
            return;
        }

        // The numbers of a program that only has bytes take one byte each.
        var bytes = _data.All(d => d.Value is >= 0 and <= 255);
        var wanted = _restores.Where(r => _dataLabels.ContainsKey(r.Name)).ToLookup(r => _dataLabels[r.Name], r => r.Name);
        code.Text(string.Empty);
        code.Text($".const DATA_ITEM_SIZE = {(bytes ? 1 : 2)}");
        code.Label("data_start");
        var row = new List<int>();
        for (var i = 0; i < _data.Count; i++)
        {
            if (wanted[i].Any())
            {
                Flush();
                foreach (var name in wanted[i].Distinct())
                {
                    code.Label("data_" + KsbNames.LabelPart(name));
                }
            }

            row.Add(_data[i].Value & (bytes ? 0xff : 0xffff));
            if (row.Count == 16)
            {
                Flush();
            }
        }

        Flush();
        code.Label("data_end");

        void Flush()
        {
            if (row.Count > 0)
            {
                code.Source($"        {(bytes ? ".byte" : ".word")} {string.Join(", ", row.Select(v => v.ToString(CultureInfo.InvariantCulture)))}");
                row.Clear();
            }
        }
    }

    private KsbCode Variables()
    {
        var code = new KsbCode();
        code.Label("vars_start");
        code.Source(_game.Variables());
        for (var i = KsbRuntime.FastTemporaries; i < _generator.TemporariesNeeded; i++)
        {
            code.Source(string.Create(CultureInfo.InvariantCulture, $"tmp{i}: .word 0"));
        }

        foreach (var (label, isByte) in _limits)
        {
            code.Source($"{label}: {(isByte ? ".byte" : ".word")} 0");
        }

        foreach (var v in _names.Variables)
        {
            if (v.Sizes is null)
            {
                code.Source($"{v.Label}: {(v.IsByte ? ".byte" : ".word")} 0");
            }
            else if (v.IsSplit)
            {
                code.Source(string.Create(CultureInfo.InvariantCulture, $"{v.Label}_lo: .fill {v.Count}, 0\n{v.Label}_hi: .fill {v.Count}, 0"));
            }
            else
            {
                code.Source(string.Create(CultureInfo.InvariantCulture, $"{v.Label}: .fill {(v.IsByte ? v.Count : 2 * v.Count)}, 0"));
            }
        }

        code.Label("vars_end");
        return code;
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
            case KsbSpriteOff off:
                WriteSpriteOff(off);
                break;
            case KsbSprite sprite:
                WriteSprite(sprite);
                break;
            case KsbShow show:
                WriteShow(show);
                break;
            case KsbDraw draw:
                WriteDraw(draw);
                break;
            case KsbMusic music:
                WriteMusic(music);
                break;
            case KsbSound sound:
                if (Find(_assets.Effects, sound.Effect, "sound effect") is { } effect)
                {
                    UseSound();
                    _code.Add($"lda #{effect}", "jsr rt_sound");
                }

                break;
            case KsbVsync:
                _game.Vsync = true;
                _code.Add("jsr rt_vsync");
                break;
            case KsbColor color:
                var chosen = _names.Bind(color.Color);
                if (chosen is KsbConstantValue { Value: < 0 or > 15 })
                {
                    _names.Warning("The colours are 0 to 15.", color.Color.Span);
                }

                _generator.Byte(chosen);
                _code.Add(color.Border ? "sta VIC_BORDER_COLOR" : "sta VIC_BG_COLOR0");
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

    // ----- Commands for assets -----

    private void UseSound()
    {
        _game.Sound = true;
        _used.Add(_assets.Sound!);
    }

    /// <summary>Looks up an asset by name, and reports one that isn't there with the names that are.</summary>
    private T? Find<T>(IReadOnlyDictionary<string, T> assets, KsbTarget name, string kind)
        where T : class
    {
        if (assets.TryGetValue(name.Name, out var found))
        {
            return found;
        }

        Missing(name, kind, assets.Keys);
        return null;
    }

    private void Missing(KsbTarget name, string kind, IEnumerable<string> names)
    {
        var known = names.Order(StringComparer.Ordinal).ToList();
        _names.Error(known.Count == 0 ? $"There is no {kind} {name.Name}. The project has none yet."
            : $"There is no {kind} {name.Name}. The project has {string.Join(", ", known.Take(8))}{(known.Count > 8 ? $" and {known.Count - 8} more" : string.Empty)}.", name.Span);
    }

    private void WriteSpriteOff(KsbSpriteOff off)
    {
        _game.Sprites = true;
        if (off.Number is null)
        {
            _code.Add("lda #0", "sta rt_sprite_on");
            return;
        }

        if (_names.BindSprite(off.Number) is KsbConstantValue { Value: var n })
        {
            _code.Add("lda rt_sprite_on", $"and #{~(1 << n) & 0xff}", "sta rt_sprite_on");
        }
        else if (_names.BindSprite(off.Number) is { } number)
        {
            _generator.Byte(number);
            _code.Add("and #7", "tax", "lda rt_bits, x", "eor #$ff", "and rt_sprite_on", "sta rt_sprite_on");
        }
    }

    private void WriteSprite(KsbSprite sprite)
    {
        _game.Sprites = true;
        var number = _names.BindSprite(sprite.Number);
        var x = _names.Bind(sprite.X);
        var y = _names.Bind(sprite.Y);
        var frame = sprite.Frame is null ? null : _names.Bind(sprite.Frame);
        CheckFits(y, 0, 255, "a sprite's y goes from 0 to 255", sprite.Y.Span);
        if (x is KsbConstantValue { Value: < -32 or > 511 })
        {
            _names.Warning("A sprite's x goes from 0 to 511, and 24 to 343 is on the screen.", sprite.X.Span);
        }

        var dot = sprite.Picture.Name.IndexOf('.', StringComparison.Ordinal);
        var sheetName = dot < 0 ? sprite.Picture.Name : sprite.Picture.Name[..dot];
        if (!_assets.Sheets.TryGetValue(sheetName, out var sheet))
        {
            Missing(sprite.Picture, "sprite", _assets.Sheets.SelectMany(s => s.Value.Sprites.Select(p => $"{s.Key}.{p.Name.ToUpperInvariant()}")));
            return;
        }

        var part = dot < 0 ? string.Empty : sprite.Picture.Name[(dot + 1)..];
        var image = sheet.Sprites.FirstOrDefault(p => p.Name.Equals(part, StringComparison.OrdinalIgnoreCase));
        var animation = sheet.Animations.FirstOrDefault(a => a.Name.Equals(part, StringComparison.OrdinalIgnoreCase));
        if (frame is null && image is null)
        {
            if (animation is not null)
            {
                _names.Error($"{sprite.Picture.Name} is an animation, so it needs a frame: {sprite.Picture.Name}(0).", sprite.Picture.Span);
            }
            else
            {
                Missing(sprite.Picture, "sprite", sheet.Sprites.Select(p => $"{sheetName}.{p.Name.ToUpperInvariant()}"));
            }

            return;
        }

        if (frame is not null && animation is null or { Frames.Count: 0 })
        {
            if (image is not null || animation is not null)
            {
                _names.Error(animation is null ? $"{sprite.Picture.Name} is a single sprite, so it takes no frame." : $"{sprite.Picture.Name} has no frames.", sprite.Picture.Span);
            }
            else
            {
                Missing(sprite.Picture, "animation", sheet.Animations.Select(a => $"{sheetName}.{a.Name.ToUpperInvariant()}"));
            }

            return;
        }

        if (number is null)
        {
            return;
        }

        _used.Add(sheet.Include);
        var upper = sheet.Include.Label.ToUpperInvariant();
        if (frame is null)
        {
            _generator.Pass((x, "rt_a", "rt_a + 1"), (y, "rt_b", null), (number, "rt_t", null));
            _code.Add($"lda #{upper}_{image!.Name.ToUpperInvariant()}_POINTER", "sta rt_b + 1", $"lda #{Attribute(image)}", "sta rt_r");
        }
        else
        {
            // The frame wraps at the end of the animation.
            var length = animation!.Frames.Count;
            var span = sprite.Frame!.Span;
            KsbValue wrapped = length == 1 ? new KsbConstantValue(0)
                : int.IsPow2(length) ? _names.Combine(KsbOperator.And, frame, new KsbConstantValue(length - 1), span)
                : frame is KsbConstantValue { Value: >= 0 } c ? new KsbConstantValue(c.Value % length)
                : _names.Combine(KsbOperator.Subtract, frame, _names.Combine(KsbOperator.Multiply, _names.Combine(KsbOperator.Divide, frame, new KsbConstantValue(length), span), new KsbConstantValue(length), span), span);
            var table = $"{sheet.Include.Label}_{animation.Name}";
            _tables[table + "_attributes"] = [.. animation.Frames.Select(f => Attribute(sheet.Sprites[f]))];
            _generator.Pass((x, "rt_a", "rt_a + 1"), (y, "rt_b", null), (number, "rt_t", null), (wrapped, "rt_r", null));
            _code.Add("ldy rt_r", $"lda {table}_frames, y", "sta rt_b + 1", $"lda {table}_attributes, y", "sta rt_r");
        }

        if (sheet.Sprites.Any(s => s.Multicolor))
        {
            _code.Add($"lda #{upper}_MC1", "sta VIC_SPRITE_MC1", $"lda #{upper}_MC2", "sta VIC_SPRITE_MC2");
        }

        if (number is KsbConstantValue { Value: var n })
        {
            _code.Add($"ldx #{n}");
        }
        else
        {
            _code.Add("lda rt_t", "and #7", "tax");
        }

        _code.Add("jsr rt_sprite");

        static int Attribute(KsbSpriteImage image) => image.Color | (image.Multicolor ? 0x80 : 0);
    }

    private void WriteShow(KsbShow show)
    {
        if (Find(_assets.Pictures, show.Picture, "screen or bitmap") is not { } picture)
        {
            return;
        }

        if (picture.Problem is not null)
        {
            _names.Error($"{show.Picture.Name} {picture.Problem}.", show.Picture.Span);
            return;
        }

        _game.Display = true;
        _game.Bitmaps |= picture.IsBitmap;
        _used.Add(picture.Include);
        if (picture.Charset is not null)
        {
            _used.Add(picture.Charset);
        }

        var id = picture.Include.Label;
        _drawings["show_" + id] = () => string.Join('\n',
        [
            $"show_{id}:",
            "        lda #$0b                // the screen is off until the picture is there",
            "        sta VIC_CONTROL1",
            .. SetBitmap(picture.IsBitmap),
            $"        {id}_show()",
            "        rts",
        ]);
        _macroSizes["show_" + id] = picture.CodeSize;
        _code.Add($"jsr show_{id}");
    }

    /// <summary>Tells the interrupt whether a bitmap is on, if the program has any.</summary>
    private IEnumerable<string> SetBitmap(bool shown) => _game.Bitmaps ? [$"        lda #{(shown ? 1 : 0)}", "        sta rt_bitmap"] : [];

    private void WriteDraw(KsbDraw draw)
    {
        if (Find(_assets.Maps, draw.Map, "map") is not { } map)
        {
            return;
        }

        var row = draw.Row is null ? 0 : _names.Constant(draw.Row, "The row to draw a map at has to be a fixed number.") ?? 0;
        if (map.Problem is not null)
        {
            _names.Error($"{draw.Map.Name} {map.Problem}.", draw.Map.Span);
            return;
        }

        if (row < 0 || row + map.Rows > 25)
        {
            _names.Error(map.Rows == 25 ? $"{draw.Map.Name} fills the screen, so it has to start at row 0." : $"{draw.Map.Name} has {map.Rows} rows, so it can start at rows 0 to {25 - map.Rows}.", (draw.Row ?? new KsbNumber(draw.Map.Span, 0)).Span);
            return;
        }

        _game.Display = true;
        _used.Add(map.Include);
        if (map.Charset is not null)
        {
            _used.Add(map.Charset);
        }

        var id = map.Include.Label;
        var name = string.Create(CultureInfo.InvariantCulture, $"draw_{id}_{row}");
        var charset = map.Charset?.Label.ToUpperInvariant();
        _drawings[name] = Draw;
        _macroSizes[name] = map.CodeSize;
        _code.Add($"jsr {name}");

        string Draw()
        {
            var lines = new List<string>
            {
                $"{name}:",
                "        lda #$0b                // the screen is off until the map is there",
                "        sta VIC_CONTROL1",
                "        lda #147                // clears the screen",
                "        jsr KERNAL_CHROUT",
                "        lda CIA2_PORT_A",
                "        ora #%00000011          // VIC bank 0",
                "        sta CIA2_PORT_A",
            };
            void Set(string value, string register) => lines.AddRange([$"        lda #{value}", $"        sta {register}"]);
            if (charset is null)
            {
                Set("$15", "VIC_MEMORY");
                Set("$08", "VIC_CONTROL2");
            }
            else
            {
                Set($"$10 | {charset}_D018", "VIC_MEMORY");
                Set($"$08 | ({charset}_MULTICOLOR << 4)", "VIC_CONTROL2");
                Set($"{charset}_BG", "VIC_BG_COLOR0");
                Set($"{charset}_MC1", "VIC_BG_COLOR1");
                Set($"{charset}_MC2", "VIC_BG_COLOR2");
                Set($"{charset}_BG3", "VIC_BG_COLOR3");
                Set("1", "$0286               // PRINT writes in white, which multicolour charsets show without gaps");
            }

            if (_game.Flags)
            {
                Set(map.HasFlags ? $"<{id}_char_flags" : "0", "rt_flag_table");
                Set(map.HasFlags ? $">{id}_char_flags" : "0", "rt_flag_table + 1");
            }

            lines.AddRange(SetBitmap(false));
            lines.Add($"        {id}_draw({KsbGenerator.Hex(KsbGame.Screen + (40 * row))}, {KsbGenerator.Hex(0xd800 + (40 * row))})");
            Set(charset is null ? "$1b" : $"$1b | ({charset}_ECM << 6)", "VIC_CONTROL1");
            lines.Add("        rts");
            return string.Join('\n', lines);
        }
    }

    private void WriteMusic(KsbMusic music)
    {
        if (music.Tune is null)
        {
            if (_assets.Sound is null)
            {
                _names.Error("The project has no music.", music.Span);
                return;
            }

            UseSound();
            _code.Add("jsr rt_music_off");
        }
        else if (Find(_assets.Tunes, music.Tune, "tune") is { } tune)
        {
            UseSound();
            if (tune.Song is { } song)
            {
                _used.Add(song);
                _code.Add("sei", $"lda #<{song.Label}", $"ldx #>{song.Label}", "jsr music_select");
            }

            _code.Add($"lda #{tune.Label}", "jsr rt_music");
        }
    }

    // ----- PRINT -----

    private void WritePrint(KsbPrint print)
    {
        if (print.At is { } at)
        {
            var column = _names.Bind(at.Column);
            var row = _names.Bind(at.Row);
            if (column is KsbConstantValue { Value: < 0 or > 39 })
            {
                _names.Error("The columns are 0 to 39.", at.Column.Span);
            }

            if (row is KsbConstantValue { Value: < 0 or > 24 })
            {
                _names.Error("The rows are 0 to 24.", at.Row.Span);
            }

            _generator.Pass((column, "rt_a", null), (row, "rt_b", null));
            _code.Add("ldy rt_a", "ldx rt_b", "clc", "jsr KERNAL_PLOT");
        }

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
