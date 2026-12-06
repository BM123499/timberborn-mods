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
  /// The game's stored flows are internal, so the outflow patch records every outflow of a base-level column it
  /// returns (the final value, ≥ 0), by 2D column index x 4 directions like the game (bottom −stride, left −1, top
  /// +stride, right +1). Two buffers: one written during a water step, the other read; they swap at the start of
  /// each step (<see cref="Patches.ClearBuffersPatch"/>). Each entry carries the step that wrote it, so a column the
  /// game skipped (no water) reads as 0. Each call writes only its own entries: no locks, no shared counters.
  /// </summary>
  public class WaterMomentumState : ILoadableSingleton, ITickableSingleton, IUnloadableSingleton {

    public const int Bottom = 0, Left = 1, Top = 2, Right = 3;

    /// <summary>Water momentum (0 = off, 1 = real, scaled by <see cref="WaterMomentum.GravityShare"/>; up to 3).</summary>
    public static volatile float Strength;

    /// <summary>The water step (s), from the game's outflow task.</summary>
    public static volatile float DeltaTime;

    /// <summary>The 2D column stride (cells per map row, margins included), 0 outside a game.</summary>
    public static volatile int Stride;

    /// <summary>The game's height limits (floodgates, dams) by 3D cell index, and the 3D stride.</summary>
    public static ReadOnlyArray<float> HeightLimits;
    public static volatile int VerticalStride;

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

    /// <summary>Records a base-level column's outflow in one direction this step (water threads).</summary>
    internal static void Record(int cell, int direction, float outflow) {
      var write = _write;
      var writeStep = _writeStep;
      var i = cell * 4 + direction;
      if ((uint) i < (uint) write.Length && write.Length == writeStep.Length) {
        write[i] = outflow > 0f ? outflow : 0f;
        writeStep[i] = _step;
      }
    }

    /// <summary>A column's outflow in one direction last step, or -1 when it wasn't recorded then.</summary>
    internal static float LastOutflow(int cell, int direction) => Read(cell * 4 + direction, -1f);

    /// <summary>The game's direction index (<see cref="Bottom"/> ...) of a 2D index offset.</summary>
    internal static int Direction(int offset, int stride) =>
        offset == -stride ? Bottom : offset == -1 ? Left : offset == stride ? Top : offset == 1 ? Right : -1;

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

    private static float Read(int i, float missing) {
      var read = _read;
      var readStep = _readStep;
      if ((uint) i >= (uint) read.Length || read.Length != readStep.Length) {
        return missing;
      }
      return readStep[i] == _step - 1 ? read[i] : missing;
    }

    /// <summary>The last step's flows and this tick's depths, as <see cref="WaterMomentum"/> reads them.</summary>
    internal readonly struct LastFlows : IFaceFlows {

      private readonly int _stride;

      public LastFlows(int stride) => _stride = stride;

      private static float Out(int cell, int direction) {
        var q = Read(cell * 4 + direction, 0f);
        return q > 0f ? q : 0f;
      }

      public float FlowX(int cell) => Out(cell, Right) - Out(cell + 1, Left);

      public float FlowY(int cell) => Out(cell, Top) - Out(cell + _stride, Bottom);

      public float Depth(int cell) {
        var count = BedFrictionState.ColumnCount;
        if (cell < 0 || cell >= count) {
          return 0f;
        }
        var depth = BedFrictionState.Columns[cell].WaterDepth;
        return depth > 0f ? depth : 0f;
      }
    }
  }
}
