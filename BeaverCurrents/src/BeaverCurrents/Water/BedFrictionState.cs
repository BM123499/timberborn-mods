using BeaverCurrents.Settings;
using Timberborn.Common;
using Timberborn.MapIndexSystem;
using Timberborn.SingletonSystem;
using Timberborn.TickSystem;
using Timberborn.WaterSystem;

namespace BeaverCurrents.Water {
  /// <summary>
  /// What the game's water threads need for the river bed's friction (<see cref="Core.BedFriction"/>, applied in
  /// <see cref="Patches.OutflowPatch"/>): the roughness setting and the water columns' floors and depths. Written
  /// on the main thread once a tick, read by the water threads: the columns are the game's thread-safe copy (one
  /// tick old at most, harmless for friction), indexed like the water simulation (3D column index).
  /// </summary>
  public class BedFrictionState : ILoadableSingleton, ITickableSingleton, IUnloadableSingleton {

    /// <summary>Manning's n of the river bed (s/m^(1/3)); 0 = off or outside a game.</summary>
    public static volatile float Roughness;

    /// <summary>Manning's n of the walls beside the water (s/m^(1/3)); 0 = off or outside a game.</summary>
    public static volatile float WallRoughness;

    /// <summary>The water columns (floor, depth) by 3D column index, and how many there are.</summary>
    public static ReadOnlyArray<ReadOnlyWaterColumn> Columns;
    public static volatile int ColumnCount;

    /// <summary>The water columns per tile (2D index; 0 = solid to the top), and the map's strides.</summary>
    public static ReadOnlyArray<byte> ColumnCounts;
    public static volatile int Stride, VerticalStride;

    private readonly IThreadSafeWaterMap _waterMap;
    private readonly MapIndexService _mapIndexService;
    private readonly CurrentsSettings _settings;

    public BedFrictionState(IThreadSafeWaterMap waterMap, MapIndexService mapIndexService, CurrentsSettings settings) {
      _waterMap = waterMap;
      _mapIndexService = mapIndexService;
      _settings = settings;
    }

    public void Load() {
      Stride = _mapIndexService.Stride;
      VerticalStride = _mapIndexService.VerticalStride;
      Tick();
    }

    public void Tick() {
      var columns = _waterMap.WaterColumns;
      ColumnCounts = _waterMap.ColumnCounts;
      Columns = columns;
      ColumnCount = columns.AsSpan.Length;
      Roughness = _settings.BedRoughness;
      WallRoughness = _settings.WallRoughness;
    }

    // Columns is written before ColumnCount (volatile), and the water threads read the count first: they never index
    // past the array they see. The array is kept on unload, so a call still running never sees a missing one.
    public void Unload() {
      Roughness = 0f;
      WallRoughness = 0f;
      ColumnCount = 0;
      Stride = 0;
    }

    /// <summary>
    /// The wall the water at a face wets beside it (m per m of width, both sides together; <see
    /// cref="Core.BedFriction"/>), the mean of the two tiles' rows: for a face along x, the tiles above and below
    /// the origin and the target. Water from the face's floor up <paramref name="depth"/>; 0 when unknown.
    /// </summary>
    public static float FaceWalls(int origin, int target, int originIndex3D, int targetIndex3D, float depth) {
      var count = ColumnCount;
      var stride = Stride;
      var vertical = VerticalStride;
      if (!(depth > 0f) || stride <= 0 || vertical <= 0 || originIndex3D < 0 || targetIndex3D < 0
          || originIndex3D >= count || targetIndex3D >= count) {
        return 0f;
      }
      var columns = Columns;
      var counts = ColumnCounts;
      int a = columns[originIndex3D].Floor, b = columns[targetIndex3D].Floor;
      var floor = a > b ? a : b;
      var side = target - origin == 1 || origin - target == 1 ? stride : 1;
      var walls = Wall(columns, counts, count, vertical, origin + side, floor, depth)
                  + Wall(columns, counts, count, vertical, origin - side, floor, depth)
                  + Wall(columns, counts, count, vertical, target + side, floor, depth)
                  + Wall(columns, counts, count, vertical, target - side, floor, depth);
      return walls * 0.5f;
    }

    /// <summary>The wall in tile <paramref name="cell"/> (2D) beside water from <paramref name="floor"/> up.</summary>
    private static float Wall(ReadOnlyArray<ReadOnlyWaterColumn> columns, ReadOnlyArray<byte> counts, int count,
                              int vertical, int cell, int floor, float depth) {
      if ((uint) cell >= (uint) counts.AsSpan.Length) {
        return 0f;
      }
      // Its columns go up from the lowest, each an open space: every one beside the water's span counts (water
      // under a solid band and above it both leave only the band as wall).
      var top = floor + depth;
      var open = 0f;
      int n = counts[cell];
      for (var i = 0; i < n; i++) {
        var index = cell + i * vertical;
        if (index >= count) {
          break;
        }
        ref readonly var c = ref columns[index];
        if (c.Floor >= top) {
          break;
        }
        open += Core.BedFriction.OpenOverlap(depth, floor, c.Floor, c.Ceiling);
      }
      return open < depth ? depth - open : 0f;
    }

    /// <summary>
    /// The depth of the water moving from one column to the next (m): the origin's water above the higher of
    /// the two floors (a waterfall's whole depth, a step up only what is above the step). Called from the water
    /// threads; -1 when the columns aren't known yet.
    /// </summary>
    public static float FaceDepth(int originIndex3D, int targetIndex3D) {
      var count = ColumnCount;
      if (originIndex3D < 0 || targetIndex3D < 0 || originIndex3D >= count || targetIndex3D >= count) {
        return -1f;
      }
      var columns = Columns;
      ref readonly var origin = ref columns[originIndex3D];
      ref readonly var target = ref columns[targetIndex3D];
      var floor = origin.Floor > target.Floor ? origin.Floor : target.Floor;
      return origin.Floor + origin.WaterDepth - floor;
    }
  }
}
