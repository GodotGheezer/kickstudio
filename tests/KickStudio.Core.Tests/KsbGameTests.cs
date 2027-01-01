using KickStudio.Core.Assets;
using KickStudio.Core.Basic;
using KickStudio.Core.Build;
using KickStudio.Core.Projects;

namespace KickStudio.Core.Tests;

/// <summary>The game commands of KickStudio BASIC, with the assets of the Alien Dodge sample.</summary>
public sealed class KsbGameTests
{
    private static readonly KickProject Project = KickProject.Load(ExampleProjectTests.FindExample("alien-dodge"));

    private static KsbConverter.Result Convert(string text) => KsbConverter.Convert(text, Project.EntryPath, KsbAssets.Read(Project));

    private static string[] Code(string statement)
    {
        const string Before = "DIM S AS BYTE, W AS WORD, G AS INTEGER\n";
        var result = Convert(Before + statement);
        Assert.Empty(result.Diagnostics);
        return [.. result.Output!.Text.Split('\n').Zip(result.Output.Lines).Where(l => l.Second.Line == 2).Select(l => l.First.Trim())];
    }

    [Fact]
    public void TheSampleConvertsAndUsesOnlyNamesThatTheExportWrites()
    {
        var result = Convert(File.ReadAllText(Project.EntryPath));
        Assert.Empty(result.Diagnostics);
        var generated = AssetPipeline.GenerateIncludes(Project);
        var text = result.Output!.Text;
        foreach (var include in KsbAssets.Read(Project).Includes)
        {
            Assert.True(generated.ContainsKey(include.File), include.File);
            Assert.Contains($"#import \"{include.File}\"", text);
        }

        var names = string.Join('\n', generated.Values);
        foreach (var name in new[] { "title_screen", "gameover_show", "playfield_draw", "sprites_alien_fly_frames", "SPRITES_SHIP_BODY_POINTER", "SPRITES_MC1", "FONT_D018", "FONT_ECM", "SUBTUNE_TITLE", "SUBTUNE_GAMEOVER", "SFX_LEVELUP", "sound_init", "sound_play", "music_start" })
        {
            Assert.Contains(name, text);
            Assert.Contains(name, names);
        }
    }

    [Theory]
    [InlineData("IF JOY(2, LEFT) THEN END", "lda CIA1_PORT_A|and #4|bne line_2_else1|jmp rt_end|line_2_else1:")]
    [InlineData("IF NOT JOY(1, FIRE) THEN END", "lda CIA1_PORT_B|and #16|beq line_2_else1|jmp rt_end|line_2_else1:")]
    [InlineData("IF HIT(3) THEN END", "lda rt_hit|and #8|beq line_2_else1|jmp rt_end|line_2_else1:")]
    [InlineData("BORDER S", "lda var_s|sta VIC_BORDER_COLOR")]
    [InlineData("BACKGROUND 6", "lda #6|sta VIC_BG_COLOR0")]
    [InlineData("BACKGROUND 11, S, 15, 2", "lda #11|sta VIC_BG_COLOR0|lda var_s|sta VIC_BG_COLOR1|lda #15|sta VIC_BG_COLOR2|lda #2|sta VIC_BG_COLOR3")]
    [InlineData("SPRITE COLORS 2, S", "lda #2|sta VIC_SPRITE_MC1|lda var_s|sta VIC_SPRITE_MC2|lda #1|sta rt_sprite_shared     // SPRITE leaves them alone now")]
    [InlineData("SPRITE 1 COLOR S", "lda var_s|sta rt_a|ldx #1|lda rt_a|and #15|ora #$80|jsr rt_sprite_own_color")]
    [InlineData("SPRITE 1 COLOR OFF", "ldx #1|lda #0                  // the color from the sheet|jsr rt_sprite_own_color")]
    [InlineData("SPRITE S SIZE 2, 1", "lda #2|sta rt_a|lda #1|sta rt_b|lda var_s|sta rt_t|lda rt_t|and #7|tax|jsr rt_sprite_size")]
    [InlineData("SPRITE 3 BEHIND ON", "ldx #3|lda #4|jsr rt_sprite_behind")]
    [InlineData("MOUSE ON 1", "lda #1|jsr rt_mouse_on")]
    [InlineData("MOUSE OFF", "lda #0|sta rt_mouse_port")]
    [InlineData("MOUSE AT W, 120", "lda var_w|sta rt_a|lda var_w + 1|sta rt_a + 1|lda #120|sta rt_b|lda #0|sta rt_b + 1|jsr rt_mouse_move")]
    [InlineData("MOUSE LIMIT 24, S, 320, 229", "lda #24|sta rt_a|lda #0|sta rt_a + 1|lda var_s|sta rt_r|lda #64|sta rt_b|lda #1|sta rt_b + 1|lda #229|sta rt_r + 1|jsr rt_mouse_limit")]
    [InlineData("MOUSE OFF : W = MOUSEX : S = MOUSEY", "lda #0|sta rt_mouse_port|jsr rt_mouse_x|sta var_w|stx var_w + 1|lda rt_mouse_at + 2|sta var_s")]
    [InlineData("VSYNC", "jsr rt_vsync")]
    [InlineData("W = RANDOM(300)", "lda #44|ldx #1|jsr rt_random|sta var_w|stx var_w + 1")]
    [InlineData("SPRITE 2 OFF", "lda rt_sprite_on|and #251|sta rt_sprite_on")]
    [InlineData("SPRITE OFF", "lda #0|sta rt_sprite_on")]
    [InlineData("SHOW TITLE", "jsr show_title")]
    [InlineData("DRAW PLAYFIELD, 1", "jsr draw_playfield_1")]
    [InlineData("MUSIC GAME", "lda #SUBTUNE_GAME|jsr rt_music")]
    [InlineData("MUSIC OFF", "jsr rt_music_off")]
    [InlineData("SOUND SHOOT", "lda #SFX_SHOOT|jsr rt_sound")]
    [InlineData("SOUND SHOOT ON", "lda #SFX_SHOOT|jsr rt_sound_on")]
    [InlineData("SOUND SHOOT OFF", "lda #SFX_SHOOT|jsr rt_sound_off")]
    public void CommandsBecomeShortCode(string statement, string code) =>
        Assert.Equal(code.Split('|'), Code(statement).Where(l => l.Length > 0 && !l.StartsWith("//", StringComparison.Ordinal)));

