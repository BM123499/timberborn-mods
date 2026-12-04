using System;
using System.IO;
using BeaverBreeze.Core;
using BeaverBreeze.Core.AirFlow;
using Xunit;
using Xunit.Abstractions;
namespace BeaverBreeze.Tests {
  /// <summary>
  /// Strong wind on a real map: BREEZE_HEIGHTS = a terrain height file ("X Y Z" then X*Y tops, written from a
  /// save). Warm-up as in game, then a full-strength wind for 4000 steps; must stay bounded. Without the
  /// advection cap (AirFlowParams.MaxAdvectionReach) BreezeLab blew up after ~1300 steps at x3.36.
  /// </summary>
  [Trait("Category", "Report")]
  public class StrongWindStabilityReport {
    private readonly ITestOutputHelper _out;
    public StrongWindStabilityReport(ITestOutputHelper o) => _out = o;
    private sealed class V : IVoxelSource {
      public int[] H; public int X;
      public bool IsSolid(int x, int y, int z) => z < H[y * X + x];
    }
    [Theory]
    [InlineData(3.36f, 0.5f)] [InlineData(5f, 0.5f)]
    public void BreezeLab(float scale, float advection) {
      var path = Environment.GetEnvironmentVariable("BREEZE_HEIGHTS");
      if (path == null) return;
      var lines = File.ReadAllLines(path);
      var dims = Array.ConvertAll(lines[0].Split(' '), int.Parse);
      var h = Array.ConvertAll(lines[1].Split(' '), int.Parse);
      var g = new WindGrid(dims[0], dims[1], 23, 1, 1, 1);
      SolidityRasterizer.Rasterize(g, new V { H = h, X = dims[0] }, CellRegion.All(g));
      var field = WindField.Compute(g, 23, SweepParams.Default);
      var angle = (float) (Math.PI / 2);
      var p = AirFlowParams.Default; p.ReferenceScale = 1.68f * 0.327f / 0.5f; p.Advection = advection;
      var a = new AirFlowSimulation(g, AirFlowParams.PipeOnly);
      a.SetReference(field, angle);
      a.ResetToReference();
      for (var i = 0; i < 300; i++) a.Step();
      a.Params = p;
      for (var i = 0; i < 300; i++) a.Step();
      p.ReferenceScale = scale; a.Params = p;
      for (var i = 1; i <= 4000; i++) {
        a.Step();
        if (i % 100 == 0 || a.HasNonFinite()) {
          a.MeanAbsFlows(out var x, out var y, out var z, 7);
          _out.WriteLine($"step {i}: |x| {x:F2} |y| {y:F2} |z| {z:F2}");
          Assert.False(a.HasNonFinite() || y > 50, "BLOWS UP " + a.VerticalReport());
        }
      }
      _out.WriteLine("stable " + a.VerticalReport());
    }
  }
}
