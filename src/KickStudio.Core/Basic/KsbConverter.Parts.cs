namespace KickStudio.Core.Basic;

/// <summary>PART, END PART and LOAD PART.</summary>
public sealed partial class KsbConverter
{
    /// <summary>As many files as the byte that counts them can hold.</summary>
    private const int MostPartFiles = 254;

    /// <summary>Names on a disk have 16 characters, and a second file of a part gets two more.</summary>
    private const int MostPartName = 14;

    /// <summary>Finds what is in each part. This comes before the code, which loads a part when it needs it.</summary>
    private void ReadParts(KsbSource source)
    {
        // A part can have only code, and then needs no line that lists assets.
        var parts = source.Parts.Concat(source.Statements.OfType<KsbPartCode>().Select(c => new KsbPart(c.Part, []))).OrderBy(p => p.Name.Span.Line).ToList();
        if (parts.Count == 0)
        {
            return;
        }

        _game.Parts = true;
        if (_assets.PartStorage == KsbPartStorage.None && !_forExport)
        {
            _names.Error("Parts need somewhere to load from. In Build > Project Options, choose D64, or CRT with the type Magic Desk or EasyFlash.", parts[0].Name.Span);
        }

        foreach (var (name, assets) in parts)
        {
            var part = _parts.FirstOrDefault(p => p.Name.Name == name.Name);
            if (part.Includes is null)
            {
                if (name.Name.Length > MostPartName)
                {
                    _names.Error($"The part is a file on the disk, so its name can have {MostPartName} characters.", name.Span);
                }
                else if (KsbParts.DiskName(name.Name) == _assets.ProgramName)
                {
                    _names.Error($"The program is already called {name.Name} on the disk. Give the part another name.", name.Span);
                }

                part = (name, []);
                _parts.Add(part);
            }

            foreach (var asset in assets)
            {
                var found = _assets.Named(asset.Name);
                if (found.Count == 0)
                {
                    MissingPartAsset(asset);
                }

                foreach (var include in found)
                {
                    if (_parts.FirstOrDefault(p => p.Includes.Contains(include)) is { Includes: not null } other)
                    {
                        if (other.Name.Name != name.Name)
                        {
                            _names.Error($"{asset.Name} is already in the part {other.Name.Name}. What two parts need stays out of both, and is then always in memory.", asset.Span);
                        }
                    }
                    else if (include.IsFixed)
                    {
                        _names.Error($"{include.Label.ToUpperInvariant()} has an address of its own. Take that out in its editor, because KickStudio gives the parts their place.", asset.Span);
                    }
                    else
                    {
                        part.Includes.Add(include);
                    }
                }
            }
        }
    }

    private void MissingPartAsset(KsbTarget asset)
    {
        if (asset.Name == _assets.OnlySong)
        {
            _names.Error($"{asset.Name} is the project's only song, so it is always in memory with the sound player. With a second song, both can be in parts.", asset.Span);
        }
        else if (asset.Name.EndsWith('*'))
        {
            _names.Error($"No asset's name begins with {asset.Name[..^1]}.", asset.Span);
        }
        else if (asset.Name.Contains('.', StringComparison.Ordinal))
        {
            _names.Error($"A part takes a whole sheet or song: {asset.Name[..asset.Name.IndexOf('.', StringComparison.Ordinal)]}.", asset.Span);
        }
        else
        {
            Missing(asset, "asset", _assets.PartNames().Select(p => p.Name).Distinct());
        }
    }

    private void WriteLoadPart(KsbLoadPart load)
    {
        var index = _parts.FindIndex(p => p.Name.Name == load.Part.Name);
        if (index < 0)
        {
            _names.Error(_parts.Count == 0 ? $"There is no part {load.Part.Name}. Say what is in it first: PART {load.Part.Name} = the names of its assets."
                : $"There is no part {load.Part.Name}. The program has {string.Join(", ", _parts.Select(p => p.Name.Name))}.", load.Part.Span);
            return;
        }

        _code.Add([.. LoadPart(index, load.Part)]);
    }

