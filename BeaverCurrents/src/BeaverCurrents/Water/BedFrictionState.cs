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

    /// <summary>Manning's n of the walls and wetted ceilings (s/m^(1/3)); 0 = off or outside a game.</summary>
    public static volatile float WallRoughness;

    /// <summary>
    /// Worked out once a tick for the water threads (<see cref="Core.BedFriction.Power"/>): n_bed^1.5, n_wall^1.5,
    /// and the loss coefficient with no wall. A setting change may reach a face a call apart from these: harmless.
    /// </summary>
    public static volatile float BedPower, WallPower, BedCoefficient;

    /// <summary>The water columns (floor, depth) by 3D column index, and how many there are.</summary>
    public static ReadOnlyArray<ReadOnlyWaterColumn> Columns;
    public static volatile int ColumnCount;

    /// <summary>The water columns per tile (2D index; 0 = solid to the top), and the map's strides.</summary>
    public static ReadOnlyArray<byte> ColumnCounts;
    public static volatile int Stride, VerticalStride;
    /// <summary>The ceiling of an open-sky column (one block above the map's height).</summary>
    public static volatile int OpenSkyCeiling;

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
      OpenSkyCeiling = _mapIndexService.TotalSize.z + 1;
      Tick();
    }

    public void Tick() {
      // The array before its count (volatile), and the water threads read the count first: they never index past
      // the array they see, even when a tick swaps it for a larger one while they run.
      var columns = _waterMap.WaterColumns;
      ColumnCounts = _waterMap.ColumnCounts;
      Columns = columns;
      ColumnCount = columns.AsSpan.Length;
      Roughness = _settings.BedRoughness;
      WallRoughness = _settings.WallRoughness;
      BedPower = Core.BedFriction.Power(Roughness);
      WallPower = Core.BedFriction.Power(WallRoughness);
      BedCoefficient = Core.BedFriction.CoefficientFromPowers(BedPower, 0f, 0f);
    }

    // The arrays are kept on unload: a call still running never sees a missing one.
    public void Unload() {
      Roughness = 0f;
      WallRoughness = 0f;
      BedPower = 0f;
      WallPower = 0f;
      BedCoefficient = 0f;
      ColumnCount = 0;
      Stride = 0;
      OpenSkyCeiling = 0;
    }

    /// <summary>
    /// The wall the water at a face wets beside it (m per m of width, both sides together; <see
    /// cref="Core.BedFriction"/>), the mean of the two tiles' rows: for a face along x, the tiles above and below
    /// the origin and the target (2D indices). Water from <paramref name="floor"/> (the face's, from
    /// <see cref="FaceDepth"/>) up <paramref name="depth"/>; 0 when unknown.
    /// </summary>
    public static float FaceWalls(int origin, int target, int floor, float depth) {
      var count = ColumnCount;
      var stride = Stride;
      var vertical = VerticalStride;
      if (!(depth > 0f) || stride <= 0 || vertical <= 0) {
        return 0f;
      }
      var columns = Columns;
      var counts = ColumnCounts;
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
    /// threads; -1 when the columns aren't known yet. <paramref name="floor"/>: that higher floor.
    /// </summary>
    public static float FaceDepth(int originIndex3D, int targetIndex3D, out int floor, out float ceiling) {
      var count = ColumnCount;
      if (originIndex3D < 0 || targetIndex3D < 0 || originIndex3D >= count || targetIndex3D >= count) {
        floor = 0;
        ceiling = 0f;
        return -1f;
      }
      var columns = Columns;
      ref readonly var origin = ref columns[originIndex3D];
      ref readonly var target = ref columns[targetIndex3D];
      floor = origin.Floor > target.Floor ? origin.Floor : target.Floor;
      var sky = OpenSkyCeiling;
      ceiling = 0.5f * (Core.BedFriction.CeilingContact(origin.Floor, origin.Ceiling, origin.WaterDepth, sky)
                        + Core.BedFriction.CeilingContact(target.Floor, target.Ceiling, target.WaterDepth, sky));
      return origin.Floor + origin.WaterDepth - floor;
    }
  }
}
