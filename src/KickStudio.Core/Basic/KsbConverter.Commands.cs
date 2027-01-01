using System.Globalization;
using System.Text;

namespace KickStudio.Core.Basic;

/// <summary>SUB, SELECT CASE, PRINT WRAP, CHARSET, ZONE and PAUSE.</summary>
public sealed partial class KsbConverter
{
    // ----- SUB -----

    // The SUB that each label is in, and the one whose code is being written.
    private readonly Dictionary<string, string> _labelSubs = new(StringComparer.Ordinal);

    /// <summary>Looks for a SUB that gets to itself. Its parameters have one place in memory, so a second call would change those of the first.</summary>
    private void CheckSubs(KsbSource source)
    {
        var calls = new Dictionary<string, List<KsbSubCall>>(StringComparer.Ordinal);
        foreach (var sub in source.Subs)
        {
            calls.TryAdd(sub.Name.Name, [.. All(sub.Body).OfType<KsbSubCall>()]);
        }

        foreach (var (name, own) in calls)
        {
            foreach (var call in own.Where(c => GetsTo(c.Name.Name, name)))
            {
                _names.Error(call.Name.Name == name ? $"{name} can't call itself. Use a loop, or GOTO to a label at its start."
                    : $"{call.Name.Name} calls {name} again, and a SUB can't run twice at the same time.", call.Name.Span);
            }
        }

        bool GetsTo(string from, string to)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var open = new Stack<string>([from]);
            while (open.TryPop(out var next))
            {
                if (next == to)
                {
                    return true;
                }

                if (seen.Add(next) && calls.TryGetValue(next, out var more))
                {
                    more.ForEach(c => open.Push(c.Name.Name));
                }
            }

            return false;
        }
    }

    /// <summary>Whether a jump keeps to the SUB it is in, and reports one that doesn't.</summary>
    private bool StaysInSub(KsbTarget target, bool subroutine)
    {
        var here = _names.Scope?.Source.Name.Name;
        var there = _labelSubs.GetValueOrDefault(target.Name);
        if (there == here || (there is null && subroutine))
        {
            return true;
        }

        _names.Error(there is null ? $"GOTO can't leave the SUB {here}. RETURN goes back to where it was called."
            : $"{target.Name} is inside the SUB {there}, so only {there} can go there.", target.Span);
        return false;
    }

    private void WriteSub(KsbSub sub)
    {
        var routine = _names.Subs[sub.Name.Name];
        if (routine.Source != sub)
        {
            return;     // the second one of that name, which has been reported
        }

        // The program passes over it. The jump belongs to no line, so stepping doesn't stop there.
        var end = _generator.NewLabel("end_sub");
        _code.SourceLine = 0;
        _code.Add($"jmp {end}");
        _code.Label(routine.Label);
        _names.Scope = routine;
        Write(sub.Body);
        _names.Scope = null;
        Begin(sub.EndSpan.Line);
        _code.Add("rts");
        _code.Label(end);
    }

    private void WriteSubCall(KsbSubCall call)
    {
        if (!_names.Subs.TryGetValue(call.Name.Name, out var sub))
        {
            return;     // its SUB line has a mistake
        }

        if (call.Arguments.Count != sub.List.Count)
        {
            var wanted = sub.List.Count switch
            {
                0 => "no values",
                1 => $"one value, {sub.List[0].Name}",
                var n => $"{n} values, {string.Join(", ", sub.List.SkipLast(1).Select(p => p.Name))} and {sub.List[^1].Name}",
            };
            _names.Error($"{call.Name.Name} takes {wanted}, not {call.Arguments.Count}.", call.Span);
            return;
        }

        foreach (var (parameter, argument) in sub.List.Zip(call.Arguments))
        {
            Assign(new KsbVariableValue(parameter), _names.Bind(argument), argument.Span);
        }

        var name = call.Name.Name;
        Go(sub.Label, _subParts.TryGetValue(name, out var part) ? _parts.FindIndex(p => p.Name.Name == part) : InMemory, true, _part != InMemory && _flow.CanLoad(KsbPartFlow.SubPrefix + name, _part));
    }

    // The part that each SUB is in, for those that are in one.
    private readonly Dictionary<string, string> _subParts = new(StringComparer.Ordinal);

    // ----- SELECT CASE -----

    private void WriteSelect(KsbSelect select)
    {
        var value = _names.Bind(select.Value);
        if (value is not (KsbConstantValue or KsbDecimalConstant or KsbTextConstant or KsbVariableValue))
        {
            // It is worked out once, and kept for all the comparisons.
            var type = value.Kind switch
            {
                KsbKind.Text => KsbType.Text,
                KsbKind.Decimal => KsbType.Decimal,
                _ => value.FitsByte ? KsbType.Byte : value.IsSigned ? KsbType.Integer : KsbType.Word,
            };
            var place = new KsbVariable("CASE", _generator.NewLabel("select"), type, null);
            _limits.Add((place.Label, place.ItemSize));
            _generator.Store(new KsbVariableValue(place), value);
            value = new KsbVariableValue(place);
        }

        var end = _generator.NewLabel("end_select");
        foreach (var (index, item) in select.Cases.Index())
        {
            Begin(item.Span.Line);
            var next = _generator.NewLabel("case");
            if (item.Values is { } values)
            {
                var body = _generator.NewLabel("do");
                foreach (var (first, last) in values.SkipLast(1))
                {
                    _generator.Branch(_names.BindCase(value, select.Value, first, last), true, body);
                }

                _generator.Branch(_names.BindCase(value, select.Value, values[^1].First, values[^1].Last), false, next);
                _code.Label(body);
            }

            Write(item.Body);
            if (index < select.Cases.Count - 1 && (item.Body.Count == 0 || !KsbPartFlow.NeverGoesOn(item.Body[^1])))
            {
                _code.SourceLine = 0;
                _code.Add($"jmp {end}");
            }

            _code.Label(next);
        }

        _code.Label(end);
    }

    // ----- PRINT WRAP and CHARSET -----

    private void WritePrintWrap(KsbPrintWrap print)
    {
        var place = print.Place.Select(_names.BindWhole).ToList();
        foreach (var (value, name, first, last, expression) in new[]
        {
            (place[0], "The columns are", 0, 39, print.Place[0]),
            (place[1], "The rows are", 0, 24, print.Place[1]),
            (place[2], "The width goes from", 1, 40, print.Place[2]),
        })
        {
            if (value is KsbConstantValue { Value: var n } && (n < first || n > last))
            {
                _names.Error($"{name} {first} to {last}.", expression.Span);
            }
        }

        if (place[0] is KsbConstantValue { Value: >= 0 and < 40 and var column } && place[2] is KsbConstantValue { Value: <= 40 and var width } && column + width > 40)
        {
            _names.Error($"The screen has 40 columns, so a text at column {column} can be {40 - column} wide.", print.Place[2].Span);
        }

        _generator.Pass((place[0], "rt_wrap_column", null), (place[1], "rt_wrap_row", null), (place[2], "rt_wrap_width", null));
        _code.Add($"lda #{(print.Center ? 1 : 0)}", "sta rt_wrap_center", "jsr rt_wrap");
        _runtime.Use("rt_wrap_text");
        foreach (var item in print.Items)
        {
            if (item is KsbCall { Name: "TAB" or "SPC" } call)
            {
                _names.Error($"{call.Name} doesn't work with PRINT WRAP, which finds the place of each word itself.", call.Span);
                continue;
            }

            var value = _names.Bind(item);
            if (value is KsbConstantValue c)
            {
                value = new KsbTextConstant(Encoding.ASCII.GetBytes(string.Create(CultureInfo.InvariantCulture, $"{(c.Value < 0 ? "" : " ")}{c.Value} ")));
            }
            else if (value.Kind != KsbKind.Text)
            {
                // As PRINT shows a number, with a space behind it.
                value = _names.Bind(new KsbBinary(item.Span, "+", new KsbCall(item.Span, "STR$", [item]), new KsbText(item.Span, " "u8.ToArray())));
            }

            _generator.UseText(value, "rt_wrap_text");
        }

        _code.Add($"lda #{(print.StaysThere ? 1 : 0)}", "jsr rt_wrap_done");
    }

    private string WrapVariables() => !_runtime.Uses("rt_wrap_text") ? string.Empty
        : string.Join('\n', KsbWrapCode.Variables.Select(v => string.Create(CultureInfo.InvariantCulture, $"{v.Name}: .fill {v.Size}, 0")));

    private void WriteCharset(KsbCharset font)
    {
        KsbInclude? charset = null;
        if (font.Charset is { } name)
        {
            charset = Find(_assets.Charsets, name, "charset");
            if (charset is null)
            {
                return;
            }

            _used.Add(charset);
            LoadPartOf(charset, name);
        }

        _game.Display = true;
        var label = "font_" + (charset?.Label ?? "off");
        _drawings[label] = () =>
        {
            var upper = charset?.Label.ToUpperInvariant();
            var lines = new List<string> { $"{label}:" };
            if (charset is not null)
            {
                // A picture with text below stays, like the sprites do when a part with a sheet loads.
                lines.AddRange(_game.TextBelow ? LoadPartOf(charset).Select(l => "        " + l) : Load(charset, 25));
            }

            void Set(string value, string register) => lines.AddRange([$"        lda #{value}", $"        sta {register}"]);
            lines.AddRange(StopScrolling());
            if (_game.TextBelow)
            {
                // Below a picture, only the text changes. SHOW with rows also goes by these when the picture comes later.
                Set(upper is null ? "$15" : $"$11 | {upper}_D018", "rt_text_memory");
                Set(upper is null ? "$08" : $"$08 | ({upper}_MULTICOLOR << 4)", "rt_text_control2");
                Set(upper is null ? "$1b" : $"$1b | ({upper}_ECM << 6)", "rt_text_control1");
                lines.AddRange(["        lda rt_text_row", "        bne !colors+"]);
            }

            lines.AddRange(NoBitmap());
            lines.AddRange(["        lda CIA2_PORT_A", "        ora #%00000011          // VIC bank 0", "        sta CIA2_PORT_A"]);
            Set(upper is null ? "$15" : $"$10 | {upper}_D018", "VIC_MEMORY");
            Set(upper is null ? "$08" : $"$08 | ({upper}_MULTICOLOR << 4)", "VIC_CONTROL2");
            Set(upper is null ? "$1b" : $"$1b | ({upper}_ECM << 6)", "VIC_CONTROL1");
            if (_game.TextBelow)
            {
                lines.Add("!colors:");
            }

            if (charset is { HasSharedColors: true })
            {
                Set($"{upper}_MC1", "VIC_BG_COLOR1");
                Set($"{upper}_MC2", "VIC_BG_COLOR2");
                Set($"{upper}_BG3", "VIC_BG_COLOR3");
            }

            lines.Add("        rts");
            return string.Join('\n', lines);
        };
        _code.Add($"jsr {label}");
    }

    // ----- ZONE and PAUSE -----

    // Zones that are known while building: nine bytes each, in memory with the code that makes them.
    private readonly List<(string Label, string Source, int Part)> _zones = [];

    /// <summary>Finds the highest number of a zone, which decides how much memory they take.</summary>
    private void CountZones(KsbSource source)
    {
        foreach (var zone in All(source.Statements).OfType<KsbZone>())
        {
            var number = _names.IsFixed(zone.Number) ? _names.Constant(zone.Number, string.Empty) ?? 1 : KsbGame.MostZones;
            if (number is < 1 or > KsbGame.MostZones)
            {
                _names.Error($"The zones have the numbers 1 to {KsbGame.MostZones}.", zone.Number.Span);
                number = 1;
            }

            _game.Zones = Math.Max(_game.Zones, number);
        }

        // ZONE OFF alone does nothing, but has to work.
        if (source.HasZones)
        {
            _game.Zones = Math.Max(_game.Zones, 1);
        }
    }

    private void WriteZone(KsbZone zone)
    {
        var number = _names.BindWhole(zone.Number);
        var places = zone.Places.Select(_names.BindWhole).ToList();
        for (var i = 0; i < places.Count; i++)
        {
            if (places[i] is KsbConstantValue { Value: < 0 })
            {
                _names.Error("The places of a zone begin at 0.", zone.Places[i].Span);
            }
            else if (i >= 2 && places[i - 2] is KsbConstantValue first && places[i] is KsbConstantValue second && second.Value < first.Value)
            {
                _names.Error("ZONE takes the left and top first, and then the right and bottom.", zone.Places[i].Span);
            }
        }

        if (number is KsbConstantValue { Value: var n } && places.All(p => p is KsbConstantValue))
        {
            var bytes = string.Join(", ", places.Cast<KsbConstantValue>().SelectMany(p => new[] { p.Value & 0xff, (p.Value >> 8) & 0xff }).Append(n & 0xff).Select(b => b.ToString(CultureInfo.InvariantCulture)));
            var label = _zones.Find(z => z.Source == bytes && (z.Part == InMemory || z.Part == _part)).Label;
            if (label is null)
            {
                label = string.Create(CultureInfo.InvariantCulture, $"zone_{_zones.Count + 1}");
                _zones.Add((label, bytes, _part));
            }

            _code.Add($"lda #<{label}", $"ldy #>{label}", "jsr rt_zone_fixed");
            return;
        }

        _generator.Pass([.. places.Select((p, i) => (p, $"rt_zone_new + {2 * i}", (string?)$"rt_zone_new + {(2 * i) + 1}")), (number, "rt_zone_new + 8", null)]);
        _code.Add("jsr rt_zone_set");
    }

    private void WriteZoneOff(KsbZoneOff zone)
    {
        if (zone.Number is null)
        {
            _code.Add("jsr rt_zone_clear");
            return;
        }

        _generator.Byte(_names.BindWhole(zone.Number));
        _code.Add("jsr rt_zone_off");
    }

    private void WritePause(KsbPause pause)
    {
        _game.Vsync = true;
        _game.Pauses = true;
        var frames = _names.BindWhole(pause.Frames);
        if (frames is KsbConstantValue { Value: < 0 })
        {
            _names.Error("PAUSE takes a number of frames, 0 to 65535.", pause.Frames.Span);
        }

        _generator.Word(frames);
        if (frames.IsSigned)
        {
            _code.Add("cpx #$80", "bcc !+", "lda #0                  // no time at all", "tax");
            _code.Label("!");
        }

        _code.Add("jsr rt_pause");
    }
}
