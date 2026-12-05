using BeaverBreeze.Core;
using Timberborn.MapIndexSystem;
using UnityEngine;

namespace BeaverBreeze.Wind {
  public static class WindGridExtensions {

    /// <summary>
    /// Grid-space centre (x, y) of the tile with the game's 2D map index. The game's indices have a one-tile border:
    /// index (x + 1) + (y + 1) * Stride is tile (x, y).
    /// </summary>
    public static Vector2 TileCenter(this MapIndexService mapIndex, int index2D) {
      var stride = mapIndex.Stride;
      return new Vector2(index2D % stride - 1 + 0.5f, index2D / stride - 1 + 0.5f);
    }

    /// <summary>Index of the cell holding a grid-space point (voxel units, clamped to the grid).</summary>
    public static int CellIndexAt(this WindGrid grid, Vector3 gridPoint) =>
        grid.VoxelIndex(Mathf.FloorToInt(gridPoint.x), Mathf.FloorToInt(gridPoint.y), Mathf.FloorToInt(gridPoint.z));
  }
}
