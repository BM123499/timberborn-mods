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

    private static StillWater.Kind Still(float[] flows, float[] gaps) => StillWater.Classify(flows, gaps);

    [Fact]
    public void StillWaterFollowsTheGamesMixingRule() {
      var nan = float.NaN;
      // Every wet edge exactly 0: nothing leaves.
      Assert.Equal(StillWater.Kind.Stuck, Still(new[] { 0f, 0f, nan, nan }, new[] { 0f, 0f, nan, nan }));
      // No wet neighbour at all: stuck too.
      Assert.Equal(StillWater.Kind.Stuck, Still(new[] { nan, nan, nan, nan }, new[] { nan, nan, nan, nan }));
      // A weak flow between level surfaces: the game spreads contamination.
      Assert.Equal(StillWater.Kind.Mixing, Still(new[] { 0.01f, 0f, 0f, 0f }, new[] { 0.02f, 0f, 0f, 0f }));
      Assert.Equal(StillWater.Kind.Mixing, Still(new[] { -0.124f, 0f, 0f, 0f }, new[] { -0.1f, 0f, 0f, 0f }));
      // One edge at the limit: a current.
      Assert.Equal(StillWater.Kind.Current, Still(new[] { 0.01f, 0.125f, 0f, 0f }, new[] { 0f, 0f, 0f, 0f }));
      // A slow flow down a step too high to mix: only carried.
      Assert.Equal(StillWater.Kind.Current, Still(new[] { 0.01f, 0f, 0f, 0f }, new[] { -0.3f, 0f, 0f, 0f }));
      // Water running onto a dry tile is carried, never mixed.
      Assert.Equal(StillWater.Kind.Current, Still(new[] { 0.01f, 0f, 0f, 0f }, new[] { nan, 0f, nan, nan }));
      // A left-out edge (NaN flow) counts for nothing.
      Assert.Equal(StillWater.Kind.Stuck, Still(new[] { nan, 0f, 0f, 0f }, new[] { 0f, 0f, 0f, 0f }));
    }
  }
}
