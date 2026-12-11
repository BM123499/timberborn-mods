using BeaverCurrents.Core;
using Xunit;

namespace BeaverCurrents.Tests {
  public class FrictionTests {

    // A flow factor of the size the game uses (its WaterFlowFactor x step); the rules hold for any.
    private const float F = 0.15f;

    [Fact]
    public void FrictionOnlySlowsAndNeverReverses() {
      foreach (var q in new[] { 0.001f, 0.1f, 1f, 3f, 50f }) {
        foreach (var h in new[] { 0f, 0.02f, 0.3f, 2f }) {
          var after = Friction.Apply(q, h, 0.035f, F);
          Assert.True(after > 0f && after <= q, $"q {q}, h {h}: {after}");
        }
      }
    }

    [Fact]
    public void MoreFlowInGivesMoreFlowOut() {
      var last = 0f;
      for (var q = 0.1f; q < 20f; q += 0.1f) {
        var after = Friction.Apply(q, 0.5f, 0.035f, F);
        Assert.True(after > last);
        last = after;
      }
    }

    [Fact]
    public void ShallowWaterIsHeldBackMoreThanDeep() {
      // The same speed (1 m/s) in 0.2 m and in 2 m of water: the shallow flow keeps a smaller share.
      var shallow = Friction.Apply(0.2f, 0.2f, 0.035f, F) / 0.2f;
      var deep = Friction.Apply(2f, 2f, 0.035f, F) / 2f;
      Assert.True(shallow < deep);
    }

    [Fact]
    public void OffAndNonPositiveFlowsAreLeftAlone() {
      Assert.Equal(1.5f, Friction.Apply(1.5f, 0.5f, 0f, F));
      Assert.Equal(-0.2f, Friction.Apply(-0.2f, 0.5f, 0.035f, F));
      Assert.Equal(0f, Friction.Apply(0f, 0.5f, 0.035f, F));
    }

    [Fact]
    public void TheFlowLosesExactlyManningsHead() {
      // Implicit: what friction removes = F x the head loss at the flow it leaves.
      const float q = 2f, h = 0.6f, n = 0.035f;
      var after = Friction.Apply(q, h, n, F);
      Assert.Equal(q - after, F * Friction.HeadLoss(after, h, n), 4);
    }

    [Fact]
    public void SteadyFlowOnASlopeRunsAtManningsSpeed() {
      // A face with a fixed level difference (slope S over the 1 m between tiles), stepped like the game
      // (without its 0.999 decay): the flow settles where friction takes the whole difference.
      const float slope = 0.004f, h = 1f, n = 0.03f;
      var q = 0f;
      for (var step = 0; step < 20000; step++) {
        q = Friction.Apply(q + F * slope, h, n, F);
      }
      Assert.Equal(Friction.SteadySpeed(slope, h, n), q / h, 3);
    }

    [Fact]
    public void ANarrowChannelRunsAtItsHydraulicRadiusSpeed() {
      // A 1-tile channel 1 m deep: walls 1 m high on both sides, R = 1 / 3, so (1/3)^(2/3) = 48% of the open speed.
      const float slope = 0.004f, h = 1f, n = 0.03f, walls = 2f;
      var q = 0f;
      for (var step = 0; step < 40000; step++) {
        q = Friction.Apply(q + F * slope, h, n, F, walls);
      }
      var expected = Friction.SteadySpeed(slope, h, n, walls);
      Assert.InRange(q / h, expected * 0.999f, expected * 1.001f); // float rounding stops it ~1e-4 short
      Assert.Equal(0.481f, expected / Friction.SteadySpeed(slope, h, n), 3);
      var after = Friction.Apply(2f, h, n, F, walls);
      Assert.Equal(2f - after, F * Friction.HeadLoss(after, h, n, walls), 4);
    }

    [Fact]
    public void WallsShareTheBedsRoughness() {
      const float slope = 0.004f, h = 1f, n = 0.025f;
      var open = Friction.SteadySpeed(slope, h, n);
      // More wetted wall, slower water; a roughness of 0 turns walls off too.
      Assert.True(open > Friction.SteadySpeed(slope, h, n, 1f));
      Assert.True(Friction.SteadySpeed(slope, h, n, 1f) > Friction.SteadySpeed(slope, h, n, 2f));
      Assert.Equal(1.5f, Friction.Apply(1.5f, h, 0f, F, 2f));
      Assert.Equal(n * n, Friction.Coefficient(n, 0f), 6);
      Assert.Equal(n * n * MathF.Pow(3f, 4f / 3f), Friction.Coefficient(n, 2f), 6);
    }

