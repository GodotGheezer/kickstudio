using System.Globalization;
using KickStudio.Core.Assets;
using KickStudio.Core.Build;
using KickStudio.Core.Projects;

namespace KickStudio.Core.Basic;

/// <summary>Converts a KickStudio BASIC (.ksb) program to Kick Assembler source.</summary>
public sealed partial class KsbConverter
{
    /// <summary>The first address the program can't use: the VIC-II, SID and CIA registers are here.</summary>
    public const int EndOfMemory = 0xd000;

    private readonly KsbProgramText _text;
    private readonly List<Diagnostic> _diagnostics;
    private readonly KsbCode _code = new();
    private readonly KsbRuntime _runtime = new();
    private readonly KsbGenerator _generator;
    private readonly KsbNames _names;
    private readonly Dictionary<string, KsbSpan> _labels = new(StringComparer.Ordinal);
    private readonly List<(byte[] Bytes, string Label, int Part)> _texts = [];
    private readonly List<(string Label, int Size)> _limits = [];
    private readonly List<KsbTarget> _restores = [];
    private int _commentedLine;
    private bool _forExport;
    private bool _hasCmd;
    private bool _hasClear;

    private readonly KsbAssets _assets;
    private readonly KsbGame _game;
    private readonly HashSet<KsbInclude> _used = [];
    private readonly List<(KsbTarget Name, List<KsbInclude> Includes)> _parts = [];
    private KsbParts _partFiles = new([], KsbPartStorage.None);

    // Routines that show a picture or draw a map, and tables, each with its label.
    private readonly Dictionary<string, Func<string>> _drawings = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _macroSizes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<int>> _tables = new(StringComparer.Ordinal);

