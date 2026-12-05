using System;

namespace BeaverBreeze.Core {
  /// <summary>
  /// Coarse 3D grid over the map. Horizontal cells are CellSize x CellSize tiles,
  /// vertical layers are LayerHeight levels, starting at BaseZ (voxels below BaseZ are terrain).
  /// Pure data, no Unity deps.
  /// </summary>
  public sealed class WindGrid {

    public int MapX { get; }
    public int MapY { get; }
    public int MapZ { get; }
    public int CellSize { get; }
    public int LayerHeight { get; }
    public int BaseZ { get; }

    public int Nx { get; }
    public int Ny { get; }
    public int Nz { get; }
    public int CellCount => Nx * Ny * Nz;

    /// <summary>Faces per axis: x faces between cells along x (and at both map edges), y faces likewise, z faces
    /// between levels (the ground face and the sky face included).</summary>
    public int FaceCountX => (Nx + 1) * Ny * Nz;
    public int FaceCountY => Nx * (Ny + 1) * Nz;
    public int FaceCountZ => Nx * Ny * (Nz + 1);

    /// <summary>Solidity from which a cell is solid for the air flow and the smog.</summary>
    public const byte SolidByte = 128;

    /// <summary>Fraction of solid voxels per cell, 0 (air) .. 255 (fully solid).</summary>
    public byte[] Solidity { get; }

    /// <summary>
    /// Porous drag per open cell, 0 (free air) .. 255 (fully porous material such as a windbreak hedge):
    /// the fraction of the wind a porous cell takes away. Solid cells ignore it. All zero = no porous cells.
    /// </summary>
    public byte[] Drag { get; }

    public WindGrid(int mapX, int mapY, int mapZ, int cellSize, int layerHeight, int baseZ) {
      if (cellSize < 1 || layerHeight < 1) {
        throw new ArgumentException("cellSize and layerHeight must be >= 1");
      }
      MapX = mapX;
      MapY = mapY;
      MapZ = mapZ;
      CellSize = cellSize;
      LayerHeight = layerHeight;
      BaseZ = Math.Max(0, Math.Min(baseZ, mapZ - 1));
      Nx = CeilDiv(mapX, cellSize);
      Ny = CeilDiv(mapY, cellSize);
      Nz = Math.Max(1, CeilDiv(mapZ - BaseZ, layerHeight));
      Solidity = new byte[CellCount];
      Drag = new byte[CellCount];
    }

    /// <summary>Deep copy (geometry + solidity) for use as an immutable snapshot on a worker thread.</summary>
    public WindGrid Clone() {
      var copy = new WindGrid(MapX, MapY, MapZ, CellSize, LayerHeight, BaseZ);
      Buffer.BlockCopy(Solidity, 0, copy.Solidity, 0, Solidity.Length);
      Buffer.BlockCopy(Drag, 0, copy.Drag, 0, Drag.Length);
      return copy;
    }

    /// <summary>Same map, cell size, layers and base: CopyFrom works between them.</summary>
    public bool SameShape(WindGrid other) =>
        other != null && other.MapX == MapX && other.MapY == MapY && other.MapZ == MapZ
        && other.CellSize == CellSize && other.LayerHeight == LayerHeight && other.BaseZ == BaseZ;

    /// <summary>Clone into this grid (same shape): a snapshot without allocating a new one.</summary>
    public void CopyFrom(WindGrid source) {
      if (!SameShape(source)) {
        throw new ArgumentException("grids differ in shape");
      }
      Buffer.BlockCopy(source.Solidity, 0, Solidity, 0, Solidity.Length);
      Buffer.BlockCopy(source.Drag, 0, Drag, 0, Drag.Length);
    }

    public int Index(int cx, int cy, int cz) => cx + Nx * (cy + Ny * cz);

    // Face index layouts (the GPU shader uses the same):
    //   x face xf (between cells xf - 1 and xf) of row (cy, cz):  xf + (nx + 1) * (cy + ny * cz)
    //   y face yf (between rows yf - 1 and yf) of column cx:      cx + nx * (yf + (ny + 1) * cz)
    //   z face zf (between levels zf - 1 and zf):                 cx + nx * (cy + ny * zf)  (= index of the upper cell)
    public int FaceX(int xf, int cy, int cz) => xf + (Nx + 1) * (cy + Ny * cz);
    public int FaceY(int cx, int yf, int cz) => cx + Nx * (yf + (Ny + 1) * cz);
    public int FaceZ(int cx, int cy, int zf) => cx + Nx * (cy + Ny * zf);

    /// <summary>Index of the cell holding a voxel (clamped to the grid).</summary>
    public int VoxelIndex(int x, int y, int z) => Index(CellX(x), CellY(y), CellZ(z));

    /// <summary>Whether a cell is inside the grid and not solid (air can be there).</summary>
    public bool IsOpenCell(int cx, int cy, int cz) =>
        cx >= 0 && cx < Nx && cy >= 0 && cy < Ny && cz >= 0 && cz < Nz && Solidity[Index(cx, cy, cz)] < SolidByte;

    public int CellX(int x) => CoreMath.Clamp(x / CellSize, 0, Nx - 1);
    public int CellY(int y) => CoreMath.Clamp(y / CellSize, 0, Ny - 1);
    public int CellZ(int z) => CoreMath.Clamp((z - BaseZ) / LayerHeight, 0, Nz - 1);

    /// <summary>Voxel range [min, max) covered by a cell, clipped to the map.</summary>
    public void VoxelBounds(int cx, int cy, int cz,
                            out int x0, out int y0, out int z0,
                            out int x1, out int y1, out int z1) {
      x0 = cx * CellSize;
      y0 = cy * CellSize;
      z0 = BaseZ + cz * LayerHeight;
      x1 = Math.Min(x0 + CellSize, MapX);
      y1 = Math.Min(y0 + CellSize, MapY);
      z1 = Math.Min(z0 + LayerHeight, MapZ);
    }

    /// <summary>Continuous cell-space coordinates of a world point (cell centers at integer + 0.5).</summary>
    public float CellCoordX(float x) => x / CellSize;
    public float CellCoordY(float y) => y / CellSize;
    public float CellCoordZ(float z) => (z - BaseZ) / LayerHeight;

    public float SolidFraction(int cx, int cy, int cz) => Solidity[Index(cx, cy, cz)] / 255f;

    public bool IsSolid(int cx, int cy, int cz, float threshold = 0.5f) =>
        SolidFraction(cx, cy, cz) >= threshold;

    private static int CeilDiv(int a, int b) => (a + b - 1) / b;

  }
}
