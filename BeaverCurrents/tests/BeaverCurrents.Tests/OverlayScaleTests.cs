using BeaverCurrents.Core;
using Xunit;

namespace BeaverCurrents.Tests {
  public class OverlayScaleTests {

    [Fact]
    public void WaterPowerIsHalfDensitySpeedCubedDepth() {
      // 2.5 m/s in 0.5 m of water: flow 1.25 m³/s per metre; ½ x 1000 x 2.5³ x 0.5 = 3.9 kW.
      Assert.Equal(3.906f, WaterPower.Kilowatts(1.25f, 0.5f), 3);
      Assert.Equal(WaterPower.Kilowatts(1.25f, 0.5f), WaterPower.Kilowatts(-1.25f, 0.5f));
      // The same flow in twice the depth: half the speed, an eighth of the power per depth, a quarter in all.
      Assert.Equal(WaterPower.Kilowatts(1.25f, 0.5f) / 4f, WaterPower.Kilowatts(1.25f, 1f), 4);
      Assert.Equal(0f, WaterPower.Kilowatts(1f, 0f));
      Assert.Equal(0f, WaterPower.Position(0f, 10f));
      Assert.Equal(0.5f, WaterPower.Position(2.5f, 10f), 4);
      Assert.Equal(1f, WaterPower.Position(50f, 10f));
    }
  }
}
