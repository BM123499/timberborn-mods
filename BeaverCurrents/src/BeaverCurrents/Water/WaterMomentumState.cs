using System;
using System.Threading;
using BeaverCurrents.Core;
using BeaverCurrents.Settings;
using Timberborn.Common;
using Timberborn.MapEditorTickSystem;
using Timberborn.MapIndexSystem;
using Timberborn.SingletonSystem;
using Timberborn.TickSystem;
using Timberborn.WaterSystem;

namespace BeaverCurrents.Water {
  /// <summary>
  /// What the water threads need for momentum (<see cref="WaterMomentum"/>, applied in
  /// <see cref="Patches.OutflowPatch"/>): the last water step's flows, the setting and the map's sizes.
  ///
  /// <b>The flow record.</b> The game keeps its flows internal, so <see cref="Patches.AcceptedFlowsPatch"/> records
  /// every base-level column's four outflows as the game accepted them (≥ 0), one <see cref="ColumnFlows"/> per 2D
  /// column index. Directions are the game's: bottom (−stride), left (−1), top (+stride), right (+1).
  /// There are two buffers. During a water step the water threads write one and read the other (last step's). At
  /// the start of each step (<see cref="Patches.ClearBuffersPatch"/>, which the game runs alone between its
  /// parallel tasks) they swap and the step number goes up. Each entry carries the step that wrote it, so a column
  /// the game skipped last step (no water) reads as unrecorded rather than with older flows. Each call writes only
  /// its own column: no locks.
  ///
  /// <b>The face cache.</b> The game asks for a face's flow from both sides (A→B, then B→A, maybe on two threads).
  /// The upstream trace and the mixing of a face don't depend on the side, so the first caller stores them with
  /// the step (<see cref="StoreFace"/>) and the second reuses them (<see cref="TryFace"/>). The values are written
  /// before the step that publishes them (Volatile.Write / Volatile.Read). Two threads racing both compute the same
  /// values from the same read-only inputs, so whichever write wins is right.
  /// </summary>
  [MapEditorTickable] // the editor ticks only singletons marked so
  public class WaterMomentumState : ILoadableSingleton, ITickableSingleton, IUnloadableSingleton {

    public const int Bottom = 0, Left = 1, Top = 2, Right = 3;

    /// <summary>A column's accepted outflows (m³/s per metre, ≥ 0) and the water step that recorded them.</summary>
    internal struct ColumnFlows {
      public int Step;
      public float Bottom, Left, Top, Right;

      public readonly float Get(int direction) =>
          direction == WaterMomentumState.Bottom ? Bottom
          : direction == WaterMomentumState.Left ? Left
          : direction == WaterMomentumState.Top ? Top : Right;
    }

    /// <summary>A face's upstream trace and mixing (signed along +x / +y), and the water step they belong to.</summary>
    private struct FaceMomentum {
      public int Step;
      public float Carried, Mixing;
    }

    /// <summary>Water momentum (0 = off, 1 = real, scaled by <see cref="WaterMomentum.GravityShare"/>; up to 3).</summary>
    public static volatile float Strength;

    /// <summary>"Realistic spillways" (Core/Weir): edges limit their flow, which needs the flow record too.</summary>
    public static volatile bool Spillways;

    /// <summary>Record the accepted flows even with momentum off (the contamination overlay reads them).</summary>
    public static volatile bool RecordForOverlay;

    /// <summary>The water step (s), from the game's outflow task.</summary>
    public static volatile float DeltaTime;

    /// <summary>The 2D column stride (cells per map row, margins included), 0 outside a game.</summary>
    public static volatile int Stride;

    /// <summary>The game's height limits (floodgates, dams) by 3D cell index.</summary>
    public static ReadOnlyArray<float> HeightLimits;

    /// <summary>
    /// The game's one-way limits (sluices, valves) by 3D cell index: 0 = free, else the only 2D index offset the water
    /// may take there.
    /// </summary>
    public static ReadOnlyArray<int> LimitedDirections;

