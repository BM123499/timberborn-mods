using Timberborn.MapIndexSystem;
using Timberborn.SingletonSystem;
using Timberborn.WaterSystem;
using UnityEngine;

namespace BeaverCurrents.Water {
  /// <summary>
  /// The water wheels' head loss per face (m, Core/WheelBetz) on each tile of their footprint, with the axis of
  /// their water (x or y) and the level of their water (the block's z). Written on the main thread by the wheels
  /// (<see cref="WheelDragComponent"/>), read by the game's parallel water tasks through
  /// <see cref="Patches.OutflowPatch"/>; a float write is atomic and a value one tick old is harmless. Indexed like
  /// the game's water arrays (MapIndexService 2D index, with its one-tile margin; a 3D column index = 2D + slot x
  /// VerticalStride, a slot being a stacked water column).
  /// </summary>
  public class WheelDragMap : ILoadableSingleton, IUnloadableSingleton {

    public const byte AxisX = 1, AxisY = 2;

    /// <summary>The map of the game being played, for the patches (null outside a game).</summary>
    public static WheelDragMap Current { get; private set; }

    /// <summary>
    /// The game's flow per metre of level difference in one substep (WaterFlowFactor x substep, caught by
    /// Patches.WaterFlowFactorPatch); 0 = not yet.
    /// </summary>
    public static float FlowFactor;

    private readonly MapIndexService _mapIndexService;
    private readonly IThreadSafeWaterMap _waterMap;
    private float[] _loss;
    private byte[] _axis;
    private byte[] _level;

    public WheelDragMap(MapIndexService mapIndexService, IThreadSafeWaterMap waterMap) {
      _mapIndexService = mapIndexService;
      _waterMap = waterMap;
    }

    public void Load() {
      _loss = new float[_mapIndexService.MaxIndex];
      _axis = new byte[_mapIndexService.MaxIndex];
      _level = new byte[_mapIndexService.MaxIndex];
      Current = this;
    }

    public void Unload() {
      if (Current == this) {
        Current = null;
      }
    }

    public int Index(Vector3Int cell) => _mapIndexService.CellToIndex(new Vector2Int(cell.x, cell.y));

    /// <summary>Sets a wheel tile's head loss per face (m) along its axis (<see cref="AxisX"/> or <see cref="AxisY"/>).</summary>
    public void Set(Vector3Int cell, float lossPerFace, byte axis) {
      var index = Index(cell);
      if (index < 0 || index >= _loss.Length) {
        return;
      }
      _level[index] = (byte) Mathf.Clamp(cell.z, 0, 255);
      _axis[index] = axis;
      _loss[index] = Mathf.Max(0f, lossPerFace);
    }

    public void Clear(Vector3Int cell) => Set(cell, 0f, 0);

    /// <summary>The head loss per face at a tile (2D index), 0 when there is no wheel.</summary>
    public float LossAt(int index2D) => index2D >= 0 && index2D < _loss.Length ? _loss[index2D] : 0f;

    /// <summary>
    /// The head loss per face of a wheel in this water column (2D index, 3D column index as the water simulation
    /// uses them) for a face in this direction (target - origin, 2D indices: ±1 along x, ±stride along y): the
    /// tile's, when the face is along the wheel's axis and the column holds the wheel's level, else 0. Called from
    /// the water threads.
    /// </summary>
    public float LossIn(int index2D, int columnIndex3D, int direction) {
      var loss = _loss[index2D];
      if (loss <= 0f) {
        return 0f;
      }
      var alongX = direction == 1 || direction == -1;
      if (alongX != (_axis[index2D] == AxisX)) {
        return 0f;
      }
      // A tile can hold several water columns, one above another (a cave, water under a platform): only the one the
      // wheel stands in counts. The common case, a lone base column, needs no lookup.
      var level = _level[index2D];
      if (columnIndex3D != index2D) {
        // A column above the base one: the wheel's level must lie between its floor and ceiling.
        if (_waterMap.ColumnFloor(columnIndex3D) > level || _waterMap.ColumnCeiling(columnIndex3D) <= level) {
          return 0f;
        }
      } else if (_waterMap.ColumnCount(index2D) > 1 && _waterMap.ColumnCeiling(columnIndex3D) <= level) {
        // The base column under others: it holds the wheel only if the wheel sits below its ceiling.
        return 0f;
      }
      return loss;
    }

    /// <summary>Tiles with a wheel's head loss now (for the diagnostic dump).</summary>
    public int ActiveTiles {
      get {
        var n = 0;
        foreach (var loss in _loss) {
          if (loss > 0f) {
            n++;
          }
        }
        return n;
      }
    }
  }
}