    /// <summary>
    /// Code that makes sure an asset's part is in memory for a command, or none when it always is or when the command is in the
    /// part itself. Code of another part can't do that, because it would be replaced while it runs.
    /// </summary>
    private IEnumerable<string> LoadPartOf(KsbInclude include, KsbTarget name)
    {
        var index = PartOf(include);
        return index < 0 ? [] : LoadPart(index, name);
    }

    private IEnumerable<string> LoadPart(int index, KsbTarget name)
    {
        if (_part == InMemory)
        {
            return LoadPart(index);
        }

        if (_part != index)
        {
            _names.Error($"This would load the part {_parts[index].Name.Name} in place of {_parts[_part].Name.Name}, with the code that is running. Go there with GOTO or GOSUB, to code in the part {_parts[index].Name.Name} or outside the parts.", name.Span);
        }

        return [];
    }

    private int PartOf(KsbInclude include) => _parts.FindIndex(p => p.Includes.Contains(include));

    /// <summary>Code that makes sure an asset's part is in memory, or none when it always is.</summary>
    private IEnumerable<string> LoadPartOf(KsbInclude include)
    {
        var index = PartOf(include);
        return index < 0 ? [] : LoadPart(index);
    }

    private IEnumerable<string> LoadPart(int index)
    {
        if (Storage == KsbPartStorage.Disk)
        {
            _runtime.Use("rt_file_error");
            _runtime.Use(KsbDrive.Load);
        }

        return [$"lda #{index + 1}", "jsr rt_part_load"];
    }

    /// <summary>An exported program is no longer packed by KickStudio's rules for BASIC, so it always loads from disk.</summary>
    private KsbPartStorage Storage => _forExport || _assets.PartStorage == KsbPartStorage.None ? KsbPartStorage.Disk : _assets.PartStorage;

    // ----- Code in parts -----

    /// <summary>The number that stands for the code outside the parts, which is always in memory.</summary>
    private const int InMemory = -1;

    // The code of each part that has some, and the part whose code is being written.
    private readonly SortedDictionary<int, KsbCode> _partCode = [];
    private readonly Dictionary<string, string> _labelParts = new(StringComparer.Ordinal);
    private KsbPartFlow _flow = null!;
    private int _part = InMemory;

    private int PartOfLabel(string label) => _labelParts.TryGetValue(label, out var name) ? _parts.FindIndex(p => p.Name.Name == name) : InMemory;

    /// <summary>Whether a label can be reached with a plain jump: it is always in memory, or in the same part.</summary>
    private bool IsHere(string label) => PartOfLabel(label) is var part && (part == InMemory || part == _part);

    /// <summary>GOTO or GOSUB, which load the part the label is in.</summary>
    private void Go(string name, bool subroutine) => Go(LabelOf(name), PartOfLabel(name), subroutine, _part != InMemory && subroutine && _flow.CanLoad(name, _part));

    /// <param name="label">Where to go.</param>
    /// <param name="part">The part it is in.</param>
    /// <param name="subroutine">True for GOSUB.</param>
    /// <param name="replaces">True when the part that runs now may not be there any more when a subroutine is done.</param>
    private void Go(string label, int part, bool subroutine, bool replaces)
    {
        if (part != InMemory && Storage == KsbPartStorage.Disk)
        {
            _runtime.Use("rt_file_error");
            _runtime.Use(KsbDrive.Load);
        }

        if (replaces)
        {
            _code.Add($"lda #<({label} - 1)", $"ldx #>({label} - 1)", $"ldy #{part + 1}", "jsr rt_part_call");
        }
        else if (part == InMemory || part == _part)
        {
            _code.Add($"{(subroutine ? "jsr" : "jmp")} {label}");
        }
        else if (subroutine)
        {
            _code.Add($"lda #{part + 1}", "jsr rt_part_load", $"jsr {label}");
        }
        else
        {
            // The RTS at the end of rt_part_load goes to the label.
            _code.Add($"lda #>({label} - 1)", "pha", $"lda #<({label} - 1)", "pha", $"lda #{part + 1}", "jmp rt_part_load");
        }
    }