    /// <summary>The 3D stride: a cell's index one block higher is index + VerticalStride.</summary>
    public static volatile int VerticalStride;

    /// <summary>
    /// The game's OutflowBalancingScaler: the face flow it carries over is its accepted outflow less this share of
    /// the accepted flow back (from WaterParametersUpdateTask; the game's spec value 0.8 until then).
    /// </summary>
    public static volatile float BalancingScaler = 0.8f;

    /// <summary>The water step being run (bumped when the buffers swap); entries written in it carry this number.</summary>
    public static int Step => _step;

    private static volatile ColumnFlows[] _write = Array.Empty<ColumnFlows>(), _read = Array.Empty<ColumnFlows>();
    private static volatile FaceMomentum[] _facesX = Array.Empty<FaceMomentum>(), _facesY = Array.Empty<FaceMomentum>();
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
      var size = _mapIndexService.MaxIndex;
      _read = new ColumnFlows[size];
      _write = new ColumnFlows[size];
      _facesX = new FaceMomentum[size];
      _facesY = new FaceMomentum[size];
      // New entries carry step 0: start past it, so nothing reads as recorded before the first real step.
      Interlocked.Exchange(ref _step, 2);
      VerticalStride = _mapIndexService.VerticalStride;
      Stride = _mapIndexService.Stride;
      Tick();
    }

    public void Tick() {
      HeightLimits = _flowLimiterService.HeightLimits;
      LimitedDirections = _flowLimiterService.LimitedDirections;
      Strength = _settings.WaterMomentum;
      Spillways = _settings.RealisticSpillwaysOn;
    }

    // The arrays are kept on unload: a water step still running never sees a missing one.
    public void Unload() {
      Strength = 0f;
      Spillways = false;
      Stride = 0;
    }

    /// <summary>Start of a water step (alone between the game's water tasks): what was written becomes what is read.</summary>
    internal static void NextStep() {
      var read = _read;
      _read = _write;
      _write = read;
      Interlocked.Increment(ref _step);
    }

    /// <summary>Records a base-level column's four accepted outflows this step (water threads).</summary>
    internal static void Record(int cell, float bottom, float left, float top, float right) {
      var write = _write;
      if ((uint) cell >= (uint) write.Length) {
        return;
      }
      ref var entry = ref write[cell];
      entry.Bottom = bottom > 0f ? bottom : 0f;
      entry.Left = left > 0f ? left : 0f;
      entry.Top = top > 0f ? top : 0f;
      entry.Right = right > 0f ? right : 0f;
      entry.Step = _step;
    }

    /// <summary>
    /// A face's trace and mixing stored this step by the call from its other side (<paramref name="low"/>: the
    /// face's low cell; <paramref name="step"/>: <see cref="LastFlows.Step"/>); false when not there yet.
    /// </summary>
    internal static bool TryFace(bool alongX, int low, int step, out float carried, out float mixing) {
      var faces = alongX ? _facesX : _facesY;
      if ((uint) low < (uint) faces.Length) {
        ref var face = ref faces[low];
        if (Volatile.Read(ref face.Step) == step) {
          carried = face.Carried;
          mixing = face.Mixing;
          return true;
        }
      }
      carried = 0f;
      mixing = 0f;
      return false;
    }

