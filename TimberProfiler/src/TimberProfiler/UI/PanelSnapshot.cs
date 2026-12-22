using System;
using System.Diagnostics;
using System.Linq;
using TimberProfiler.Core;

namespace TimberProfiler {
  internal sealed class MethodDescriptor {
    public readonly string Source;
    public readonly string Name;
    public readonly string FullName;
    public readonly string Key;
    public readonly string Category;
    public readonly string Subcategory;
    public readonly string Kind;
    public readonly string PatchTargets;
    public readonly string Includes;
    public readonly string CalledBy;

    public MethodDescriptor(Probes.Slot slot, string calledBy) {
      var method = slot.Method;
      var source = slot.Source;
      var name = method.DeclaringType.Name + "." + method.Name;
      var fullName = method.DeclaringType.FullName + "." + method.Name;
      Source = source;
      Name = name;
      FullName = fullName;
      Key = method.Module.ModuleVersionId.ToString("N") + ":" + method.MetadataToken.ToString("X8");
      Category = CategoryFor(source, fullName);
      Subcategory = SubcategoryFor(source, fullName);
      Kind = slot.MethodKind.ToString();
      PatchTargets = slot.PatchedMethods == null ? "—" : string.Join(", ", slot.PatchedMethods
          .Take(2).Select(target => target.DeclaringType?.Name + "." + target.Name));
      Includes = slot.Includes == null || slot.Includes.Count == 0 ? null
          : string.Join(", ", slot.Includes.Select(ShortName));
      CalledBy = calledBy;
    }

    internal static string ShortName(string fullName) {
      var method = fullName.LastIndexOf('.');
      var type = method <= 0 ? -1 : fullName.LastIndexOf('.', method - 1);
      return type < 0 ? fullName : fullName.Substring(type + 1);
    }

    private static string CategoryFor(string source, string name) {
      if (source != "Game") return "Mod systems";
      if (name.IndexOf("Beaver", StringComparison.OrdinalIgnoreCase) >= 0
          || name.IndexOf("Animator", StringComparison.OrdinalIgnoreCase) >= 0
          || name.IndexOf("Walker", StringComparison.OrdinalIgnoreCase) >= 0) return "Beavers";
      if (name.IndexOf("Water", StringComparison.OrdinalIgnoreCase) >= 0
          || name.IndexOf("Soil", StringComparison.OrdinalIgnoreCase) >= 0) return "Water and soil";
      if (name.IndexOf("Sound", StringComparison.OrdinalIgnoreCase) >= 0
          || name.IndexOf("Camera", StringComparison.OrdinalIgnoreCase) >= 0) return "Sound and camera";
      if (name.IndexOf("Panel", StringComparison.OrdinalIgnoreCase) >= 0
          || name.IndexOf("UISystem", StringComparison.OrdinalIgnoreCase) >= 0
          || name.IndexOf("Input", StringComparison.OrdinalIgnoreCase) >= 0) return "Interface";
      return "Game systems";
    }

    private static string SubcategoryFor(string source, string name) {
      if (source != "Game") return name.IndexOf("Visual", StringComparison.OrdinalIgnoreCase) >= 0
          ? source + " · Visuals" : source;
      if (name.IndexOf("Move", StringComparison.OrdinalIgnoreCase) >= 0
          || name.IndexOf("Walk", StringComparison.OrdinalIgnoreCase) >= 0) return "Movement";
      if (name.IndexOf("Animat", StringComparison.OrdinalIgnoreCase) >= 0) return "Animation";
      if (name.IndexOf("Behav", StringComparison.OrdinalIgnoreCase) >= 0) return "Behavior";
      return "Other";
    }
  }

