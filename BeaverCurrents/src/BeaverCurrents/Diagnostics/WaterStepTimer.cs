using System.Diagnostics;
using System.Reflection;
using BeaverCurrents.Patches;
using HarmonyLib;

namespace BeaverCurrents.Diagnostics {
  /// <summary>
  /// How long the game's water takes per tick (both substeps and the water changes after them), for the diagnostic
  /// dump: change "Momentum" or the roughness settings and compare. Wall time from the first substep's
  /// ClearBuffersTask to UpdateWaterChangesTask, so it includes the mod's own work on the water threads. Timed only
  /// while "Diagnostic files" is on (<see cref="OutflowPatch.Diagnostics"/>).
  /// Both ends are single tasks the game runs one after the other, so _start needs no lock. The totals do: a water
  /// thread adds to them while the dump reads and clears them on the main thread, and without a shared lock a tick
  /// could be counted twice, lost, or have its time and its count land in different dumps.
  /// </summary>
  internal static class WaterStepTimer {

    private static long _start;  // the tick's first substep began (Stopwatch ticks); 0 = not timing
    private static readonly object Lock = new();
    private static long _count, _total, _max;  // under Lock

    internal static void Start() {
      if (OutflowPatch.Diagnostics && _start == 0) {
        _start = Stopwatch.GetTimestamp();
      }
    }

    internal static void Stop() {
      var start = _start;
      if (start == 0) {
        return;
      }
      _start = 0;
      var elapsed = Stopwatch.GetTimestamp() - start;
      lock (Lock) {
        _count++;
        _total += elapsed;
        if (elapsed > _max) {
          _max = elapsed;
        }
      }
    }

    /// <summary>Water ticks timed since the last call, their mean and longest (ms); starts counting afresh.</summary>
    internal static void Take(out long ticks, out float meanMs, out float maxMs) {
      long total, max;
      lock (Lock) {
        ticks = _count;
        total = _total;
        max = _max;
        _count = 0;
        _total = 0;
        _max = 0;
      }
      var toMs = 1000.0 / Stopwatch.Frequency;
      meanMs = ticks > 0 ? (float) (total * toMs / ticks) : 0f;
      maxMs = (float) (max * toMs);
    }
  }

  [HarmonyPatch]
  internal static class WaterStepStartPatch {

    private static readonly MethodBase Target = PatchTarget.Find(
        "Timberborn.WaterSystem.ClearBuffersTask", "Run", "the dump won't time the water");

    private static bool Prepare() => Target != null;

    private static MethodBase TargetMethod() => Target;

    private static void Prefix() => WaterStepTimer.Start();
  }

  [HarmonyPatch]
  internal static class WaterStepEndPatch {

    private static readonly MethodBase Target = PatchTarget.Find(
        "Timberborn.WaterSystem.UpdateWaterChangesTask", "Run", "the dump won't time the water");

    private static bool Prepare() => Target != null;

    private static MethodBase TargetMethod() => Target;

    private static void Postfix() => WaterStepTimer.Stop();
  }
}
