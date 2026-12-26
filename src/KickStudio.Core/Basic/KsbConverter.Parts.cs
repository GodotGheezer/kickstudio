namespace KickStudio.Core.Basic;

/// <summary>PART and LOAD PART.</summary>
public sealed partial class KsbConverter
{
    /// <summary>As many files as the byte that counts them can hold.</summary>
    private const int MostPartFiles = 254;

    /// <summary>Names on a disk have 16 characters, and a second file of a part gets two more.</summary>
    private const int MostPartName = 14;

    /// <summary>Finds what is in each part. This comes before the code, which loads a part when it needs it.</summary>
    private void ReadParts(KsbSource source)
    {
        if (source.Parts.Count == 0)
        {
            return;
        }

        _game.Parts = true;
        if (_assets.PartStorage == KsbPartStorage.None && !_forExport)
        {
            _names.Error("Parts need somewhere to load from. In Build > Project Options, choose D64, or CRT with the type Magic Desk.", source.Parts[0].Name.Span);
        }

        foreach (var (name, assets) in source.Parts)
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

        _code.Add([.. LoadPart(index)]);
    }

    /// <summary>Code that makes sure an asset's part is in memory, or none when it always is.</summary>
    private IEnumerable<string> LoadPartOf(KsbInclude include)
    {
        var index = _parts.FindIndex(p => p.Includes.Contains(include));
        return index < 0 ? [] : LoadPart(index);
    }

    private IEnumerable<string> LoadPart(int index)
    {
        if (Storage == KsbPartStorage.Disk)
        {
            _runtime.Use("rt_file_error");
        }

        return [$"lda #{index + 1}", "jsr rt_part_load"];
    }

    /// <summary>An exported program is no longer packed by KickStudio's rules for BASIC, so it always loads from disk.</summary>
    private KsbPartStorage Storage => _assets.PartStorage == KsbPartStorage.MagicDesk && !_forExport ? KsbPartStorage.MagicDesk : KsbPartStorage.Disk;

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

        var always = used.Where(i => !_parts.Any(p => p.Includes.Contains(i))).ToList();
        foreach (var (name, includes) in _parts)
        {
            includes.RemoveAll(i => !used.Contains(i));
            if (includes.Count == 0)
            {
                _names.Warning($"The program doesn't use anything in the part {name.Name}, so it stays empty.", name.Span);
            }

            if (KsbParts.Overlap(includes.Concat(always)) is var (first, second))
            {
                _names.Error($"{first.Label.ToUpperInvariant()} and {second.Label.ToUpperInvariant()} would be in the same memory at the same time. Give one of the bitmaps another address, or put them in different parts.", name.Span);
            }
        }

        _partFiles = new KsbParts(_parts.Select(p => (p.Name.Name, (IReadOnlyList<KsbInclude>)p.Includes)), Storage);
        if (_partFiles.Files.Count > MostPartFiles)
        {
            _names.Error($"The parts are {_partFiles.Files.Count} files, and there can be {MostPartFiles}.", source.Parts[0].Name.Span);
        }
    }
}
