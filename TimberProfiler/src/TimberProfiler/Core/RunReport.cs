using System;
using System.Globalization;
using System.Linq;
using System.Text;

namespace TimberProfiler.Core {
  // The test project compiles Core alone; runtime assignments live in Recorder.
#pragma warning disable CS0649
  internal sealed class RunReport {
    public double ActiveSeconds, ExcludedSeconds;
    public double AcceptedSeconds, PartialStartMs, PartialEndMs, ExcludedIntervalMs;
    public long SessionId, RequestedBuckets, NormalBuckets, NaturalCycles, ForcedBuckets, ForcedCycles;
    public long PartialStartVisits, PartialEndVisits, ExcludedVisits;
    public long NormalSingletonBuckets, NormalEntityBuckets, ForcedSingletonBuckets, ForcedEntityBuckets;
    public long TickOnceCalls, FinishFullTickCalls, FailedBatches;
    public long TickerUpdates, TickerUpdateTicks;
    public double ScaledInputSeconds;
    public int ExcludedIntervals, CoverageChanges;
    public bool FrameOnly, PhaseMode, PhaseWorkers, SimulationProgressAvailable;
    public ReportPhase[] Phases = Array.Empty<ReportPhase>();
    public int ScreenWidth, ScreenHeight, VSyncCount, TargetFrameRate;
    public FrameEvidenceSummary Evidence = new FrameEvidenceSummary();
    public string CsvError;
    public double CsvQueueMs;
    public double CsvWriterMs;
    public int CapMinutes, HotMethodLimit, CachedHotCount, HookFailures;
    public bool CsvEnabled, ComponentHooks, PatchHooks;
    public long TicksRecorded, TicksInFrames, ObservedCalls;
    public double HookCostMs;
    /// <summary>The profiler's own main-thread cost, ms/frame (stopwatch at its entry points; hooks estimated).</summary>
    public double OwnRecorderMs, OwnPanelMs, OwnHooksMs;
    public FrameSummary Frames;
    public SlowFrame[] SlowestFrames = Array.Empty<SlowFrame>();
    /// <summary>The recorded stutters (most recent kept), for the causes and the slowest frames' details.</summary>
    public StutterLog Stutters;
    public string[] EnabledMods = Array.Empty<string>();
    public string[] OwnershipEvidence = Array.Empty<string>();
    public string IncidentCoverage = "unavailable";
    public int DroppedIncidents;
    public ReportDiagnostics Diagnostics = new ReportDiagnostics();
    public ReportSource[] Sources = Array.Empty<ReportSource>();
    public ReportModMetric[] ModMetrics = Array.Empty<ReportModMetric>();
    public ReportMethod[] TimedMethods = Array.Empty<ReportMethod>();
    public ReportMethod[] WorkerMethods = Array.Empty<ReportMethod>();
    public ReportMethod[] UnmeasurablePatches = Array.Empty<ReportMethod>();
    public string[] HotMethodNames = Array.Empty<string>();
    public int Bursts, CallerHooks;
    public double InstallMs;
    public bool SampleHot;
    public string[] CallersNotFound = Array.Empty<string>();
    public string[] InitialHookCounts = Array.Empty<string>();
    public string DeepMod;
    public int DeepCandidates, DeepHookLimit, DeepHooked, DeepLimitSkipped, DeepShortSkipped;
    public string[] DeepSkipped = Array.Empty<string>();
    public string[] DeepUncalled = Array.Empty<string>();
  }

  internal sealed class ReportDiagnostics {
    public int Day, Beavers, Bots, FrameSamples, GpuSamples, Gc0, Gc1, Gc2, SampledBeavers;
    public float Speed;
    public float EffectiveSpeed;
    public bool FrameTimingAvailable, GpuTimingAvailable, AllocationAvailable, GameTimersEnabled;
    public double CpuFrameMs, CpuMainMs, CpuRenderMs, CpuPresentWaitMs, GpuFrameMs;
    public double ParallelTickMs, ParallelWaitMsPerFrame, AllocationMiBPerSecond;
    public long WaterMeshMs = -1, WaterTexturesMs = -1;
    public long MonoUsedBytes, MonoHeapBytes, TotalAllocatedBytes;
    public string[] Activities = Array.Empty<string>();
    public ReportTimer[] GameTimers = Array.Empty<ReportTimer>();
  }

