namespace BeaverBreeze.Core {

  public interface IVoxelSource {
    /// <summary>True if voxel (x, y, z) blocks wind. Coordinates are inside the map.</summary>
    bool IsSolid(int x, int y, int z);
  }

  /// <summary>A voxel source that also has porous voxels (windbreak hedges): open, but slowing the wind.</summary>
  public interface IPorousVoxelSource : IVoxelSource {
    /// <summary>Fraction of the wind an open voxel takes away (0 = free air, 1 = fully porous material).</summary>
    float Porosity(int x, int y, int z);
  }

  /// <summary>Fills WindGrid.Solidity (and WindGrid.Drag, for porous sources) from a voxel source.</summary>
  public static class SolidityRasterizer {

    /// <returns>Number of solid voxels found in the region.</returns>
    public static long Rasterize(WindGrid grid, IVoxelSource source, CellRegion region) {
      if (region.IsEmpty) {
        return 0;
      }
      long solidTotal = 0;
      var porous = source as IPorousVoxelSource;
      for (var cz = region.Z0; cz <= region.Z1; cz++) {
        for (var cy = region.Y0; cy <= region.Y1; cy++) {
          for (var cx = region.X0; cx <= region.X1; cx++) {
            grid.VoxelBounds(cx, cy, cz, out var x0, out var y0, out var z0, out var x1, out var y1, out var z1);
            int solid = 0, total = 0;
            var drag = 0f;
            for (var z = z0; z < z1; z++) {
              for (var y = y0; y < y1; y++) {
                for (var x = x0; x < x1; x++) {
                  total++;
                  if (source.IsSolid(x, y, z)) {
                    solid++;
                  } else if (porous != null) {
                    drag += porous.Porosity(x, y, z);
                  }
                }
              }
            }
            solidTotal += solid;
            var index = grid.Index(cx, cy, cz);
            grid.Solidity[index] = total == 0 ? (byte) 0 : (byte) ((solid * 255 + total / 2) / total);
            var d = total == 0 ? 0f : drag / total;
            grid.Drag[index] = (byte) (d <= 0f ? 0 : d >= 1f ? 255 : (int) (d * 255f + 0.5f));
          }
        }
      }
      return solidTotal;
    }

  }
}
