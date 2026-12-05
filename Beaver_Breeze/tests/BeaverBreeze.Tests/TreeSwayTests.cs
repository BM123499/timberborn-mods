using BeaverBreeze.Core;
using Xunit;

namespace BeaverBreeze.Tests {
  public class TreeSwayTests {

    [Fact]
    public void Amplitude_FollowsTheWind() {
      Assert.Equal(TreeSway.Calm, TreeSway.Amplitude(0f), 3);
      Assert.Equal(TreeSway.Calm, TreeSway.Amplitude(float.NaN), 3);
      Assert.Equal(1f, TreeSway.Amplitude(1f), 3);          // average wind = the game's sway
      Assert.Equal(TreeSway.Storm, TreeSway.Amplitude(2f), 3);  // strongest weather = the game's storm boost
      Assert.Equal(TreeSway.Max, TreeSway.Amplitude(10f), 3);
      Assert.True(TreeSway.Amplitude(0.3f) < TreeSway.Amplitude(0.6f));
    }

    [Fact]
    public void Level_PicksTheNearestStep() {
      Assert.Equal(0, TreeSway.Level(0f, -1));
      Assert.Equal(TreeSway.AverageLevel, TreeSway.Level(1f, -1));
      Assert.Equal(1f, TreeSway.Levels[TreeSway.AverageLevel]);
      Assert.Equal(TreeSway.Levels.Length - 1, TreeSway.Level(5f, -1));
      for (var i = 0; i < TreeSway.Levels.Length; i++) {
        Assert.Equal(i, TreeSway.Level(TreeSway.Levels[i], -1));
      }
    }

    [Fact]
    public void Level_KeepsItsStepNearTheEdge() {
      // Just past the midpoint between 1 and 1.25: a new plant takes 1.25, one at 1 stays.
      var amplitude = 1.13f;
      Assert.Equal(TreeSway.AverageLevel + 1, TreeSway.Level(amplitude, -1));
      Assert.Equal(TreeSway.AverageLevel, TreeSway.Level(amplitude, TreeSway.AverageLevel));
      // Well past it, it moves.
      Assert.Equal(TreeSway.AverageLevel + 1, TreeSway.Level(1.2f, TreeSway.AverageLevel));
      // Far away, it jumps straight to the right step.
      Assert.Equal(0, TreeSway.Level(0.1f, TreeSway.AverageLevel));
    }
  }
}