    private KsbConverter(KsbSource source, KsbProgramText text, KsbAssets assets, List<Diagnostic> diagnostics)
    {
        _text = text;
        _diagnostics = diagnostics;
        _generator = new KsbGenerator(_code, _runtime);
        _names = new KsbNames(source, text, diagnostics);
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
    /// <param name="files">Gets the files that the program includes.</param>
    public static Result Convert(string text, string path, KsbAssets? assets = null, bool forExport = false, KsbFiles? files = null)
    {
        var diagnostics = new List<Diagnostic>();
        var program = KsbProgramText.Read(text, path, files ?? KsbFiles.OnDisk, diagnostics);
        var source = KsbParser.Parse(program, diagnostics);
        var converter = new KsbConverter(source, program, assets ?? KsbAssets.None, diagnostics) { _forExport = forExport };
        converter.Write(source);
        var hasErrors = diagnostics.Any(d => d.Severity == DiagnosticSeverity.Error);
        return new Result(hasErrors ? null : converter.Assemble(source), [.. diagnostics.OrderBy(d => d.Line).ThenBy(d => d.Column).Select(program.Place)]);
    }

    /// <summary>Converts a project's program, with the files it includes.</summary>
    /// <param name="project">The project.</param>
    /// <param name="replacements">Unsaved editor text: original path to temporary file path.</param>
    /// <param name="forExport">True for a copy to go on working with, instead of a file in the build folder.</param>
    public static Result Convert(KickProject project, IReadOnlyDictionary<string, string>? replacements = null, bool forExport = false)
    {
        var path = project.EntryPath;
        return Convert(File.ReadAllText(replacements?.GetValueOrDefault(path) ?? path), path, KsbAssets.Read(project), forExport, KsbFiles.Of(project, replacements));
    }

    private void Write(KsbSource source)
    {
        FindLabels(source.Statements);
        ReadParts(source);
        _flow = new KsbPartFlow(source.Statements, PartsLoadedBy, name => _parts.FindIndex(p => p.Name.Name == name));
        FindScrolling(source);
        CountSprites(source);
        CountZones(source);
        CheckSubs(source);
        if (_data.Count > 0)
        {
            Restore("data_start");
        }

        _hasCmd = source.HasCmd;
        WriteProgram(source.Statements);
        CheckRasters();
        _code.SourceLine = 0;
        _code.Add("jmp rt_end");
        _names.CheckFunctions();
        foreach (var function in _names.UsedFunctions.ToList())
        {
            _code.SourceLine = function.Source.Span.Line;
            _generator.KeepTemporaries();
            _code.Text(string.Empty);
            _code.Label(function.Label);
            _generator.Load(function.Body!);
            _code.Add("rts");
        }

        _code.SourceLine = 0;
        foreach (var target in _restores)
        {
            CheckTarget(target);
        }

        PlaceParts(source);
        if (UsedIncludes(source).Except(_partFiles.Includes).Where(i => i.IsHigh).Take(2).ToList() is [var one, var two])
        {
            _names.Error($"{one.Label.ToUpperInvariant()} and {two.Label.ToUpperInvariant()} are both at {KsbGenerator.Hex(two.Reserved[0].Start)}. Give one of them another address, or put them in different parts.", _shown.GetValueOrDefault(two, new KsbSpan(1, 1, 1)));
        }

        _names.WarnAboutUnset(string.Join('\n', AsmBlocks(source.Statements).SelectMany(b => b.Lines)));
    }

    private KsbOutput Assemble(KsbSource source)
    {
        // What every program does first and last depends on what the rest of it uses. These parts stay low in memory, because
        // BASIC's ROM is there while they run.
        var start = new KsbCode();
        start.Source("""
            start:
                    ldx #rt_saved_end - rt_saved - 5    // zero page as BASIC has it
            !:      lda $02, x
                    sta rt_saved, x
                    dex
                    bpl !-
                    lda $7a
                    sta rt_saved_end - 4
                    lda $7b
                    sta rt_saved_end - 3
                    lda $0300
                    sta rt_saved_end - 2
                    lda $0301
                    sta rt_saved_end - 1
                    tsx
                    stx rt_stack
            """);
        start.Source(_partFiles.Start());
        if (_saves is not null && !SavesToFlash)
        {
            start.Source(KsbSaves.DiskStart);
        }

        var always = UsedIncludes(source).Except(_partFiles.Includes).ToList();
        if (always.Find(i => i.IsHigh) is { } high)
        {
            start.Source($$"""
                        lda #<{{high.Label}}_bitmap    // to its place below the KERNAL's ROM
                        ldy #>{{high.Label}}_bitmap
                        sta rt_a
                        sty rt_a + 1
                        lda #0
                        ldy #{{high.Reserved[0].Start >> 8}}
                        sta rt_b
                        sty rt_b + 1
                        ldx #32
                        tay
                        lda #$36
                        sta CPU_PORT
                !:      lda (rt_a), y
                        sta (rt_b), y
                        iny
                        bne !-
                        inc rt_a + 1
                        inc rt_b + 1
                        dex
                        bne !-
                """);
        }

        start.Source("""
            rt_restart:
                    lda #$36                // BASIC's ROM makes room for more memory
                    sta CPU_PORT
                    lda #<rt_error          // errors in the ROM end the program too
                    sta $0300
                    lda #>rt_error
                    sta $0301
            """);
        if (_runtime.HasFiles)
        {
            start.Add("jsr KERNAL_CLALL");
        }

        Clear(start, "vars_start");
        start.Source(_game.Start());
        start.Add("jmp program");
        if (_hasClear)
        {
            // What this does depends on the whole program, so CLR calls it.
            start.Text(string.Empty);
            start.Label("rt_clr");
            if (_runtime.HasFiles)
            {
                start.Add("jsr KERNAL_CLALL");
            }

            Clear(start, "vars_program");
            start.Add("rts");
        }

        start.Text(string.Empty);
        start.Text("// The end of the program: back to READY.");
        start.Label("rt_end");
        start.Add("ldx rt_stack", "txs");
        start.Label("rt_finish");
        start.Source(_game.End());
        if (_runtime.HasFiles)
        {
            start.Add("jsr KERNAL_CLRCHN");
        }

        start.Source("""
                    lda #$37                // BASIC's ROM is back
                    sta CPU_PORT
                    ldx #rt_saved_end - rt_saved - 5
            !:      lda rt_saved, x
                    sta $02, x
                    dex
                    bpl !-
                    lda rt_saved_end - 4
                    sta $7a
                    lda rt_saved_end - 3
                    sta $7b
                    lda rt_saved_end - 2
                    sta $0300
                    lda rt_saved_end - 1
                    sta $0301
                    cli
                    rts

            // Ends the program with BASIC's error message number X.
            rt_error:
                    stx rt_error_number
                    jsr rt_finish
                    lda #$ff                // no line number
                    sta $3a
                    ldx rt_error_number
                    jmp ($0300)
            rt_error_number:
                    .byte 0
            rt_saved:
                    .fill 36, 0
            rt_saved_end:
            """);
        foreach (var part in _runtime.LowSource().Prepend(SaveRoutines()).Prepend(_partFiles.Routines(_game)).Prepend(_game.Interrupt()).Where(p => p.Length > 0))
        {
            start.Text(string.Empty);
            start.Source(part);
        }

        var program = new KsbCode();
        program.Text(string.Empty);
        program.Label("program");
        program.Append(_code);

        var support = new KsbCode();
        support.Text(string.Empty);
        support.Source(_game.Routines());
        if (_runtime.Uses(KsbDrive.Ready))
        {
            support.Source(KsbDrive.Calm(_game.HasLines));
        }

        WriteData(support);
        foreach (var part in _drawings.Values.Select(d => d()).Concat(_runtime.Source()))
        {
            support.Text(string.Empty);
            support.Source(part);
        }

        var constants = _generator.Constants().ToList();
        if (_texts.Any(t => t.Part == InMemory) || _zones.Count > 0 || _tables.Count > 0 || constants.Count > 0)
        {
            support.Text(string.Empty);
        }

        WriteTexts(support, InMemory);

        constants.ForEach(support.Source);
        foreach (var (label, bytes) in _tables)
        {
            support.Source($"{label}: .byte {string.Join(", ", bytes.Select(b => b.ToString(CultureInfo.InvariantCulture)))}");
        }

        var output = new KsbCode();
        output.Text($"// Made by KickStudio from {Path.GetFileName(_text.Paths[0])}.{(_forExport ? string.Empty : " Every build writes this file again.")}");
        output.Text($"#import \"{HardwareSource.FileName}\"");
        output.Text(string.Empty);
        output.Source(KsbRuntime.ZeroPage);
        foreach (var (name, value) in _names.Constants)
        {
            if (value is KsbConstantValue or KsbDecimalConstant)
            {
                output.Text(string.Create(CultureInfo.InvariantCulture, $".const const_{KsbNames.LabelPart(name)} = {(value is KsbDecimalConstant d ? d.Value.ToString("0.0###############", CultureInfo.InvariantCulture) : value.Minimum)}"));
            }
        }

        if (_runtime.HasText)
        {
            output.Text($".const TEXT_END = {KsbGenerator.Hex(EndOfMemory)}");
        }

        output.Text(string.Empty);
        output.Text("BasicUpstart2(start)");
        // The show and draw macros only show as a call in the code, so their size is added.
        new KsbLayout(always, _partFiles, start, (program, program.EstimatedSize), (support, support.EstimatedSize + _macroSizes.Values.Sum()), Variables(), _runtime.HasText, _game.Scroll).Write(output);
        var converted = output.ToOutput();
        return converted with { Lines = [.. converted.Lines.Select(_text.Place)], Files = _text.Paths, SavesGames = _hasSaveGame && SavesToFlash, Parts = _partFiles.Files, PartNames = [.. _parts.Select(p => p.Name.Name)] };
    }

    private void WriteTexts(KsbCode code, int part)
    {
        foreach (var (bytes, label, _) in _texts.Where(t => t.Part == part))
        {
            code.Label(label);
            code.Source("        .byte " + string.Join(", ", bytes.Append((byte)0).Select(b => string.Create(CultureInfo.InvariantCulture, $"${b:x2}"))));
        }

        foreach (var (label, source, _) in _zones.Where(z => z.Part == part))
        {
            code.Source($"{label}: .byte {source}");
        }

        if (part != InMemory)
        {
            _generator.TextConstants(part).ToList().ForEach(code.Source);
        }
    }

    /// <summary>Code that sets the variables from a label on to zero.</summary>
    private void Clear(KsbCode code, string from)
    {
        code.Add($"lda #<{from}", $"ldy #>{from}", $"jsr {_runtime.Use("rt_clear")}");
        if (_runtime.HasText)
        {
            code.Add("lda #<vars_end", "sta rt_heap", "lda #>vars_end", "sta rt_heap + 1");
        }
    }

    /// <summary>The assets that commands use, and those whose names an ASM block mentions.</summary>
    private List<KsbInclude> UsedIncludes(KsbSource source)
    {
        var assembly = string.Join('\n', AsmBlocks(source.Statements).SelectMany(b => b.Lines));
        return [.. _assets.Includes.Where(i => _used.Contains(i)
            || (assembly.Length > 0 && System.Text.RegularExpressions.Regex.IsMatch(assembly, $@"(?<!\w){System.Text.RegularExpressions.Regex.Escape(i.Label)}(?![a-z0-9])", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant)))];
    }

    private static IEnumerable<KsbAsm> AsmBlocks(IEnumerable<KsbStatement> statements) => All(statements).OfType<KsbAsm>();

    /// <summary>Statements with those inside them.</summary>
    internal static IEnumerable<KsbStatement> All(IEnumerable<KsbStatement> statements) => statements.SelectMany(s => All(s switch
    {
        KsbIf i => i.Then.Concat(i.Else ?? []),
        KsbFor f => f.Body,
        KsbWhile w => w.Body,
        KsbPartCode p => p.Body,
        KsbSub sub => sub.Body,
        KsbSelect c => c.Cases.SelectMany(b => b.Body),
        _ => [],
    }).Prepend(s));

    // ----- Labels and DATA -----

    private readonly List<KsbValue> _data = [];
    private bool _readsText;

    // DATA with only whole numbers takes one or two bytes for each. Otherwise all items are decimal numbers, or all are text.
    private KsbKind _dataKind;

    private void FindLabels(List<KsbStatement> statements)
    {
        var waiting = new List<string>();
        string? part = null;
        string? sub = null;
        Visit(statements);
        _dataKind = _readsText || _data.Any(d => d.Kind == KsbKind.Text) ? KsbKind.Text
            : _data.Any(d => d.Kind == KsbKind.Decimal) || (_data.Any(d => d.Minimum < 0) && _data.Any(d => d.Maximum > short.MaxValue)) ? KsbKind.Decimal
            : KsbKind.Whole;

        void Visit(List<KsbStatement> list)
        {
            foreach (var statement in list)
            {
                switch (statement)
                {
                    case KsbLabel label:
                        if (!_labels.TryAdd(label.Name, label.Span))
                        {
                            _names.Error($"There is a {(char.IsAsciiDigit(label.Name[0]) ? "line" : "label")} {label.Name} already, on {_text.Describe(_labels[label.Name].Line, label.Span.Line)}.", label.Span);
                        }

                        if (part is not null)
                        {
                            _labelParts[label.Name] = part;
                        }

                        if (sub is not null)
                        {
                            _labelSubs[label.Name] = sub;
                        }

                        waiting.Add(label.Name);
                        break;
                    case KsbData data:
                        foreach (var item in data.Items)
                        {
                            // A word without quotes is text, unless it is the name of a constant or a hardware address.
                            _data.Add(item is KsbName word && !_names.IsConstant(word.Name) ? new KsbTextConstant(KsbLexer.TextOf(word.Name))
                                : _names.FixedValue(item, "DATA needs fixed values.") ?? new KsbConstantValue(0));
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
                    case KsbRead read:
                        _readsText |= read.Targets.Any(t => (t as KsbName)?.Name.EndsWith('$') ?? ((KsbCall)t).Name.EndsWith('$'));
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
                    case KsbSelect c:
                        c.Cases.ForEach(b => Visit(b.Body));
                        break;
                    case KsbSub s:
                        sub = s.Name.Name;
                        if (part is not null)
                        {
                            _subParts[sub] = part;
                        }

                        Visit(s.Body);
                        sub = null;
                        break;
                    case KsbPartCode p:
                        part = p.Part.Name;
                        Visit(p.Body);
                        part = null;
                        break;
                }
            }
        }
    }

    // The index of the first DATA item after each label.
    private readonly Dictionary<string, int> _dataLabels = new(StringComparer.Ordinal);

    internal static string LabelOf(string name) => "lbl_" + KsbNames.LabelPart(name);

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
        var bytes = _dataKind == KsbKind.Whole && _data.All(d => d.FitsByte);
        var wanted = _restores.Where(r => _dataLabels.ContainsKey(r.Name)).ToLookup(r => _dataLabels[r.Name], r => r.Name);
        code.Text(string.Empty);
        if (_dataKind == KsbKind.Whole)
        {
            code.Text($".const DATA_ITEM_SIZE = {(bytes ? 1 : 2)}");
        }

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

            switch (_dataKind)
            {
                case KsbKind.Whole:
                    row.Add(_data[i].Minimum & (bytes ? 0xff : 0xffff));
                    break;
                case KsbKind.Decimal:
                    row.AddRange(KsbDecimal.ToBytes(_data[i] is KsbDecimalConstant d ? d.Value : _data[i].Minimum).Select(b => (int)b));
                    break;
                default:
                    var text = _data[i] switch
                    {
                        KsbTextConstant t => t.Bytes,
                        KsbDecimalConstant number => KsbLexer.TextOf(number.Value.ToString("G9", CultureInfo.InvariantCulture)),
                        var n => KsbLexer.TextOf(n.Minimum.ToString(CultureInfo.InvariantCulture)),
                    };
                    row.Add(text.Length);
                    row.AddRange(text.Select(b => (int)b));
                    break;
            }

            if (row.Count >= 16 || _dataKind == KsbKind.Text)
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
                code.Source($"        {(_dataKind != KsbKind.Whole || bytes ? ".byte" : ".word")} {string.Join(", ", row.Select(v => v.ToString(CultureInfo.InvariantCulture)))}");
                row.Clear();
            }
        }
    }

    /// <summary>The next DATA item, as the kind that its variable needs.</summary>
    private KsbValue NextData(KsbKind kind) => _dataKind switch
    {
        KsbKind.Whole => new KsbRoutineValue([], g => g.Add($"jsr {g.Use("rt_read")}"), Math.Min(_data.Min(d => d.Minimum), 0), _data.Max(d => d.Maximum)),
        KsbKind.Decimal => new KsbDecimalRoutine([], g => g.Add($"jsr {g.Use("rt_read_number")}")),
        _ when kind == KsbKind.Text => new KsbTextRoutine([], (g, place) =>
        {
            g.Add($"jsr {g.Use("rt_read_text")}");
            g.AppendRaw(place);
        }),
        _ => new KsbDecimalRoutine([], g => g.Add($"jsr {g.Use("rt_read_text_number")}")),
    };

    private KsbCode Variables()
    {
        var code = new KsbCode();
        code.Label("vars_start");
        code.Source(_game.Variables());
        if (_runtime.HasOutput || _runtime.HasInput)
        {
            code.Source("rt_channel: .byte 0        // 1 when PRINT goes to a file");
        }

        if (_runtime.HasInput)
        {
            code.Source("rt_input_at: .byte 0       // how much of the line has been read\nrt_input_file: .byte 0");
        }

        code.Label("vars_program");
        if (_runtime.HasText)
        {
            code.Source(string.Create(CultureInfo.InvariantCulture, $"rt_texts: .fill {3 * Math.Max(_generator.TextsNeeded, 1)}, 0   // the texts being put together: length and address"));
        }

        for (var i = 0; i < _generator.NumbersNeeded; i++)
        {
            code.Source(string.Create(CultureInfo.InvariantCulture, $"num{i}: .fill 5, 0"));
        }

        for (var i = KsbRuntime.FastTemporaries; i < _generator.TemporariesNeeded; i++)
        {
            code.Source(string.Create(CultureInfo.InvariantCulture, $"tmp{i}: .word 0"));
        }

        foreach (var (label, size) in _limits)
        {
            code.Source(string.Create(CultureInfo.InvariantCulture, $"{label}: .fill {size}, 0"));
        }

        if (WrapVariables() is { Length: > 0 } wrap)
        {
            code.Source(wrap);
        }

        foreach (var v in _names.Variables.Concat(_names.UsedFunctions.Select(f => f.Parameter!)).Concat(_names.Subs.Values.SelectMany(s => s.List)))
        {
            if (v.Sizes is null)
            {
                code.Source(v.IsWhole ? $"{v.Label}: {(v.IsByte ? ".byte" : ".word")} 0" : string.Create(CultureInfo.InvariantCulture, $"{v.Label}: .fill {v.ItemSize}, 0"));
            }
            else if (v.IsSplit)
            {
                code.Source(string.Create(CultureInfo.InvariantCulture, $"{v.Label}_lo: .fill {v.Count}, 0\n{v.Label}_hi: .fill {v.Count}, 0"));
            }
            else
            {
                code.Source(string.Create(CultureInfo.InvariantCulture, $"{v.Label}: .fill {v.ItemSize * v.Count}, 0"));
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
        if (line > _commentedLine && line <= _text.Lines.Count)
        {
            _code.Text(string.Empty);
            if (_text.FileOf(line) is var file && file != _text.FileOf(Math.Max(1, _commentedLine)))
            {
                _code.Text($"        // ----- {Path.GetFileName(file)} -----");
            }

            _commentedLine = line;
            _code.Text("        // " + _text.Lines[line - 1].Trim());
        }
    }

    private void Write(KsbStatement statement)
    {
        switch (statement)
        {
            case KsbLabel label:
                _code.Label(LabelOf(label.Name));
                break;
            case KsbAssign { Target: KsbName { Name: "TI$" } } time when !_names.Variables.Any(v => v.Name == "TI$"):
                _generator.UseText(_names.Text(_names.Bind(time.Value), time.Value.Span), "rt_set_time");
                break;
            case KsbAssign assign:
                var target = _names.BindTarget(assign.Target);
                var value = _names.Bind(assign.Value);
                if (target is not null)
                {
                    Assign(target, value, assign.Value.Span);
                }

                break;
            case KsbPoke poke:
                var address = _names.BindWhole(poke.Address);
                var number = _names.BindWhole(poke.Value);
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
                _generator.Branch(Condition(w.Condition), false, end);
                Write(w.Body);
                Begin(w.WendSpan.Line);
                _code.Add($"jmp {loop}");
                _code.Label(end);
                break;
            case KsbJump jump:
                if (CheckTarget(jump.Target) && StaysInSub(jump.Target, jump.Subroutine))
                {
                    Go(jump.Target.Name, jump.Subroutine);
                }

                break;
            case KsbOn on:
                WriteOn(on);
                break;
            case KsbRaster raster:
                WriteRaster(raster);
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
                        var kind = VariableOf(bound).Type == KsbType.Text ? KsbKind.Text : bound.Kind;
                        if (_data.Count > 0)
                        {
                            Assign(bound, NextData(kind), place.Span);
                        }
                    }
                }

                break;
            case KsbDefine:
                break;
            case KsbInput input:
                WriteInput(input);
                break;
            case KsbGet get:
                WriteGet(get);
                break;
            case KsbOpen open:
                WriteOpen(open);
                break;
            case KsbClose close:
                _generator.Byte(_names.BindWhole(close.File));
                _runtime.Use("rt_file_error");
                _code.Add("jsr KERNAL_CLOSE");
                break;
            case KsbLoad load:
                WriteLoad(load);
                break;
            case KsbSave save:
                WriteSave(save);
                break;
            case KsbSaveGame game:
                WriteSaveGame(game);
                break;
            case KsbClear clear:
                _code.Add("ldx rt_stack", "txs");
                if (clear.Restart)
                {
                    _code.Add("jmp rt_restart");
                    break;
                }

                _hasClear = true;
                _code.Add("jsr rt_clr");
                if (_data.Count > 0)
                {
                    Restore("data_start");
                }

                break;
            case KsbRestore restore:
                WriteRestore(restore);
                break;
            case KsbSys sys:
                var routine = _names.BindWhole(sys.Address);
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
            case KsbSpriteColors shared:
                _generator.Byte(BindColor(shared.First));
                _code.Add("sta VIC_SPRITE_MC1");
                _generator.Byte(BindColor(shared.Second));
                _code.Add("sta VIC_SPRITE_MC2", "lda #1", "sta rt_sprite_shared     // SPRITE leaves them alone now");
                break;
            case KsbSpriteColor own:
                WriteSpriteColor(own);
                break;
            case KsbSpriteSize size:
                WriteSpriteSize(size);
                break;
            case KsbSpriteBehind behind:
                if (_names.BindSprite(behind.Number) is { } hidden)
                {
                    PassWithSprite(hidden);
                    _code.Add($"lda #{(behind.On ? 4 : 0)}", "jsr rt_sprite_behind");
                }

                break;
            case KsbMouse mouse:
                WriteMouse(mouse);
                break;
            case KsbMouseAt at:
                var (pointerX, pointerY) = (BindMousePlace(at.X, "x"), BindMousePlace(at.Y, "y"));
                _generator.Pass((pointerX, "rt_a", "rt_a + 1"), (pointerY, "rt_b", "rt_b + 1"));
                _code.Add("jsr rt_mouse_move");
                break;
            case KsbMouseLimit limit:
                WriteMouseLimit(limit);
                break;
            case KsbSprite sprite:
                WriteSprite(sprite);
                break;
            case KsbLoadPart load:
                WriteLoadPart(load);
                break;
            case KsbPartCode part:
                WritePartCode(part);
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
                    _game.HeldSounds |= sound.On is not null;
                    _code.Add($"lda #{effect}", sound.On switch { null => "jsr rt_sound", true => "jsr rt_sound_on", false => "jsr rt_sound_off" });
                }

                break;
            case KsbScrollTo scroll:
                WriteScroll(scroll);
                break;
            case KsbPutTile tile:
                WriteTile(tile);
                break;
            case KsbSub sub:
                WriteSub(sub);
                break;
            case KsbSubCall call:
                WriteSubCall(call);
                break;
            case KsbSelect select:
                WriteSelect(select);
                break;
            case KsbPrintWrap wrap:
                WritePrintWrap(wrap);
                break;
            case KsbCharset font:
                WriteCharset(font);
                break;
            case KsbZone zone:
                WriteZone(zone);
                break;
            case KsbZoneOff zone:
                WriteZoneOff(zone);
                break;
            case KsbPause pause:
                WritePause(pause);
                break;
            case KsbVsync:
                _game.Vsync = true;
                _code.Add("jsr rt_vsync");
                break;
            case KsbColor color:
                for (var n = 0; n < color.Colors.Count; n++)
                {
                    _generator.Byte(BindColor(color.Colors[n]));
                    _code.Add(color.Border ? "sta VIC_BORDER_COLOR" : $"sta VIC_BG_COLOR{n}");
                }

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

    private static KsbVariable VariableOf(KsbValue target) => target is KsbItemValue i ? i.Variable : ((KsbVariableValue)target).Variable;

    private void Assign(KsbValue target, KsbValue value, KsbSpan span)
    {
        var variable = VariableOf(target);
        value = _names.Convert(value, variable.Type, span);
        if (variable.IsWhole)
        {
            CheckFits(value, variable.Minimum, variable.Maximum, $"{variable.Name} is {(variable.Type == KsbType.Integer ? "an" : "a")} {variable.TypeName}", span);
        }

        _generator.Store(target, value);
    }

    private KsbValue Condition(KsbExpression expression)
    {
        var condition = _names.Bind(expression);
        return condition.Kind == KsbKind.Text ? _names.BindWhole(expression) : condition;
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
        var condition = Condition(statement.Condition);
        if (statement is { Else: null, Then: [KsbJump { Subroutine: false } jump] } && jump.Span.Line == statement.Span.Line && _labels.ContainsKey(jump.Target.Name) && IsHere(jump.Target.Name) && StaysInSub(jump.Target, false))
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
        if (target is KsbVariableValue { Variable.IsDecimal: true } number)
        {
            WriteDecimalFor(statement, number.Variable);
            return;
        }

        if (target is KsbVariableValue { Variable.IsText: true })
        {
            _names.Error("FOR needs a number to count with, not a text.", statement.Variable.Span);
            return;
        }

        var type = (target as KsbVariableValue)?.Variable.Type ?? KsbType.Integer;
        var first = _names.Whole(_names.Bind(statement.First), statement.First.Span, type);
        var last = _names.Whole(_names.Bind(statement.Last), statement.Last.Span, type);
        var step = statement.Step is null ? 1 : WholeStep(statement.Step, type);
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
            _limits.Add((limitLabel, variable.ItemSize));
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

    private int WholeStep(KsbExpression step, KsbType type)
    {
        var message = $"With {(type == KsbType.Integer ? "an INTEGER" : "a " + type.ToString().ToUpperInvariant())} variable, STEP needs a fixed whole number such as 2 or -1. A variable without a type can use any step.";
        if (_names.FixedValue(step, message) is KsbDecimalConstant { Value: var n } && Math.Floor(n) != n)
        {
            _names.Error(message, step.Span);
            return 1;
        }

        return _names.Constant(step, message) ?? 1;
    }

    private void WriteDecimalFor(KsbFor statement, KsbVariable variable)
    {
        var first = Number(statement.First);
        var last = Number(statement.Last);
        var step = statement.Step is null ? new KsbDecimalConstant(1) : Number(statement.Step);
        if (step is KsbDecimalConstant { Value: 0 })
        {
            _names.Error("With STEP 0 the loop would never end.", statement.Step!.Span);
        }

        _generator.Store(new KsbVariableValue(variable), first);
        var start = _generator.NewLabel("for");
        var limitPlace = Keep(last, "_last");
        var stepPlace = Keep(step, "_step");
        _code.Label(start);
        Write(statement.Body);
        Begin(statement.NextSpan.Line);
        _generator.NextNumber(variable, (step as KsbDecimalConstant)?.Value, stepPlace, limitPlace, start);

        KsbValue Number(KsbExpression expression) => _names.Decimal(_names.Bind(expression), expression.Span);

        string Keep(KsbValue value, string name)
        {
            if (value is KsbDecimalConstant c)
            {
                return _generator.NumberConstant(c.Value);
            }

            _limits.Add((start + name, 5));
            _generator.Number(value);
            _generator.SaveNumber(start + name);
            return start + name;
        }
    }

    private void WriteOn(KsbOn on)
    {
        var value = _names.BindWhole(on.Value);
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
            if (!CheckTarget(target) || !StaysInSub(target, on.Subroutine))
            {
                continue;
            }

            _code.Add(string.Create(CultureInfo.InvariantCulture, $"cmp #{i + 1}"));
            if (on.Subroutine)
            {
                var next = _generator.NewLabel("next");
                _code.Branch("bne", next);
                Go(target.Name, true);
                _code.Add($"jmp {end}");
                _code.Label(next);
            }
            else if (!IsHere(target.Name))
            {
                var next = _generator.NewLabel("next");
                _code.Branch("bne", next);
                Go(target.Name, false);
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
        var address = _names.BindWhole(wait.Address);
        _names.CheckAddress(address, wait.Address.Span);
        KsbValue value = new KsbPeekValue(address);
        var mask = _names.BindWhole(wait.Mask);
        var flip = wait.Flip is null ? null : _names.BindWhole(wait.Flip);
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

    /// <summary>Finds out how many sprites there are, which decides how all of them work.</summary>
    private void CountSprites(KsbSource source)
    {
        if (source.LastSprite is { } last && _names.Constant(last, "The number of the last sprite has to be fixed.") is { } number)
        {
            if (number is < 0 or >= KsbSprites.Most)
            {
                _names.Error($"DIM SPRITE goes up to {KsbSprites.Most - 1}, which is {KsbSprites.Most} sprites.", last.Span);
                number = KsbSprites.Most - 1;
            }

            _game.SpriteCount = Math.Max(number + 1, KsbSprites.Hardware);
            _game.Sprites = true;
            if (_game.IsShared && !All(source.Statements).Any(s => s is KsbVsync or KsbPause))
            {
                _names.Warning("With more than 8 sprites, they show and move at VSYNC, and the program has none.", last.Span);
            }
        }

        foreach (var statement in All(source.Statements))
        {
            _game.SharedColors |= statement is KsbSpriteColors;
            _game.OwnColors |= statement is KsbSpriteColor;
            _game.Sizes |= statement is KsbSpriteSize;
            _game.Behind |= statement is KsbSpriteBehind;
            _game.Mouse |= statement is KsbMouse or KsbMouseAt or KsbMouseLimit;
        }

        _game.Sprites |= _game.SharedColors || _game.OwnColors || _game.Looks;
        _game.Boxes = source.Hits.Two || (source.Hits.One && _game.IsShared);
    }

    /// <summary>The number of an image's box, for HIT.</summary>
    private int BoxOf(KsbSpriteImage image)
    {
        if (image.Box.Width == 0)
        {
            return 0;
        }

        var index = _game.BoxList.IndexOf(image.Box);
        if (index < 0 && _game.BoxList.Count == 256)
        {
            index = 255;        // more sizes than fit in a byte
        }
        else if (index < 0)
        {
            index = _game.BoxList.Count;
            _game.BoxList.Add(image.Box);
        }

        return index;
    }

    private void WriteSpriteOff(KsbSpriteOff off)
    {
        _game.Sprites = true;
        if (off.Number is null)
        {
            _code.Add(_game.IsShared || _game.Boxes ? ["jsr rt_sprites_off"] : ["lda #0", "sta rt_sprite_on"]);
            return;
        }

        if (_game.IsShared || _game.Boxes)
        {
            if (_names.BindSprite(off.Number) is { } any)
            {
                _generator.Byte(any);
                _code.Add(_game.IsShared ? ["tax"] : ["and #7", "tax"]);
                _code.Add("jsr rt_sprite_off");
            }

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

    private KsbValue BindColor(KsbExpression color)
    {
        var value = _names.BindWhole(color);
        if (value is KsbConstantValue { Value: < 0 or > 15 })
        {
            _names.Warning("The colors are 0 to 15.", color.Span);
        }

        return value;
    }

    private void WriteSpriteColor(KsbSpriteColor own)
    {
        var number = _names.BindSprite(own.Number);
        var color = own.Color is null ? new KsbConstantValue(0) : BindColor(own.Color);
        if (number is null)
        {
            return;
        }

        PassWithSprite(number, own.Color is null ? [] : [(color, "rt_a", null)]);
        _code.Add(own.Color is null ? ["lda #0                  // the color from the sheet"] : ["lda rt_a", "and #15", "ora #$80"]);
        _code.Add("jsr rt_sprite_own_color");
    }

    private void WriteSpriteSize(KsbSpriteSize size)
    {
        var number = _names.BindSprite(size.Number);
        var width = Times(size.Width);
        var height = Times(size.Height);
        if (number is null)
        {
            return;
        }

        PassWithSprite(number, (width, "rt_a", null), (height, "rt_b", null));
        _code.Add("jsr rt_sprite_size");

        KsbValue Times(KsbExpression expression)
        {
            var value = _names.BindWhole(expression);
            if (value is KsbConstantValue { Value: not (1 or 2) })
            {
                _names.Error("A sprite's width and height are 1 for normal or 2 for double.", expression.Span);
            }

            return value;
        }
    }

    /// <summary>Loads numbers into zero page, and the number of a sprite into X.</summary>
    private void PassWithSprite(KsbValue number, params IReadOnlyList<(KsbValue Value, string Low, string? High)> values)
    {
        _generator.Pass(number is KsbConstantValue ? values : [.. values, (number, "rt_t", null)]);
        LoadSpriteNumber(number);
    }

    /// <summary>Puts the number of a sprite in X. One that isn't fixed is in rt_t.</summary>
    private void LoadSpriteNumber(KsbValue number)
    {
        if (number is KsbConstantValue { Value: var n })
        {
            _code.Add($"ldx #{n}");
        }
        else
        {
            _code.Add(_game.IsShared ? ["ldx rt_t"] : ["lda rt_t", "and #7", "tax"]);
        }
    }

    private void WriteMouse(KsbMouse mouse)
    {
        if (mouse.Port is null)
        {
            _code.Add("lda #0", "sta rt_mouse_port");
            return;
        }

        if (_names.Constant(mouse.Port, "The port of the mouse has to be a fixed number, 1 or 2.") is not { } port)
        {
            return;
        }

        if (port is not (1 or 2))
        {
            _names.Error("The mouse is in port 1 or 2.", mouse.Port.Span);
            return;
        }

        _game.MouseInPort2 |= port == 2;
        _code.Add($"lda #{port}", "jsr rt_mouse_on");
    }

    private KsbValue BindMousePlace(KsbExpression expression, string name)
    {
        var last = name == "x" ? KsbMouseCode.LastX : KsbMouseCode.LastY;
        var value = _names.BindWhole(expression);
        if (value is KsbConstantValue { Value: var place } && (place < 0 || place > last))
        {
            _names.Error($"The {name} of the pointer goes from 0 to {last}.", expression.Span);
        }

        return value;
    }

    private void WriteMouseLimit(KsbMouseLimit limit)
    {
        var places = limit.Places.Select((p, i) => BindMousePlace(p, i % 2 == 0 ? "x" : "y")).ToList();
        for (var i = 2; i < places.Count; i++)
        {
            if (places[i - 2] is KsbConstantValue first && places[i] is KsbConstantValue second && second.Value < first.Value)
            {
                _names.Error("MOUSE LIMIT takes the left and top first, and then the right and bottom.", limit.Places[i].Span);
            }
        }

        _generator.Pass((places[0], "rt_a", "rt_a + 1"), (places[1], "rt_r", null), (places[2], "rt_b", "rt_b + 1"), (places[3], "rt_r + 1", null));
        _code.Add("jsr rt_mouse_limit");
    }

    private void WriteSprite(KsbSprite sprite)
    {
        _game.Sprites = true;
        var number = _names.BindSprite(sprite.Number);
        var x = _names.BindWhole(sprite.X);
        var y = _names.BindWhole(sprite.Y);
        var frame = sprite.Frame is null ? null : _names.BindWhole(sprite.Frame);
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
        _code.Add([.. LoadPartOf(sheet.Include, sprite.Picture)]);
        var upper = sheet.Include.Label.ToUpperInvariant();
        if (frame is null)
        {
            _generator.Pass((x, "rt_a", "rt_a + 1"), (y, "rt_b", null), (number, "rt_t", null));
            _code.Add($"lda #{upper}_{image!.Name.ToUpperInvariant()}_POINTER", "sta rt_b + 1", $"lda #{Attribute(image)}", "sta rt_r");
            if (_game.Boxes)
            {
                _code.Add($"lda #{BoxOf(image)}", "sta rt_box");
            }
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
            if (_game.Boxes)
            {
                _tables[table + "_boxes"] = [.. animation.Frames.Select(f => BoxOf(sheet.Sprites[f]))];
                _code.Add($"lda {table}_boxes, y", "sta rt_box");
            }
        }

        if (sheet.Sprites.Any(s => s.Multicolor))
        {
            var keep = _generator.NewLabel("colors");
            if (_game.SharedColors)
            {
                _code.Add("lda rt_sprite_shared", $"bne {keep}");
            }

            _code.Add($"lda #{upper}_MC1", "sta VIC_SPRITE_MC1", $"lda #{upper}_MC2", "sta VIC_SPRITE_MC2");
            if (_game.SharedColors)
            {
                _code.Label(keep);
            }
        }

        LoadSpriteNumber(number);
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

        if (_game.Scroll && picture.Include.Reserved.Any(r => r.Start < 0x4000 && r.End >= KsbScroll.SecondScreen))
        {
            _names.Error($"{show.Picture.Name} is where SCROLL has its second screen, $3c00 to $3fff. Give it the address $6000.", show.Picture.Span);
            return;
        }

        _game.Display = true;
        _game.Bitmaps |= picture.IsBitmap;
        _used.UnionWith(picture.Includes);
        _shown.TryAdd(picture.Include, show.Picture.Span);
        if (picture.Charset is not null)
        {
            _used.Add(picture.Charset);
        }

        LoadPartOf(picture.Include, show.Picture);
        var id = picture.Include.Label;
        _drawings["show_" + id] = () => string.Join('\n',
        [
            $"show_{id}:",
            .. LoadPartOf(picture.Include).Select(l => "        " + l),
            "        lda #$0b                // the screen is off until the picture is there",
            "        sta VIC_CONTROL1",
            .. StopScrolling(),
            .. SetBitmap(picture.IsBitmap),
            .. _game.Tiles ? ["        lda #0                  // no map for TILE", "        sta rt_tile_on"] : Array.Empty<string>(),
            .. picture.Colors is null ? [$"        {id}_show()", "        rts"] : ShowHigh(id, picture),
        ]);
        _macroSizes["show_" + id] = picture.CodeSize;
        _code.Add($"jsr show_{id}");
    }

    // The bitmaps that SHOW uses, for messages about them.
    private readonly Dictionary<KsbInclude, KsbSpan> _shown = [];

    /// <summary>
    /// Shows a bitmap at $e000. The VIC-II reads its colors from $d000, below its own registers, which is memory that nothing
    /// else can use. While they are copied there, no interrupt can happen, and the RESTORE key only leads to an RTI.
    /// </summary>
    private static IEnumerable<string> ShowHigh(string id, KsbPicture picture)
    {
        var bitmap = picture.Bitmap!;
        var multicolor = bitmap.Mode == BitmapMode.Multicolor;
        IEnumerable<string> Copy(string from, int to) =>
        [
            "        ldx #0",
            "!:",
            .. new[] { 0, 0x100, 0x200, C64Bitmap.Cells - 0x100 }.SelectMany(o => new[] { $"        lda {id}_{from} + {KsbGenerator.Hex(o)}, x", $"        sta {KsbGenerator.Hex(to + o)}, x" }),
            "        inx",
            "        bne !-",
        ];
        return
        [
            $"        lda #{bitmap.BorderColor}",
            "        sta VIC_BORDER_COLOR",
            $"        lda #{bitmap.BackgroundColor}",
            "        sta VIC_BG_COLOR0",
            .. Copy("colors", 0xd800),
            "        sei",
            $"        lda #<show_{id}_nmi",
            "        sta $fffa",
            $"        lda #>show_{id}_nmi",
            "        sta $fffb",
            "        lda #$34                // only memory",
            "        sta CPU_PORT",
            .. Copy("screen", 0xd000),
            "        lda #$36",
            "        sta CPU_PORT",
            "        cli",
            "        lda CIA2_PORT_A",
            "        and #%11111100          // VIC bank 3",
            "        sta CIA2_PORT_A",
            "        lda #$48                // colors at $d000, bitmap at $e000",
            "        sta VIC_MEMORY",
            $"        lda #{(multicolor ? "$18" : "$08")}",
            "        sta VIC_CONTROL2",
            "        lda #$3b",
            "        sta VIC_CONTROL1",
            "        rts",
            $"show_{id}_nmi:",
            "        rti",
        ];
    }

    /// <summary>Tells the interrupt whether a bitmap is on, if the program has any.</summary>
    private IEnumerable<string> SetBitmap(bool shown) => _game.Bitmaps ? [$"        lda #{(shown ? 1 : 0)}", "        sta rt_bitmap"] : [];

    private IEnumerable<string> StopScrolling() => _game.Scroll ? ["        jsr rt_scroll_off"] : [];

    private bool _drawsMaps;

    private bool _putsTiles;

    /// <summary>Whether SCROLL has something to do. That decides how maps are drawn, so it has to be known first.</summary>
    private void FindScrolling(KsbSource source)
    {
        var statements = All(source.Statements).ToList();
        _drawsMaps = statements.OfType<KsbDraw>().Any();
        _putsTiles = statements.OfType<KsbPutTile>().Any();
        if (statements.OfType<KsbScrollTo>().FirstOrDefault() is not { } first)
        {
            return;
        }

        var maps = statements.OfType<KsbDraw>().Select(d => _assets.Maps.GetValueOrDefault(d.Map.Name)).OfType<KsbMap>().ToList();
        _game.Scroll = maps.Any(KsbScroll.IsNeeded);
        if (!_game.Scroll)
        {
            _names.Warning(maps.Count == 0 ? "SCROLL moves a map from DRAW, and the program draws none, so it does nothing."
                : "SCROLL moves a map that is bigger than the screen, and the program draws none, so it does nothing.", first.Span);
        }
    }

    private void WriteScroll(KsbScrollTo scroll)
    {
        var x = _names.BindWhole(scroll.X);
        var y = scroll.Y is null ? new KsbConstantValue(0) : _names.BindWhole(scroll.Y);
        if (!_game.Scroll)
        {
            return;
        }

        _generator.Pass((x, "rt_a", "rt_a + 1"), (y, "rt_b", "rt_b + 1"));
        foreach (var (value, place) in new[] { (x, "rt_a"), (y, "rt_b") })
        {
            // Left of the map or above it is its edge.
            if (value.Minimum < 0)
            {
                _code.Add($"lda {place} + 1", "bpl !+", "lda #0", $"sta {place}", $"sta {place} + 1");
                _code.Text("!:");
            }
        }

        _code.Add("jsr rt_scroll_to_place");
    }

    private void WriteTile(KsbPutTile tile)
    {
        if (!_drawsMaps)
        {
            _names.Warning("TILE changes a map from DRAW, and the program draws none, so it does nothing.", tile.Span);
        }

        _game.Tiles = true;
        var number = _names.BindWhole(tile.Tile);
        if (number is KsbConstantValue { Value: < 0 or > 255 })
        {
            _names.Error("The tiles of a map have the numbers 0 to 255.", tile.Tile.Span);
            return;
        }

        _generator.Pass((_names.BindWhole(tile.Column), "rt_a", "rt_a + 1"), (_names.BindWhole(tile.Row), "rt_b", "rt_b + 1"), (number, "rt_tile_new", null));
        _code.Add("jsr rt_tile_set");
    }

    private void WriteDraw(KsbDraw draw)
    {
        if (Find(_assets.Maps, draw.Map, "map") is not { } map)
        {
            return;
        }

        if (_putsTiles)
        {
            map = map with { Color = map.TileColor };
        }

        var row = draw.Row is null ? 0 : _names.Constant(draw.Row, "The row to draw a map at has to be a fixed number.") ?? 0;
        var scroll = _game.Scroll && KsbScroll.IsNeeded(map) ? new KsbScroll(map, row) : null;
        if ((scroll is null ? map.Problem : KsbScroll.Problem(map)) is { } problem)
        {
            _names.Error($"{draw.Map.Name} {problem}.", draw.Map.Span);
            return;
        }

        if (scroll is not null && row != 0 && map.FullRows > 25)
        {
            _names.Error($"{draw.Map.Name} has {map.FullRows} rows, so it scrolls up and down too and needs the whole screen. It has to start at row 0.", draw.Row!.Span);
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

        LoadPartOf(map.Include, draw.Map);
        var id = map.Include.Label;
        var name = string.Create(CultureInfo.InvariantCulture, $"draw_{id}_{row}");
        var charset = map.Charset?.Label.ToUpperInvariant();
        _drawings[name] = Draw;
        _macroSizes[name] = scroll is null ? map.CodeSize : 0;
        _code.Add($"jsr {name}");
        _game.TileCells = Math.Max(_game.TileCells, map.Tiles.TileSize);
        _game.FixedMaps |= scroll is null;
        if (scroll is not null)
        {
            _game.ScrollColors |= scroll.HasColors;
            if (scroll.Divides)
            {
                _runtime.Use("rt_div16");
            }
        }

        string Draw()
        {
            var lines = new List<string>
            {
                $"{name}:",
            };
            lines.AddRange(LoadPartOf(map.Include).Select(l => "        " + l));
            lines.AddRange(StopScrolling());
            lines.AddRange(
            [
                "        lda #$0b                // the screen is off until the map is there",
                "        sta VIC_CONTROL1",
                "        lda #147                // clears the screen",
                "        jsr KERNAL_CHROUT",
                "        lda CIA2_PORT_A",
                "        ora #%00000011          // VIC bank 0",
                "        sta CIA2_PORT_A",
            ]);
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
                Set("1", "$0286               // PRINT writes in white, which multicolor charsets show without gaps");
            }

            if (_game.Flags)
            {
                Set(map.HasFlags ? $"<{id}_char_flags" : "0", "rt_flag_table");
                Set(map.HasFlags ? $">{id}_char_flags" : "0", "rt_flag_table + 1");
            }

            var tiles = _game.Tiles ? new KsbTiles(map, row, scroll is not null) : null;
            lines.AddRange(tiles?.Draw() ?? []);
            lines.AddRange(SetBitmap(false));
            if (scroll is not null)
            {
                lines.AddRange(scroll.Draw(charset is null ? "$05" : $"{charset}_D018", charset is null ? string.Empty : $" | ({charset}_MULTICOLOR << 4)", charset is null ? string.Empty : $" | ({charset}_ECM << 6)", _game.Flags));
                lines.Add("        rts");
                lines.Add(string.Empty);
                lines.Add(scroll.Routines(_game.Flags));
                if (tiles is not null)
                {
                    lines.Add(tiles.Routines());
                }

                return string.Join('\n', lines);
            }

            lines.Add($"        {id}_draw({KsbGenerator.Hex(KsbGame.Screen + (40 * row))}, {KsbGenerator.Hex(0xd800 + (40 * row))})");
            Set(charset is null ? "$1b" : $"$1b | ({charset}_ECM << 6)", "VIC_CONTROL1");
            lines.Add("        rts");
            if (tiles is not null)
            {
                lines.Add(tiles.Routines());
            }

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
                _code.Add([.. LoadPartOf(song, music.Tune)]);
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
            var column = _names.BindWhole(at.Column);
            var row = _names.BindWhole(at.Row);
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

        if (print.File is { } file)
        {
            _generator.Byte(_names.BindWhole(file));
            _code.Add($"jsr {_runtime.Use("rt_channel_out")}");
            _runtime.Use("rt_channel_off");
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
                case KsbCall { Name: "CHR$" } call when _names.BindWhole(call.Arguments[0]) is var code and not KsbConstantValue:
                    Flush();
                    _generator.Byte(code);
                    _code.Add("jsr KERNAL_CHROUT");
                    break;
                case KsbCall { Name: "TAB" or "SPC" } call:
                    if (print.File is not null && call.Name == "TAB")
                    {
                        _names.Error("TAB only works on the screen. SPC writes spaces to a file.", call.Span);
                    }

                    var count = _names.BindWhole(call.Arguments[0]);
                    CheckFits(count, 0, 255, $"{call.Name} takes one byte", call.Arguments[0].Span);
                    Flush();
                    _generator.Byte(count);
                    _code.Add($"jsr {_runtime.Use(call.Name == "TAB" ? "rt_tab" : "rt_right")}");
                    break;
                default:
                    var value = _names.Bind(item);
                    if (value is KsbTextConstant fixedText)
                    {
                        text.AddRange(fixedText.Bytes.Where(b => b != 0));
                        break;
                    }

                    if (value is KsbConstantValue c)
                    {
                        text.AddRange($"{(c.Value < 0 ? "" : " ")}{c.Value.ToString(CultureInfo.InvariantCulture)}".Select(d => (byte)d));
                        if (_hasCmd && print.File is null)
                        {
                            Flush();
                            _code.Add($"jsr {_runtime.Use("rt_skip")}");
                        }
                        else
                        {
                            text.Add((byte)(print.File is null ? 29 : ' '));
                        }

                        break;
                    }

                    Flush();
                    _generator.Print(value);
                    break;
            }
        }

        if (print.NewLine)
        {
            text.Add(13);
        }

        Flush();
        if (print.File is not null && !print.StaysOpen)
        {
            _code.Add("jsr rt_channel_off");
        }

        void Flush()
        {
            PrintText(text);
            text.Clear();
        }
    }

    /// <summary>Prints fixed characters.</summary>
    private void PrintText(List<byte> text)
    {
        if (text.Count == 1)
        {
            _code.Add($"lda #{text[0]}", "jsr KERNAL_CHROUT");
        }
        else if (text.Count > 1)
        {
            // A text that only a part's code prints is in memory with that code.
            var label = _texts.Find(t => (t.Part == InMemory || t.Part == _part) && t.Bytes.AsSpan().SequenceEqual(text.ToArray())).Label;
            if (label is null)
            {
                label = string.Create(CultureInfo.InvariantCulture, $"text_{_texts.Count + 1}");
                _texts.Add(([.. text], label, _part));
            }

            _code.Add($"lda #<{label}", $"ldy #>{label}", $"jsr {_runtime.Use("rt_print")}");
        }
    }

    // ----- INPUT and GET -----

    private void OpenInput(KsbExpression file)
    {
        _generator.Byte(_names.BindWhole(file));
        _code.Add($"jsr {_runtime.Use("rt_channel_in")}");
        _runtime.Use("rt_channel_off");
    }

    private void WriteInput(KsbInput input)
    {
        var again = _generator.NewLabel("input");
        var wrong = _generator.NewLabel("wrong");
        var end = _generator.NewLabel("end");
        if (input.File is null)
        {
            _code.Label(again);
            PrintText([.. (input.Prompt?.Bytes ?? []).Where(b => b != 0), (byte)'?', (byte)' ']);
            _code.Add($"jsr {_runtime.Use("rt_input_line")}");

            // As in V2, a line with nothing in it changes nothing.
            _code.Branch("beq", end);
        }
        else
        {
            OpenInput(input.File);
        }

        var hasNumbers = false;
        foreach (var place in input.Targets)
        {
            if (_names.BindTarget(place) is not { } target)
            {
                continue;
            }

            hasNumbers |= target.Kind != KsbKind.Text;
            Assign(target, target.Kind == KsbKind.Text
                ? new KsbTextRoutine([], (g, number) =>
                {
                    g.Add($"jsr {g.Use("rt_input_item")}");
                    g.AppendRaw(number);
                })
                : new KsbDecimalRoutine([], g =>
                {
                    g.Add($"jsr {g.Use("rt_input_item")}", $"jsr {g.Use("rt_raw_number")}");
                    _code.Branch("bne", wrong);
                }), place.Span);
        }

        _code.Add(input.File is null ? $"jsr {_runtime.Use("rt_input_done")}" : "jsr rt_channel_off");
        if (hasNumbers)
        {
            _code.Add($"jmp {end}");
            _code.Label(wrong);
            _code.Add(input.File is null ? [$"jsr {_runtime.Use("rt_input_again")}", $"jmp {again}"] : (string[])["ldx #24", "jmp rt_error"]);
        }

        _code.Label(end);
    }

    private void WriteGet(KsbGet get)
    {
        if (get.File is not null)
        {
            OpenInput(get.File);
        }

        foreach (var place in get.Targets)
        {
            if (_names.BindTarget(place) is not { } target)
            {
                continue;
            }

            Assign(target, target.Kind == KsbKind.Text
                ? new KsbTextRoutine([], (g, number) =>
                {
                    g.Add("jsr KERNAL_GETIN");
                    g.AppendKey(number);
                })
                : new KsbRoutineValue([], g => g.Add("jsr KERNAL_GETIN", $"jsr {g.Use("rt_key_digit")}"), 0, 9), place.Span);
        }

        if (get.File is not null)
        {
            _code.Add("jsr rt_channel_off");
        }
    }

    // ----- Files -----

    /// <summary>Tells the KERNAL which file comes next, and calls a routine for it.</summary>
    private void UseFile(KsbExpression? name, KsbValue file, KsbValue device, KsbValue? channel, string routine)
    {
        var text = name is null ? new KsbTextConstant([]) : _names.Text(_names.Bind(name), name.Span);

        // As in V2, the disk drive and the printer get no channel when there is none in the program.
        channel ??= device is KsbConstantValue { Value: < 3 } ? new KsbConstantValue(0) : new KsbConstantValue(255);
        _generator.WithText(text, place =>
        {
            _generator.Pass((file, "rt_a", null), (device, "rt_a + 1", null), (channel, "rt_b", null));
            _code.Add($"lda #<({place})", $"ldy #>({place})", $"jsr {_runtime.Use(routine)}");
        });
    }

    private KsbValue Device(KsbExpression? device) => device is null ? new KsbConstantValue(1) : _names.BindWhole(device);

    private void WriteOpen(KsbOpen open) =>
        UseFile(open.Name, _names.BindWhole(open.File), Device(open.Device), open.Channel is null ? null : _names.BindWhole(open.Channel), "rt_open");

    private void WriteLoad(KsbLoad load)
    {
        var toOwnAddress = load.Channel is null ? 0 : _names.Constant(load.Channel, "After the device comes 1 to load data to its own address, or 0 to run another program.") ?? 0;
        if (toOwnAddress != 0)
        {
            UseFile(load.Name, new KsbConstantValue(1), Device(load.Device), new KsbConstantValue(1), "rt_load");
            return;
        }

        UseFile(load.Name, new KsbConstantValue(1), Device(load.Device), new KsbConstantValue(0), "rt_load_program");
    }

    private void WriteSave(KsbSave save)
    {
        UseFile(save.Name, new KsbConstantValue(1), Device(save.Device), new KsbConstantValue(0), "rt_file_set");
        var first = _names.BindWhole(save.First);
        var last = _names.BindWhole(save.Last);
        _names.CheckAddress(first, save.First.Span);
        _names.CheckAddress(last, save.Last.Span);
        _generator.Pass((first, "rt_a", "rt_a + 1"), (last, "rt_b", "rt_b + 1"));
        _code.Add($"jsr {_runtime.Use("rt_save")}");
    }
}
