using BeaverBreeze.Core;
using Xunit;

namespace BeaverBreeze.Tests {
  /// <summary>m/s and meteorological directions (where the wind comes from); windmill cap speed.</summary>
  public class WindUnitsTests {

    [Fact]
    public void Speed_ConvertsBothWays() {
      Assert.Equal(12f, WindUnits.ToMetersPerSecond(1f), 4);
      Assert.Equal(6f, WindUnits.ToMetersPerSecond(0.5f), 4);
      Assert.Equal(0.3f, WindUnits.ToStrength(3.6f), 4);
      Assert.Equal(0.75f, WindUnits.ToStrength(WindUnits.ToMetersPerSecond(0.75f)), 4);
    }

    [Theory]
    // Map grid: east = -x, north = -y (checked in game).
    [InlineData(1f, 0f, 2)]     // toward +x (west): from the east
    [InlineData(0f, 1f, 0)]     // toward +y (south): from the north
    [InlineData(-1f, 0f, 6)]    // toward -x (east): from the west
    [InlineData(0f, -1f, 4)]    // toward -y (north): from the south
    [InlineData(1f, 1f, 1)]     // toward south-west: from the north-east
    [InlineData(-1f, -1f, 5)]   // toward north-east: from the south-west
    public void Compass_PointsWhereTheWindComesFrom(float dx, float dy, int expected) {
      Assert.Equal(expected, WindUnits.CompassFrom(dx, dy));
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(45f)]
    [InlineData(90f)]
    [InlineData(200f)]
    [InlineData(270f)]
    [InlineData(359f)]
    public void Degrees_RoundTrip(float from) {
      var (x, y) = WindUnits.TowardVector(from);
      Assert.Equal(from, WindUnits.FromDegrees(x, y), 2);
    }

    [Fact]
    public void EastWind_BlowsTowardPlusX() {
      var (x, y) = WindUnits.TowardVector(90f);
      Assert.Equal(1f, x, 4);
      Assert.Equal(0f, y, 4);
    }

    [Fact]
    public void CapStrength_ReachesTheCap() {
      var s = WindmillPower.CapStrength(1f, 1.5f);
      Assert.Equal(1.5f, WindmillPower.Uniform(s, 0.3f, 1f, true, 1.5f), 3);
      Assert.Equal(1.1447f, s, 3);
      Assert.Equal(0.8f, WindmillPower.CapStrength(0.8f, 1f), 4);
    }
  }
}
