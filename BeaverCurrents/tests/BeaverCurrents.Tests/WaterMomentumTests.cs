using System;
using BeaverCurrents.Core;
using Xunit;

namespace BeaverCurrents.Tests {
  public class WaterMomentumTests {

    private const int W = 20, H = 20;
    private const float Dt = 0.3f;

    /// <summary>A W x H grid of cells (stride W): flows through each cell's x and y faces, and depths.</summary>
    private readonly struct Grid : IFaceFlows {
      public readonly float[] Qx, Qy, Depths;

      public Grid(Func<int, int, float> qx, Func<int, int, float> qy, float depth) {
        Qx = new float[W * H];
        Qy = new float[W * H];
        Depths = new float[W * H];
        for (var j = 0; j < H; j++) {
          for (var i = 0; i < W; i++) {
            Qx[i + j * W] = qx(i, j);
            Qy[i + j * W] = qy(i, j);
            Depths[i + j * W] = depth;
          }
        }
      }

      private static float At(float[] a, int cell) => cell >= 0 && cell < a.Length ? a[cell] : 0f;

      public float FlowX(int cell) => At(Qx, cell);
      public float FlowY(int cell) => At(Qy, cell);
      public float Depth(int cell) => At(Depths, cell);
      public float MixingDepth(int cell, int neighbour, int next) =>
          Math.Min(Math.Min(Depth(cell), Depth(cell + next)), Math.Min(Depth(neighbour), Depth(neighbour + next)));
    }

    private static int Cell(int i, int j) => i + j * W;

    [Fact]
    public void UniformFlowIsCarriedUnchanged() {
      var g = new Grid((i, j) => 1.2f, (i, j) => 0f, 1f);
      Assert.Equal(1.2f, WaterMomentum.CarriedX(g, Cell(10, 10), W, 1f, Dt), 5);
      var gy = new Grid((i, j) => 0f, (i, j) => -0.8f, 1f);
      Assert.Equal(-0.8f, WaterMomentum.CarriedY(gy, Cell(10, 10), W, 1f, Dt), 5);
    }

    [Theory]
    [InlineData(0f, 0f)]
    [InlineData(-1f, 1f)]
    [InlineData(0f, -.375f)]
    [InlineData(.625f, 0f)]
    [InlineData(-.5f, .75f)]
    public void SamplingMatchesFourCornerInterpolation(float dx, float dy) {
      var g = new Grid((i, j) => i * i - j * .7f, (i, j) => j * j + i * .2f, 1f);
      int cell = Cell(10, 10);
      int x = (int)Math.Floor(dx), y = (int)Math.Floor(dy);
      int low = cell + x + W * y;
      float Lerp(float a, float b, float t) => a + (b - a) * t;
      float Expected(float[] q) =>
          Lerp(Lerp(q[low], q[low + 1], dx - x), Lerp(q[low + W], q[low + W + 1], dx - x), dy - y);
      Assert.Equal(Expected(g.Qx), WaterMomentum.SampleX(g, cell, W, dx, dy));
      Assert.Equal(Expected(g.Qy), WaterMomentum.SampleY(g, cell, W, dx, dy));
    }

    [Fact]
    public void FlowIsTracedBackAlongItsOwnSpeed() {
      // Flow growing along x: the face carries the flow found u x dt upstream.
      var g = new Grid((i, j) => 1f + 0.1f * i, (i, j) => 0f, 1f);
      var q = 1f + 0.1f * 10;
      Assert.Equal(1f + 0.1f * (10 - q * Dt), WaterMomentum.CarriedX(g, Cell(10, 10), W, 1f, Dt), 4);
    }

    [Fact]
    public void FlowIsCarriedAcrossBySideways()
    {
      // A current along +y (0.5 m/s in 1 m of water) carries a jet's x flow profile (varying with y) along it.
      var g = new Grid((i, j) => 1f + 0.2f * j, (i, j) => 0.5f, 1f);
      var u = (1f + 0.2f * 10) / 1f;
      var carried = WaterMomentum.CarriedX(g, Cell(10, 10), W, 1f, Dt);
      Assert.Equal(1f + 0.2f * (10 - 0.5f * Dt), carried, 4);
      Assert.True(u * Dt < 1f);
    }

