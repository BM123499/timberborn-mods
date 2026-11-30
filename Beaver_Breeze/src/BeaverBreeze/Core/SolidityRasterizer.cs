namespace BeaverBreeze.Core {

  public interface IVoxelSource {
    /// <summary>True if voxel (x, y, z) blocks wind. Coordinates are inside the map.</summary>
    bool IsSolid(int x, int y, int z);
  }

  /// <summary>Fills WindGrid.Solidity from a voxel source.</summary>
  public static class SolidityRasterizer {

    /// <returns>Number of solid voxels found in the region.</returns>
    public static long Rasterize(WindGrid grid, IVoxelSource source, CellRegion region) {
      if (region.IsEmpty) {
        return 0;
      }
      long solidTotal = 0;
      for (var cz = region.Z0; cz <= region.Z1; cz++) {
        for (var cy = region.Y0; cy <= region.Y1; cy++) {
          for (var cx = region.X0; cx <= region.X1; cx++) {
            grid.VoxelBounds(cx, cy, cz, out var x0, out var y0, out var z0, out var x1, out var y1, out var z1);
            int solid = 0, total = 0;
            for (var z = z0; z < z1; z++) {
              for (var y = y0; y < y1; y++) {
                for (var x = x0; x < x1; x++) {
                  total++;
                  if (source.IsSolid(x, y, z)) {
                    solid++;
                  }
                }
              }
            }
            solidTotal += solid;
            grid.Solidity[grid.Index(cx, cy, cz)] =
                total == 0 ? (byte) 0 : (byte) ((solid * 255 + total / 2) / total);
          }
        }
      }
      return solidTotal;
    }

  }
}
