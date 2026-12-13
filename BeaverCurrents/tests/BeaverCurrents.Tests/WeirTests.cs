using System;
using BeaverCurrents.Core;
using Xunit;

namespace BeaverCurrents.Tests {
  public class WeirTests {

    private const float Dt = 0.3f;

    // The face's flow after many substeps with the water held as it is and the game pushing without limit.
    private static float Settled(float head, float depth, float tail) {
      var q = 0f;
      for (var i = 0; i < 500; i++) {
        q = Weir.Limit(100f, head, q, depth, tail, Dt);
      }
      return q;
    }

    [Theory]
    [InlineData(0.28f, 0.25f)]
    [InlineData(0.70f, 1f)]
    [InlineData(1.77f, 4f)]
    public void AStillLakePassesTheBroadCrestFlow(float head, float expected) =>
        // A deep lake: next to no velocity head.
        Assert.InRange(Settled(head, 20f, -1f), 0.98f * expected, 1.02f * expected);

    [Fact]
    public void AChannelAtItsBrinkFlowsAtCriticalDepth() {
      // q = 1: critical depth (q² / g)^(1/3) = 0.467 m, the speed head half of it.
      var depth = (float) Math.Pow(1.0 / 9.81, 1.0 / 3.0);
      // Critical flow reproduces itself; from below it is only approached slowly, the two solutions meet there.
      Assert.InRange(Weir.Limit(100f, depth, 1f, depth, -1f, Dt), 0.98f, 1.02f);
    }

    [Fact]
    public void NeverMoreThanTheGameAsks() => Assert.Equal(0.1f, Weir.Limit(0.1f, 1f, 0.1f, 1f, -1f, Dt), 5);

    [Theory]
    [InlineData(0f)]
    [InlineData(-0.2f)]
    public void BelowTheEdgeIsTheGames(float head) => Assert.Equal(2f, Weir.Limit(2f, head, 1f, 1f, -1f, Dt));

    [Fact]
    public void ALowFarSideChangesNothing() =>
        Assert.Equal(Settled(0.7f, 20f, -1f), Settled(0.7f, 20f, 0.7f * Weir.Modular), 5);

    [Fact]
    public void LevelWithTheFarSideTheLimitIsGone() => Assert.Equal(100f, Weir.Limit(100f, 0.7f, 0.5f, 20f, 0.7f, Dt));

    [Fact]
    public void WaterStandingOnASillDoesNotDrownAFlowThatNeedsMoreHead() {
      // The lake has dropped to 0.5 m over the sill, level with the water on it, while 1 m³/s still needs 0.70 m.
      var q = Weir.Limit(100f, 0.5f, 1f, 20f, 0.5f, Dt);
      Assert.True(q < 1f, $"{q}");
    }

    [Fact]
    public void TheLimitIsApproachedNotJumpedTo() {
      var q = Weir.Limit(100f, 1f, 0f, 20f, -1f, Dt);
      Assert.InRange(q, 0.1f, Weir.Coefficient * 0.99f);
    }
  }
}
