using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace TimberProfiler.Core {
  internal enum TimingEvidenceStatus { Pending, HeuristicMatch, Unavailable, Unmatched }
  internal readonly struct StutterMethod {
    public readonly string Name;
    public readonly string Source;
    public readonly double Ms;

    public StutterMethod(string name, string source, double ms) {
      Name = name;
      Source = source;
      Ms = ms;
    }
  }

  /// <summary>What was measured in one stutter frame, and the cause read from it.</summary>
  internal sealed class Stutter {
    public long Frame;
    /// <summary>Seconds into the recording.</summary>
    public double Seconds;
    public double FrameMs;
    public int Ticks;
    /// <summary>Garbage collections that finished in the frame.</summary>
    public int Collections;
    /// <summary>Managed memory allocated in the frame (Unity's counter; -1 when unavailable).</summary>
    public double AllocatedKiB = -1;
    /// <summary>Main thread waiting for the parallel (worker) part of the game tick.</summary>
    public double WaitMs;
    public bool ExactWait;
    /// <summary>Timed main-thread self time in the frame, the wait included.</summary>
    public double MeasuredMs;
    public bool MethodTimingAvailable = true;
    /// <summary>The profiler hooked or unhooked methods, or timed a burst, in the frame.</summary>
    public bool ProfilerWork;
    public string WorkDetail;
    public StutterMethod[] Top = Array.Empty<StutterMethod>();
    /// <summary>Unity's frame timings for this frame, once read (a few frames later); -1 until then.</summary>
    public double GpuMs = -1, CpuMainMs = -1, PresentWaitMs = -1;
    public string Cause = "";
    public string Detail = "";
    public string Incidents = "", Context = "";
    public string Confidence => TimingStatus == TimingEvidenceStatus.HeuristicMatch
        ? "observed clues; Unity link heuristic; cause unproven" : "observed clues; cause unproven";
    public TimingEvidenceStatus TimingStatus = TimingEvidenceStatus.Unavailable;

    public double UnmeasuredMs => Math.Max(0, FrameMs - MeasuredMs);
    public bool TimingResolved => GpuMs >= 0 || CpuMainMs >= 0;
  }

  /// <summary>
  /// Builds a provisional summary label; Facts preserves concurrent clues and their confidence separately.
  /// </summary>
  internal static class StutterCauses {
    public const string Profiler = "Profiler's own work";
    public const string Gc = "Garbage collection";
    public const string Catchup = "Several singleton visits";
    public const string Wait = "Parallel wait clue";
    public const string Gpu = "GPU timing clue";
    public const string Outside = "Outside timed code";
    public const string FrameOnly = "Unattributed (frame only)";

    public static void Classify(Stutter s) {
      var top = s.Top.Length > 0 ? s.Top[0] : default;
      var topMs = s.Top.Length > 0 ? top.Ms : 0;
      var unmeasured = s.UnmeasuredMs;
      var gpuBound = s.GpuMs > 0 && s.GpuMs >= 0.8 * s.FrameMs && s.GpuMs > s.CpuMainMs;
      if (s.ProfilerWork) {
        s.Cause = Profiler;
        s.Detail = (s.WorkDetail ?? "hooking or unhooking methods") + (topMs > 0 ? " · top " + top.Name + " " + Ms(topMs) + " ms" : "");
      } else if (s.Collections > 0) {
        s.Cause = Gc;
        s.Detail = (s.Collections > 1 ? s.Collections + " collections observed" : "1 collection observed")
            + (topMs >= 0.3 * s.FrameMs ? "; top coincident scope " + top.Name : "")
            + (s.AllocatedKiB >= 0 ? " · " + Kib(s.AllocatedKiB) + " allocated" : "");
      } else if (gpuBound) {
        s.Cause = Gpu;
        s.Detail = "GPU " + Ms(s.GpuMs) + " ms, main thread " + Ms(s.CpuMainMs) + " ms";
      } else if (!s.MethodTimingAvailable) {
        s.Cause = FrameOnly;
        s.Detail = "Method timing disabled; frame and passive diagnostics only";
      } else if (s.WaitMs > 0 && s.WaitMs >= topMs && s.WaitMs >= unmeasured) {
        s.Cause = Wait;
        s.Detail = (s.ExactWait ? "Parallelizer.Wait" : "FinishParallelTick envelope (includes bookkeeping)")
            + " · " + Ms(s.WaitMs) + " ms";
      } else if (topMs > 0 && topMs >= unmeasured) {
        if (s.Ticks >= 2) {
          s.Cause = Catchup;
          s.Detail = s.Ticks + " singleton visits · " + top.Name + " " + Ms(topMs) + " ms";
        } else {
          s.Cause = top.Name;
          s.Detail = top.Source + " · " + Ms(topMs) + " ms";
        }
      } else {
        s.Cause = s.Ticks >= 2 ? Catchup : Outside;
        s.Detail = (s.Ticks >= 2 ? s.Ticks + " singleton visits · " : "")
            + Ms(unmeasured) + " ms not in timed methods (rendering, engine or untimed code)";
      }
    }

    /// <summary>Everything measured in the frame, in one line.</summary>
    public static string Facts(Stutter s) {
      var parts = new List<string> {
        s.Ticks + (s.Ticks == 1 ? " singleton visit" : " singleton visits"),
        "GC " + s.Collections,
        "Unity timing " + s.TimingStatus.ToString().ToLowerInvariant()
      };
      if (s.MethodTimingAvailable) {
        parts.Insert(2, "timed " + Ms(s.MeasuredMs - s.WaitMs) + " ms");
        parts.Insert(3, (s.ExactWait ? "exact wait " : "wait envelope ") + Ms(s.WaitMs) + " ms");
        parts.Insert(4, "not timed " + Ms(s.UnmeasuredMs) + " ms");
      } else parts.Insert(2, "method timing off");
      if (s.AllocatedKiB >= 0) parts.Add("allocated " + Kib(s.AllocatedKiB));
      if (s.CpuMainMs >= 0) parts.Add("main thread " + Ms(s.CpuMainMs) + " ms");
      if (s.GpuMs >= 0) parts.Add("GPU " + Ms(s.GpuMs) + " ms");
      if (s.PresentWaitMs > 0.5) parts.Add("present wait " + Ms(s.PresentWaitMs) + " ms");
      if (s.ProfilerWork) parts.Add("profiler patched methods");
      if (!string.IsNullOrEmpty(s.Incidents)) parts.Add("overlapping incidents: " + s.Incidents);
      if (!string.IsNullOrEmpty(s.Context)) parts.Add("boundary context: " + s.Context);
      parts.Add(s.Confidence);
      var text = string.Join(" · ", parts);
      if (s.Top.Length > 0)
        text += " · top: " + string.Join(", ", s.Top.Select(m => m.Name + " " + Ms(m.Ms) + " ms"));
      return text;
    }

    internal static string Ms(double ms) => ms.ToString(ms >= 10 ? "F0" : "F1", CultureInfo.InvariantCulture);

    private static string Kib(double kib) => kib >= 1024
        ? (kib / 1024).ToString("F1", CultureInfo.InvariantCulture) + " MiB"
        : kib.ToString("F0", CultureInfo.InvariantCulture) + " KiB";
  }

  /// <summary>Recent stutters with their causes, and how often each cause was seen over the recording.</summary>
  internal sealed class StutterLog {
    private const int Kept = 2000;
    private readonly List<Stutter> _stutters = new List<Stutter>();
    private readonly Dictionary<string, int> _counts = new Dictionary<string, int>(StringComparer.Ordinal);
    private readonly Dictionary<string, double> _ms = new Dictionary<string, double>(StringComparer.Ordinal);
    public int Total { get; private set; }

    public void Add(Stutter stutter) {
      StutterCauses.Classify(stutter);
      Count(stutter, +1);
      _stutters.Add(stutter);
      if (_stutters.Count > Kept) _stutters.RemoveAt(0);
      Total++;
    }

    /// <summary>Recounts a stutter whose cause changed (Unity's frame timings arrive a few frames late).</summary>
    public void Reclassify(Stutter stutter) {
      Count(stutter, -1);
      StutterCauses.Classify(stutter);
      Count(stutter, +1);
    }

    public Stutter[] Recent(int maximum) =>
        _stutters.Skip(Math.Max(0, _stutters.Count - maximum)).Reverse().ToArray();

    public Stutter Find(long frame) {
      for (var i = _stutters.Count - 1; i >= 0; i--) if (_stutters[i].Frame == frame) return _stutters[i];
      return null;
    }

    /// <summary>Causes, most frequent first: name, count, total ms of those stutters.</summary>
    public (string Cause, int Count, double Ms)[] Causes() => _counts
        .Where(pair => pair.Value > 0)
        .OrderByDescending(pair => pair.Value).ThenByDescending(pair => _ms[pair.Key])
        .Select(pair => (pair.Key, pair.Value, _ms[pair.Key])).ToArray();

    private void Count(Stutter stutter, int sign) {
      _counts.TryGetValue(stutter.Cause, out var count);
      _ms.TryGetValue(stutter.Cause, out var ms);
      _counts[stutter.Cause] = count + sign;
      _ms[stutter.Cause] = ms + sign * stutter.FrameMs;
    }
  }
}
