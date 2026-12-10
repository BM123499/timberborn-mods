using BeaverBreeze.Core;
using Xunit;

namespace BeaverBreeze.Tests {
  public class WindRangeTests {

    [Theory]
    [InlineData(0f)]
    [InlineData(37f)]
    [InlineData(180f)]
    [InlineData(359.5f)]
    public void AnyDirectionKeepsTheRoll(float raw) {
      foreach (var prevailing in new[] { 0f, 90f, 270f }) {
        Assert.Equal(raw, WindRange.MapFromDegrees(raw, prevailing, WindRange.AnyDirection), 3);
      }
    }

    [Fact]
    public void ZeroSpreadIsAlwaysThePrevailingDirection() {
      for (var raw = 0f; raw < 360f; raw += 15f) {
        Assert.Equal(270f, WindRange.MapFromDegrees(raw, 270f, 0f), 3);
      }
    }

    [Fact]
    public void DirectionsStayWithinTheSpreadAcrossNorth() {
      for (var raw = 0f; raw < 360f; raw += 5f) {
        var from = WindRange.MapFromDegrees(raw, 0f, 45f);
        Assert.True(from <= 45f || from >= 315f, $"raw {raw} -> {from}");
      }
    }

    [Fact]
    public void UniformRollsFillTheRangeEvenly() {
      // 360 evenly spread rolls into W ± 30: 60 degrees, so 6 rolls per degree, the same in each half.
      int left = 0, right = 0;
      for (var raw = 0.5f; raw < 360f; raw += 1f) {
        var offset = WindRange.Wrap180(WindRange.MapFromDegrees(raw, 270f, 30f) - 270f);
        Assert.InRange(offset, -30f, 30f);
        if (offset < 0f) {
          left++;
        } else {
          right++;
        }
      }
      Assert.Equal(180, left);
      Assert.Equal(180, right);
    }

    [Fact]
    public void StrengthMapsTheGameRangeOntoTheSetting() {
      Assert.Equal(0.25f, WindRange.MapStrength(0f, 0f, 1f, 0.25f, 0.75f), 5);
      Assert.Equal(0.5f, WindRange.MapStrength(0.5f, 0f, 1f, 0.25f, 0.75f), 5);
      Assert.Equal(0.75f, WindRange.MapStrength(1f, 0f, 1f, 0.25f, 0.75f), 5);
      Assert.Equal(0.3f, WindRange.MapStrength(0.3f, 0f, 1f, 0f, 1f), 5);  // defaults: unchanged
      Assert.Equal(0.5f, WindRange.MapStrength(0.9f, 0f, 1f, 0.5f, 0.5f), 5);  // fixed strength
      Assert.Equal(0.75f, WindRange.MapStrength(1f, 0f, 1f, 0.75f, 0.25f), 5);  // either order
    }
  }
}