    [Fact]
    public void NeverReversesAFace() {
      // Upstream (−x) the water runs hard the other way: traced back 0.03 tiles, the sample 0.03 x −10 + 0.97 x 0.1
      // is negative: nothing is carried.
      var g = new Grid((i, j) => i < 10 ? -10f : 0.1f, (i, j) => 0f, 1f);
      Assert.Equal(0f, WaterMomentum.CarriedX(g, Cell(10, 10), W, 1f, Dt));
    }

    [Fact]
    public void SpeedIsCappedSoTheTraceStaysNear() {
      // 50 m³/s in 1 m would trace 15 tiles back; capped at 4 m/s it reaches 1.2 tiles.
      var g = new Grid((i, j) => i == 10 ? 50f : 1f + 0.1f * i, (i, j) => 0f, 1f);
      var expected = Lerp(1f + 0.1f * 8, 1f + 0.1f * 9, 0.8f);
      Assert.Equal(expected, WaterMomentum.CarriedX(g, Cell(10, 10), W, 1f, Dt), 4);
    }

    [Fact]
    public void CorrectionBlendsTheCarriedFlowIntoTheOutflow() {
      Assert.Equal(0f, WaterMomentum.Correction(2f, true, 1f, 0f));
      Assert.Equal(WaterMomentum.Carry * (2f - 1f), WaterMomentum.Correction(2f, true, 1f, 1f), 5);
      Assert.Equal(WaterMomentum.Carry * 0.5f * (2f - 1f), WaterMomentum.Correction(2f, true, 1f, 0.5f), 5);
      // Against this outflow's direction: nothing carried this way, the own carry-over goes.
      Assert.Equal(-WaterMomentum.Carry * 1f, WaterMomentum.Correction(2f, false, 1f, 1f), 5);
      Assert.Equal(WaterMomentum.Carry * 2f, WaterMomentum.Correction(-2f, false, 0f, 1f), 5);
    }

    [Fact]
    public void MomentumIsScaledToTheGamesSlopePush() {
      // The game's 0.675 per step against real gravity, 9.81 x h x 0.3 s.
      Assert.Equal(0.675f / (9.81f * 1f * 0.3f), WaterMomentum.GravityShare(1f, 0.675f, 0.3f), 5);
      Assert.Equal(0.675f / (9.81f * 0.5f * 0.3f), WaterMomentum.GravityShare(0.5f, 0.675f, 0.3f), 5);
      Assert.Equal(1f, WaterMomentum.GravityShare(0.1f, 0.675f, 0.3f));
      Assert.Equal(0f, WaterMomentum.GravityShare(1f, 0f, 0.3f));
      // A strength above 1 x the share never carries more than the upstream flow.
      Assert.Equal(WaterMomentum.Carry * (2f - 1f), WaterMomentum.Correction(2f, true, 1f, 3f), 5);
    }

    [Fact]
    public void AFallCarriesTheMomentumItHitsThePoolWith() {
      // 1 m³/s over a 0.35 m brink (2.86 m/s), 0.5 m down to the pool's surface: 4.3 m/s, at 1 m deep √(1 x 4.3 x 1).
      var speed = (float) Math.Sqrt(2.857f * 2.857f + 2f * 9.81f * 0.5f);
      Assert.Equal((float) Math.Sqrt(speed), WaterMomentum.FallCarried(1f, 0.35f, 0.5f, 1f, 0.15f), 3);
      // Rand's toe below a 1 m drop (q 1, critical brink 0.47 m): ~4.9 m/s.
      Assert.InRange(WaterMomentum.FallCarried(1f, 0.47f, 1f, 1f, 0.53f), 2.1f, 2.3f);
      // A high fall hits at most 8 m/s; a shallow face carries at most 4 m/s.
      Assert.Equal((float) Math.Sqrt(8f), WaterMomentum.FallCarried(1f, 0.35f, 10f, 1f, 9.65f), 3);
      Assert.Equal(4f * 0.2f, WaterMomentum.FallCarried(1f, 0.35f, 10f, 0.2f, 9.65f), 5);
      // Drowned (the pool at or above the brink), no flow, no water: nothing.
      Assert.Equal(0f, WaterMomentum.FallCarried(1f, 0.35f, 0f, 1f, -0.35f));
      Assert.Equal(0f, WaterMomentum.FallCarried(1f, 0.35f, -0.2f, 1f, -0.55f));
      Assert.Equal(0f, WaterMomentum.FallCarried(0f, 0.35f, 1f, 1f, 0.65f));
      Assert.Equal(0f, WaterMomentum.FallCarried(1f, 0.35f, 1f, 0f, 0.65f));
      // A submerged ledge in a still pond (a 1 mm level difference over a ledge 0.5 m under the surface): it would
      // carry ~20x the flow that crossed it; drowned, nothing.
      Assert.True(WaterMomentum.FallCarried(0.001f, 1f, 0.001f, 2f, 0.5f) > 0.01f);
      Assert.Equal(0f, WaterMomentum.FallCarried(0.001f, 1f, 0.001f, 2f, -0.5f));
      // The pool exactly at the lip: drowned.
      Assert.Equal(0f, WaterMomentum.FallCarried(1f, 0.35f, 0.35f, 1f, 0f));
    }

