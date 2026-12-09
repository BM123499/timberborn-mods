using System;
using System.Threading;
using BeaverCurrents.Core;
using BeaverCurrents.Settings;
using Timberborn.Common;
using Timberborn.MapIndexSystem;
using Timberborn.SingletonSystem;
using Timberborn.TickSystem;
using Timberborn.WaterSystem;

namespace BeaverCurrents.Water {
  /// <summary>
  /// What the water threads need for momentum (<see cref="WaterMomentum"/>, applied in
  /// <see cref="Patches.OutflowPatch"/>): the last water step's flows, the setting and the map's sizes.
  ///
  /// The game's stored flows are internal, so <see cref="Patches.AcceptedFlowsPatch"/> records the four outflows of
  /// every base-level column as the game accepted them (after its valve and available-water caps, ≥ 0), by 2D column
  /// index x 4 directions like the game (bottom −stride, left −1, top
  /// +stride, right +1). Two buffers: one written during a water step, the other read; they swap at the start of
  /// each step (<see cref="Patches.ClearBuffersPatch"/>). Each entry carries the step that wrote it, so a column the
  /// game skipped (no water) reads as 0. Each call writes only its own entries: no locks, no shared counters.
  /// </summary>
  public class WaterMomentumState : ILoadableSingleton, ITickableSingleton, IUnloadableSingleton {

    public const int Bottom = 0, Left = 1, Top = 2, Right = 3;

    /// <summary>Water momentum (0 = off, 1 = real, scaled by <see cref="WaterMomentum.GravityShare"/>; up to 3).</summary>
    public static volatile float Strength;

    /// <summary>Record the accepted flows even with momentum off (the contamination overlay reads them).</summary>
    public static volatile bool RecordForOverlay;

    /// <summary>The water step (s), from the game's outflow task.</summary>
    public static volatile float DeltaTime;

    /// <summary>The 2D column stride (cells per map row, margins included), 0 outside a game.</summary>
    public static volatile int Stride;

    /// <summary>The game's height limits (floodgates, dams) by 3D cell index, and the 3D stride.</summary>
    public static ReadOnlyArray<float> HeightLimits;

    /// <summary>
    /// The game's one-way limits (sluices, valves) by 3D cell index: 0 = free, else the only 2D index offset the water
    /// may take there.
    /// </summary>
    public static ReadOnlyArray<int> LimitedDirections;

    public static volatile int VerticalStride;

    /// <summary>
    /// The game's OutflowBalancingScaler: the face flow it carries over is its accepted outflow less this share of
    /// the accepted flow back (from WaterParametersUpdateTask; the game's spec value 0.8 until then).
    /// </summary>
    public static volatile float BalancingScaler = 0.8f;

    /// <summary>The water step being run (bumped when the buffers swap); entries written in it carry this number.</summary>
    public static int Step => _step;

    private static volatile float[] _write = Array.Empty<float>(), _read = Array.Empty<float>();
    private static volatile int[] _writeStep = Array.Empty<int>(), _readStep = Array.Empty<int>();
    private static int _step;

    private readonly MapIndexService _mapIndexService;
    private readonly IFlowLimiterService _flowLimiterService;
    private readonly CurrentsSettings _settings;

    public WaterMomentumState(MapIndexService mapIndexService, IFlowLimiterService flowLimiterService,
                              CurrentsSettings settings) {
      _mapIndexService = mapIndexService;
      _flowLimiterService = flowLimiterService;
      _settings = settings;
    }

    public void Load() {
      var size = _mapIndexService.MaxIndex * 4;
      _readStep = new int[size];
      _read = new float[size];
      _writeStep = new int[size];
      _write = new float[size];
      // New arrays carry step 0: start past it, so nothing reads as recorded before the first real step.
      Interlocked.Exchange(ref _step, 2);
      VerticalStride = _mapIndexService.VerticalStride;
      Stride = _mapIndexService.Stride;
      Tick();
    }

    public void Tick() {
      HeightLimits = _flowLimiterService.HeightLimits;
      LimitedDirections = _flowLimiterService.LimitedDirections;
      Strength = _settings.WaterMomentum;
    }

    // Arrays are kept on unload: a water step still running never sees a missing one.
    public void Unload() {
      Strength = 0f;
      Stride = 0;
    }

    /// <summary>
    /// Start of a water step (before the game computes its flows): what was written becomes what is read.
    /// Runs alone between the game's water tasks.
    /// </summary>
    internal static void NextStep() {
      var read = _read;
      var readStep = _readStep;
      _read = _write;
      _readStep = _writeStep;
      _write = read;
      _writeStep = readStep;
      Interlocked.Increment(ref _step);
    }

    /// <summary>Records a base-level column's four accepted outflows this step (water threads).</summary>
    internal static void Record(int cell, float bottom, float left, float top, float right) {
      var write = _write;
      var writeStep = _writeStep;
      var i = cell * 4;
      if (i >= 0 && i + 3 < write.Length && write.Length == writeStep.Length) {
        var step = _step;
        write[i + Bottom] = bottom > 0f ? bottom : 0f;
        write[i + Left] = left > 0f ? left : 0f;
        write[i + Top] = top > 0f ? top : 0f;
        write[i + Right] = right > 0f ? right : 0f;
        writeStep[i + Bottom] = step;
        writeStep[i + Left] = step;
        writeStep[i + Top] = step;
        writeStep[i + Right] = step;
      }
    }