    [Fact]
    public void OnlyTheAssetsInUseAreInTheProgram()
    {
        var text = Convert("SHOW GAMEOVER").Output!.Text;
        Assert.Contains("gameover.screen.asm", text);
        Assert.DoesNotContain("sprites.sprites.asm", text);
        Assert.DoesNotContain("sound.asm", text);
        Assert.DoesNotContain("title.bitmap.asm", text);
        Assert.DoesNotContain("rt_frame_interrupt", text);

        // A name in an ASM block counts too.
        Assert.Contains("sprites.sprites.asm", Convert("ASM\n    lda #SPRITES_SHIP_BODY_POINTER\nEND ASM").Output!.Text);
    }

    [Theory]
    [InlineData("SPRITE 8, SPRITES.SHIP_BODY, 1, 2", "2:8", "sprites 0 to 7")]
    [InlineData("SPRITE 0, SPRITES.SHIPS, 1, 2", "2:11", "There is no sprite SPRITES.SHIPS. The project has ")]
    [InlineData("SPRITE 0, NOBODY.SHIP, 1, 2", "2:11", "There is no sprite NOBODY.SHIP. The project has SPRITES.")]
    [InlineData("SPRITE 0, SPRITES.ALIEN_FLY, 1, 2", "2:11", "needs a frame: SPRITES.ALIEN_FLY(0)")]
    [InlineData("SPRITE 0, SPRITES.SHIP_BODY(1), 1, 2", "2:11", "takes no frame")]
    [InlineData("SPRITE 0 SIZE 3, 1", "2:15", "1 for normal or 2 for double")]
    [InlineData("SPRITE 0 SIZE 2", "2:16", "SPRITE 0 SIZE 2, 1")]
    [InlineData("SPRITE 0 BEHIND", "2:16", "ON or OFF")]
    [InlineData("SPRITE COLORS 5", "2:16", "SPRITE COLORS 2, 7")]
    [InlineData("SPRITE 8 COLOR 1", "2:8", "sprites 0 to 7")]
    [InlineData("MOUSE ON", "2:9", "MOUSE ON 1")]
    [InlineData("MOUSE ON 3", "2:10", "port 1 or 2")]
    [InlineData("MOUSE ON S", "2:10", "fixed number")]
    [InlineData("MOUSE SHOW", "2:7", "ON, OFF, AT or LIMIT")]
    [InlineData("MOUSE AT 5", "2:1", "two values, x and y, not 1")]
    [InlineData("MOUSE AT 5, 256", "2:13", "y of the pointer goes from 0 to 255")]
    [InlineData("MOUSE LIMIT 1, 2, 3", "2:1", "four values, left, top, right and bottom, not 3")]
    [InlineData("MOUSE LIMIT 24, 50, 512, 249", "2:21", "x of the pointer goes from 0 to 511")]
    [InlineData("MOUSE LIMIT 24, 50, 343, 49", "2:26", "left and top first")]
    [InlineData("MOUSE ON 1 : MOUSEX = 5", "2:14", "can't change here")]
    [InlineData("MOUSE ON 1 : SAVE GAME MOUSEY", "2:24", "belongs to the mouse")]
    [InlineData("BACKGROUND 1, 2, 3, 4, 5", "2:1", "up to 4 colors, not 5")]
    [InlineData("SHOW NOTHING", "2:6", "There is no screen or bitmap NOTHING. The project has GAMEOVER, TITLE.")]
    [InlineData("DRAW PLAYFIELD, 2", "2:17", "rows 0 to 1")]
    [InlineData("DRAW PLAYFIELD, S", "2:17", "fixed number")]
    [InlineData("MUSIC NONE", "2:7", "There is no tune NONE")]
    [InlineData("SOUND BANG", "2:7", "There is no sound effect BANG")]
    [InlineData("PRINT AT 40, 0; S", "2:10", "columns are 0 to 39")]
    [InlineData("PRINT AT 0, 25; S", "2:13", "rows are 0 to 24")]
    [InlineData("S = RANDOM(0)", "2:12", "1 or more")]
    [InlineData("IF JOY(3, UP) THEN END", "2:8", "ports are 1 and 2")]
    [InlineData("IF JOY(2, JUMP) THEN END", "2:11", "UP, DOWN, LEFT, RIGHT or FIRE")]
    public void MistakesShowWhereTheyAre(string statement, string place, string message)
    {
        var result = Convert("DIM S AS BYTE\n" + statement);
        Assert.Null(result.Output);
        var error = Assert.Single(result.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        Assert.Equal(place, $"{error.Line}:{error.Column}");
        Assert.Contains(message, error.Message);
    }

    [Fact]
    public void TheWordsBehindSpriteCanStillBeVariables()
    {
        var result = Convert("DIM COLORS, COLOR, SIZE, BEHIND AS BYTE\nCOLORS = 1 : COLOR = 2 : SIZE = 3 : BEHIND = 4\nSPRITE COLORS, SPRITES.SHIP_BODY, SIZE, BEHIND\nSPRITE COLORS COLOR COLOR : SPRITE COLOR OFF : SPRITE COLORS OFF : SPRITE SIZE SIZE 1, 2\nSPRITE COLORS COLOR, SIZE");
        Assert.Empty(result.Diagnostics);
        Assert.Contains("sta VIC_SPRITE_MC1", result.Output!.Text);
    }

    [Theory]
    [InlineData("MOUSE = 1 : LIMIT = 2 : MOUSEX = 3 : MOUSEY = MOUSE + LIMIT + MOUSEX : PRINT MOUSEY", false)]
    [InlineData("DIM MOUSE, LIMIT, MOUSEX AS BYTE\nMOUSE = 1 : LIMIT = 2 : MOUSEX = MOUSEY : MOUSE ON 1 : MOUSE LIMIT MOUSE, LIMIT, MOUSEX, 9", true)]
    public void TheWordsOfTheMouseCanStillBeVariables(string program, bool follows)
    {
        var result = Convert(program);
        Assert.Empty(result.Diagnostics);
        Assert.Contains("var_mousex", result.Output!.Text);
        Assert.Equal(follows, result.Output.Text.Contains("rt_mouse", StringComparison.Ordinal));
        Assert.DoesNotContain("jsr rt_mouse_x", result.Output.Text[..result.Output.Text.IndexOf("rt_end:", StringComparison.Ordinal)]);
    }

    [Fact]
    public void OnlyAMouseInPort2NeedsTheKernalToComeBack()
    {
        Assert.DoesNotContain("rt_mouse_select", Convert("MOUSE ON 1").Output!.Text);
        Assert.Contains("rt_mouse_select", Convert("MOUSE ON 2").Output!.Text);
    }

    [Fact]
    public void WithoutAssetsTheMessageSaysSo() =>
        Assert.Contains("The project has none yet", Assert.Single(KsbConverter.Convert("SHOW TITLE", "/game/main.ksb").Diagnostics).Message);
}
