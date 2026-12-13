using System.Text;
using KickStudio.Core.Assets;
using KickStudio.Core.Build;
using KickStudio.Core.Projects;
using KickStudio.Core.Tools;

namespace KickStudio.Core.Tests;

public sealed class PetsciiScreenTests
{
    [Fact]
    public void NewScreenIsFortyByTwentyFiveSpaces()
    {
        var screen = PetsciiScreen.CreateDefault();
        Assert.Equal(1000, screen.Chars.Length);
        Assert.All(screen.Chars, c => Assert.Equal(32, c));
        Assert.All(screen.Colors, c => Assert.Equal(14, c));
        Assert.Equal(2000, screen.ByteCount);
    }

    [Fact]
    public void TypedLettersFollowTheFont()
    {
        Assert.Equal((byte)1, PetsciiScreen.ScreenCode('A', lowerCaseFont: false));
        Assert.Equal((byte)1, PetsciiScreen.ScreenCode('a', lowerCaseFont: false));
        Assert.Equal((byte)65, PetsciiScreen.ScreenCode('A', lowerCaseFont: true));
        Assert.Equal((byte)1, PetsciiScreen.ScreenCode('a', lowerCaseFont: true));
        Assert.Equal((byte)48, PetsciiScreen.ScreenCode('0', lowerCaseFont: false));
        Assert.Equal((byte)0, PetsciiScreen.ScreenCode('@', lowerCaseFont: false));
        Assert.Null(PetsciiScreen.ScreenCode('{', lowerCaseFont: false));
    }

    [Fact]
    public void SetCanChangeOnlyTheColour()
    {
        var screen = PetsciiScreen.CreateDefault();
        Assert.True(screen.Set(3, 2, null, 2));
        Assert.Equal(32, screen.GetChar(3, 2));
        Assert.Equal(2, screen.GetColor(3, 2));
        Assert.False(screen.Set(3, 2, null, 2));
        Assert.False(screen.Set(40, 0, 1, 1));
    }

    [Fact]
    public void LinesAndBoxes()
    {
        var screen = PetsciiScreen.CreateDefault();
        screen.Line(0, 0, 3, 3, 160, 1);
        Assert.Equal(160, screen.GetChar(2, 2));
        Assert.Equal(32, screen.GetChar(2, 1));

        screen.Box(10, 10, 13, 12, 81, 5, filled: false);
        Assert.Equal(81, screen.GetChar(13, 10));
        Assert.Equal(81, screen.GetChar(10, 12));
        Assert.Equal(32, screen.GetChar(11, 11));
        screen.Box(13, 12, 10, 10, 81, 5, filled: true);
        Assert.Equal(81, screen.GetChar(11, 11));
    }

    [Fact]
    public void FillStopsAtADifferentCharOrColour()
    {
        var screen = PetsciiScreen.CreateDefault();
        screen.Box(0, 0, 4, 4, 160, 2, filled: false);
        var filled = screen.Fill(2, 2, 46, 7);
        Assert.Equal(9, filled);
        Assert.Equal(46, screen.GetChar(1, 1));
        Assert.Equal(32, screen.GetChar(5, 5));
        Assert.Equal(0, screen.Fill(2, 2, 46, 7));
    }

    [Fact]
    public void CopyPasteAndScroll()
    {
        var screen = PetsciiScreen.CreateDefault();
        screen.Set(1, 1, 1, 2);
        screen.Set(2, 1, 2, 3);
        var part = screen.Copy(2, 1, 1, 1);
        Assert.Equal(2, part.Width);
        Assert.Equal(1, part.Height);
        screen.Paste(part, 39, 24); // clipped to the corner
        Assert.Equal(1, screen.GetChar(39, 24));
        Assert.Equal(2, screen.GetColor(39, 24));

        screen.Scroll(1, 0);
        Assert.Equal(1, screen.GetChar(0, 24)); // wrapped round from column 39
        Assert.Equal(1, screen.GetChar(2, 1));
    }

    [Fact]
    public void ResizeKeepsTheTopLeftAndLoadRepairsSizes()
    {
        var screen = PetsciiScreen.CreateDefault();
        screen.Set(1, 1, 7, 7);
        screen.Resize(20, 10);
        Assert.Equal(7, screen.GetChar(1, 1));
        Assert.Equal(200, screen.Chars.Length);

        var loaded = PetsciiScreen.FromJson("""{ "width": 2, "height": 2, "chars": [1, 2, 3], "colors": [17] }""");
        Assert.Equal(new byte[] { 1, 2, 3, 32 }, loaded.Chars);
        Assert.Equal(new byte[] { 1, 14, 14, 14 }, loaded.Colors);
    }

    [Fact]
    public void ImportsPetsciiEditorCFiles()
    {
        var sb = new StringBuilder("unsigned char frame0000[]={// border,bg,chars,colors\n0,6,\n");
        for (var i = 0; i < 1000; i++)
        {
            sb.Append(i == 41 ? "0x51" : "32").Append(',');
        }

        for (var i = 0; i < 1000; i++)
        {
            sb.Append(i == 41 ? 2 : 14).Append(',');
        }

        sb.Append("};\n// META: 40 25 C64 upper\n");
        var screen = PetsciiScreen.FromPetsciiC(sb.ToString());
        Assert.Equal(0, screen.BorderColor);
        Assert.Equal(6, screen.BackgroundColor);
        Assert.Equal(0x51, screen.GetChar(1, 1));
        Assert.Equal(2, screen.GetColor(1, 1));
        Assert.Throws<InvalidDataException>(() => PetsciiScreen.FromPetsciiC("unsigned char x[]={1,2,3};"));
    }

