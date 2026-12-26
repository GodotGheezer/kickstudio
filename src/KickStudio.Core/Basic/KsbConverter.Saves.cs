using System.Globalization;

namespace KickStudio.Core.Basic;

/// <summary>SAVE GAME and LOAD GAME.</summary>
public sealed partial class KsbConverter
{
    // The first one says what a saved game is. All others have to agree with it.
    private KsbSaveGame? _savedGame;
    private KsbSaves? _saves;
    private bool _hasSaveGame;

    /// <summary>True for an EasyFlash, which has the saves itself. All other programs save to a disk.</summary>
    private bool SavesToFlash => Storage == KsbPartStorage.EasyFlash;

    private string SaveRoutines() =>
        _saves is null ? string.Empty
        : SavesToFlash ? _saves.Routines(_game.HasInterrupt, _hasSaveGame)
        : _saves.DiskRoutines(_hasSaveGame, _runtime.HasOutput, _game.HidesSprites);

    private void WriteSaveGame(KsbSaveGame save)
    {
        var variables = save.Items.Select(i => _names.BindSaved(i.Name, i.IsArray, save.Load)).OfType<KsbVariable>().ToList();
        if (_savedGame is null)
        {
            _savedGame = save;
            var size = KsbSaves.SizeOf(variables);
            if (size > KsbSaves.MostBytes)
            {
                _names.Error(string.Create(CultureInfo.InvariantCulture, $"This saves {size:N0} bytes, and a saved game can have {KsbSaves.MostBytes:N0}."), save.Span);
            }
            else if (variables.Count > KsbSaves.MostItems)
            {
                _names.Error($"A saved game can have {KsbSaves.MostItems} variables. An array counts as one.", save.Span);
            }
            else if (save.Items.GroupBy(i => i.Name.Name).FirstOrDefault(g => g.Count() > 1) is { } twice)
            {
                _names.Error($"{twice.Key} is in the list twice.", twice.Last().Name.Span);
            }

            _saves = new KsbSaves(variables, _assets.ProgramName);
        }
        else if (!save.Items.Select(i => i.Name.Name).SequenceEqual(_savedGame.Items.Select(i => i.Name.Name)))
        {
            _names.Error($"Every SAVE GAME and LOAD GAME needs the same variables in the same order. L{_text.Describe(_savedGame.Span.Line, save.Span.Line)[1..]} has {string.Join(", ", _savedGame.Items.Select(i => i.Name.Name + (i.IsArray ? "()" : string.Empty)))}.", save.Span);
        }

        _hasSaveGame |= !save.Load;
        _game.InterruptsCartridge |= SavesToFlash;
        _game.UsesDisk = !SavesToFlash;
        if (_game.UsesDisk)
        {
            _runtime.Use(KsbDrive.Ready);
            _runtime.Use(KsbDrive.Get);
            _runtime.Use(KsbDrive.Open);
            _runtime.Use(KsbDrive.Close);
            if (!save.Load)
            {
                _runtime.Use(KsbDrive.Put);
            }
        }

        _code.Add(save.Load ? "jsr rt_game_load" : "jsr rt_game_save");
    }
}
