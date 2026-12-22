using System;
using System.Diagnostics;
using System.Reflection;
using BeaverCurrents.Patches;
using HarmonyLib;

namespace BeaverCurrents.Diagnostics {
  /// <summary>
  /// How long the game's water takes per tick (both substeps and the water changes after them), for the diagnostic
  /// dump: change "Momentum" or the roughness settings and compare. Wall time from the first substep's
  /// ClearBuffersTask to UpdateWaterChangesTask, so it includes the mod's own work on the water threads. Timed only
  /// while "Diagnostic files" is on.
  /// Both ends are single tasks the game runs one after the other, so _start needs no lock. The totals do: a water
  /// thread adds to them while the dump reads and clears them on the main thread, and without a shared lock a tick
  /// could be counted twice, lost, or have its time and its count land in different dumps.
  /// </summary>
  internal static class WaterStepTimer {

    internal static volatile bool Enabled;
    private const int Capacity = 2048;
    private static long[] _samples = new long[Capacity], _snapshot = new long[Capacity];
    private static long _start;  // the tick's first substep began (Stopwatch ticks); 0 = not timing
    private static readonly object Lock = new();
    private static long _count, _total, _max;  // under Lock

    internal static void Start() {
      if (Enabled && _start == 0) {
        _start = Stopwatch.GetTimestamp();
      }
    }

    internal static void Stop() {
      var start = _start;
      if (start == 0) {
        return;
      }
      _start = 0;
      Record(Stopwatch.GetTimestamp() - start);
    }

    private static void Record(long elapsed) {
      lock (Lock) {
        _samples[_count % Capacity] = elapsed;
        _count++;
        _total += elapsed;
        if (elapsed > _max) {
          _max = elapsed;
        }
      }
    }

    /// <summary>Single main-thread consumer. Totals cover every tick. Percentiles use the last
    /// Capacity ticks if a dump is delayed. Swap under the lock and sort outside it.</summary>
    internal static void Take(out long ticks, out float meanMs, out float maxMs,
                              out float medianMs, out float p95Ms, out int samples) {
      long total, max;
      lock (Lock) {
        (_samples, _snapshot) = (_snapshot, _samples);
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
      samples = (int) Math.Min(ticks, Capacity);
      medianMs = p95Ms = 0f;
      if (samples > 0) {
        Array.Sort(_snapshot, 0, samples);
        medianMs = (float) ((_snapshot[(samples - 1) / 2] * 0.5 + _snapshot[samples / 2] * 0.5) * toMs);
        p95Ms = (float) (_snapshot[(95 * samples - 1) / 100] * toMs);
      }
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
