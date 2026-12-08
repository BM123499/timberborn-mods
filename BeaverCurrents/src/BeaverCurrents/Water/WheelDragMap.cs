using Timberborn.MapIndexSystem;
using Timberborn.SingletonSystem;
using Timberborn.WaterSystem;
using UnityEngine;

namespace BeaverCurrents.Water {
  /// <summary>
  /// The water wheels' head loss (m, Core/WheelBetz) on each face between two tiles, with the level of the wheel's
  /// water (the block's z). Each wheel adds its own share to the faces into, through and out of its 3-tile footprint
  /// and takes back exactly what it added (<see cref="WheelDragComponent"/>), so wheels close together add up, in any
  /// build order, and removing one leaves the others' share. Faces along x and along y are kept apart: wheels at
  /// right angles never meet. Written on the main thread only, read by the game's parallel water tasks through
  /// <see cref="Patches.OutflowPatch"/>; a float write is atomic and a value one tick old is harmless. Indexed like
  /// the game's water arrays (MapIndexService 2D index, with its one-tile margin; a 3D column index = 2D + slot x
  /// VerticalStride, a slot being a stacked water column). A face is named by its lower tile: x faces by the tile on
  /// their -x side, y faces by the tile on their -y side.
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
    private Layer _x, _y, _tiles;

    public WheelDragMap(MapIndexService mapIndexService, IThreadSafeWaterMap waterMap) {
      _mapIndexService = mapIndexService;
      _waterMap = waterMap;
    }

    public void Load() {
      var size = _mapIndexService.MaxIndex;
      _x = new Layer(size);
      _y = new Layer(size);
      _tiles = new Layer(size);
      Current = this;
    }

    public void Unload() {
      if (Current == this) {
        Current = null;
      }
    }

    public int Index(Vector3Int cell) => _mapIndexService.CellToIndex(new Vector2Int(cell.x, cell.y));

    /// <summary>
    /// Adds <paramref name="delta"/> (m) to the face named by <paramref name="lowCell"/> along <paramref name="axis"/>;
    /// <paramref name="wheels"/> +1 when a wheel joins the face, -1 when it leaves (its last share taken back).
    /// Main thread.
    /// </summary>
    public void AddFace(Vector3Int lowCell, byte axis, float delta, int wheels) =>
        (axis == AxisX ? _x : _y).Add(Index(lowCell), delta, wheels, lowCell.z);

    /// <summary>Adds to a footprint tile's head loss per face, shown on the overlay and in the dump. Main thread.</summary>
    public void AddTile(Vector3Int cell, float delta, int wheels) => _tiles.Add(Index(cell), delta, wheels, cell.z);

    /// <summary>The wheels' head loss per face on a footprint tile (2D index), summed; 0 when there is none.</summary>
    public float LossAt(int index2D) => Mathf.Max(0f, _tiles.Loss(index2D));

    /// <summary>
    /// The wheels' head loss (m) on the face between two water columns (2D indices as the water simulation uses
    /// them, 3D column indices), summed over the wheels whose footprint it touches; 0 when none, or when neither
    /// column holds the wheels' level. Called from the water threads.
    /// </summary>
    public float FaceLoss(int origin, int originIndex3D, int target, int targetIndex3D) {
      var direction = target - origin;
      var layer = direction == 1 || direction == -1 ? _x : _y;
      var low = direction > 0 ? origin : target;
      var loss = layer.Loss(low);
      if (!(loss > 0f)) {
        return 0f;
      }
      var level = layer.Level(low);
      return Holds(origin, originIndex3D, level) || Holds(target, targetIndex3D, level) ? loss : 0f;
    }

    /// <summary>
    /// A tile can hold several water columns, one above another (a cave, water under a platform): only the one the
    /// wheel stands in counts. The common case, a lone base column, needs no lookup.
    /// </summary>
    private bool Holds(int index2D, int columnIndex3D, int level) {
      if (columnIndex3D != index2D) {
        // A column above the base one: the wheel's level must lie between its floor and ceiling.
        return _waterMap.ColumnFloor(columnIndex3D) <= level && _waterMap.ColumnCeiling(columnIndex3D) > level;
      }
      // The base column under others: it holds the wheel only if the wheel sits below its ceiling.
      return _waterMap.ColumnCount(index2D) <= 1 || _waterMap.ColumnCeiling(columnIndex3D) > level;
    }

    /// <summary>Tiles with a wheel's head loss now (for the diagnostic dump).</summary>
    public int ActiveTiles {
      get {
        var n = 0;
        for (var i = 0; i < _tiles.Length; i++) {
          if (_tiles.Loss(i) > 0f) {
            n++;
          }
        }
        return n;
      }
    }

    /// <summary>Summed losses, how many wheels share each entry, and the level of the wheels' water.</summary>
    private sealed class Layer {

      private readonly float[] _loss;
      private readonly int[] _wheels;
      private readonly byte[] _level;

      public Layer(int size) {
        _loss = new float[size];
        _wheels = new int[size];
        _level = new byte[size];
      }

      public int Length => _loss.Length;

      public float Loss(int index) => (uint) index < (uint) _loss.Length ? _loss[index] : 0f;

      public int Level(int index) => _level[index];

      public void Add(int index, float delta, int wheels, int level) {
        if ((uint) index >= (uint) _loss.Length) {
          return;
        }
        var count = _wheels[index] + wheels;
        if (count <= 0) {
          // The last wheel left: exactly nothing, whatever rounding the adds and takes left behind.
          _wheels[index] = 0;
          _loss[index] = 0f;
          return;
        }
        _wheels[index] = count;
        if (wheels > 0) {
          _level[index] = (byte) Mathf.Clamp(level, 0, 255);
        }
        // Kept as summed, even a hair below 0 from rounding, so each wheel takes back exactly what it added;
        // readers count only a positive loss.
        _loss[index] += delta;
      }
    }
  }
}