    private void WritePartCode(KsbPartCode part)
    {
        var index = _parts.FindIndex(p => p.Name.Name == part.Part.Name);
        var begin = _generator.NewLabel("part");
        var end = _generator.NewLabel("end_part");
        if (_flow.RunsInto(part))
        {
            Go(begin, index, false, false);
        }

        var position = _code.Position;
        _part = index;
        _generator.Part = index;
        _code.Label(begin);
        Write(part.Body);
        if (part.Body.Count == 0 || !KsbPartFlow.NeverGoesOn(part.Body[^1]))
        {
            _code.SourceLine = 0;
            _code.Add($"jmp {end}");
        }

        _part = InMemory;
        _generator.Part = InMemory;
        var code = _code.Cut(position);
        if (_partCode.TryGetValue(index, out var before))
        {
            before.Append(code);
        }
        else
        {
            _partCode[index] = code;
        }

        _code.Label(end);
    }

    /// <summary>The parts that a statement may load, apart from what it jumps to.</summary>
    private IEnumerable<int> PartsLoadedBy(KsbStatement statement)
    {
        switch (statement)
        {
            case KsbLoadPart load:
                return [_parts.FindIndex(p => p.Name.Name == load.Part.Name)];
            case KsbSprite { Picture.Name: var name }:
                return _assets.Sheets.TryGetValue(name.Split('.')[0], out var sheet) ? [PartOf(sheet.Include)] : [];
            case KsbShow show:
                return _assets.Pictures.TryGetValue(show.Picture.Name, out var picture) ? [PartOf(picture.Include)] : [];
            case KsbDraw draw:
                return _assets.Maps.TryGetValue(draw.Map.Name, out var map) ? [PartOf(map.Include)] : [];
            case KsbCharset { Charset: { } font }:
                return _assets.Charsets.TryGetValue(font.Name, out var charset) ? [PartOf(charset)] : [];
            case KsbMusic { Tune: { } name }:
                return _assets.Tunes.TryGetValue(name.Name, out var tune) && tune.Song is { } song ? [PartOf(song)] : [];
            default:
                return [];
        }
    }

    /// <summary>Works out the files, now that it is known what the program uses.</summary>
    private void PlaceParts(KsbSource source)
    {
        if (_parts.Count == 0)
        {
            return;
        }

        // A charset goes with the maps and screens that use it when they are all in one part.
        var used = UsedIncludes(source).ToHashSet();
        var users = _assets.Maps.Values.Select(m => (m.Charset, m.Include)).Concat(_assets.Pictures.Values.Select(p => (p.Charset, p.Include)))
            .Where(u => u.Charset is not null && used.Contains(u.Include)).ToLookup(u => u.Charset!, u => u.Include);
        foreach (var charset in used.Where(i => i.IsCharset && !i.IsFixed && !_parts.Any(p => p.Includes.Contains(i))).ToList())
        {
            var homes = users[charset].Select(u => _parts.FindIndex(p => p.Includes.Contains(u))).Distinct().ToList();
            if (homes is [>= 0])
            {
                _parts[homes[0]].Includes.Add(charset);
            }
        }

        foreach (var (index, code) in _partCode)
        {
            WriteTexts(write => write(code), index);
        }

        var always = used.Where(i => !_parts.Any(p => p.Includes.Contains(i))).ToList();
        foreach (var (index, (name, includes)) in _parts.Index())
        {
            includes.RemoveAll(i => !used.Contains(i));
            if (includes.Count == 0 && !_partCode.ContainsKey(index))
            {
                _names.Warning($"The program doesn't use anything in the part {name.Name}, so it stays empty.", name.Span);
            }

            if (KsbParts.Overlap(includes.Concat(always)) is var (first, second))
            {
                _names.Error($"{first.Label.ToUpperInvariant()} and {second.Label.ToUpperInvariant()} would be in the same memory at the same time. Give one of the bitmaps another address, or put them in different parts.", name.Span);
            }
        }

        _partFiles = new KsbParts(_parts.Select((p, i) => (p.Name.Name, (IReadOnlyList<KsbInclude>)p.Includes, _partCode.GetValueOrDefault(i))), Storage);
        _game.InterruptsCartridge |= _partFiles.CanInterruptCartridge;
        _game.PartData = _partFiles.DataSize > 0;
        if (_partFiles.Files.Count > MostPartFiles)
        {
            _names.Error($"The parts are {_partFiles.Files.Count} files, and there can be {MostPartFiles}.", _parts[0].Name.Span);
        }
    }
}
