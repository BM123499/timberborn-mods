using TimberReload.Core;
using Xunit;

public class DragTests
{
    // A title 100 wide that starts at 450 on a screen 1000 wide.
    [Theory]
    [InlineData(0, 0)]
    [InlineData(200, 200)]
    [InlineData(-900, -450)]
    [InlineData(900, 450)]
    public void TheTitle_CannotLeaveTheScreen(float offset, float expected)
    {
        Assert.Equal(expected, DragRules.Clamp(offset, 450, 100, 1000));
    }

    [Fact]
    public void ATitleWiderThanTheScreen_KeepsItsLeftEdgeOnIt()
    {
        Assert.Equal(-20, DragRules.Clamp(50, 20, 300, 200));
    }
}

public class DragOrClickTests
{
    [Theory]
    [InlineData(0, 0, false)]
    [InlineData(2, -2, false)]
    [InlineData(5, 0, true)]
    [InlineData(0, -9, true)]
    public void ASmallWobble_IsStillAClick(float x, float y, bool drag)
    {
        Assert.Equal(drag, DragRules.IsDrag(x, y));
    }
}