    /// <summary>The direction facing the other way (bottom and top, left and right).</summary>
    internal static int Opposite(int direction) => (direction + 2) & 3;

    /// <summary>The game's direction index (<see cref="Bottom"/> ...) of a 2D index offset.</summary>
    internal static int Direction(int offset, int stride) =>
        offset == -stride ? Bottom : offset == -1 ? Left : offset == stride ? Top : offset == 1 ? Right : -1;

    /// <summary>
    /// True when the game lets no water across this face (a one-way limit on either side), the same test as its
    /// FlowLimitCalculator.CanInflowInDirection / CanOutflowInDirection: the game's flow there is exactly 0, and so
    /// is momentum's.
    /// </summary>
    internal static bool DirectionBlocked(int origin, int target, int originFloor, int targetFloor) {
      var limits = LimitedDirections;
      var verticalStride = VerticalStride;
      var length = limits.AsSpan.Length;
      var direction = target - origin;
      var into = target + targetFloor * verticalStride;
      if (into >= 0 && into < length) {
        var limit = limits[into];
        if (limit != 0 && limit != direction) {
          return true;
        }
      }
      var from = origin + originFloor * verticalStride;
      if (from >= 0 && from < length) {
        var limit = limits[from];
        if (limit != 0 && limit != direction && limit != -direction) {
          return true;
        }
      }
      return false;
    }

    /// <summary>
    /// True when the game limits the water's height on the target column between the two levels (floodgates, dams):
    /// those faces follow the game's own dam rules, momentum leaves them alone. Same loop as the game's
    /// FlowLimitCalculator.GetHeightLimit.
    /// </summary>
    internal static bool HeightLimited(int target, int waterBase, int waterHeight) {
      var limits = HeightLimits;
      var verticalStride = VerticalStride;
      var length = limits.AsSpan.Length;
      for (var z = waterBase; z < waterHeight; z++) {
        var i = target + z * verticalStride;
        if (i >= 0 && i < length && limits[i] >= 0f) {
          return true;
        }
      }
      return false;
    }

    /// <summary>
    /// The last step's flows and this tick's water columns, as <see cref="WaterMomentum"/> reads them. Taken once per
    /// face (<see cref="Capture"/>): the shared buffers are loaded once, not on each of the ~30 reads of a trace.
    /// </summary>
    internal readonly struct LastFlows : IFaceFlows {

      private readonly float[] _flows;
      private readonly int[] _steps;
      private readonly int _lastStep;
      private readonly ReadOnlyArray<ReadOnlyWaterColumn> _columns;
      private readonly int _stride;

      /// <summary>How many water columns <see cref="Column"/> knows (0 before the first tick).</summary>
      public readonly int ColumnCount;

      private LastFlows(float[] flows, int[] steps, int lastStep, ReadOnlyArray<ReadOnlyWaterColumn> columns,
                        int columnCount, int stride) {
        _flows = flows;
        _steps = steps;
        _lastStep = lastStep;
        _columns = columns;
        ColumnCount = columnCount;
        _stride = stride;
      }

      /// <summary>The record as it stands (water threads; the buffers only swap between the game's water tasks).</summary>
      public static LastFlows Capture(int stride) {
        var flows = _read;
        var steps = _readStep;
        if (flows.Length != steps.Length) {  // mid-load: read nothing
          flows = Array.Empty<float>();
          steps = Array.Empty<int>();
        }
        // The count first, then the array (written in the other order, see BedFrictionState.Unload).
        var count = BedFrictionState.ColumnCount;
        return new LastFlows(flows, steps, _step - 1, BedFrictionState.Columns, count, stride);
      }

      /// <summary>A column's outflow in one direction last step (≥ 0), or -1 when it wasn't recorded then.</summary>
      public float LastOutflow(int cell, int direction) {
        var i = cell * 4 + direction;
        // An entry counts only if written during the last step; older ones belong to a column the game skipped.
        return (uint) i < (uint) _flows.Length && _steps[i] == _lastStep ? _flows[i] : -1f;
      }

      /// <summary>A base-level water column by its 2D index (check against <see cref="ColumnCount"/> first).</summary>
      public ref readonly ReadOnlyWaterColumn Column(int cell) => ref _columns[cell];

      private float Out(int cell, int direction) {
        var q = LastOutflow(cell, direction);
        return q > 0f ? q : 0f;
      }

      public float FlowX(int cell) => Out(cell, Right) - Out(cell + 1, Left);

      public float FlowY(int cell) => Out(cell, Top) - Out(cell + _stride, Bottom);

      public float Depth(int cell) {
        if (cell < 0 || cell >= ColumnCount) {
          return 0f;
        }
        var depth = _columns[cell].WaterDepth;
        return depth > 0f ? depth : 0f;
      }
    }
  }
}
