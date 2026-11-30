using System;

namespace BeaverBreeze.Core {
  /// <summary>Inclusive box of cell coordinates. Empty when Min > Max.</summary>
  public struct CellRegion {

    public int X0, Y0, Z0, X1, Y1, Z1;

    public static CellRegion Empty => new() {
        X0 = int.MaxValue, Y0 = int.MaxValue, Z0 = int.MaxValue,
        X1 = int.MinValue, Y1 = int.MinValue, Z1 = int.MinValue
    };

    public static CellRegion All(WindGrid g) => new() { X1 = g.Nx - 1, Y1 = g.Ny - 1, Z1 = g.Nz - 1 };

    public bool IsEmpty => X0 > X1 || Y0 > Y1 || Z0 > Z1;

    public int CellCount => IsEmpty ? 0 : (X1 - X0 + 1) * (Y1 - Y0 + 1) * (Z1 - Z0 + 1);

    public void Include(int cx, int cy, int cz) {
      X0 = Math.Min(X0, cx); Y0 = Math.Min(Y0, cy); Z0 = Math.Min(Z0, cz);
      X1 = Math.Max(X1, cx); Y1 = Math.Max(Y1, cy); Z1 = Math.Max(Z1, cz);
    }

    /// <summary>Marks the cells covering voxel box [x0..x1] x [y0..y1] x [z0..z1] (inclusive).</summary>
    public void IncludeVoxels(WindGrid g, int x0, int y0, int z0, int x1, int y1, int z1) {
      Include(g.CellX(x0), g.CellY(y0), g.CellZ(z0));
      Include(g.CellX(x1), g.CellY(y1), g.CellZ(z1));
    }

    public override string ToString() =>
        IsEmpty ? "(empty)" : $"[{X0}..{X1}, {Y0}..{Y1}, {Z0}..{Z1}] ({CellCount} cells)";

  }
}
