using System;
using System.Collections.Generic;
using System.IO;
using BeaverBreeze.Core;
using BeaverBreeze.Core.AirFlow;
using Xunit;
using Xunit.Abstractions;

namespace BeaverBreeze.Tests {
  /// <summary>
  /// How large the live air flow's pressure gets at the average wind (ReferenceScale = gain 1.68), to pick the
  /// overlay's pressure full scale. Uses BREEZE_HEIGHTS (see StrongWindStabilityReport) when set, else a
  /// synthetic scene with a long wall, a hill and a tower.
  /// </summary>
  [Trait("Category", "Report")]
  public class PressureScaleReport {
    private readonly ITestOutputHelper _out;
    public PressureScaleReport(ITestOutputHelper o) => _out = o;

    private sealed class Heights : IVoxelSource {
      public int[] H; public int X;
      public bool IsSolid(int x, int y, int z) => z < H[y * X + x];
    }

    [Fact]
    public void PressurePercentiles() {
      int nx, ny;
      int[] h;
      var path = Environment.GetEnvironmentVariable("BREEZE_HEIGHTS");
      if (path != null && File.Exists(path)) {
        var lines = File.ReadAllLines(path);
        var dims = Array.ConvertAll(lines[0].Split(' '), int.Parse);
        nx = dims[0];
        ny = dims[1];
        h = Array.ConvertAll(lines[1].Split(' '), int.Parse);
        _out.WriteLine("terrain: " + path);
      } else {
        nx = ny = 96;
        h = new int[nx * ny];
        for (var y = 0; y < ny; y++) {
          for (var x = 0; x < nx; x++) {
            var hill = 8 - Math.Sqrt((x - 60) * (x - 60) + (y - 60) * (y - 60)) / 2;
            var top = 2 + (int) Math.Max(0, hill);
            if (x is >= 30 and <= 31 && y is >= 20 and <= 70) top = 12;   // long wall across the wind
            if (x is >= 70 and <= 73 && y is >= 20 and <= 23) top = 16;   // tower
            h[y * nx + x] = top;
          }
        }
        _out.WriteLine("terrain: synthetic wall + hill + tower");
      }
      var g = new WindGrid(nx, ny, 23, 1, 1, 1);
      SolidityRasterizer.Rasterize(g, new Heights { H = h, X = nx }, CellRegion.All(g));
      var field = WindField.Compute(g, 23, SweepParams.Default);
      foreach (var angle in new[] { 0f, (float) (Math.PI / 2) }) {
        var sim = new AirFlowSimulation(g, AirFlowParams.PipeOnly);
        sim.SetReference(field, angle);
        sim.ResetToReference();
        for (var i = 0; i < 300; i++) sim.Step();
        var p = AirFlowParams.Default;
        p.ReferenceScale = 1.68f;  // average wind
        sim.Params = p;
        for (var i = 0; i < 1000; i++) sim.Step();
        var all = new List<float>();
        _out.WriteLine($"angle {angle * 180 / Math.PI:F0} deg, |pressure| percentiles (average-wind units):");
        for (var cz = 0; cz < g.Nz; cz++) {
          var level = new List<float>();
          for (var cy = 0; cy < g.Ny; cy++) {
            for (var cx = 0; cx < g.Nx; cx++) {
              if (!sim.IsSolid(g.Index(cx, cy, cz))) {
                level.Add(Math.Abs(sim.Pressure(cx, cy, cz)));
              }
            }
          }
          all.AddRange(level);
          if (cz % 3 == 0) {
            _out.WriteLine($"  level {cz,2}: {Describe(level)}");
          }
        }
        _out.WriteLine($"  all     : {Describe(all)}");
      }
    }

    private static string Describe(List<float> values) {
      if (values.Count == 0) return "-";
      values.Sort();
      float At(double q) => values[(int) Math.Min(values.Count - 1, q * values.Count)];
      return $"p50 {At(0.5):F3}  p90 {At(0.9):F3}  p99 {At(0.99):F3}  max {values[^1]:F3}";
    }
  }
}
