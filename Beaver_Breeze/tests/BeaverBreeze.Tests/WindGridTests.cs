using BeaverBreeze.Core;
using Xunit;

namespace BeaverBreeze.Tests {
  public class WindGridTests {

    private sealed class FuncVoxels : IVoxelSource {
      private readonly Func<int, int, int, bool> _f;
      public FuncVoxels(Func<int, int, int, bool> f) => _f = f;
      public bool IsSolid(int x, int y, int z) => _f(x, y, z);
    }

    [Fact]
    public void Dimensions_RoundUpPartialCells() {
      var g = new WindGrid(10, 7, 12, cellSize: 4, layerHeight: 2, baseZ: 3);
      Assert.Equal(3, g.Nx);
      Assert.Equal(2, g.Ny);
      Assert.Equal(5, g.Nz); // levels 3..11 = 9 levels / 2 -> 5
      g.VoxelBounds(2, 1, 4, out var x0, out var y0, out var z0, out var x1, out var y1, out var z1);
      Assert.Equal((8, 4, 11, 10, 7, 12), (x0, y0, z0, x1, y1, z1));
    }

    [Fact]
    public void CellLookup_ClampsOutsideValues() {
      var g = new WindGrid(16, 16, 10, 4, 1, 2);
      Assert.Equal(0, g.CellZ(0));
      Assert.Equal(g.Nz - 1, g.CellZ(100));
      Assert.Equal(3, g.CellX(15));
    }

    [Fact]
    public void Rasterize_ComputesSolidFraction() {
      var g = new WindGrid(8, 8, 4, cellSize: 4, layerHeight: 1, baseZ: 0);
      // Ground at z=0 everywhere; a 2x4 wall at x in [0,1], y in [0,3], z in [1,2].
      var src = new FuncVoxels((x, y, z) => z == 0 || (x <= 1 && y <= 3 && z <= 2));
      SolidityRasterizer.Rasterize(g, src, CellRegion.All(g));
      Assert.Equal(1f, g.SolidFraction(0, 0, 0), 3);
      Assert.Equal(0.5f, g.SolidFraction(0, 0, 1), 2); // 8 of 16 voxels
      Assert.Equal(0f, g.SolidFraction(1, 0, 1), 3);
      Assert.Equal(0f, g.SolidFraction(0, 0, 3), 3);
      Assert.True(g.IsSolid(0, 0, 1));
      Assert.False(g.IsSolid(1, 1, 2));
    }

    [Fact]
    public void Rasterize_OnlyTouchesRegion() {
      var g = new WindGrid(8, 8, 2, 4, 1, 0);
      var region = CellRegion.Empty;
      region.IncludeVoxels(g, 5, 5, 0, 6, 6, 0);
      SolidityRasterizer.Rasterize(g, new FuncVoxels((_, _, _) => true), region);
      Assert.Equal(255, g.Solidity[g.Index(1, 1, 0)]);
      Assert.Equal(0, g.Solidity[g.Index(0, 0, 0)]);
      Assert.Equal(1, region.CellCount);
    }

  }
}
