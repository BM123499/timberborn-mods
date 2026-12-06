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
    }

    private static int Cell(int i, int j) => i + j * W;

    [Fact]
    public void UniformFlowIsCarriedUnchanged() {
      var g = new Grid((i, j) => 1.2f, (i, j) => 0f, 1f);
      Assert.Equal(1.2f, WaterMomentum.CarriedX(g, Cell(10, 10), W, 1f, Dt), 5);
      var gy = new Grid((i, j) => 0f, (i, j) => -0.8f, 1f);
      Assert.Equal(-0.8f, WaterMomentum.CarriedY(gy, Cell(10, 10), W, 1f, Dt), 5);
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
    public void ShallowCellsHaveNoSpeed() {
      var g = new Grid((i, j) => 1f, (i, j) => 1f, 0.01f);
      Assert.Equal(0f, WaterMomentum.CellSpeedX(g, Cell(5, 5)));
      Assert.Equal(0f, WaterMomentum.CellSpeedY(g, Cell(5, 5), W));
    }

    private static float Lerp(float a, float b, float t) => a + (b - a) * t;
  }
}
