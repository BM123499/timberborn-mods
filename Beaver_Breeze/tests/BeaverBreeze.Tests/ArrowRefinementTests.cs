using System.Collections.Generic;
using System.Linq;
using BeaverBreeze.Core;
using BeaverBreeze.Core.AirFlow;
using Xunit;
using Xunit.Abstractions;

namespace BeaverBreeze.Tests {
  public class ArrowRefinementTests {

    private readonly ITestOutputHelper _out;

    public ArrowRefinementTests(ITestOutputHelper output) => _out = output;

    private delegate (float X, float Y, float Z) VelocityAt(int x, int y, int z);

    private sealed class FakeCells : IAirCells {
      public System.Func<int, int, int, bool> Open = (_, _, _) => true;
      public VelocityAt Air = (_, _, _) => (1f, 0f, 0f);
      public System.Func<int, int, int, float> PressureAt = (_, _, _) => 0f;

      public bool IsOpen(int cx, int cy, int cz) => Open(cx, cy, cz);

      public void Velocity(int cx, int cy, int cz, out float vx, out float vy, out float vz) =>
          (vx, vy, vz) = Air(cx, cy, cz);

      public float Pressure(int cx, int cy, int cz) => PressureAt(cx, cy, cz);
    }

    /// <summary>Flat view of level 0: finest 2, coarse 8 (two levels), as the overlay's default spacing.</summary>
    private static List<ArrowBlock> Flat(IAirCells cells, WindGrid g) {
      var output = new List<ArrowBlock>();
      ArrowRefinement.Build(cells, g, 0, 0, 2, 1, 2, true, output);
      return output;
    }

    [Fact]
    public void UniformFlow_KeepsCoarseBlocks() {
      var g = new WindGrid(32, 32, 1, 1, 1, 0);
      var arrows = Flat(new FakeCells(), g);
      Assert.Equal(16, arrows.Count);
      Assert.All(arrows, a => Assert.Equal(8f, a.Size));
      Assert.All(arrows, a => Assert.Equal(1f, a.Vx, 3));
    }

    [Fact]
    public void Uniform3D_KeepsCoarseCubes() {
      var g = new WindGrid(32, 32, 8, 1, 1, 0);
      var output = new List<ArrowBlock>();
      ArrowRefinement.Build(new FakeCells(), g, 0, 7, 2, 2, 2, false, output);
      Assert.Equal(16, output.Count);
      Assert.All(output, a => Assert.Equal(4f, a.Z, 3));
    }

    [Fact]
    public void TurningFlow_RefinesOnlyThere() {
      var g = new WindGrid(32, 32, 1, 1, 1, 0);
      // The air turns north in a 3x3 patch inside the coarse block at (8..15, 8..15).
      var cells = new FakeCells { Air = (x, y, _) => x >= 10 && x < 13 && y >= 10 && y < 13 ? (0f, 1f, 0f) : (1f, 0f, 0f) };
      var arrows = Flat(cells, g);
      var fine = arrows.Where(a => a.Size < 8f).ToList();
      Assert.NotEmpty(fine);
      Assert.All(fine, a => Assert.InRange(a.X, 8f, 16f));
      Assert.All(fine, a => Assert.InRange(a.Y, 8f, 16f));
      Assert.Equal(15, arrows.Count(a => a.Size == 8f));
      Assert.Contains(arrows, a => a.Size == 2f && a.Vy > 0.5f);
    }

    [Fact]
    public void PressureStep_RefinesAlongIt() {
      var g = new WindGrid(32, 32, 1, 1, 1, 0);
      var cells = new FakeCells { PressureAt = (x, _, _) => x < 13 ? 0.5f : 0f };
      var arrows = Flat(cells, g);
      var fine = arrows.Where(a => a.Size < 8f).ToList();
      Assert.NotEmpty(fine);
      Assert.All(fine, a => Assert.InRange(a.X, 8f, 16f));
      Assert.Equal(12, arrows.Count(a => a.Size == 8f));
    }

    [Fact]
    public void CalmAndSolid_DrawNothing() {
      var g = new WindGrid(32, 32, 1, 1, 1, 0);
      // Left half solid, a calm strip, the rest blowing.
      var cells = new FakeCells {
          Open = (x, _, _) => x >= 16,
          Air = (x, _, _) => x < 24 ? (0f, 0f, 0f) : (1f, 0f, 0f),
      };
      var arrows = Flat(cells, g);
      Assert.NotEmpty(arrows);
      Assert.All(arrows, a => Assert.True(a.X >= 24f, $"arrow at x {a.X}"));
    }

    [Fact]
    public void Centroid_LiesInOpenCells() {
      var g = new WindGrid(32, 32, 1, 1, 1, 0);
      // Only a diagonal band is open: block centres often fall on solid cells, centroids must not.
      bool Open(int x, int y) => System.Math.Abs(x - y) <= 1;
      var arrows = Flat(new FakeCells { Open = (x, y, _) => Open(x, y) }, g);
      Assert.NotEmpty(arrows);
      Assert.All(arrows, a => Assert.True(System.Math.Abs(a.X - a.Y) <= 2f, $"arrow at {a.X}, {a.Y}"));
    }

    private sealed class FuncVoxels : IVoxelSource {
      private readonly System.Func<int, int, int, bool> _f;
      public FuncVoxels(System.Func<int, int, int, bool> f) => _f = f;
      public bool IsSolid(int x, int y, int z) => _f(x, y, z);
    }

    [Fact]
    public void Obstacle_GetsDenserArrowsThanOpenAir() {
      // A wall across part of the flow, settled with the live model.
      var g = new WindGrid(64, 32, 8, 1, 1, 0);
      SolidityRasterizer.Rasterize(g, new FuncVoxels((x, y, z) => z == 0 || (x >= 30 && x < 33 && y >= 8 && y < 24 && z < 5)),
                                   CellRegion.All(g));
      var sim = new AirFlowSimulation(g, AirFlowParams.Default);
      sim.SetReference((_, _, _) => 1f, 0f, parallel: false);
      sim.ResetToReference();
      sim.Settle(parallel: false);
      var output = new List<ArrowBlock>();
      ArrowRefinement.Build(sim, g, 2, 2, 2, 1, 2, true, output);
      int Near(ArrowBlock a) => a.X >= 22f && a.X < 42f ? 1 : 0;
      var near = output.Count(a => Near(a) == 1);
      var upstream = output.Count(a => a.X < 16f);
      _out.WriteLine($"{output.Count} arrows: {near} around the wall (x 22-42), {upstream} upstream (x 0-16)");
      Assert.True(near > upstream, $"{near} near vs {upstream} upstream");
      Assert.Contains(output, a => Near(a) == 1 && a.Size < 8f);
    }
  }
}
