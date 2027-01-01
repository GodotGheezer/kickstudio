using System.Globalization;
using KickStudio.Core.Images;
using KickStudio.Core.Projects;

namespace KickStudio.Core.Basic;

/// <summary>SPRITE, STREAM, SHOW and PATCH.</summary>
public sealed partial class KsbConverter
{
    // Data of pictures and objects, by label, with the part whose code it belongs to.
    private readonly Dictionary<string, (string Source, int Part)> _pictureData = new(StringComparer.Ordinal);

    // The sheets that stay in the cartridge, each with the number of its first sprite among all of them.
    private readonly Dictionary<KsbInclude, int> _streams = [];

    // The sprite numbers that show pictures from the cartridge.
    private readonly HashSet<int> _streamedSprites = [];

    // The bitmaps that SHOW uses, for messages about them.
    private readonly Dictionary<KsbInclude, KsbSpan> _shown = [];

    /// <summary>Finds out what the program does with pictures, which decides how the sprites work.</summary>
    private void FindPictures(KsbSource source)
    {
        foreach (var statement in All(source.Statements))
        {
            _game.ShowsSprites |= statement is KsbSprite;
            _game.Patches |= statement is KsbPatch;
            if (statement is KsbShow show && _assets.Pictures.TryGetValue(show.Picture.Name, out var picture) && picture is { IsBitmap: true, Problem: null })
            {
                _game.Bitmaps = true;
                _game.Banks.Add(picture.Address & 0xc000);
                if (show.Rows is not null && !_game.TextBelow)
                {
                    _game.TextBelow = true;
                    _game.Rasters.AddText();
                }
            }
        }

        var number = 0;
        foreach (var name in source.Streams)
        {
            if (Find(_assets.Sheets, name, "sprite sheet") is not { } sheet || _streams.ContainsKey(sheet.Include))
            {
                continue;
            }

            if (_parts.FirstOrDefault(p => p.Includes.Contains(sheet.Include)) is { Includes: not null } part)
            {
                _names.Error($"{name.Name} is in the part {part.Name.Name} too. STREAM leaves it in the cartridge, so take it out of the part.", name.Span);
            }

            _streams[sheet.Include] = number;
            number += sheet.Sprites.Count;
        }

        if (_streams.Count == 0)
        {
            return;
        }

        if (_forExport || _assets.PartStorage is not (KsbPartStorage.MagicDesk or KsbPartStorage.EasyFlash))
        {
            _names.Error(_forExport ? "STREAM only works in a KickStudio BASIC project, because its build puts the sprites into the cartridge."
                : "STREAM needs a cartridge. In Build > Project Options, choose CRT with the type Magic Desk or EasyFlash.", source.Streams[0].Span);
        }

        _game.Streams = true;
        _game.InterruptsCartridge |= _assets.PartStorage == KsbPartStorage.EasyFlash;
    }

    private string StreamRoutines() => !_game.Streams ? string.Empty
        : _game.Slots.FromCartridge(
            _assets.PartStorage == KsbPartStorage.EasyFlash,
            0x8000 + KsbCartridge.DirectoryOffset(_assets.PartStorage == KsbPartStorage.EasyFlash ? CartridgeType.EasyFlash : CartridgeType.MagicDesk) + (_partFiles.Files.Count * KsbParts.DirectoryEntrySize));

    /// <summary>Enough slots on the text screen for the pictures that the sprites show, and for the next ones.</summary>
    private void CountSlots() => _game.Slots.TextSlots = Math.Min(2 * _streamedSprites.Count, _game.IsShared ? 32 : 16);

    private void WritePictureData(Action<Action<KsbCode>> add, int part)
    {
        foreach (var (label, (source, _)) in _pictureData.Where(d => d.Value.Part == part))
        {
            add(code =>
            {
                code.Label(label);
                code.Source(source);
            });
        }
    }

