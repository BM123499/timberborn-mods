using Timberborn.MapIndexSystem;
using Timberborn.SingletonSystem;
using Timberborn.WaterSystem;
using UnityEngine;

namespace BeaverCurrents.Water {
  /// <summary>
  /// The water wheels' head loss (m, Core/WheelBetz) on each face between two tiles, read by Patches/OutflowPatch.
  /// Each wheel adds its own share to the faces into, through and out of its footprint and takes back exactly what
  /// it added (<see cref="WheelDragComponent"/>): wheels close together add up in any build order, and removing one
  /// leaves the others' shares. Kept per level of the wheels' water (the block's z), so wheels at different heights
  /// over the same tiles (one in a cave, one above it) keep apart; faces along x and along y are kept apart too.
  ///
  /// Threads: written on the main thread only, read by the game's parallel water tasks. A float write is atomic and
  /// a value one tick old is harmless. A level's layers are made and published before the level is listed, and
  /// unlisted before they are dropped (when its last wheel leaves), so readers only ever see whole ones. Dropping
  /// empty levels keeps the water threads' per-face loop over levels as short as the wheels standing now.
  /// Indices: the game's 2D index (MapIndexService, with its one-tile margin). A face is named by its lower tile: an
  /// x face by the tile on its -x side, a y face by the tile on its -y side.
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
    private int _size;

    // One count per four adjacent indices, shared by both axes and all elevations.
    // Main thread updates membership (including idle wheels), workers only read.
    private const int BlockShift = 2;
    private volatile int[] _occupied;

    /// <summary>The layers per level (z), null where no wheel stands; and the levels that have some, in order.</summary>
    private volatile Level[] _levels = new Level[0];
    private volatile int[] _used = new int[0];

    public WheelDragMap(MapIndexService mapIndexService, IThreadSafeWaterMap waterMap) {
      _mapIndexService = mapIndexService;
      _waterMap = waterMap;
    }

    public void Load() {
      _size = _mapIndexService.MaxIndex;
      _occupied = null;
      _levels = new Level[0];
      _used = new int[0];
      Current = this;
    }

    public void Unload() {
      if (Current == this) {
        Current = null;
      }
    }

    /// <summary>False while no wheel stands anywhere: the overlay then skips its per-tile lookups.</summary>
    public bool HasWheels => _used.Length > 0;

    public int Index(Vector3Int cell) => _mapIndexService.CellToIndex(new Vector2Int(cell.x, cell.y));

    /// <summary>
    /// Adds <paramref name="delta"/> (m) to the face named by <paramref name="lowCell"/> along <paramref name="axis"/>,
    /// at the cell's level; <paramref name="wheels"/> +1 when a wheel joins the face, -1 when it leaves (its last
    /// share taken back). Main thread.
    /// </summary>
    public void AddFace(Vector3Int lowCell, byte axis, float delta, int wheels) {
      var z = LevelOf(lowCell.z);
      var level = LevelAt(z);
      var index = Index(lowCell);
      var change = (axis == AxisX ? level.X : level.Y).Add(index, delta, wheels);
      if (change != 0) {
        var blocks = _occupied ??= new int[(_size + (1 << BlockShift) - 1) >> BlockShift];
        ref var count = ref blocks[index >> BlockShift];
        System.Threading.Volatile.Write(ref count, count + change);
      }
      Count(z, level, change);
    }

    /// <summary>Adds to a footprint tile's head loss per face, shown on the overlay and in the dump. Main thread.</summary>
    public void AddTile(Vector3Int cell, float delta, int wheels) {
      var z = LevelOf(cell.z);
      var level = LevelAt(z);
      Count(z, level, level.Tiles.Add(Index(cell), delta, wheels));
    }

    /// <summary>Keeps a level's count of entries in use; drops the level when none is left.</summary>
    private void Count(int z, Level level, int change) {
      level.InUse += change;
      if (level.InUse <= 0) {
        Drop(z);
      }
    }

    /// <summary>The wheels' head loss per face on a footprint tile (2D index), summed over levels; 0 when there is none.</summary>
    public float LossAt(int index2D) {
      // The levels listed first: a level is published before it is listed, so every listed one is there.
      var used = _used;
      var levels = _levels;
      var sum = 0f;
      foreach (var z in used) {
        var level = (uint) z < (uint) levels.Length ? levels[z] : null;
        if (level != null) {
          sum += Mathf.Max(0f, level.Tiles.Loss(index2D));
        }
      }
      return sum;
    }

