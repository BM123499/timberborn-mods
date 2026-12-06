using BeaverCurrents.Core;
using Xunit;

namespace BeaverCurrents.Tests {
  public class BedFrictionTests {

    // A flow factor of the size the game uses (its WaterFlowFactor x step); the rules hold for any.
    private const float F = 0.15f;

    [Fact]
    public void FrictionOnlySlowsAndNeverReverses() {
      foreach (var q in new[] { 0.001f, 0.1f, 1f, 3f, 50f }) {
        foreach (var h in new[] { 0f, 0.02f, 0.3f, 2f }) {
          var after = BedFriction.Apply(q, h, 0.035f, F);
          Assert.True(after > 0f && after <= q, $"q {q}, h {h}: {after}");
        }
      }
    }

    [Fact]
    public void MoreFlowInGivesMoreFlowOut() {
      var last = 0f;
      for (var q = 0.1f; q < 20f; q += 0.1f) {
        var after = BedFriction.Apply(q, 0.5f, 0.035f, F);
        Assert.True(after > last);
        last = after;
      }
    }

    [Fact]
    public void ShallowWaterIsHeldBackMoreThanDeep() {
      // The same speed (1 m/s) in 0.2 m and in 2 m of water: the shallow flow keeps a smaller share.
      var shallow = BedFriction.Apply(0.2f, 0.2f, 0.035f, F) / 0.2f;
      var deep = BedFriction.Apply(2f, 2f, 0.035f, F) / 2f;
      Assert.True(shallow < deep);
    }

    [Fact]
    public void OffAndNonPositiveFlowsAreLeftAlone() {
      Assert.Equal(1.5f, BedFriction.Apply(1.5f, 0.5f, 0f, F));
      Assert.Equal(-0.2f, BedFriction.Apply(-0.2f, 0.5f, 0.035f, F));
      Assert.Equal(0f, BedFriction.Apply(0f, 0.5f, 0.035f, F));
    }

    [Fact]
    public void TheFlowLosesExactlyManningsHead() {
      // Implicit: what friction removes = F x the head loss at the flow it leaves.
      const float q = 2f, h = 0.6f, n = 0.035f;
      var after = BedFriction.Apply(q, h, n, F);
      Assert.Equal(q - after, F * BedFriction.HeadLoss(after, h, n), 4);
    }

    [Fact]
    public void SteadyFlowOnASlopeRunsAtManningsSpeed() {
      // A face with a fixed level difference (slope S over the 1 m between tiles), stepped like the game
      // (without its 0.999 decay): the flow settles where friction takes the whole difference.
      const float slope = 0.004f, h = 1f, n = 0.03f;
      var q = 0f;
      for (var step = 0; step < 20000; step++) {
        q = BedFriction.Apply(q + F * slope, h, n, F);
      }
      Assert.Equal(BedFriction.SteadySpeed(slope, h, n), q / h, 3);
    }
  }
}