    [Fact]
    public void AFallFadesInOverItsFirstCentimetresOfLip() {
      // A steady 1 m³/s fall into a pool rising to the lip: no jump from full push to none.
      var full = WaterMomentum.FallCarried(1f, 0.35f, 0.5f, 1f, WaterMomentum.FallFadeIn);
      Assert.Equal(full, WaterMomentum.FallCarried(1f, 0.35f, 0.5f, 1f, 0.15f), 5);
      Assert.Equal(full / 2f, WaterMomentum.FallCarried(1f, 0.35f, 0.5f, 1f, WaterMomentum.FallFadeIn / 2f), 4);
      // 1 mm below the lip: 2% of the full push (it carried ~1.9 m³/s there).
      Assert.InRange(WaterMomentum.FallCarried(1f, 0.35f, 0.5f, 1f, 0.001f), 0f, 0.05f * full);
      Assert.Equal(0f, WaterMomentum.FallCarried(1f, 0.35f, 0.5f, 1f, 0f));
    }

    [Fact]
    public void ShallowCellsHaveNoSpeed() {
      var g = new Grid((i, j) => 1f, (i, j) => 1f, 0.01f);
      Assert.Equal(0f, WaterMomentum.CellSpeedX(g, Cell(5, 5)));
      Assert.Equal(0f, WaterMomentum.CellSpeedY(g, Cell(5, 5), W));
    }

    [Fact]
    public void StillFacesRespondToSmallCurrentsOnEitherSide() {
      var g = new Grid((i, j) => 0f, (i, j) => 0f, 1f);
      var cell = Cell(10, 10);
      Assert.Equal(0f, WaterMomentum.MixingX(g, cell, W, 1f, Dt));
      Assert.Equal(0f, WaterMomentum.MixingY(g, cell, W, 1f, Dt));
      // Check both neighbors in each direction. A tiny nonzero current must not be rounded away.
      foreach (var sign in new[] { -1, 1 }) {
        g.Qx[cell + sign * W] = g.Qy[cell + sign] = sign * 0.0001f;
        Assert.True(sign * WaterMomentum.MixingX(g, cell, W, 1f, Dt) > 0f);
        Assert.True(sign * WaterMomentum.MixingY(g, cell, W, 1f, Dt) > 0f);
        g.Qx[cell + sign * W] = g.Qy[cell + sign] = 0f;
      }
    }

    [Fact]
    public void UniformCurrentIsNotMixed() {
      var g = new Grid((i, j) => 1.2f, (i, j) => -0.5f, 1f);
      Assert.Equal(0f, WaterMomentum.MixingX(g, Cell(10, 10), W, 1f, Dt));
      Assert.Equal(0f, WaterMomentum.MixingY(g, Cell(10, 10), W, 1f, Dt));
    }

    [Fact]
    public void FastWaterDragsSlowWaterBeside() {
      // A jet row (y = 10) at 2 m/s in still water: it loses to both sides, each side gains what it lost to that side.
      var g = new Grid((i, j) => j == 10 ? 2f : 0f, (i, j) => 0f, 1f);
      var k = WaterMomentum.MixingConstant * WaterMomentum.MixingConstant * 2f * Dt;
      Assert.Equal(-2f * k * 2f, WaterMomentum.MixingX(g, Cell(10, 10), W, 1f, Dt), 5);
      Assert.Equal(k * 2f, WaterMomentum.MixingX(g, Cell(10, 9), W, 1f, Dt), 5);
      Assert.Equal(k * 2f, WaterMomentum.MixingX(g, Cell(10, 11), W, 1f, Dt), 5);
      // Along y: the same with the faces beside it at ±x.
      var gy = new Grid((i, j) => 0f, (i, j) => i == 10 ? 2f : 0f, 1f);
      Assert.Equal(-2f * k * 2f, WaterMomentum.MixingY(gy, Cell(10, 10), W, 1f, Dt), 5);
      Assert.Equal(k * 2f, WaterMomentum.MixingY(gy, Cell(11, 10), W, 1f, Dt), 5);
    }