    [Fact]
    public void ImportsRawDumpsAndPrgs()
    {
        var raw = new byte[2002];
        raw[0] = 0x00;
        raw[1] = 0x04;
        raw[2] = 81;
        raw[1002] = 0xf5; // colour RAM reads back with junk in the top nibble
        var screen = PetsciiScreen.FromRaw(raw);
        Assert.Equal(81, screen.GetChar(0, 0));
        Assert.Equal(5, screen.GetColor(0, 0));
        Assert.Throws<InvalidDataException>(() => PetsciiScreen.FromRaw(new byte[10]));
    }

    [Fact]
    public void ExportHasLabelsDataAndAShowMacro()
    {
        var screen = PetsciiScreen.CreateDefault();
        screen.BorderColor = 0;
        var asm = PetsciiScreenExporter.ToAssembly(screen, "title", "title.screen.bin", "title.screen.colors.bin", "assets/title.screen.json");
        Assert.Contains(".label TITLE_BORDER = 0", asm);
        Assert.Contains(".label TITLE_D018 = $15", asm);
        Assert.Contains("title_screen: .import binary \"title.screen.bin\"", asm);
        Assert.Contains(".macro title_show()", asm);
        Assert.Contains("sta $d800 + $2e8, x", asm);
        Assert.Contains(".label TITLE_D011 = $1b", asm);
        Assert.Contains(".label TITLE_D016 = $08", asm);
        Assert.Contains("ora #%00000011          // VIC bank 0", asm);   // works straight after a bitmap in another bank
        Assert.Contains("sta $d016", asm);
        Assert.Contains("sta $d011", asm);

        screen.Charset = "font.charset.json";
        asm = PetsciiScreenExporter.ToAssembly(screen, "title", "a.bin", "b.bin", "x");
        Assert.Contains(".label TITLE_D011 = $1b | (FONT_ECM << 6)", asm);
        Assert.Contains(".label TITLE_D016 = $08 | (FONT_MULTICOLOR << 4)", asm);

        screen.Charset = "font.charset.json";
        screen.Resize(80, 25);
        asm = PetsciiScreenExporter.ToAssembly(screen, "title", "a.bin", "b.bin", "x");
        Assert.Contains(".label TITLE_D018 = FONT_D018 | %00010000", asm);
        Assert.DoesNotContain(".macro", asm);
    }

    [Fact]
    public void PipelineExportsScreens()
    {
        var dir = Directory.CreateTempSubdirectory("kickstudio-screen-").FullName;
        try
        {
            var project = KickProject.Create(dir, "demo");
            var screen = PetsciiScreen.CreateDefault();
            screen.Set(0, 0, 8, 2);
            screen.Save(Path.Combine(dir, "assets", "title.screen.json"));

            var diagnostics = AssetPipeline.Run(project);

            Assert.Empty(diagnostics);
            var chars = File.ReadAllBytes(Path.Combine(project.GeneratedDirectory, "title.screen.bin"));
            Assert.Equal(1000, chars.Length);
            Assert.Equal(8, chars[0]);
            Assert.Equal(2, File.ReadAllBytes(Path.Combine(project.GeneratedDirectory, "title.screen.colors.bin"))[0]);
            Assert.Contains("#import \"title.screen.asm\"", File.ReadAllText(Path.Combine(project.GeneratedDirectory, AssetPipeline.AssetsInclude)));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task ScreenAssemblesWithKickAssembler()
    {
        var jar = Environment.GetEnvironmentVariable("KICKASS_JAR");
        var java = JavaLocator.Find();
        Assert.SkipWhen(string.IsNullOrEmpty(jar) || java is null, "Set KICKASS_JAR to run Kick Assembler integration tests.");
        var dir = Directory.CreateTempSubdirectory("kickstudio-screen-").FullName;
        try
        {
            var project = KickProject.Create(dir, "demo");
            var screen = PetsciiScreen.CreateDefault();
            screen.Address = "$4000";
            screen.Set(0, 0, 8, 2);
            screen.Save(Path.Combine(dir, "assets", "title.screen.json"));
            File.WriteAllText(project.EntryPath, File.ReadAllText(project.EntryPath).Replace("sei", "sei\n        title_show()"));

            var result = await new KickAssemblerRunner(java!, jar!).BuildAsync(project, cancellationToken: TestContext.Current.CancellationToken);

            Assert.True(result.Success, result.Output);
            var prg = File.ReadAllBytes(project.ProgramPath);
            var load = prg[0] | (prg[1] << 8);
            Assert.Equal(8, prg[2 + 0x4000 - load]);
            Assert.Equal(2, prg[2 + 0x4000 - load + 1000]);
            Assert.True(prg.AsSpan().IndexOf(new byte[] { 0xbd, 0x00, 0x40, 0x9d, 0x00, 0x04 }) >= 0, "lda $4000,x / sta $0400,x not found");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
