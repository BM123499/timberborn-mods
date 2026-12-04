using BeaverBreeze.Core;
using BeaverBreeze.Core.AirFlow;
using Xunit;
using Xunit.Abstractions;

namespace BeaverBreeze.Tests {
  /// <summary>Windmill power rules (linear / capped cube), gusts and whole-rotor drag.</summary>
  public class WindmillPowerTests {

    private readonly ITestOutputHelper _out;

    public WindmillPowerTests(ITestOutputHelper output) => _out = output;

    [Theory]
    [InlineData(0.2f, 0.69f)]
    [InlineData(0.3f, 0.72f)]
    public void Cube_KeepsVanillaAverageOverTheWeather(float cutIn, float expectedRated) {
      var rated = WindmillPower.RatedFor(cutIn);
      var linear = WindmillPower.WeatherAverage(cutIn, 1f, false);
      var cube = WindmillPower.WeatherAverage(cutIn, rated, true);
      _out.WriteLine($"cut-in {cutIn}: rated {rated:F3}, average linear {linear:F3}, cube {cube:F3}");
      Assert.InRange(rated, expectedRated - 0.02f, expectedRated + 0.02f);
      Assert.InRange(cube, linear - 0.002f, linear + 0.002f);
    }

    [Fact]
    public void Cube_LittleInLightWind_FullInStrongWind() {
      var rated = WindmillPower.RatedFor(0.2f);
      Assert.True(WindmillPower.Uniform(0.4f, 0.2f, rated, true) < 0.25f);
      Assert.Equal(1f, WindmillPower.Uniform(0.8f, 0.2f, rated, true));
      Assert.Equal(0f, WindmillPower.Uniform(0.2f, 0.2f, rated, true));
    }

    [Fact]
    public void Tiles_ANarrowJetGivesLittle() {
      // 2 of 18 tiles at 0.64 (a fan's jet), the rest still: below the minimum on average.
      var tiles = new float[18];
      tiles[0] = tiles[1] = 0.64f;
      Assert.Equal(0f, WindmillPower.Fraction(tiles, 18, 0.2f, WindmillPower.RatedFor(0.2f), true));
      // The same over the whole rotor gives most of the power.
      Array.Fill(tiles, 0.64f);
      Assert.True(WindmillPower.Fraction(tiles, 18, 0.2f, WindmillPower.RatedFor(0.2f), true) > 0.7f);
    }

    [Fact]
    public void Tiles_LinearIsTheAverage() {
      var tiles = new[] { 0.2f, 0.4f, 0.6f };
      Assert.Equal(0.4f, WindmillPower.Fraction(tiles, 3, 0.2f, 0.7f, false), 4);
    }

    [Fact]
    public void Gusts_SmoothBoundedAndCentred() {
      float min = 1f, max = -1f, sum = 0f, largestStep = 0f;
      var previous = WindGusts.Noise(0, 3);
      const int n = 200000;
      for (var i = 1; i <= n; i++) {
        var v = WindGusts.Noise(i * 0.01, 3);
        min = Math.Min(min, v);
        max = Math.Max(max, v);
        sum += v;
        largestStep = Math.Max(largestStep, Math.Abs(v - previous));
        previous = v;
      }
      _out.WriteLine($"noise min {min:F2}, max {max:F2}, mean {sum / n:F3}, largest step per 0.01 {largestStep:F3}");
      Assert.InRange(min, -1f, -0.8f);
      Assert.InRange(max, 0.8f, 1f);
      Assert.InRange(sum / n, -0.05f, 0.05f);
      Assert.True(largestStep < 0.05f, "smooth");
      Assert.Equal(WindGusts.Noise(12.34, 3), WindGusts.Noise(12.34, 3));
    }

    [Fact]
    public void Transition_GoesFromZeroToOne() {
      Assert.Equal(0f, WindGusts.Transition(0, 1f));
      Assert.Equal(0.5f, WindGusts.Transition(0.5, 1f), 3);
      Assert.Equal(1f, WindGusts.Transition(1.5, 1f));
      Assert.Equal(1f, WindGusts.Transition(0, 0f));
      Assert.Equal(0.5f, WindGusts.LerpAngle(0f, 1f, 0.5f), 4);
      Assert.InRange(WindGusts.LerpAngle(3f, -3f, 0.5f), 3.1f, 3.2f);  // the short way, across pi
    }

    [Fact]
    public void RotorBlock_SlowsItselfMoreThanOneCell() {
      var one = RotorDrag.Measure(0.04f, SweepParams.Default, AirFlowParams.Default);
      var block = RotorDrag.Measure(0.04f, SweepParams.Default, AirFlowParams.Default, 3, 2);
      _out.WriteLine($"self: one cell {one.Self.Live:F3}, 3x3x2 {block.Self.Live:F3}; wake 1 behind {one.Wake[0]:F3} / {block.Wake[0]:F3}");
      Assert.True(block.Self.Live < one.Self.Live);
      Assert.True(block.Wake[0] < one.Wake[0]);
    }
  }
}
