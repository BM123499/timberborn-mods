using System;
using System.Diagnostics;
using System.Threading;
using HarmonyLib;
using TimberProfiler.Core;
using UnityEngine;

namespace TimberProfiler {
  // Observes two infrequent managed boundaries; never requests a save or screenshot.
  internal static class IncidentHooks {
    private const string Id = "TimberProfiler.Incidents";
    private static IncidentLedger _ledger;
    private static int _mainThread;
    internal static int Count { get; private set; }
    internal static string Status { get; private set; } = "disabled";
    internal static int Dropped => _ledger?.Dropped ?? 0;
    private struct State { internal IncidentLedger Ledger; internal IncidentSpan Span; }

    internal static void Start(bool enabled) {
      _ledger?.Retire();
      if (!enabled) { Uninstall(); _ledger = null; Status = "disabled (no incident hooks)"; return; }
      _ledger = new IncidentLedger();
      _mainThread = Thread.CurrentThread.ManagedThreadId;
      if (Count > 0) return;
      var missing = "";
      void Patch(string typeName, string method, string prefix) {
        try {
          var type = AccessTools.TypeByName(typeName);
          var target = type == null ? null : AccessTools.Method(type, method);
          if (target == null) throw new MissingMethodException(typeName, method);
          new Harmony(Id).Patch(target,
              prefix: new HarmonyMethod(AccessTools.Method(typeof(IncidentHooks), prefix)),
              finalizer: new HarmonyMethod(AccessTools.Method(typeof(IncidentHooks), nameof(Finish))));
          Count++;
        } catch (Exception e) {
          missing += " " + method + " unavailable (" + e.GetType().Name + ")";
          UnityEngine.Debug.LogWarning("[TimberProfiler] Incident boundary unavailable: " + typeName + "." + method + ": " + e.Message);
        }
      }
      Patch("Timberborn.GameSaveRuntimeSystem.GameSaver", "Save", nameof(Save));
      Patch("Timberborn.ScreenCapturing.ScreenshotService", "CaptureScreenshot", nameof(Screenshot));
      Status = Count + "/2 managed incident hooks; native/OS screenshot completion unobserved." + missing;
    }
    private static State Begin(string kind) {
      if (_ledger == null || Thread.CurrentThread.ManagedThreadId != _mainThread) return default;
      return new State { Ledger = _ledger, Span = _ledger.Begin(kind, Stopwatch.GetTimestamp()) };
    }
    private static void Save(out State __state) => __state = Begin("Save (includes forced simulation)");
    private static void Screenshot(bool upscale, out State __state) => __state = Begin(
        upscale ? "Upscaled screenshot request (native completion unobserved)" : "Screenshot request (native completion unobserved)");
    private static Exception Finish(Exception __exception, State __state) {
      __state.Ledger?.End(__state.Span, Stopwatch.GetTimestamp(), __exception != null);
      return __exception;
    }
    internal static string ReadWindow(long start, long end) => _ledger?.ReadWindow(start, end) ?? "";
    internal static void Retire() => _ledger?.Retire();
    internal static void Uninstall() {
      Retire();
      if (Count == 0) return;
      new Harmony(Id).UnpatchAll(Id);
      Count = 0;
    }
  }
}
