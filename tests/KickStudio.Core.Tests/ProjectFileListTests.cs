using KickStudio.Core.Projects;

namespace KickStudio.Core.Tests;

public class ProjectFileListTests
{
    [Fact]
    public void FilesAreGroupedUnderTheirFoldersFromAToZ()
    {
        string[] files =
        [
            Path.Combine("src", "main.asm"),
            Path.Combine("gfx-old", "a.sprites.json"),
            Path.Combine("gfx", "title", "logo.bitmap.json"),
            Path.Combine("gfx", "Zebra.sprites.json"),
            Path.Combine("gfx", "apple.sprites.json"),
            "readme.inc",
        ];

        var rows = ProjectFileList.Rows(files);

        Assert.Equal(
            ["readme.inc", "gfx", "apple.sprites.json", "Zebra.sprites.json", "gfx/title", "logo.bitmap.json", "gfx-old", "a.sprites.json", "src", "main.asm"],
            rows.Select(r => r.Text));
        Assert.Equal(["gfx", "gfx/title", "gfx-old", "src"], rows.Where(r => r.IsFolder).Select(r => r.Text));
        Assert.Equal(files.Order(), rows.Where(r => r.IsFile).Select(r => r.RelativePath!).Order());
        Assert.False(rows[0].IsInFolder);
        Assert.True(rows[2].IsInFolder);
    }
}