  internal readonly struct ReportTimer {
    public readonly string Context, Name;
    public readonly long Milliseconds;
    public ReportTimer(string context, string name, long milliseconds) {
      Context = context; Name = name; Milliseconds = milliseconds;
    }
  }

  internal sealed class ReportSource {
    public string Name;
    public long MainSelfTicks, WorkerSelfTicks, PatchSelfTicks;
    public int HotMethods;
    public ReportMethod[] TopMethods = Array.Empty<ReportMethod>();
    public string[] UnmeasuredMethods = Array.Empty<string>();
  }
  internal sealed class ReportModMetric {
    public string Source, Name, Kind, Unit;
    public double Total, Latest, Maximum;
    public long Calls;
  }

  internal sealed class ReportMethod {
    public string Source, Kind, Name, PatchTargets;
    public long MainSelfTicks, WorkerSelfTicks, Calls;
    /// <summary>The slowest single call's own time (0 when unknown).</summary>
    public long WorstTicks;
    public bool TooHot, IsPatchCode;
  }

  internal static class RunReportWriter {
#pragma warning restore CS0649
    private static string N(double value, string format = "F3") =>
        value.ToString(format, CultureInfo.InvariantCulture);
    private static string Ms(long ticks, long frequency) => N(ticks * 1000.0 / frequency);

