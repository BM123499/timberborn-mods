using BeaverBreeze.Core;
using Xunit;

namespace BeaverBreeze.Tests {
  public class GainCalibratorTests {

    private sealed class FuncVoxels : IVoxelSource {
      private readonly Func<int, int, int, bool> _f;
      public FuncVoxels(Func<int, int, int, bool> f) => _f = f;
      public bool IsSolid(int x, int y, int z) => _f(x, y, z);
    }

    private static WindField Hilly() {
      var g = new WindGrid(64, 64, 20, 1, 1, 0);
      SolidityRasterizer.Rasterize(
          g, new FuncVoxels((x, y, z) => z < 3 + (int) (5 * (1 + Math.Sin(x * 0.2) * Math.Cos(y * 0.15)))),
          CellRegion.All(g));
      return WindField.Compute(g, 16, SweepParams.Default, parallel: false);
    }

    [Fact]
    public void Expected_MatchesVanillaClosedForm() {
      // Vanilla windmill: integral of s over [0.3, 1] = (1 - 0.09) / 2
      Assert.Equal(0.455f, GainCalibrator.Expected(1f, 0.3f), 3);
      Assert.Equal(0f, GainCalibrator.Expected(0.25f, 0.3f));
      Assert.True(GainCalibrator.Expected(1.5f, 0.3f) > GainCalibrator.Expected(1f, 0.3f));
    }

    [Theory]
    [InlineData(1.0f)]
    [InlineData(0.9f)]
    [InlineData(1.1f)]
    public void Solve_HitsTargetMedian(float target) {
      var field = Hilly();
      var gain = GainCalibrator.Solve(field, target);
      var samples = GainCalibrator.SampleSurface(field, GainCalibrator.ReferenceHeightBlocks);
      var spots = samples.Length / WindField.DirectionCount;
      var power = new float[spots];
      for (var s = 0; s < spots; s++) {
        var sum = 0f;
        for (var k = 0; k < WindField.DirectionCount; k++) {
          sum += GainCalibrator.Expected(samples[s * WindField.DirectionCount + k] * gain, 0.3f);
        }
        power[s] = sum / WindField.DirectionCount / GainCalibrator.Expected(1f, 0.3f);
      }
      Array.Sort(power);
      Assert.Equal(target, power[spots / 2], 2);
      Assert.True(gain > 1f, $"gain {gain}"); // local wind < global on average, so gain must lift it
    }

  }
}