    /// <summary>
    /// The wheels' head loss (m) on the face between two water columns (2D indices as the water simulation uses
    /// them, 3D column indices), summed over the wheels whose footprint it touches at a level either column holds;
    /// 0 when none. Called from the water threads.
    /// </summary>
    public float FaceLoss(int origin, int originIndex3D, int target, int targetIndex3D) {
      var used = _used;
      if (used.Length == 0) {
        return 0f;
      }
      var levels = _levels;
      var direction = target - origin;
      var low = direction > 0 ? origin : target;
      var blocks = _occupied;
      if ((uint) low >= (uint) _size || blocks == null
          || System.Threading.Volatile.Read(ref blocks[low >> BlockShift]) == 0) {
        return 0f;
      }
      var alongX = direction == 1 || direction == -1;
      var sum = 0f;
      foreach (var z in used) {
        var level = (uint) z < (uint) levels.Length ? levels[z] : null;
        if (level == null) {
          continue;
        }
        var loss = (alongX ? level.X : level.Y).Loss(low);
        if (loss > 0f && (Holds(origin, originIndex3D, z) || Holds(target, targetIndex3D, z))) {
          sum += loss;
        }
      }
      return sum;
    }

    /// <summary>
    /// Whether the water column a flow uses is the one a wheel at <paramref name="level"/> stands in. A tile can hold
    /// several columns, one above another (a cave, water under a platform), each from its floor up to its ceiling;
    /// the game gives the base one the 2D index and the ones above it index + slot x VerticalStride.
    /// - A column above the base one: the wheel's level must lie between its floor and ceiling.
    /// - The base column: alone on its tile (the common case: no lookup) it holds every wheel there; under other
    ///   columns, only a wheel below its ceiling (one higher up stands in a column above).
    /// </summary>
    private bool Holds(int index2D, int columnIndex3D, int level) {
      if (columnIndex3D != index2D) {
        return _waterMap.ColumnFloor(columnIndex3D) <= level && _waterMap.ColumnCeiling(columnIndex3D) > level;
      }
      return _waterMap.ColumnCount(index2D) <= 1 || _waterMap.ColumnCeiling(columnIndex3D) > level;
    }

    /// <summary>Tiles with a wheel's head loss now, at any level (for the diagnostic dump).</summary>
    public int ActiveTiles {
      get {
        var n = 0;
        for (var i = 0; i < _size; i++) {
          if (LossAt(i) > 0f) {
            n++;
          }
        }
        return n;
      }
    }

    private static int LevelOf(int z) => Mathf.Clamp(z, 0, 255);

    /// <summary>The layers of level <paramref name="z"/> (0..255), made and published on first use. Main thread.</summary>
    private Level LevelAt(int z) {
      var levels = _levels;
      if (z < levels.Length && levels[z] != null) {
        return levels[z];
      }
      var grown = new Level[Mathf.Max(levels.Length, z + 1)];
      System.Array.Copy(levels, grown, levels.Length);
      var level = new Level(_size);
      grown[z] = level;
      _levels = grown;
      var used = new int[_used.Length + 1];
      System.Array.Copy(_used, used, _used.Length);
      used[used.Length - 1] = z;
      System.Array.Sort(used);
      _used = used;
      return level;
    }

    /// <summary>
    /// Drops an empty level (all its entries back to exactly 0): unlisted first, then its slot cleared, both as new
    /// arrays. A water thread still holding the old list or the old level finishes with zeros. Main thread.
    /// </summary>
    private void Drop(int z) {
      var used = _used;
      var index = System.Array.IndexOf(used, z);
      if (index >= 0) {
        var shorter = new int[used.Length - 1];
        System.Array.Copy(used, shorter, index);
        System.Array.Copy(used, index + 1, shorter, index, used.Length - index - 1);
        _used = shorter;
      }
      var levels = _levels;
      if (z < levels.Length && levels[z] != null) {
        var cleared = (Level[]) levels.Clone();
        cleared[z] = null;
        _levels = cleared;
      }
    }

    /// <summary>One level's faces along x, along y, and footprint tiles.</summary>
    private sealed class Level {
      public readonly Layer X, Y, Tiles;

      /// <summary>Entries of its three layers that some wheel shares now (main thread).</summary>
      public int InUse;

      public Level(int size) {
        X = new Layer(size);
        Y = new Layer(size);
        Tiles = new Layer(size);
      }
    }

    /// <summary>Summed losses, and how many wheels share each entry.</summary>
    private sealed class Layer {

      private readonly float[] _loss;
      private readonly int[] _wheels;

      public Layer(int size) {
        _loss = new float[size];
        _wheels = new int[size];
      }

      public float Loss(int index) => (uint) index < (uint) _loss.Length ? _loss[index] : 0f;

      /// <summary>Adds to an entry; returns +1 when it comes into use, -1 when its last wheel leaves, else 0.</summary>
      public int Add(int index, float delta, int wheels) {
        if ((uint) index >= (uint) _loss.Length) {
          return 0;
        }
        var before = _wheels[index];
        var count = before + wheels;
        if (count <= 0) {
          // The last wheel left: exactly nothing, whatever rounding the adds and takes left behind.
          _wheels[index] = 0;
          _loss[index] = 0f;
          return before > 0 ? -1 : 0;
        }
        _wheels[index] = count;
        // Kept as summed, even a hair below 0 from rounding, so each wheel takes back exactly what it added;
        // readers count only a positive loss.
        _loss[index] += delta;
        return before > 0 ? 0 : 1;
      }
    }
  }
}
