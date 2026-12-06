using BeaverCurrents.Settings;
using Timberborn.Common;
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

    /// <summary>The water columns (floor, depth) by 3D column index, and how many there are.</summary>
    public static ReadOnlyArray<ReadOnlyWaterColumn> Columns;
    public static volatile int ColumnCount;

    private readonly IThreadSafeWaterMap _waterMap;
    private readonly CurrentsSettings _settings;

    public BedFrictionState(IThreadSafeWaterMap waterMap, CurrentsSettings settings) {
      _waterMap = waterMap;
      _settings = settings;
    }

    public void Load() => Tick();

    public void Tick() {
      var columns = _waterMap.WaterColumns;
      Columns = columns;
      ColumnCount = columns.AsSpan.Length;
      Roughness = _settings.BedRoughness;
    }

    // Columns is written before ColumnCount (volatile), and the water threads read the count first: they never index
    // past the array they see. The array is kept on unload, so a call still running never sees a missing one.
    public void Unload() {
      Roughness = 0f;
      ColumnCount = 0;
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