    /// <summary>Notes some data, which the code of a part has with it.</summary>
    /// <returns>Its label, which is that of the same data when there is some already.</returns>
    private string Data(string label, string source, int part = InMemory)
    {
        foreach (var (known, data) in _pictureData)
        {
            if (data.Source == source && (data.Part == InMemory || data.Part == part))
            {
                return known;
            }
        }

        label = _pictureData.ContainsKey(label) ? string.Create(CultureInfo.InvariantCulture, $"{label}_{_pictureData.Count + 1}") : label;
        _pictureData[label] = (source, part);
        return label;
    }

    // ----- SPRITE -----

    private static int Attribute(KsbSpriteImage image) => image.Color | (image.Multicolor ? 0x80 : 0);

    /// <summary>The number of a picture: its sprite pointer, or its place among those in the cartridge. These are the low and the high byte.</summary>
    private (string Low, string High) NumberOf(KsbSpriteSheet sheet, int index)
    {
        if (!_streams.TryGetValue(sheet.Include, out var first))
        {
            return ($"{sheet.Include.Label}_{sheet.Sprites[index].Name}_POINTER".ToUpperInvariant(), "0");
        }

        var number = KsbImages.FirstStreamed + first + index;
        return ((number & 0xff).ToString(CultureInfo.InvariantCulture), (number >> 8).ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>The label of an object's four bytes. See <see cref="KsbObjects"/>.</summary>
    private string ObjectData(KsbSpriteSheet sheet, KsbSpriteObject item)
    {
        var first = item.Parts.Min(p => p.Sprite);
        var layout = Data("object_layout", "        " + KsbObjects.Layout(_game, [.. item.Parts.Select(p => (p.X, p.Y, Attribute(sheet.Sprites[p.Sprite]), _game.Boxes ? BoxOf(sheet.Sprites[p.Sprite]) : 0, p.Sprite - first))]));
        var (low, high) = NumberOf(sheet, first);
        return Data($"object_{sheet.Include.Label}_{item.Name}", $"        .byte <{layout}, >{layout}, {low}, {high}");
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
            Missing(sprite.Picture, "sprite", _assets.Sheets.SelectMany(s => NamesIn(s.Key, s.Value)));
            return;
        }

        var part = dot < 0 ? string.Empty : sprite.Picture.Name[(dot + 1)..];
        var image = sheet.Sprites.Index().FirstOrDefault(p => p.Item.Name.Equals(part, StringComparison.OrdinalIgnoreCase));
        var item = image.Item is null ? sheet.Objects.FirstOrDefault(o => o.Name.Equals(part, StringComparison.OrdinalIgnoreCase)) : null;
        var animation = sheet.Animations.FirstOrDefault(a => a.Name.Equals(part, StringComparison.OrdinalIgnoreCase));
        if (frame is null && image.Item is null && item is null)
        {
            if (animation is not null)
            {
                _names.Error($"{sprite.Picture.Name} is an animation, so it needs a frame: {sprite.Picture.Name}(0).", sprite.Picture.Span);
            }
            else
            {
                Missing(sprite.Picture, "sprite", NamesIn(sheetName, sheet));
            }

            return;
        }

        if (frame is not null && animation is null or { Frames.Count: 0 })
        {
            if (image.Item is not null || item is not null || animation is not null)
            {
                _names.Error(animation is null ? $"{sprite.Picture.Name} is a single {(item is null ? "sprite" : "object")}, so it takes no frame." : $"{sprite.Picture.Name} has no frames.", sprite.Picture.Span);
            }
            else
            {
                Missing(sprite.Picture, "animation", sheet.Animations.Select(a => $"{sheetName}.{a.Name.ToUpperInvariant()}"));
            }

            return;
        }

        IReadOnlyList<KsbSpriteObject> objects = frame is not null ? animation!.OfObjects ? [.. animation.Frames.Select(f => sheet.Objects[f])] : [] : item is not null ? [item] : [];
        if (number is null || !ObjectsFit(sprite, number, objects))
        {
            return;
        }

        var streams = _streams.ContainsKey(sheet.Include);
        if (streams)
        {
            _streamedSprites.UnionWith(number is KsbConstantValue { Value: var n } ? Enumerable.Range(n, Math.Max(1, objects.Select(o => o.Parts.Count).DefaultIfEmpty(1).Max())) : Enumerable.Range(0, _game.SpriteCount));
        }
        else
        {
            _used.Add(sheet.Include);
            _code.Add([.. LoadPartOf(sheet.Include, sprite.Picture)]);
        }

        if (frame is null)
        {
            _generator.Pass((x, "rt_a", "rt_a + 1"), (y, "rt_b", null), (number, "rt_t", null));
            if (item is null)
            {
                SetPicture(NumberOf(sheet, image.Index));
                _code.Add($"lda #{Attribute(image.Item!)}", "sta rt_r");
                if (_game.Boxes)
                {
                    _code.Add($"lda #{BoxOf(image.Item!)}", "sta rt_box");
                }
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
            _generator.Pass((x, "rt_a", "rt_a + 1"), (y, "rt_b", null), (number, "rt_t", null), (wrapped, "rt_r", null));
            if (objects.Count == 0)
            {
                SetFrame(sheet, animation, streams);
            }
        }

        if (sheet.Sprites.Any(s => s.Multicolor))
        {
            var keep = _generator.NewLabel("colors");
            if (_game.SharedColors)
            {
                _code.Add("lda rt_sprite_shared", $"bne {keep}");
            }

            var name = sheet.Include.Label.ToUpperInvariant();
            _code.Add(streams ? $"lda #{sheet.SharedColors.First}" : $"lda #{name}_MC1", "sta VIC_SPRITE_MC1", streams ? $"lda #{sheet.SharedColors.Second}" : $"lda #{name}_MC2", "sta VIC_SPRITE_MC2");
            if (_game.SharedColors)
            {
                _code.Label(keep);
            }
        }

        LoadSpriteNumber(number);
        if (objects.Count == 0)
        {
            _code.Add("jsr rt_sprite");
            return;
        }

        _game.Objects = true;
        _code.Add($"lda #{objects.Max(o => o.Parts.Count)}", "sta rt_object_most");
        var labels = objects.Select(o => ObjectData(sheet, o)).ToList();
        if (frame is null)
        {
            _code.Add($"lda #<{labels[0]}", $"ldy #>{labels[0]}");
        }
        else
        {
            var table = $"{sheet.Include.Label}_{animation!.Name}_objects";
            var low = Data(table, $"        .byte {string.Join(", ", labels.Select(l => "<" + l))}");
            var high = Data(table + "_high", $"        .byte {string.Join(", ", labels.Select(l => ">" + l))}");
            _code.Add("ldy rt_r", $"lda {low}, y", "pha", $"lda {high}, y", "tay", "pla");
        }

        _code.Add("jsr rt_object");
    }

    private static IEnumerable<string> NamesIn(string name, KsbSpriteSheet sheet) =>
        sheet.Objects.Select(o => o.Name).Concat(sheet.Sprites.Select(p => p.Name)).Select(p => $"{name}.{p.ToUpperInvariant()}");

    /// <summary>Whether there are enough sprites for all parts of an object, or of each object in an animation.</summary>
    private bool ObjectsFit(KsbSprite sprite, KsbValue number, IReadOnlyList<KsbSpriteObject> objects)
    {
        if (objects.Count == 0)
        {
            return true;
        }

        if (objects.FirstOrDefault(o => o.Parts.Count == 0) is { } empty)
        {
            _names.Error($"The object {empty.Name} has no sprites.", sprite.Picture.Span);
            return false;
        }

        var most = objects.Max(o => o.Parts.Count);
        var first = _game.SpriteCount - most;
        var what = $"{sprite.Picture.Name} is {most} sprites";
        if (first < 0)
        {
            _names.Error(most > KsbSprites.Most ? $"{what}, and a program can have {KsbSprites.Most}." : $"{what}, and the program has {_game.SpriteCount}. Begin it with DIM SPRITE({KsbSprites.Most - 1}).", sprite.Picture.Span);
            return false;
        }

        if (number is KsbConstantValue { Value: var n } && n > first)
        {
            _names.Error($"{what}, from number {n} to {n + most - 1}, and the last one is {_game.SpriteCount - 1}. Begin with {(first == 0 ? "0" : $"a number from 0 to {first}")}{(_game.IsShared ? string.Empty : $", or begin the program with DIM SPRITE({KsbSprites.Most - 1})")}.", sprite.Number.Span);
            return false;
        }

        return true;
    }

    private void SetPicture((string Low, string High) number) =>
        _code.Add(_game.Images ? [$"lda #{number.Low}", "sta rt_image", $"lda #{number.High}", "sta rt_image + 1"] : [$"lda #{number.Low}", "sta rt_b + 1"]);

    /// <summary>Code that takes the picture, color and box of the frame in rt_r.</summary>
    private void SetFrame(KsbSpriteSheet sheet, KsbAnimation animation, bool streams)
    {
        var table = $"{sheet.Include.Label}_{animation.Name}";
        _tables[table + "_attributes"] = [.. animation.Frames.Select(f => Attribute(sheet.Sprites[f]))];
        _code.Add("ldy rt_r");
        if (streams)
        {
            var numbers = animation.Frames.Select(f => KsbImages.FirstStreamed + _streams[sheet.Include] + f).ToList();
            _tables[table + "_pictures"] = [.. numbers.Select(n => n & 0xff)];
            _tables[table + "_pictures_high"] = [.. numbers.Select(n => n >> 8)];
            _code.Add($"lda {table}_pictures, y", "sta rt_image", $"lda {table}_pictures_high, y", "sta rt_image + 1");
        }
        else
        {
            _code.Add($"lda {table}_frames, y", _game.Images ? "sta rt_image" : "sta rt_b + 1");
            if (_game.Images)
            {
                _code.Add("lda #0", "sta rt_image + 1");
            }
        }

        _code.Add($"lda {table}_attributes, y", "sta rt_r");
        if (_game.Boxes)
        {
            _tables[table + "_boxes"] = [.. animation.Frames.Select(f => BoxOf(sheet.Sprites[f]))];
            _code.Add($"lda {table}_boxes, y", "sta rt_box");
        }
    }

    // ----- SHOW and PATCH -----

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

        int? rows = null;
        if (show.Rows is not null)
        {
            if (!picture.IsBitmap)
            {
                _names.Error($"{show.Picture.Name} is a PETSCII screen, and PRINT works on all of it. Only a bitmap takes a number of rows.", show.Rows.Span);
                return;
            }

            if (_names.Constant(show.Rows, "The number of rows has to be fixed.") is not { } count)
            {
                return;
            }

            if (count is < 1 or > 24)
            {
                _names.Error("SHOW takes 1 to 24 rows. The screen has 25, and the rest is for text.", show.Rows.Span);
                return;
            }

            rows = count;
        }

        _game.Display = true;
        _used.UnionWith(picture.Includes);
        _shown.TryAdd(picture.Include, show.Picture.Span);
        if (picture.Charset is not null)
        {
            _used.Add(picture.Charset);
        }

        LoadPartOf(picture.Include, show.Picture);
        var id = picture.Include.Label;
        var name = "show_" + id + (rows is null ? string.Empty : string.Create(CultureInfo.InvariantCulture, $"_{rows}_rows"));
        _drawings[name] = picture.IsBitmap ? () => ShowBitmap(name, picture, rows) : () => string.Join('\n',
        [
            $"{name}:",
            .. Load(picture.Include, 25),
            .. NoBitmap(),
            "        lda #$0b                // the screen is off until the picture is there",
            "        sta VIC_CONTROL1",
            .. StopScrolling(),
            .. NoTiles(),
            $"        {id}_show()",
            "        rts",
        ]);
        _macroSizes[name] = picture.CodeSize;
        _code.Add($"jsr {name}");
    }

    private string ShowBitmap(string name, KsbPicture picture, int? rows)
    {
        var id = picture.Include.Label;
        return string.Join('\n',
        [
            $"{name}:",
            .. Load(picture.Include, rows ?? 25),
            .. StopScrolling(),
            .. NoTiles(),
            $"        lda #<picture_{id}",
            $"        ldy #>picture_{id}",
            string.Create(CultureInfo.InvariantCulture, $"        ldx #{rows ?? 25}"),
            "        jmp rt_show",
            .. rows is null || !_drawings.ContainsKey("show_" + id) ? _describedPictures.Add(id) ? [KsbPictures.Describe(id, picture.Bitmap!, picture.Address)] : Array.Empty<string>() : [],
        ]);
    }

    // The bitmaps whose description is in the code already.
    private readonly HashSet<string> _describedPictures = new(StringComparer.Ordinal);

    private IEnumerable<string> NoTiles() => _game.Tiles ? ["        lda #0                  // no map for TILE", "        sta rt_tile_on"] : [];

    /// <summary>Tells the interrupt and PATCH that there is no bitmap on the screen from now on, if the program has any.</summary>
    private IEnumerable<string> NoBitmap() => _game.Bitmaps ? ["        jsr rt_picture_off"] : [];

    /// <summary>Loads the part that an asset for the screen is in, if it is in one. A bitmap could be where it loads to.</summary>
    private IEnumerable<string> Load(KsbInclude include, int rows)
    {
        var load = LoadPartOf(include).Select(l => "        " + l).ToList();
        return load.Count == 0 || !_game.Bitmaps ? load : [string.Create(CultureInfo.InvariantCulture, $"        lda #{rows}"), "        jsr rt_picture_hide", .. load];
    }

    private IEnumerable<string> StopScrolling() => _game.Scroll ? ["        jsr rt_scroll_off"] : [];

    private void WritePatch(KsbPatch patch)
    {
        if (!_game.Bitmaps)
        {
            _names.Error("PATCH changes a bitmap from SHOW, and the program shows none.", patch.Span);
            return;
        }

        if (Find(_assets.Pictures, patch.Picture, "bitmap") is not { } picture)
        {
            return;
        }

        if (picture.Bitmap is not { } bitmap)
        {
            _names.Error(picture.IsBitmap ? $"{patch.Picture.Name} {picture.Problem}." : $"{patch.Picture.Name} is a PETSCII screen, and PATCH takes cells from a bitmap.", patch.Picture.Span);
            return;
        }

        var area = patch.Area.Select(a => _names.Constant(a, "The numbers of PATCH have to be fixed, because only these cells of the picture go into the program.")).ToList();
        if (area is not [{ } column, { } row, { } width, { } height])
        {
            return;
        }

        if (column is < 0 or > 39 || row is < 0 or > 24 || width < 1 || height < 1 || column + width > 40 || row + height > 25)
        {
            _names.Error("PATCH takes a column, a row, a width and a height in cells. A picture has 40 x 25, so the columns are 0 to 39 and the rows 0 to 24.", patch.Area[0].Span with { EndColumn = patch.Area[^1].Span.EndColumn });
            return;
        }

        var label = Data(string.Create(CultureInfo.InvariantCulture, $"patch_{picture.Include.Label}_{column}_{row}_{width}_{height}"), KsbPictures.PatchData(bitmap, column, row, width, height), _part);
        _code.Add($"lda #<{label}", $"ldy #>{label}", "jsr rt_patch");
    }
}