    /// <summary>Stores a face's trace and mixing for the call from its other side (values first, then the step).</summary>
    internal static void StoreFace(bool alongX, int low, int step, float carried, float mixing) {
      var faces = alongX ? _facesX : _facesY;
      if ((uint) low < (uint) faces.Length) {
        ref var face = ref faces[low];
        face.Carried = carried;
        face.Mixing = mixing;
        Volatile.Write(ref face.Step, step);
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
    internal static bool HeightLimited(int target, int waterBase, int waterHeight) =>
        HeightLimit(target, waterBase, waterHeight) >= 0f;

    /// <summary>The first such limit: the top of the gate or dam above the target column's floor (m), else -1.</summary>
    internal static float HeightLimit(int target, int waterBase, int waterHeight) {
      var limits = HeightLimits;
      var verticalStride = VerticalStride;
      var length = limits.AsSpan.Length;
      for (var z = waterBase; z < waterHeight; z++) {
        var i = target + z * verticalStride;
        if (i >= 0 && i < length && limits[i] >= 0f) {
          return limits[i];
        }
      }
      return -1f;
    }

    /// <summary>
    /// The last step's flows and this tick's water columns, as <see cref="WaterMomentum"/> reads them. Taken once per
    /// face (<see cref="Capture"/>): the shared fields are loaded once, not on each of the ~30 reads of a trace.
    /// </summary>
    internal readonly struct LastFlows : IFaceFlows {

      private readonly ColumnFlows[] _flows;
      private readonly int _lastStep;
      private readonly ReadOnlyArray<ReadOnlyWaterColumn> _columns;
      private readonly int _stride;

      /// <summary>How many water columns <see cref="Column"/> knows (0 before the first tick).</summary>
      public readonly int ColumnCount;

      private LastFlows(ColumnFlows[] flows, int lastStep, ReadOnlyArray<ReadOnlyWaterColumn> columns,
                        int columnCount, int stride) {
        _flows = flows;
        _lastStep = lastStep;
        _columns = columns;
        ColumnCount = columnCount;
        _stride = stride;
      }

      /// <summary>The record as it stands (water threads; the buffers only swap between the game's water tasks).</summary>
      public static LastFlows Capture(int stride) {
        // The count first, then the array (FrictionState publishes them the other way round).
        var count = FrictionState.ColumnCount;
        return new LastFlows(_read, _step - 1, FrictionState.Columns, count, stride);
      }

      /// <summary>The water step being run (the one this record is read in).</summary>
      public int Step => _lastStep + 1;

      /// <summary>A column's outflow in one direction last step (≥ 0), or -1 when it wasn't recorded then.</summary>
      public float LastOutflow(int cell, int direction) {
        if ((uint) cell >= (uint) _flows.Length) {
          return -1f;
        }
        ref readonly var entry = ref _flows[cell];
        return entry.Step == _lastStep ? entry.Get(direction) : -1f;
      }

      /// <summary>A base-level water column by its 2D index (check against <see cref="ColumnCount"/> first).</summary>
      public ref readonly ReadOnlyWaterColumn Column(int cell) => ref _columns[cell];

      private float Out(int cell, int direction) {
        var q = LastOutflow(cell, direction);
        return q > 0f ? q : 0f;
      }

      public float FlowX(int cell) => Out(cell, Right) - Out(cell + 1, Left);

      public float FlowY(int cell) => Out(cell, Top) - Out(cell + _stride, Bottom);

      public float MixingDepth(int cell, int neighbour, int next) {
        if (neighbour < 0 || neighbour + next >= ColumnCount || cell < 0 || cell + next >= ColumnCount) {
          return 0f;
        }
        ref readonly var a = ref _columns[cell];
        ref readonly var b = ref _columns[cell + next];
        ref readonly var c = ref _columns[neighbour];
        ref readonly var d = ref _columns[neighbour + next];
        if (a.Floor != b.Floor || c.Floor != d.Floor || a.Overflow > 0f || b.Overflow > 0f
            || c.Overflow > 0f || d.Overflow > 0f
            || a.WaterDepth < WaterMomentum.MinCellDepth || b.WaterDepth < WaterMomentum.MinCellDepth
            || c.WaterDepth < WaterMomentum.MinCellDepth || d.WaterDepth < WaterMomentum.MinCellDepth) {
          return 0f;
        }
        return WaterMomentum.SharedWaterDepth(a.Floor, Math.Min(Surface(in a), Surface(in b)),
                                              c.Floor, Math.Min(Surface(in c), Surface(in d)));
      }

      private static float Surface(in ReadOnlyWaterColumn c) => Math.Min(c.Ceiling, c.Floor + c.WaterDepth);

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
