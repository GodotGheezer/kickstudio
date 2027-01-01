namespace KickStudio.Core.Basic;

/// <summary>
/// Where a program can get to. It finds the subroutines that may load another part, because after those the part that called
/// them has to be loaded again. It may see ways that the program never takes, which only costs a little time.
/// </summary>
internal sealed class KsbPartFlow
{
    private sealed record Step(string? Part, HashSet<string> Targets, HashSet<int> Loads, bool GoesOn);

    // The statements in order, each with everything inside it. The code of a part has a step for each of its statements.
    private readonly List<Step> _steps = [];
    private readonly Dictionary<string, int> _labels = new(StringComparer.Ordinal);
    private readonly HashSet<KsbPartCode> _runInto = [];
    private readonly Dictionary<string, int> _parts = new(StringComparer.Ordinal);
    private readonly Dictionary<(string Label, int Part), bool> _known = [];

    /// <summary>What the name of a SUB has in front where others have labels.</summary>
    public const string SubPrefix = "SUB ";

    /// <param name="statements">The program.</param>
    /// <param name="loads">The numbers of the parts that a statement loads.</param>
    /// <param name="partNumber">The number of a part.</param>
    public KsbPartFlow(IEnumerable<KsbStatement> statements, Func<KsbStatement, IEnumerable<int>> loads, Func<string, int> partNumber)
    {
        var goesOn = true;
        var subs = new List<(KsbSub Sub, string? Part)>();
        foreach (var statement in statements)
        {
            if (statement is KsbSub sub)
            {
                // The program passes over it, whatever is in it.
                subs.Add((sub, null));
            }
            else if (statement is KsbPartCode part)
            {
                if (goesOn)
                {
                    _runInto.Add(part);
                }

                _parts[part.Part.Name] = partNumber(part.Part.Name);
                goesOn = part.Body.Count == 0 || !NeverGoesOn(part.Body[^1]);
                subs.AddRange(part.Body.OfType<KsbSub>().Select(s => (s, (string?)part.Part.Name)));
                part.Body.Where(s => s is not KsbSub).ToList().ForEach(s => Add(s, part.Part.Name));
            }
            else
            {
                goesOn = !NeverGoesOn(statement);
                Add(statement, null);
            }
        }

        foreach (var (sub, part) in subs)
        {
            _labels.TryAdd(SubPrefix + sub.Name.Name, _steps.Count);
            sub.Body.ForEach(s => Add(s, part));
            _steps.Add(new Step(part, [], [], false));
        }

        void Add(KsbStatement statement, string? part)
        {
            var step = new Step(part, new HashSet<string>(StringComparer.Ordinal), [], !NeverGoesOn(statement));
            foreach (var inner in KsbConverter.All([statement]))
            {
                switch (inner)
                {
                    case KsbLabel label:
                        _labels.TryAdd(label.Name, _steps.Count);
                        break;
                    case KsbJump jump:
                        step.Targets.Add(jump.Target.Name);
                        break;
                    case KsbSubCall call:
                        step.Targets.Add(SubPrefix + call.Name.Name);
                        break;
                    case KsbOn on:
                        step.Targets.UnionWith(on.Targets.Select(t => t.Name));
                        break;
                }

                step.Loads.UnionWith(loads(inner).Where(p => p >= 0));
            }

            _steps.Add(step);
        }
    }

    /// <summary>True for a statement after which the program never gets to the next one.</summary>
    public static bool NeverGoesOn(KsbStatement statement) => statement is KsbJump { Subroutine: false } or KsbReturn or KsbEnd or KsbClear { Restart: true };

    /// <summary>True when the program can come to a part's code from the statement above it.</summary>
    public bool RunsInto(KsbPartCode part) => _runInto.Contains(part);

    /// <summary>True when the program may load another part than one between a label and the RETURN.</summary>
    public bool CanLoad(string label, int part)
    {
        if (_known.TryGetValue((label, part), out var known))
        {
            return known;
        }

        var seen = new HashSet<int>();
        var open = new Stack<string>([label]);
        var result = false;
        while (!result && open.TryPop(out var next))
        {
            for (var i = _labels.GetValueOrDefault(next, _steps.Count); i < _steps.Count && seen.Add(i); i++)
            {
                var step = _steps[i];
                result |= step.Loads.Any(l => l != part) || (step.Part is not null && _parts[step.Part] != part);
                foreach (var target in step.Targets)
                {
                    open.Push(target);
                }

                if (!step.GoesOn)
                {
                    break;
                }
            }
        }

        return _known[(label, part)] = result;
    }
}
