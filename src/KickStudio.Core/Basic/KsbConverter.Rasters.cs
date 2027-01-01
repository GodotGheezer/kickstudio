using System.Text.RegularExpressions;

namespace KickStudio.Core.Basic;

/// <summary>ON RASTER, and what its subroutines can do while the rest of the program is interrupted.</summary>
public sealed partial class KsbConverter
{
    /// <summary>Routines that only work in zero page, which is kept, or that can be interrupted at any time.</summary>
    private static readonly string[] RasterRoutines = ["rt_mul8", "rt_mul16", "rt_div8", "rt_div16", "rt_div16_signed", "rt_negate", "rt_sys", "rt_key"];

    private sealed record ProgramStep(KsbStatement Statement, int From, int To);

    // The statements outside IF, FOR and WHILE, with where their code is. Those in parts are left out.
    private readonly List<ProgramStep> _steps = [];
    private readonly Dictionary<string, KsbSpan> _rasters = new(StringComparer.Ordinal);

    private void WriteProgram(List<KsbStatement> statements)
    {
        foreach (var statement in statements)
        {
            var from = _code.Position;
            Write([statement]);
            if (statement is not KsbPartCode)
            {
                _steps.Add(new ProgramStep(statement, from, _code.Position));
            }
        }
    }

    private void WriteRaster(KsbRaster raster)
    {
        _game.Rasters.Use();
        if (raster.Target is not { } target)
        {
            _code.Add("jsr rt_raster_off");
            return;
        }

        if (!CheckTarget(target))
        {
            return;
        }

        if (raster.Line is null)
        {
            _code.Add("lda #0");
        }
        else
        {
            var line = _names.BindWhole(raster.Line);
            if (line is KsbConstantValue { Value: < KsbRasters.FirstLine or > KsbRasters.LastLine })
            {
                _names.Error($"The line for ON RASTER goes from {KsbRasters.FirstLine} to {KsbRasters.LastLine}. The first row of text begins at 51, and each row has 8 lines.", raster.Line.Span);
            }

            _rasters.TryAdd(target.Name, target.Span);
            _generator.Byte(line);
        }

        _code.Add($"ldx #{_game.Rasters.Add(target.Name)}", "jsr rt_raster_set");
    }

    /// <summary>Goes through what each subroutine can get to, for commands it can't use and for the zero page it changes.</summary>
    private void CheckRasters()
    {
        var labels = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < _steps.Count; i++)
        {
            foreach (var label in All([_steps[i].Statement]).OfType<KsbLabel>())
            {
                labels.TryAdd(label.Name, i);
            }
        }

        var reported = new HashSet<KsbSpan>();
        foreach (var (name, span) in _rasters)
        {
            var places = new SortedSet<string>(StringComparer.Ordinal);
            var seen = new HashSet<int>();
            var open = new Stack<KsbTarget>([new KsbTarget(span, name)]);
            while (open.TryPop(out var target))
            {
                if (!labels.TryGetValue(target.Name, out var at))
                {
                    if (_labels.ContainsKey(target.Name) && reported.Add(target.Span))
                    {
                        _names.Error($"{target.Name} is in a part, which isn't always in memory. ON RASTER needs code outside the parts.", target.Span);
                    }

                    continue;
                }

                var ends = false;
                for (; at < _steps.Count && !ends && seen.Add(at); at++)
                {
                    foreach (var statement in All([_steps[at].Statement]))
                    {
                        if (!CanBeInRaster(statement) && reported.Add(statement.Span))
                        {
                            _names.Error($"This can't be in {name}, which ON RASTER runs while the program is somewhere else. It can use POKE, BORDER, BACKGROUND, IF, SELECT CASE, loops, GOSUB and variables.", statement.Span);
                        }

                        foreach (var next in statement switch { KsbJump j => [j.Target], KsbOn o => o.Targets, _ => [] })
                        {
                            open.Push(next);
                        }
                    }

                    CheckRasterCode(name, _steps[at], places, reported);
                    ends = KsbPartFlow.NeverGoesOn(_steps[at].Statement);
                }

                if (at == _steps.Count && !ends && reported.Add(span))
                {
                    _names.Error($"{name} needs a RETURN at its end.", span);
                }
            }

            _game.Rasters.Save(name, [.. places]);
        }
    }

    private static bool CanBeInRaster(KsbStatement statement) => statement is KsbLabel or KsbAssign or KsbPoke or KsbIf or KsbSelect or KsbFor or KsbWhile or KsbJump
        or KsbOn or KsbReturn or KsbWait or KsbColor or KsbAsm or KsbSys or KsbData or KsbDefine;

    private void CheckRasterCode(string name, ProgramStep step, SortedSet<string> places, HashSet<KsbSpan> reported)
    {
        foreach (var (text, isPassedThrough) in _code.Between(step.From, step.To))
        {
            var code = text.Split("//")[0];
            AddPlaces(code);
            if (isPassedThrough || Call().Match(code) is not { Success: true } call)
            {
                continue;
            }

            var routine = call.Groups["routine"].Value;
            if (routine == "rt_random")
            {
                places.UnionWith(["rt_a", "rt_a + 1", "rt_b", "rt_b + 1", "rt_r", "rt_r + 1"]);
            }
            else if (routine is "rt_mouse_x" or "rt_background")
            {
                // It works without zero page.
            }
            else if (RasterRoutines.Contains(routine))
            {
                AddPlaces(KsbRuntime.SourceOf(routine));
            }
            else if (All([step.Statement]).All(CanBeInRaster) && reported.Add(step.Statement.Span))
            {
                _names.Error($"{name} runs while the program is somewhere else, so it can't use decimal numbers, text or functions that look at the map. Give its variables a type, such as DIM X AS BYTE.", step.Statement.Span);
            }
        }

        void AddPlaces(string code)
        {
            foreach (Match match in Place().Matches(code))
            {
                var place = match.Groups["place"].Value;
                places.Add(match.Groups["high"].Success ? place + " + 1" : place);
                if (match.Groups["pointer"].Success)
                {
                    places.Add(place + " + 1");
                }
            }
        }
    }

    [GeneratedRegex(@"^\s*(jsr|jmp)\s+(?<routine>(rt_|fn_|KERNAL_)\w+)")]
    private static partial Regex Call();

    [GeneratedRegex(@"(?<pointer>\()?\b(?<place>rt_a|rt_b|rt_t|rt_r|rt_ptr|rt_from|rt_sign|tmp\d+)\b(?<high> \+ 1)?")]
    private static partial Regex Place();
}