    [Fact]
    public void MixingIsCappedAndSkipsDryFaces() {
      // 4 m/s against still water: k = 0.16 x 4 x 0.3 = 0.19, under the cap; 8 m/s flows are clamped to 4 m/s.
      var g = new Grid((i, j) => j == 10 ? 8f : 0f, (i, j) => 0f, 1f);
      var k = Math.Min(WaterMomentum.MaxMixing, WaterMomentum.MixingConstant * WaterMomentum.MixingConstant * 4f * Dt);
      Assert.Equal(k * 4f, WaterMomentum.MixingX(g, Cell(10, 9), W, 1f, Dt), 5);
      // A bank (dry) beside the face takes nothing.
      var dry = new Grid((i, j) => 1f, (i, j) => 0f, 1f);
      for (var i = 0; i < W; i++) {
        dry.Depths[Cell(i, 11)] = 0f;
      }
      dry.Qx[Cell(10, 9)] = 1f;
      Assert.Equal(0f, WaterMomentum.MixingX(dry, Cell(10, 10), W, 1f, Dt));
      Assert.Equal(0f, WaterMomentum.MixingX(dry, Cell(10, 10), W, 0.05f, Dt));
    }

    [Theory]
    [InlineData(0.999f, 0f, -0.048f, 0.951f, 0f)]
    [InlineData(0f, 0.999f, 0.048f, 0f, 0.951f)]
    [InlineData(0f, 0f, 0.048f, 0.048f, 0f)]
    [InlineData(0.03f, 0f, -0.048f, 0f, 0.018f)]
    public void MixingChangesTheSignedFlowOnce(float forward, float reverse, float mixing,
                                               float expectedForward, float expectedReverse) {
      Assert.Equal(expectedForward, forward + WaterMomentum.MixingChange(mixing, true, 1f, forward, reverse), 5);
      Assert.Equal(expectedReverse, reverse + WaterMomentum.MixingChange(mixing, false, 1f, reverse, forward), 5);
      Assert.Equal(0f, WaterMomentum.MixingChange(mixing, true, 0f, forward, reverse));
    }

    [Fact]
    public void SidewaysExchangeNeedsOverlappingWater() {
      Assert.Equal(0f, WaterMomentum.SharedWaterDepth(0f, 2f, 3f, 4f));
      Assert.Equal(0.5f, WaterMomentum.SharedWaterDepth(0f, 1.5f, 1f, 2f));
      Assert.Equal(0.136f, StillWater.BalancedNetFlow(0.2f, 0.08f, 0.8f), 5);
    }

    [Fact]
    public void AFaceTracesAndMixesAsTheSeparateCalls() {
      // A swirl with a jet in it: every face has its own trace and its own mixing.
      var g = new Grid((i, j) => (j == 10 ? 2.5f : 0.3f) + 0.05f * i - 0.02f * j,
                       (i, j) => 0.4f * MathF.Sin(i * 0.7f) - 0.1f * j, 0.8f);
      for (var j = 3; j < H - 3; j++) {
        for (var i = 3; i < W - 3; i++) {
          var c = Cell(i, j);
          WaterMomentum.FaceX(g, c, W, 0.8f, Dt, out var carriedX, out var mixingX);
          Assert.Equal(WaterMomentum.CarriedX(g, c, W, 0.8f, Dt), carriedX);
          Assert.Equal(WaterMomentum.MixingX(g, c, W, 0.8f, Dt), mixingX);
          WaterMomentum.FaceY(g, c, W, 0.8f, Dt, out var carriedY, out var mixingY);
          Assert.Equal(WaterMomentum.CarriedY(g, c, W, 0.8f, Dt), carriedY);
          Assert.Equal(WaterMomentum.MixingY(g, c, W, 0.8f, Dt), mixingY);
        }
      }
    }

    private static float Lerp(float a, float b, float t) => a + (b - a) * t;
  }
}