  internal readonly struct MethodReading {
    public readonly double MsPerFrame;
    public readonly long Calls;
    public readonly bool Unmeasured;
    public readonly bool Patch;
    public readonly double WorkerMs;
    /// <summary>The slowest single call's own time, ms (0 for a too-hot method).</summary>
    public readonly double WorstMs;
    /// <summary>Measured time on worker threads, per frame.</summary>
    public readonly double WorkerMsPerFrame;
    /// <summary>A too-hot method with an estimate from bursts (the Est* values).</summary>
    public readonly bool Estimated;
    public readonly double EstMainMs, EstWorkerMs, EstMsPerCall, EstCallsPerFrame;
    public readonly int Bursts;
    private readonly MethodDescriptor _method;
    public string Source => _method.Source;
    public string Name => _method.Name;
    public string FullName => _method.FullName;
    public string Key => _method?.Key;
    public string Category => _method.Category;
    public string Subcategory => _method.Subcategory;
    public string Kind => _method.Kind;
    public string PatchTargets => _method.PatchTargets;
    public string Includes => _method.Includes;
    public string CalledBy => _method.CalledBy;

    public MethodReading(Probes.Slot slot, long frames, LiveHistory.Reading reading, MethodDescriptor method) {
      _method = method;
      var msPerFrame = slot.TooHot ? 0
          : reading.Main * 1000.0 / Stopwatch.Frequency / Math.Max(1, frames);
      var calls = reading.Calls;
      MsPerFrame = msPerFrame;
      Calls = calls;
      Unmeasured = slot.TooHot;
      Patch = slot.IsPatchCode || slot.MethodKind == Probes.Kind.PatchedMethod;
      WorkerMs = reading.Worker * 1000.0 / Stopwatch.Frequency;
      WorkerMsPerFrame = slot.TooHot ? 0 : WorkerMs / Math.Max(1, frames);
      WorstMs = slot.TooHot ? 0 : reading.Peak * 1000.0 / Stopwatch.Frequency;
      var estimate = default(Probes.Estimate);
      Estimated = slot.TooHot && Probes.TryEstimate(slot, out estimate);
      EstMainMs = Estimated ? estimate.MainMsPerFrame : 0;
      EstWorkerMs = Estimated ? estimate.WorkerMsPerFrame : 0;
      EstMsPerCall = Estimated ? estimate.MsPerCall : 0;
      EstCallsPerFrame = Estimated ? estimate.CallsPerFrame : 0;
      Bursts = Estimated ? estimate.Bursts : 0;
    }
  }

  internal sealed class PanelSnapshot {
    /// <summary>Measuring (live or recording).</summary>
    public bool Recording;
    public bool PhaseMode;
    public string IncidentCoverage;
    public string[] OwnershipEvidence = Array.Empty<string>();
    public bool PhaseWorkers;
    public ReportPhase[] Phases = Array.Empty<ReportPhase>();
    public long SessionFrames;
    /// <summary>The session is a recording that writes a report.</summary>
    public bool Saving;
    public bool FrameOnly;
    public string DeepMod;
    public bool Starting;
    public string Status = "Ready";
    public string LastReportName;
    public double Fps;
    public double RecentMs;
    public double P50Ms;
    public double P99Ms;
    public double LowFps;
    public double TicksPerSecond;
    public long FramesRecorded;
    public bool SustainedSlow => Recording && FramesRecorded >= 30 && P50Ms >= 33.3;
    public long TicksRecorded;
    public bool SimulationProgressAvailable;
    public long NaturalCycles, ForcedCycles, RequestedBuckets;
    public float EffectiveSpeed;
    public double AverageFrameMs;
    public int Stutters;
    /// <summary>The commonest cause among the stutters of the recent frames (null when none).</summary>
    public string RecentStutterCause;
    public int StutterTotal;
    public Stutter[] RecentStutters = Array.Empty<Stutter>();
    public (string Cause, int Count, double Ms)[] StutterCauses = Array.Empty<(string, int, double)>();
    public int HotMethods, HotMethodLimit;
    public double ParallelWaitMsPerFrame;
    public DiagnosticsSnapshot Diagnostics = new DiagnosticsSnapshot();
    public float[] Frames = Array.Empty<float>();
    public ModReading[] Mods = Array.Empty<ModReading>();
    public MethodReading[] Methods = Array.Empty<MethodReading>();
    public ModMetric[] ModMetrics = Array.Empty<ModMetric>();
  }

}