    public static string Write(RunReport report, long stopwatchFrequency) {
      var b = new StringBuilder();
      var f = report.Frames;
      var d = report.Diagnostics;
      b.AppendLine("TIMBER PROFILER");
      b.AppendLine("Report schema: " + FrameCsv.SchemaVersion);
      b.AppendLine("Recording options: cap " + report.CapMinutes + " min; frame CSV "
          + OnOff(report.CsvEnabled) + "; component hooks " + OnOff(report.ComponentHooks)
          + "; patch hooks " + OnOff(report.PatchHooks) + "; hot method limit "
          + report.HotMethodLimit + " calls/frame");
      b.AppendLine("Capture mode: " + (report.FrameOnly ? "frame only (no method detours)"
          : report.PhaseMode ? (report.PhaseWorkers ? "phases (experimental; workers on)"
              : "phases (experimental; workers off)") : "methods"));
      b.AppendLine("Capture conditions at stop: " + report.ScreenWidth + "x" + report.ScreenHeight
          + "; vSync " + report.VSyncCount + "; target FPS " + report.TargetFrameRate);
      if (report.CsvError != null) b.AppendLine("Frame CSV unavailable: " + report.CsvError);
      if (report.DeepMod != null) {
        b.AppendLine("DEEP RECORDING: " + report.DeepMod + "; frame times and method costs may be inflated by extra probes.");
        b.AppendLine("  Initial extra method hooks: " + report.DeepHooked + " / " + report.DeepHookLimit
            + " cap; " + report.DeepCandidates + " candidates; "
            + report.DeepLimitSkipped + " skipped by cap");
        if (report.DeepShortSkipped > 0)
          b.AppendLine("  " + report.DeepShortSkipped + " short methods without loops not hooked: their time is in their callers'.");
        b.AppendLine("  Ordinary methods, lambdas, and job code are included when managed and hookable.");
        b.AppendLine("  Skipped or failed examples:");
        foreach (var item in report.DeepSkipped.Take(30)) b.AppendLine("    " + item);
        b.AppendLine("  Hooked but uncalled examples (could be unused, inlined, or Burst/native):");
        foreach (var item in report.DeepUncalled.Take(30)) b.AppendLine("    " + item);
      }
      b.AppendLine("Recorded duration: " + N(report.ActiveSeconds, "F1")
          + " s (unfocused pauses excluded)");
      b.AppendLine("Accepted frame duration: " + N(report.AcceptedSeconds, "F3") + " s; session " + report.SessionId);
      b.AppendLine("Excluded intervals: " + report.ExcludedIntervals + " (" + N(report.ExcludedIntervalMs)
          + " ms); partial start " + N(report.PartialStartMs) + " ms; trailing "
          + N(report.PartialEndMs) + " ms; coverage changes " + report.CoverageChanges);
      b.AppendLine("Visits outside accepted frames: partial start " + report.PartialStartVisits
          + "; excluded " + report.ExcludedVisits + "; trailing " + report.PartialEndVisits);
      if (report.ExcludedSeconds > 0)
        b.AppendLine("Unfocused pause excluded: " + N(report.ExcludedSeconds, "F1") + " s");
      b.AppendLine("CONTEXT");
      b.AppendLine("  Day " + d.Day + "; speed " + N(d.Speed, "F1") + "x; "
          + d.Beavers + " beavers; " + d.Bots + " bots");
      b.AppendLine("  Effective Unity time scale at stop: " + N(d.EffectiveSpeed, "F2") + "x");
      b.AppendLine("  Enabled mods:");
      foreach (var mod in report.EnabledMods) b.AppendLine("    " + mod);
      b.AppendLine("FRAME AND SIMULATION TOTALS");
      b.AppendLine("  Frames: " + f.Count + "; average " + N(f.AverageMs) + " ms");
      b.AppendLine("  Singleton visits in accepted frames: " + report.TicksInFrames
          + (report.CsvEnabled && f.Count > 0 ? " (matches final CSV cumulative_singleton_visits)" : ""));
      b.AppendLine("  Singleton visits recorded: " + report.TicksRecorded + "; outside accepted frames: "
          + Math.Max(0, report.TicksRecorded - report.TicksInFrames));
      b.AppendLine("  Actual singleton visits/s: " + N(report.AcceptedSeconds <= 0 ? 0
          : report.TicksInFrames / report.AcceptedSeconds, "F2"));
      if (report.Evidence.Frames > 0) {
        var e = report.Evidence;
        b.AppendLine("FRAME EVIDENCE (accepted intervals; ms/frame, measured main-thread self time is partial)");
        b.AppendLine("  Game " + N(e.GameMs / e.Frames) + "; known mods " + N(e.KnownModsMs / e.Frames)
            + "; unknown measured " + N(e.UnknownMs / e.Frames) + "; residual "
            + N(e.ResidualMs / e.Frames) + " (signed, includes untimed/native/pacing and alignment error)");
        b.AppendLine("  Worker elapsed " + N(e.WorkerMs / e.Frames)
            + " (overlaps frames); parallel wait subset " + N(e.WaitMs / e.Frames)
            + "; recorder " + N(e.RecorderMs / e.Frames) + "; panel "
            + N(e.PanelMs / e.Frames) + "; hook estimate " + N(e.HookEstimateMs / e.Frames));
        b.AppendLine("  Negative residual frames " + e.NegativeResidualFrames
            + "; profiler patch/work frames " + e.ProfilerWorkFrames
            + "; accepted unfocused frames " + e.UnfocusedFrames
            + "; CSV queue enqueue total " + N(report.CsvQueueMs)
            + " ms; background CSV writes " + N(report.CsvWriterMs) + " ms");
        b.AppendLine(report.PhaseMode
            ? "  Exact Parallelizer.Wait is a subset of shared phase time. Phase scopes include profiler callbacks."
            : "  Parallel wait uses the FinishParallelTick envelope, including bookkeeping. Hook estimates can overlap timed methods.");
        if (report.FrameOnly) b.AppendLine("  Frame-only capture has no method timing; residual is the full frame, not a diagnosis of untimed code.");
        foreach (var change in e.CoverageEvents.Take(100)) b.AppendLine("  Coverage change: " + change);
      }
      if (report.SimulationProgressAvailable) {
        b.AppendLine("  Natural completed bucket cycles: " + report.NaturalCycles + "; forced completions: "
            + report.ForcedCycles + " (TickOnce " + report.TickOnceCalls + ", FinishFullTick "
            + report.FinishFullTickCalls + ")");
        b.AppendLine("  Requested normal buckets " + report.RequestedBuckets + "; completed normal buckets "
            + report.NormalBuckets + " (singleton " + report.NormalSingletonBuckets + ", entity "
            + report.NormalEntityBuckets + "); forced buckets " + report.ForcedBuckets
            + " (singleton " + report.ForcedSingletonBuckets + ", entity " + report.ForcedEntityBuckets + ")"
            + "; failed or mismatched batches " + report.FailedBatches);
        b.AppendLine("  Ticker.Update calls " + report.TickerUpdates + "; scaled input "
            + N(report.ScaledInputSeconds, "F3") + " s; update envelope "
            + Ms(report.TickerUpdateTicks, stopwatchFrequency) + " ms wall elapsed");
      } else b.AppendLine("  Completed bucket cycles: unavailable in frame-only capture or if boundary hooks failed");
      if (report.PhaseMode) {
        b.AppendLine("SHARED PHASES (accepted intervals; exclusive elapsed, game + mods)");
        b.AppendLine("  Timing boundaries installed: " + report.Phases.Length + "/" + (report.PhaseWorkers ? 7 : 6) + "; simulation progress boundaries: "
            + (report.SimulationProgressAvailable ? "4" : "unavailable"));
        b.AppendLine("  No per-mod attribution. Nested phase time is subtracted; worker elapsed overlaps main-thread work.");
        b.AppendLine("  Covers singleton update/late-update and normal simulation dispatch, not every Unity callback or synchronous task.");
        b.AppendLine("  Main-thread phases are split at recorder boundaries, including active nested scopes. Worker elapsed is charged at completion.");
        b.AppendLine(report.PhaseWorkers ? "  Worker batch timing enabled: observes every scheduler batch; observer cost requires a paired control."
            : "  Worker batch timing disabled: no ExecuteTask hook; worker elapsed is unavailable, not zero workload.");
        foreach (var phase in report.Phases) b.AppendLine("  " + phase.Name
            + " | main " + N(phase.MainMs / Math.Max(1, report.Frames.Count))
            + " ms/frame | worker " + N(phase.WorkerMs / Math.Max(1, report.Frames.Count))
            + " ms/frame | calls " + phase.Calls);
      }
      b.AppendLine("FRAME DISTRIBUTION");
      b.AppendLine("  p50 " + N(f.P50Ms) + " ms | p95 " + N(f.P95Ms)
          + " ms | p99 " + N(f.P99Ms) + " ms | max " + N(f.MaxMs) + " ms");
      b.AppendLine("  1% low " + N(f.OnePercentLowFps, "F1") + " FPS; stutters " + f.Stutters);
      b.AppendLine("SLOWEST FRAMES");
      foreach (var frame in report.SlowestFrames) {
        var stutter = report.Stutters?.Find(frame.Frame);
        b.AppendLine("  #" + frame.Frame + " | " + N(frame.Milliseconds)
            + " ms | " + frame.Ticks + " singleton visits | "
            + (stutter != null ? stutter.Cause + ": " + stutter.Detail
                : frame.Ticks > 1 ? "multiple singleton visits in this frame" : "cause not resolved per frame"));
        if (stutter != null) b.AppendLine("      " + StutterCauses.Facts(stutter));
      }
      if (report.Stutters != null && report.Stutters.Total > 0) {
        b.AppendLine("STUTTER SUMMARY CLUES (" + report.Stutters.Total + " stutters; provisional label per frame)");
        foreach (var (cause, count, ms) in report.Stutters.Causes())
          b.AppendLine("  " + cause + ": " + count + " (" + N(ms / count, "F1") + " ms average)");
        b.AppendLine("  Read from each stutter frame: garbage collections, singleton visits, main-thread wait for workers,");
        b.AppendLine("  each timed method's main-thread self time, Unity's CPU/GPU frame timings, profiler patching.");
      }
      b.AppendLine("STUTTER CLUES (run averages)");
      b.AppendLine("  " + (d.GpuTimingAvailable ? "GPU " + N(d.GpuFrameMs)
          + " ms; CPU " + N(d.CpuFrameMs) + " ms" : "GPU timing unavailable"));
      b.AppendLine("  Parallel tick main-thread wait " + N(d.ParallelWaitMsPerFrame) + " ms/frame");
      b.AppendLine("  GC collections gen 0/1/2: " + d.Gc0 + "/" + d.Gc1 + "/" + d.Gc2);
      b.AppendLine("SYSTEM DIAGNOSTICS (sampled counters; separate from method self time)");
      b.AppendLine("  Water latest cached mesh/texture timings: "
          + (d.WaterMeshMs < 0 ? "unavailable" : d.WaterMeshMs + " / " + d.WaterTexturesMs + " ms")
          + " (whole milliseconds; publication age unknown, may be stale; not a frame average)");
      b.AppendLine("  Unity CPU frame: " + (d.FrameTimingAvailable
          ? N(d.CpuFrameMs) + " ms; main active " + N(d.CpuMainMs)
              + " ms; render thread " + N(d.CpuRenderMs) + " ms; present wait "
              + N(d.CpuPresentWaitMs) + " ms (" + d.FrameSamples + " samples)" : "unavailable"));
      b.AppendLine("  Unity GPU frame: " + (d.GpuTimingAvailable
          ? N(d.GpuFrameMs) + " ms (" + d.GpuSamples + " samples)" : "unavailable"));
      b.AppendLine("  Latest parallel tick duration: " + N(d.ParallelTickMs) + " ms");
      b.AppendLine("  Memory: managed used " + N(d.MonoUsedBytes / 1048576.0, "F1")
          + " MiB; heap " + N(d.MonoHeapBytes / 1048576.0, "F1")
          + " MiB; total allocated " + N(d.TotalAllocatedBytes / 1048576.0, "F1") + " MiB");
      b.AppendLine("  GC allocation rate: " + (d.AllocationAvailable
          ? N(d.AllocationMiBPerSecond, "F2") + " MiB/s" : "unavailable"));
      b.AppendLine("COLONY ACTIVITY (snapshot; not time spent)");
      b.AppendLine("  " + d.SampledBeavers + " beavers and bots counted (all of them, a few frames before the report)");
      foreach (var activity in d.Activities) b.AppendLine("  " + activity);
      b.AppendLine("BUILT-IN GAME TIMERS (whole milliseconds; read by differences, never reset)");
      if (!d.GameTimersEnabled) b.AppendLine("  Unavailable; launch with -metrics and enable the Mod Setting.");
      foreach (var timer in d.GameTimers)
        b.AppendLine("  " + timer.Context + " / " + timer.Name + ": " + timer.Milliseconds + " ms");
      b.AppendLine("INITIAL HOOK CANDIDATES (" + report.CachedHotCount + " cached hot methods skipped)");
      foreach (var count in report.InitialHookCounts) b.AppendLine("  " + count);
      b.AppendLine("PER SOURCE (observed self time; partial coverage)");
      foreach (var source in report.Sources.OrderByDescending(s => s.MainSelfTicks)) {
        b.AppendLine("  " + source.Name + ": " + Ms(source.MainSelfTicks, stopwatchFrequency)
            + " ms main self total; " + N(f.Count == 0 ? 0
                : source.MainSelfTicks * 1000.0 / stopwatchFrequency / f.Count)
            + " ms/frame; patch code " + Ms(source.PatchSelfTicks, stopwatchFrequency)
            + " ms; worker elapsed " + Ms(source.WorkerSelfTicks, stopwatchFrequency)
            + " ms; " + source.HotMethods + " hot methods unmeasured");
        foreach (var name in source.UnmeasuredMethods) b.AppendLine("    UNMEASURED " + name);
        foreach (var method in source.TopMethods) WriteMethod(b, method, stopwatchFrequency, "    ");
      }
      b.AppendLine("MOD-REPORTED METRICS (worker elapsed time can overlap frames)");
      foreach (var metric in report.ModMetrics.OrderBy(m => m.Source).ThenBy(m => m.Name))
        b.AppendLine("  " + metric.Source + " | " + metric.Name + " | " + metric.Kind
            + " | " + N(metric.Kind == "value" ? metric.Latest : metric.Total)
            + " " + metric.Unit + " | " + metric.Calls + " samples | max " + N(metric.Maximum));
      b.AppendLine("TIMED METHODS (top 100 by observed elapsed self time)");
      foreach (var method in report.TimedMethods) WriteMethod(b, method, stopwatchFrequency, "  ");
      b.AppendLine("BACKGROUND THREADS (elapsed self time; do not add to frame time)");
      foreach (var method in report.WorkerMethods.Where(m => m.WorkerSelfTicks > 0)
          .OrderByDescending(m => m.WorkerSelfTicks).Take(20))
        b.AppendLine("  " + method.Source + " | " + method.Name + " | "
            + Ms(method.WorkerSelfTicks, stopwatchFrequency) + " ms worker self");
      b.AppendLine("PATCH HOOKS WITH NO OBSERVED CALLS");
      foreach (var method in report.UnmeasurablePatches) WriteMethod(b, method, stopwatchFrequency, "  ");
      b.AppendLine("Hook failures: " + report.HookFailures);
      b.AppendLine("Hook installation: " + N(report.InstallMs) + " ms; burst sampling " + (report.SampleHot ? "on" : "off"));
      b.AppendLine("HOOK OVERHEAD (calibration estimate; not subtracted)");
      if (report.SimulationProgressAvailable)
        b.AppendLine("  Excludes simulation and incident observer hook costs; compare capture modes to measure their effect.");
      b.AppendLine("  " + N(report.HookCostMs, "F6") + " ms/call; " + report.ObservedCalls
          + " observed calls; roughly " + N(report.HookCostMs * report.ObservedCalls, "F1") + " ms");
      b.AppendLine("PROFILER OWN COST (main thread, ms/frame; recorder/panel measured directly; may overlap phase scopes)");
      b.AppendLine("  Recorder " + N(report.OwnRecorderMs) + "; panel " + N(report.OwnPanelMs)
          + "; hooks on main-thread calls ≈" + N(report.OwnHooksMs) + " (partly inside the timed methods' times)");
      b.AppendLine("TOO HOT TO TIME (over " + report.HotMethodLimit + " calls/frame)");
      b.AppendLine("  " + report.CachedHotCount + " skipped from the previous recording's cache");
      foreach (var name in report.HotMethodNames) b.AppendLine("  " + name);
      if (report.SampleHot || report.Bursts > 0) b.AppendLine("  Estimates come from bursts: each too-hot method in turn timed again for one game tick, every 5 seconds ("
          + report.Bursts + " bursts). Hook time inside a call is taken off; still approximate.");
      b.AppendLine("  Their callers are timed instead (" + report.CallerHooks + " caller hooks, kind Caller): a caller's own time"
          + " includes the too-hot methods it calls.");
      foreach (var name in report.CallersNotFound) b.AppendLine("  No caller found for " + name);
      b.AppendLine("ATTRIBUTION LIMITS");
      b.AppendLine("  Incident annotations: " + report.IncidentCoverage + "; dropped events " + report.DroppedIncidents);
      b.AppendLine("  Stutter labels summarize clues, not proven causes. Incident overlap and heuristic Unity matching do not establish causality.");
      b.AppendLine("  Code ownership matches module name/version/MVID to enabled-mod payloads. It does not identify scheduling origin or content contributors.");
      foreach (var item in report.OwnershipEvidence) b.AppendLine("  Module: " + item);
      b.AppendLine("  Source totals cover measured methods only; do not treat them as total mod cost.");
      b.AppendLine("  Patched game methods remain under Game. Patch code is listed under its source; transpiler time cannot be separated.");
      b.AppendLine("  Hot methods and failed or missing hooks are unmeasured. Inlined, native, and Burst code may be absent.");
      b.AppendLine("  Allocation rate is global; this recording cannot identify allocation sources.");
      b.AppendLine("  Worker elapsed time is separate from frame time and may overlap with main-thread work; it is not CPU utilization.");
      if (report.DeepMod != null)
        b.AppendLine("  Deep recording adds hook overhead; compare frame times using ordinary recordings only.");
      return b.ToString();
    }

    private static void WriteMethod(StringBuilder b, ReportMethod method, long frequency, string indent) {
      b.Append(indent).Append(method.Source).Append(" | ").Append(method.Kind).Append(" | ")
          .Append(method.Name).Append(" | main self ").Append(Ms(method.MainSelfTicks, frequency))
          .Append(" ms | worker self ").Append(Ms(method.WorkerSelfTicks, frequency))
          .Append(" ms | ").Append(method.Calls).Append(" calls");
      if (method.WorstTicks > 0) b.Append(" | worst call ").Append(N(method.WorstTicks * 1000.0 / frequency, "F3")).Append(" ms");
      if (method.TooHot) b.Append(" | partial measurement before hot-method removal");
      if (method.IsPatchCode) b.Append(" | patch code");
      if (!string.IsNullOrEmpty(method.PatchTargets)) b.Append(" | targets: ").Append(method.PatchTargets);
      b.AppendLine();
    }

    private static string OnOff(bool value) => value ? "on" : "off";
  }
}
