using System;

namespace BeaverBreeze.Core {
  /// <summary>
  /// The sweep: the wind's pattern for one direction in a single upwind-to-downwind pass over the grid. It shapes
  /// the air flow's reference (AirFlowSimulation.SetReference) and stands in while the live air flow is off.
  ///
  ///   solid cell        : w = 0
  ///   porous cell       : w as below, times (1 - drag)
  ///   otherwise         : raw = 0.5 * U(z) + 0.25 * (U(z+1) + U(z-1))
  ///                       w   = raw + (T(z) - raw) * R
  ///   U(z)              : upwind value at level z, mixing the x- and y-upwind neighbours by
  ///                       the wind vector's |dx|, |dy| (diagonal winds)
  ///   outside the map   : upwind values = T(z) (free-stream inflow); above grid = T(top);
  ///                       below grid = solid
  ///   T(z)              : free-stream profile, BaseFraction at grid bottom -> 1 at skyZ
  ///
  /// Output is normalised for global wind = 1 and quantised to bytes (0..255).
  /// </summary>
  public static class DirectionalSweep {

    /// <param name="flowX">Grid-space x component of the direction the wind blows TOWARD.</param>
    /// <param name="flowY">Grid-space y component of the direction the wind blows TOWARD.</param>
    public static void Run(WindGrid grid, float flowX, float flowY, int skyZ, SweepParams p, byte[] output) {
      int nx = grid.Nx, ny = grid.Ny, nz = grid.Nz;
      var solidity = grid.Solidity;

      var len = Math.Abs(flowX) + Math.Abs(flowY);
      if (len < 1e-6f) {
        flowX = 1f;
        len = 1f;
      }
      var wx = Math.Abs(flowX) / len;
      var wy = Math.Abs(flowY) / len;
      var sx = flowX >= 0 ? 1 : -1;
      var sy = flowY >= 0 ? 1 : -1;

      var recovery = 1f - (float) Math.Pow(1f - p.RecoveryPerTile, grid.CellSize);
      var target = Profile(grid, skyZ, p.BaseFraction);
      var top = target[nz - 1];

      // Rolling buffers: values of the previous (upwind) row and the current row, [cx * nz + cz].
      var prev = new float[nx * nz];
      var cur = new float[nx * nz];
      // Upwind same-level values for the current column, per level (incl. one above / below padding).
      var up = new float[nz];

      for (var iy = 0; iy < ny; iy++) {
        var cy = sy > 0 ? iy : ny - 1 - iy;
        for (var ix = 0; ix < nx; ix++) {
          var cx = sx > 0 ? ix : nx - 1 - ix;
          var xUpBase = ix > 0 ? (cx - sx) * nz : -1;
          var yUpBase = iy > 0 ? cx * nz : -1;

          for (var cz = 0; cz < nz; cz++) {
            var fromX = xUpBase >= 0 ? cur[xUpBase + cz] : target[cz];
            var fromY = yUpBase >= 0 ? prev[yUpBase + cz] : target[cz];
            up[cz] = wx * fromX + wy * fromY;
          }

          var colBase = cx * nz;
          for (var cz = 0; cz < nz; cz++) {
            var index = grid.Index(cx, cy, cz);
            if (solidity[index] >= p.SolidThreshold) {
              cur[colBase + cz] = 0f;
              output[index] = 0;
              continue;
            }
            var same = up[cz];
            var above = cz + 1 < nz ? up[cz + 1] : top;
            var below = cz > 0 ? up[cz - 1] : 0f;
            if (p.SolidNeighbourFactor > 0f) {
              if (cz + 1 < nz && IsSolidUpwind(grid, solidity, p, cx, cy, cz + 1, sx, sy, wx, wy)) {
                above = Math.Max(above, p.SolidNeighbourFactor * same);
              }
              if (cz == 0 || IsSolidUpwind(grid, solidity, p, cx, cy, cz - 1, sx, sy, wx, wy)) {
                below = Math.Max(below, p.SolidNeighbourFactor * same);
              }
            }
            var raw = 0.5f * same + 0.25f * (above + below);
            var w = raw + (target[cz] - raw) * recovery;
            w = w < 0f ? 0f : w > 1f ? 1f : w;
            var drag = grid.Drag[index];
            if (drag != 0) {
              w *= 1f - drag / 255f;  // a porous cell (hedge) lets part of the wind through
            }
            cur[colBase + cz] = w;
            output[index] = (byte) (w * 255f + 0.5f);
          }
        }
        var swap = prev;
        prev = cur;
        cur = swap;
      }
    }

    /// <summary>T(z) per layer, evaluated at the layer centre.</summary>
    public static float[] Profile(WindGrid grid, int skyZ, float baseFraction) {
      var t = new float[grid.Nz];
      for (var cz = 0; cz < grid.Nz; cz++) {
        var zc = grid.BaseZ + (cz + 0.5f) * grid.LayerHeight;
        t[cz] = WindProfile.Target(1f, zc - grid.BaseZ, skyZ - grid.BaseZ, baseFraction);
      }
      return t;
    }

    private static bool IsSolidUpwind(WindGrid g, byte[] solidity, SweepParams p,
                                      int cx, int cy, int cz, int sx, int sy, float wx, float wy) {
      // Solid if the dominant upwind neighbour at that level is solid.
      int ux = cx, uy = cy;
      if (wx >= wy) {
        ux -= sx;
      } else {
        uy -= sy;
      }
      if (ux < 0 || uy < 0 || ux >= g.Nx || uy >= g.Ny) {
        return false;
      }
      return solidity[g.Index(ux, uy, cz)] >= p.SolidThreshold;
    }

  }
}
