using System;
using System.Collections.Generic;

namespace TimberProfiler.Core {
  // One accepted interval. Worker elapsed, wait, and profiler work are separate evidence,
  // not extra pieces to add to main-thread measured self time.
  internal struct FrameEvidence {
    public string CaptureMode;
    public string Incidents;
    public bool BackgroundRunning;
    public int VSync, TargetFps;
    public FrameInterval Interval;
    public double FrameMs, GameMs, KnownModsMs, UnknownMs, WorkerMs, WaitMs, ResidualMs;
    public double RecorderMs, PanelMs, HookEstimateMs;
    public double[] ModMs;
    public string ModMetrics;
    public Stutter Stutter;
    public bool ProfilerWork;
    public bool Focused;
    public int HookCount, HotCount;
    public long Visits, NaturalCycles, ForcedCycles;
    public float SelectedSpeed, EffectiveSpeed;
    public double ExcludedTotalMs;
  }

  internal sealed class FrameEvidenceSummary {
    public readonly List<string> CoverageEvents = new List<string>();
    private int _lastCoverage = -1;
    public long Frames, NegativeResidualFrames, ProfilerWorkFrames, UnfocusedFrames;
    public double GameMs, KnownModsMs, UnknownMs, WorkerMs, WaitMs, ResidualMs;
    public double RecorderMs, PanelMs, HookEstimateMs;
    public void Add(in FrameEvidence frame) {
      Frames++;
      GameMs += frame.GameMs;
      KnownModsMs += frame.KnownModsMs;
      UnknownMs += frame.UnknownMs;
      WorkerMs += frame.WorkerMs;
      WaitMs += frame.WaitMs;
      ResidualMs += frame.ResidualMs;
      RecorderMs += frame.RecorderMs;
      PanelMs += frame.PanelMs;
      HookEstimateMs += frame.HookEstimateMs;
      if (frame.ResidualMs < 0) NegativeResidualFrames++;
      if (frame.ProfilerWork) ProfilerWorkFrames++;
      if (!frame.Focused) UnfocusedFrames++;
      if (_lastCoverage >= 0 && frame.Interval.CoverageVersion != _lastCoverage)
        CoverageEvents.Add("frame " + frame.Interval.FrameId + ": coverage " + _lastCoverage + " → "
            + frame.Interval.CoverageVersion + ", " + frame.HookCount + " hooks, " + frame.HotCount + " hot");
      _lastCoverage = frame.Interval.CoverageVersion;
    }
  }
}
