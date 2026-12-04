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

    public int Index(int cx, int cy, int cz) => cx + Nx * (cy + Ny * cz);

    public int CellX(int x) => Clamp(x / CellSize, 0, Nx - 1);
    public int CellY(int y) => Clamp(y / CellSize, 0, Ny - 1);
    public int CellZ(int z) => Clamp((z - BaseZ) / LayerHeight, 0, Nz - 1);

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

    /// <summary>Porous drag of a cell, 0..1.</summary>
    public float DragFraction(int cx, int cy, int cz) => Drag[Index(cx, cy, cz)] / 255f;

    public bool IsSolid(int cx, int cy, int cz, float threshold = 0.5f) =>
        SolidFraction(cx, cy, cz) >= threshold;

    private static int CeilDiv(int a, int b) => (a + b - 1) / b;
    private static int Clamp(int v, int min, int max) => v < min ? min : v > max ? max : v;

  }
}