    [Fact]
    public void AWallIsWhatTheNeighboursOpenSpaceDoesntCover() {
      // Water from floor 3 up 0.8 m.
      Assert.Equal(0f, Friction.WallHeight(0.8f, 3, 3, 20), 5);     // open ground at the same floor
      Assert.Equal(0f, Friction.WallHeight(0.8f, 3, 1, 20), 5);     // a drop: lower ground
      Assert.Equal(0.8f, Friction.WallHeight(0.8f, 3, 5, 20), 5); // a bank two blocks up
      Assert.Equal(0.8f, Friction.WallHeight(0.8f, 3, 0, 0));    // solid to the top
      Assert.Equal(2f, Friction.WallHeight(2.3f, 3, 5, 20), 5);   // a 2-block step under 2.3 m of water
      Assert.Equal(0.5f, Friction.WallHeight(1.5f, 3, 3, 4), 5); // under a bridge: open only up to floor 4
      Assert.Equal(0f, Friction.WallHeight(0f, 3, 5, 20));
    }

    [Fact]
    public void EveryOpenSpaceBesideTheWaterCounts() {
      // 3 m of water from floor 3; beside it water up to floor 4, a solid band 4-5, open again from 5.
      var open = Friction.OpenOverlap(3f, 3, 0, 4) + Friction.OpenOverlap(3f, 3, 5, 20);
      Assert.Equal(1f, 3f - open, 5);
      // The same band at the bottom: solid 3-4, open from 4.
      Assert.Equal(1f, 3f - Friction.OpenOverlap(3f, 3, 4, 20), 5);
      // One open space: the same as WallHeight.
      Assert.Equal(Friction.WallHeight(1.5f, 3, 3, 4), 1.5f - Friction.OpenOverlap(1.5f, 3, 3, 4), 5);
      Assert.Equal(0f, Friction.OpenOverlap(1f, 3, 5, 20));
    }

    [Fact]
    public void OnlyWaterTouchingASolidCeilingAddsDrag() {
      Assert.Equal(0f, Friction.CeilingContact(3, 4, 0.99f, 12));
      Assert.Equal(1f, Friction.CeilingContact(3, 4, 1f, 12));
      Assert.Equal(1f, Friction.CeilingContact(3, 4, 1.3f, 12));
      Assert.Equal(0f, Friction.CeilingContact(3, 12, 9f, 12)); // open sky is not a roof
      Assert.Equal(0f, Friction.CeilingContact(3, 4, 0f, 12));
      Assert.Equal(0f, Friction.CeilingContact(3, 4, 1f, 0)); // no map loaded

      const float slope = 0.004f, depth = 1f, n = 0.03f;
      var open = Friction.SteadySpeed(slope, depth, n);
      var covered = Friction.SteadySpeed(slope, depth, n, 1f);
      Assert.Equal(MathF.Pow(2f, -2f / 3f), covered / open, 5);
    }

    [Fact]
    public void ACoefficientWorkedOutAheadGivesTheSameFlow() {
      foreach (var (n, walls) in new[] { (0.025f, 0f), (0.025f, 1.5f), (0f, 2f), (0.05f, 0.3f), (0.035f, 3f) }) {
        var k = Friction.CoefficientFromSquare(n * n, walls);
        Assert.Equal(Friction.Coefficient(n, walls), k);
        foreach (var q in new[] { 0.05f, 0.8f, 3f }) {
          Assert.Equal(Friction.Apply(q, 0.6f, n, F, walls),
                       Friction.ApplyWithCoefficient(q, 0.6f, k, F));
        }
      }
      Assert.Equal(-0.4f, Friction.ApplyWithCoefficient(-0.4f, 0.6f, 0.01f, F));
      Assert.Equal(1.2f, Friction.ApplyWithCoefficient(1.2f, 0.6f, 0f, F));
    }
  }
}
