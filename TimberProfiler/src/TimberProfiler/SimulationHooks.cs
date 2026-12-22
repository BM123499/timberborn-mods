using System;
using System.Diagnostics;
using System.Reflection;
using System.Threading;
using HarmonyLib;
using Timberborn.TickSystem;
using TimberProfiler.Core;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace TimberProfiler {
  // Three low-frequency boundaries. These counts describe bucket progress, not worker completion.
  internal static class SimulationHooks {
    private const string HarmonyId = "TimberProfiler.Simulation";
    private static readonly FieldInfo BucketField = AccessTools.Field(typeof(Ticker), "_tickableBucketService");
    private static FieldInfo _cursorField;
    private static PropertyInfo _totalProperty;
    private static SimulationProgress _progress = new SimulationProgress();
    private static int _collecting;
    internal static bool Active { get; private set; }

    private struct State {
      internal SimulationProgress Progress;
      internal long Started;
      internal int Cursor, Total, Requested;
    }

    internal static void Install() {
      Uninstall();
      var bucketType = AccessTools.TypeByName("Timberborn.TickSystem.TickableBucketService");
      if (bucketType == null || BucketField == null) return;
      _cursorField = AccessTools.Field(bucketType, "_nextBucketIndex");
      _totalProperty = AccessTools.Property(bucketType, "TotalNumberOfBuckets");
      if (_cursorField == null || _totalProperty == null) return;
      var harmony = new Harmony(HarmonyId);
      try {
        harmony.Patch(AccessTools.Method(typeof(Ticker), nameof(Ticker.Update)),
            prefix: new HarmonyMethod(AccessTools.Method(typeof(SimulationHooks), nameof(UpdatePrefix))),
            finalizer: new HarmonyMethod(AccessTools.Method(typeof(SimulationHooks), nameof(UpdateFinalizer))));
        harmony.Patch(AccessTools.Method(bucketType, "TickBuckets"),
            prefix: new HarmonyMethod(AccessTools.Method(typeof(SimulationHooks), nameof(BatchPrefix))),
            finalizer: new HarmonyMethod(AccessTools.Method(typeof(SimulationHooks), nameof(BatchFinalizer))));
        harmony.Patch(AccessTools.Method(typeof(Ticker), nameof(Ticker.TickOnce)),
            prefix: new HarmonyMethod(AccessTools.Method(typeof(SimulationHooks), nameof(ForcedPrefix))),
            finalizer: new HarmonyMethod(AccessTools.Method(typeof(SimulationHooks), nameof(ForcedFinalizer))));
        harmony.Patch(AccessTools.Method(typeof(Ticker), nameof(Ticker.FinishFullTick)),
            prefix: new HarmonyMethod(AccessTools.Method(typeof(SimulationHooks), nameof(ForcedPrefix))),
            finalizer: new HarmonyMethod(AccessTools.Method(typeof(SimulationHooks), nameof(ForcedFinalizer))));
        Active = true;
        Reset();
      } catch (Exception e) {
        Volatile.Write(ref _collecting, 0);
        try { harmony.UnpatchAll(HarmonyId); } catch { }
        Active = false;
        Debug.LogWarning("[TimberProfiler] Simulation boundaries unavailable: " + e.Message);
      }
    }

    internal static void Reset() {
      Volatile.Write(ref _collecting, 0);
      Volatile.Write(ref _progress, new SimulationProgress());
      if (Active) Volatile.Write(ref _collecting, 1);
    }

    internal static void Retire() => Volatile.Write(ref _collecting, 0);

    internal static void Uninstall() {
      Retire();
      if (!Active) return;
      new Harmony(HarmonyId).UnpatchAll(HarmonyId);
      Active = false;
    }

    internal static void CopyTo(SimulationProgress target) => Volatile.Read(ref _progress).CopyInto(target);

    private static object Bucket(Ticker ticker) => BucketField?.GetValue(ticker);
    private static int Cursor(object bucket) => bucket == null ? -1 : (int)_cursorField.GetValue(bucket);
    private static int Total(object bucket) => bucket == null ? 0 : (int)_totalProperty.GetValue(bucket);
    private static SimulationProgress Current() => Volatile.Read(ref _collecting) == 0
        ? null : Volatile.Read(ref _progress);

    private static void UpdatePrefix(out State __state) {
      var progress = Current();
      __state = new State { Progress = progress, Started = progress == null ? 0 : Stopwatch.GetTimestamp() };
    }
    private static Exception UpdateFinalizer(Exception __exception, State __state, float deltaTimeInSeconds) {
      if (__state.Progress != null && Volatile.Read(ref _collecting) != 0) {
        __state.Progress.UpdateCalls++;
        __state.Progress.ScaledInputSeconds += deltaTimeInSeconds;
        __state.Progress.UpdateTimeTicks += Stopwatch.GetTimestamp() - __state.Started;
      }
      return __exception;
    }

    private static void BatchPrefix(object __instance, int numberOfBucketsToTick, out State __state) {
      var progress = Current();
      __state = new State { Progress = progress, Requested = numberOfBucketsToTick,
          Cursor = progress == null ? -1 : Cursor(__instance),
          Total = progress == null ? 0 : Total(__instance) };
    }
    private static Exception BatchFinalizer(Exception __exception, object __instance, State __state) {
      if (__state.Progress != null && Volatile.Read(ref _collecting) != 0)
        __state.Progress.NaturalBatch(__state.Requested, __state.Cursor, Cursor(__instance),
            __state.Total, __exception == null);
      return __exception;
    }

    private static void ForcedPrefix(Ticker __instance, out State __state) {
      var progress = Current();
      var bucket = progress == null ? null : Bucket(__instance);
      __state = new State { Progress = progress, Cursor = progress == null ? -1 : Cursor(bucket),
          Total = progress == null ? 0 : Total(bucket) };
    }
    private static Exception ForcedFinalizer(Exception __exception, Ticker __instance,
        MethodBase __originalMethod, State __state) {
      if (__state.Progress != null && Volatile.Read(ref _collecting) != 0)
        __state.Progress.Forced(__state.Cursor, Cursor(Bucket(__instance)), __state.Total,
            __originalMethod.Name == nameof(Ticker.TickOnce), __exception == null);
      return __exception;
    }
  }
}
