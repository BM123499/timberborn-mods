using BeaverBreeze.Core;
using BeaverBreeze.Core.AirFlow;
using Xunit;
using Xunit.Abstractions;

namespace BeaverBreeze.Tests {
  /// <summary>A spinning carousel in the air flow (CarouselPins): a swirl around its rim and an outward puff.</summary>
  public class CarouselAirTests {

    private readonly ITestOutputHelper _out;

    public CarouselAirTests(ITestOutputHelper output) => _out = output;

    private sealed class Voxels : IVoxelSource {
      public bool IsSolid(int x, int y, int z) => z == 0 || (z == 1 && x is >= 18 and <= 20 && y is >= 18 and <= 20);
    }

    // A 5x5 carousel at x, y 17..21 on the ground (z 1..3): a 3x3 solid base at z 1, the spinning top at z 2..3.
    private static readonly CarouselSpin Spin = new() {
        X0 = 17, Y0 = 17, X1 = 21, Y1 = 21, Z0 = 2, Z1 = 3, Swirl = 0.5f, Outward = 0.35f,
    };

    private static AirFlowSimulation Run(float wind, CarouselSpin? spin) {
      var g = new WindGrid(40, 40, 8, 1, 1, 0);
      SolidityRasterizer.Rasterize(g, new Voxels(), CellRegion.All(g));
      var p = AirFlowParams.Default;
      p.ReferenceScale = wind;
      var air = new AirFlowSimulation(g, p);
      air.SetReference((_, _, _) => 1f, 0f, parallel: false);
      air.ResetToReference();
      var pins = new List<FacePin>();
      if (spin is { } s) {
        s.WindX = wind;
        CarouselPins.Add(g, s, pins);
      }
      air.SetPins(pins);
      for (var i = 0; i < 800; i++) {
        air.Step(parallel: false);
      }
      return air;
    }

    private static (float vx, float vy) V(AirFlowSimulation a, int x, int y, int z) {
      a.Velocity(x, y, z, out var vx, out var vy, out _);
      return (vx, vy);
    }

    [Fact]
    public void Calm_SwirlsAndPuffsOut() {
      var a = Run(0f, Spin);
      var (low, _) = V(a, 19, 17, 2);   // middle of the low-y side: +x
      var (high, _) = V(a, 19, 21, 2);  // middle of the high-y side: -x
      var (_, right) = V(a, 21, 19, 2); // middle of the high-x side: +y
      _out.WriteLine($"swirl: low side {low:F2}, high side {high:F2}, right side {right:F2}");
      Assert.True(low > 0.3f && high < -0.3f && right > 0.3f, "counterclockwise around the rim");
      for (var d = 1; d <= 4; d++) {
        var (outX, _) = V(a, 21 + d, 19, 2);
        var (_, outY) = V(a, 19, 17 - d, 3);
        _out.WriteLine($"{d} tile(s) out: {outX:F2} (+x side, low level), {-outY:F2} (-y side, top level)");
      }
      Assert.InRange(V(a, 22, 19, 2).vx, 0.15f, 0.5f);
      Assert.InRange(V(a, 24, 19, 2).vx, 0.02f, 0.3f);
      Assert.True(V(a, 28, 19, 2).vx < 0.08f, "gone 7 tiles out");
    }

    [Fact]
    public void LightWind_FadedBreezeOnTop() {
      var without = Run(0.3f, null);
      var with = Run(0.3f, Spin);
      // Downwind of the carousel (its lee, +x), at the spinning levels.
      for (var d = 1; d <= 6; d += 1) {
        _out.WriteLine($"{d} behind: {V(without, 21 + d, 19, 2).vx:F2} without, {V(with, 21 + d, 19, 2).vx:F2} with");
      }
      Assert.True(V(with, 22, 19, 2).vx >= V(without, 22, 19, 2).vx - 0.02f, "not slower right behind it");
      // The wind carries the puff a bit further than in calm (+0.13 four tiles behind), still under every
      // windmill's start-up wind (0.4-0.6 average-wind units); by the wind that turns windmills it has faded.
      Assert.True(V(with, 25, 19, 2).vx - V(without, 25, 19, 2).vx < 0.18f, "a little faster 4 tiles behind");
      Assert.True(V(with, 27, 19, 2).vx < 0.4f, "under the windmills' start-up 6 tiles behind");
      var (low, _) = V(with, 19, 17, 2);
      var (high, _) = V(with, 19, 21, 2);
      _out.WriteLine($"rim in light wind: low side {low:F2}, high side {high:F2}");
      Assert.True(low > high + 0.4f, "the swirl still shows on top of the wind");
    }

    [Fact]
    public void AverageWind_NoBreeze() {
      var g = new WindGrid(40, 40, 8, 1, 1, 0);
      var pins = new List<FacePin>();
      var spin = Spin;
      spin.WindX = 0.8f;
      spin.WindY = 0.6f;
      CarouselPins.Add(g, spin, pins);
      Assert.Empty(pins);
      Assert.Equal(1f, CarouselPins.Fade(0f));
      Assert.Equal(0.7f, CarouselPins.Fade(0.3f), 3);
    }
  }
}
