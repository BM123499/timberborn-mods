using BeaverCurrents.Core;
using Xunit;

namespace BeaverCurrents.Tests {
  public class PressureShareTests {

    [Fact]
    public void OpenWaterTakesTheWholeDifference() =>
        Assert.Equal(1f, PressureShare.Of(0, 9, 2f, 0f, 0, 9, 1f, 0f, 8f));

    [Theory]
    [InlineData(0.5f, 0.25f)] // downhill
    [InlineData(0.25f, 0.5f)] // against the difference (water still carried along)
    [InlineData(0.5f, 0.5f)] // level
    public void AFullTunnelTakesAnEighth(float originOverflow, float targetOverflow) =>
        Assert.Equal(0.125f, PressureShare.Of(0, 1, 1f, originOverflow, 0, 1, 1f, targetOverflow, 8f), 5);

    [Fact]
    public void ATunnelIntoAShaftIsInBetween() {
      // Level 5 in the tunnel (1 m + 4 m of pressure), 2 in the shaft: all 3 m of difference is pressure.
      Assert.Equal(0.125f, PressureShare.Of(0, 1, 1f, 0.5f, 0, 9, 2f, 0f, 8f), 5);
      // Level 3 in the tunnel, 0.5 in the shaft: 2 of the 2.5 m are pressure.
      Assert.Equal(1f - 2f / 2.5f * 0.875f, PressureShare.Of(0, 1, 1f, 0.25f, 0, 9, 0.5f, 0f, 8f), 5);
    }
  }
}
