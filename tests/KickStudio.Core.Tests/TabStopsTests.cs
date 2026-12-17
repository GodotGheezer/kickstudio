using KickStudio.Core.Editing;
using KickStudio.Core.Settings;

namespace KickStudio.Core.Tests;

public class TabStopsTests
{
    [Theory]
    [InlineData(0, 4, 4)]
    [InlineData(1, 4, 3)]
    [InlineData(3, 4, 1)]
    [InlineData(4, 4, 4)]
    [InlineData(13, 8, 3)]
    public void ColumnsToNextStopReachesTheNextMultiple(int column, int size, int expected) =>
        Assert.Equal(expected, TabStops.ColumnsToNextStop(column, size));

    [Fact]
    public void ColumnAfterRunsEachTabToTheNextStop()
    {
        Assert.Equal(0, TabStops.ColumnAfter("", 4));
        Assert.Equal(8, TabStops.ColumnAfter("lda #1\t", 4));
        Assert.Equal(8, TabStops.ColumnAfter("\t\t", 4));
        Assert.Equal(8, TabStops.ColumnAfter("a\tb\t", 4));
        Assert.Equal(16, TabStops.ColumnAfter("sta $d020\t", 8));
    }

    [Fact]
    public void SizesOutsideTheRangeAreClampedAndTheSettingDefaultsToFour()
    {
        Assert.Equal(1, TabStops.Clamp(0));
        Assert.Equal(16, TabStops.Clamp(99));
        Assert.Equal(4, new AppSettings().TabSize);
    }
}
