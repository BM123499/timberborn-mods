using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using TimberProfiler.Core;
using TimberProfiler.Settings;
using Timberborn.Modding;
using Timberborn.SingletonSystem;
using Timberborn.TickSystem;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace TimberProfiler {
  internal readonly struct ModReading {
    public readonly string Name;
    public readonly double MainMsPerFrame;
    public readonly int HotMethods;

    public ModReading(string name, double mainMsPerFrame, int hotMethods) {
      Name = name;
      MainMsPerFrame = mainMsPerFrame;
      HotMethods = hotMethods;
    }
  }

  public sealed class Recorder : ILoadableSingleton, IUnloadableSingleton, ITickableSingleton,
      IUpdatableSingleton, ILateUpdatableSingleton {
    private readonly ISingletonRepository _singletons;
    private readonly ModRepository _mods;
    private readonly RecordingSection _recordingSettings;
    private readonly GameDiagnostics _diagnostics;
    private HotMethodCache _hotCache;
    private bool _writeCsv;
    private int _capSeconds;
    private int _hotMethodLimit;
    private bool _probeComponents;
    private bool _probePatches;
    private ITickableSingletonService _tickService;
    private long _start;
    private long _last;
    private readonly FocusTracker _focus = new FocusTracker(Stopwatch.Frequency);
    private GameObject _focusWatcher;
    private long _ticks;
    private long _frames;
    private long _lastFrameTicks;
    private FrameHistory _history = new FrameHistory();
    private bool _pendingStart;
    private bool _pendingStop;
    private bool _checkAutoStart;
    private readonly StringBuilder _csv = new StringBuilder();
    private readonly List<ModColumn> _modColumns = new List<ModColumn>();
    private sealed class ModColumn {
      public string Name;
      public string CsvName;
      public Probes.Slot[] Slots;
      public long LastMainTicks;
    }
    public static Recorder Instance { get; private set; }
    public bool IsRecording { get; private set; }
    public bool IsStarting => _pendingStart;
    public bool IsStopping => _pendingStop;
    public long Frames => _frames;
    public long TicksRecorded => _ticks;
    public double AverageFrameMs => _history.AverageMs;
    public double ElapsedSeconds => IsRecording ? ActiveSeconds(Stopwatch.GetTimestamp()) : 0;
    public double TicksPerSecond => ElapsedSeconds <= 0 ? 0 : _ticks / ElapsedSeconds;
    internal FrameSummary CurrentFrames => _history.Summarize();
    internal FrameSummary RecentFrameSummary => _history.SummarizeRecent(300);
    internal float[] RecentFrames(int maximum) => _history.Recent(maximum);
    internal DiagnosticsSnapshot ReadDiagnostics() => _diagnostics.Snapshot();
    internal double ParallelWaitMsPerFrame => _frames == 0 ? 0
        : Ms(Probes.Slots.Where(slot => slot.MethodKind == Probes.Kind.ParallelTickWait)
            .Sum(slot => slot.MainSelfTicks)) / _frames;
    internal ModReading[] ReadSources() {
      var readings = _modColumns.Select(mod => ReadSource(mod.Name, mod.Slots)).ToList();
      readings.Add(ReadSource("Game", Probes.Slots.Where(slot => slot.Source == "Game")));
      return readings.OrderByDescending(source => source.MainMsPerFrame).ToArray();
    }

    private ModReading ReadSource(string name, IEnumerable<Probes.Slot> slots) {
      long ticks = 0;
      var hot = 0;
      foreach (var slot in slots) {
        if (slot.TooHot) hot++;
        else ticks += slot.MainSelfTicks;
      }
      return new ModReading(name, _frames == 0 ? 0 : Ms(ticks) / _frames, hot);
    }
    public string LastReportPath { get; private set; }

    public Recorder(ISingletonRepository singletons, ModRepository mods, RecordingSection recordingSettings,
        GameDiagnostics diagnostics) {
      _singletons = singletons;
      _mods = mods;
      _recordingSettings = recordingSettings;
      _diagnostics = diagnostics;
    }

    public void Load() {
      Instance = this;
      _checkAutoStart = true;
      _focusWatcher = new GameObject("TimberProfilerFocusWatcher");
      _focusWatcher.AddComponent<ProfilerFocusWatcher>().Recorder = this;
      _tickService = _singletons.GetSingletons<ILoadableSingleton>()
          .OfType<ITickableSingletonService>().FirstOrDefault();
    }

    public void Unload() {
      if (IsRecording) Stop();
      Probes.Uninstall();
      if (_focusWatcher != null) UnityEngine.Object.Destroy(_focusWatcher);
      Instance = null;
    }

    public void Tick() {
      ApplyPending(insideTick: true);
      Probes.RemoveHotMethods(_frames, _hotMethodLimit);
      if (IsRecording) _ticks++;
    }

    public void UpdateSingleton() {
      if (_checkAutoStart) {
        _checkAutoStart = false;
        if (_recordingSettings.AutoRecordOnLoad.Value) {
          _pendingStart = true;
          Debug.Log("[TimberProfiler] Automatic recording queued after game load");
        }
      }
      if (IsRecording) SetFocus(Application.isFocused);
      if (IsRecording && ElapsedSeconds > _capSeconds) _pendingStop = true;
      ApplyPending(insideTick: false);
    }

    public void LateUpdateSingleton() {
      if (!IsRecording) return;
      var now = Stopwatch.GetTimestamp();
      if (_focus.BeforeFrame(now, _last, _ticks - _lastFrameTicks)) {
        _last = now;
        return;
      }
      if (_last == 0) {
        _last = now;
        return;
      }
      var ms = (now - _last) * 1000.0 / Stopwatch.Frequency;
      _last = now;
      var tickDelta = (int)Math.Min(int.MaxValue, _ticks - _lastFrameTicks);
      _lastFrameTicks = _ticks;
      var stutter = _history.Add(ms, tickDelta);
      _frames++;
      _diagnostics.OnFrame(_frames, ms);
      if (_writeCsv) {
        FrameCsv.FramePrefix(_csv, (int)_frames, ms, _ticks, tickDelta, stutter);
        foreach (var mod in _modColumns) {
          long total = 0;
          foreach (var slot in mod.Slots) if (!slot.TooHot) total += slot.MainSelfTicks;
          _csv.Append(',').Append((Math.Max(0, total - mod.LastMainTicks) * 1000.0 / Stopwatch.Frequency)
              .ToString("F4", CultureInfo.InvariantCulture));
          mod.LastMainTicks = total;
        }
        _csv.AppendLine();
      }
    }

    public void Toggle() {
      if (IsRecording) _pendingStop = true;
      else _pendingStart = !_pendingStart;
    }

    internal void SetFocus(bool focused) {
      if (!IsRecording) return;
      if (_focus.SetFocus(focused, Stopwatch.GetTimestamp(), _last, _ticks - _lastFrameTicks)) _last = 0;
    }

    private double ActiveSeconds(long now) {
      return _focus.ActiveTicks(_start, now, _last, _ticks - _lastFrameTicks) / (double)Stopwatch.Frequency;
    }

    private void ApplyPending(bool insideTick) {
      if (!_pendingStart && !_pendingStop) return;
      if (!insideTick && _tickService != null && !_tickService.ParalleTicklIsFinished) return;
      if (_pendingStop) {
        _pendingStop = false;
        Stop();
      } else {
        _pendingStart = false;
        Start();
      }
    }

    private void Start() {
      _ticks = _frames = 0;
      _lastFrameTicks = 0;
      _history = new FrameHistory();
      _modColumns.Clear();
      try {
        _writeCsv = _recordingSettings.WriteCsv.Value;
        _probeComponents = _recordingSettings.ProbeComponents.Value;
        _probePatches = _recordingSettings.ProbePatches.Value;
        _capSeconds = Math.Max(1, _recordingSettings.RecordCapMinutes.Value) * 60;
        _hotMethodLimit = Math.Max(1, _recordingSettings.HotMethodLimit.Value);
        var cacheName = _hotMethodLimit == 2000 ? "hot-methods.txt"
            : "hot-methods-" + _hotMethodLimit + ".txt";
        _hotCache = new HotMethodCache(Path.Combine(Application.persistentDataPath,
            "TimberProfiler", cacheName));
        if (_recordingSettings.RecheckHotMethods.Value) {
          _hotCache.Clear();
          _recordingSettings.RecheckHotMethods.SetValue(false);
          Debug.Log("[TimberProfiler] Saved hot-method exclusions cleared");
        } else {
          _hotCache.Load();
        }
        Probes.Install(_singletons, new SourceMap(_mods), _hotCache,
            _probeComponents, _probePatches);
        _diagnostics.Start(_recordingSettings.ReadGameTimers.Value);
        var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var mod in _mods.EnabledMods) {
          var baseName = "mod_" + new string(mod.DisplayName.ToLowerInvariant()
              .Select(c => char.IsLetterOrDigit(c) ? c : '_').ToArray()).Trim('_') + "_ms";
          var csvName = baseName;
          for (var suffix = 2; !usedNames.Add(csvName); suffix++) csvName = baseName + "_" + suffix;
          _modColumns.Add(new ModColumn {
            Name = mod.DisplayName,
            CsvName = csvName,
            Slots = Probes.Slots.Where(s => s.Source == mod.DisplayName).ToArray()
          });
        }
        _csv.Clear();
        if (_writeCsv) FrameCsv.Header(_csv, _modColumns.Select(mod => mod.CsvName));
        _start = _last = Stopwatch.GetTimestamp();
        _focus.Reset(Application.isFocused, _start);
        IsRecording = true;
        Debug.Log("[TimberProfiler] Recording started, " + (Probes.Slots.Count - Probes.CachedHotCount)
            + " methods hooked, " + Probes.CachedHotCount + " previously hot methods skipped");
      } catch (Exception e) {
        Probes.Uninstall();
        _diagnostics.Stop();
        Debug.LogError("[TimberProfiler] Recording could not start: " + e);
      }
    }

    private void Stop() {
      var stoppedAt = Stopwatch.GetTimestamp();
      var seconds = ActiveSeconds(stoppedAt);
      var excludedSeconds = _focus.ExcludedTicks(stoppedAt, _last, _ticks - _lastFrameTicks)
          / (double)Stopwatch.Frequency;
      IsRecording = false;
      Probes.Uninstall();
      _diagnostics.Stop();
      try { _hotCache.Save(); }
      catch (Exception e) { Debug.LogWarning("[TimberProfiler] Could not save hot-method exclusions: " + e.Message); }
      var report = new StringBuilder();
      report.AppendLine("TIMBER PROFILER");
      report.AppendLine("Recording options: cap " + (_capSeconds / 60) + " min; frame CSV "
          + (_writeCsv ? "on" : "off") + "; component hooks " + (_probeComponents ? "on" : "off")
          + "; patch hooks " + (_probePatches ? "on" : "off")
          + "; hot method limit " + _hotMethodLimit + " calls/frame");
      report.AppendLine("Recorded duration: " + seconds.ToString("F1") + " s (unfocused pauses excluded)");
      if (excludedSeconds > 0) report.AppendLine("Unfocused pause excluded: " + excludedSeconds.ToString("F1") + " s");
      var frameStats = _history.Summarize();
      report.AppendLine("Frames: " + frameStats.Count + ", average: " + frameStats.AverageMs.ToString("F3") + " ms");
      report.AppendLine("Ticks: " + _ticks + ", actual ticks/s: " + (seconds == 0 ? 0 : _ticks / seconds).ToString("F2")
          + ", wall ms/tick: " + (_ticks == 0 ? 0 : seconds * 1000.0 / _ticks).ToString("F2"));
      if (_ticks != _lastFrameTicks)
        report.AppendLine("  Last CSV frame includes " + _lastFrameTicks + " ticks; "
            + (_ticks - _lastFrameTicks) + " additional ticks occurred before recording stopped.");
      report.AppendLine("FRAME DISTRIBUTION");
      report.AppendLine("  p50 " + frameStats.P50Ms.ToString("F3") + " ms | p95 "
          + frameStats.P95Ms.ToString("F3") + " ms | p99 " + frameStats.P99Ms.ToString("F3")
          + " ms | max " + frameStats.MaxMs.ToString("F3") + " ms");
      report.AppendLine("  1% low " + frameStats.OnePercentLowFps.ToString("F1")
          + " FPS (from the mean of the slowest 1% frame times); stutters " + frameStats.Stutters);
      var diagnostics = _diagnostics.Snapshot();
      report.AppendLine("GAME AND SYSTEM DIAGNOSTICS (sampled counters; separate from method self time)");
      report.AppendLine("  Colony: day " + diagnostics.Day + ", " + diagnostics.Beavers + " beavers, "
          + diagnostics.Bots + " bots; speed " + diagnostics.Speed.ToString("F1") + "x");
      report.AppendLine("  Unity frame timing: " + (diagnostics.FrameTimingAvailable
          ? "CPU " + diagnostics.CpuFrameMs.ToString("F3") + " ms, main active "
              + diagnostics.CpuMainMs.ToString("F3") + " ms, render thread "
              + diagnostics.CpuRenderMs.ToString("F3") + " ms, present wait "
              + diagnostics.CpuPresentWaitMs.ToString("F3") + " ms (" + diagnostics.FrameTimingSamples + " samples)"
          : "unavailable in this game build"));
      report.AppendLine("  Unity GPU frame timing: " + (diagnostics.GpuTimingAvailable
          ? diagnostics.GpuFrameMs.ToString("F3") + " ms (" + diagnostics.GpuTimingSamples + " samples)"
          : "unavailable in this game build"));
      report.AppendLine("  Parallel tick: latest game duration " + diagnostics.ParallelTickMs.ToString("F3")
          + " ms; measured main-thread FinishParallelTick wait " + ParallelWaitMsPerFrame.ToString("F3")
          + " ms/frame");
      report.AppendLine("  Memory: managed used " + (diagnostics.MonoUsedBytes / 1048576.0).ToString("F1")
          + " MiB, managed heap " + (diagnostics.MonoHeapBytes / 1048576.0).ToString("F1")
          + " MiB, total allocated memory " + (diagnostics.TotalAllocatedBytes / 1048576.0).ToString("F1")
          + " MiB");
      report.AppendLine("  GC collections during recording: generation 0 " + diagnostics.Gc0
          + ", generation 1 " + diagnostics.Gc1 + ", generation 2 " + diagnostics.Gc2);
      report.AppendLine("  GC allocation rate: " + (diagnostics.AllocationAvailable
          ? diagnostics.AllocationMiBPerSecond.ToString("F2") + " MiB/s (Unity frame counter)"
          : "unavailable in this game build"));
      report.AppendLine("  Beaver activity snapshot: " + diagnostics.SampledBeavers + " sampled (max 64)");
      foreach (var activity in diagnostics.Activities) report.AppendLine("    " + activity);
      report.AppendLine("  Built-in game timers: " + (diagnostics.GameTimersEnabled
          ? "read as changes in whole milliseconds; the game's counters were not reset"
          : "unavailable (launch with -metrics to enable)"));
      foreach (var timer in diagnostics.GameTimers)
        report.AppendLine("    " + timer.Context + " / " + timer.Name + ": "
            + timer.Milliseconds + " ms during recording");
      report.AppendLine("SLOWEST FRAMES");
      foreach (var frame in _history.Slowest(10))
        report.AppendLine("  #" + frame.Frame + " | " + frame.Milliseconds.ToString("F3")
            + " ms | " + frame.Ticks + " ticks");
      report.AppendLine("Enabled mods:");
      foreach (var mod in _mods.EnabledMods) report.AppendLine("  " + mod.DisplayName + " " + mod.Manifest.Version.Full);
      report.AppendLine("INITIAL HOOK CANDIDATES (includes " + Probes.CachedHotCount
          + " previously hot methods skipped before hooking; others may be removed during recording)");
      foreach (var kind in Probes.Slots.GroupBy(s => s.MethodKind).OrderBy(g => g.Key))
        report.AppendLine("  " + kind.Key + ": " + kind.Count() + " methods");
      report.AppendLine("PER MOD (observed self time; hot methods unmeasured after removal; patch code is part of the total)");
      report.AppendLine("  Game methods patched by mods remain under Game; time inside transpilers cannot be separated.");
      report.AppendLine("  Worker CPU time is separate and must not be added to frame time.");
      foreach (var mod in _modColumns.OrderByDescending(m => m.Slots.Where(s => !s.TooHot).Sum(s => s.MainSelfTicks))) {
        var measured = mod.Slots.Where(s => !s.TooHot).ToArray();
        var total = measured.Sum(s => s.MainSelfTicks);
        var worker = measured.Sum(s => Math.Max(0, s.SelfTicks - s.MainSelfTicks));
        var patches = measured.Where(s => s.IsPatchCode).Sum(s => s.MainSelfTicks);
        var hot = mod.Slots.Where(s => s.TooHot).ToArray();
        report.AppendLine("  " + mod.Name + ": " + Ms(total).ToString("F3") + " ms main-thread total, "
            + (_frames == 0 ? 0 : Ms(total) / _frames).ToString("F3") + " ms/frame; patch code "
            + Ms(patches).ToString("F3") + " ms; worker CPU " + Ms(worker).ToString("F3")
            + " ms; " + (hot.Length == 0 ? "no hot methods skipped" : hot.Length + " hot methods unmeasured"));
        foreach (var slot in hot)
          report.AppendLine("    UNMEASURED " + slot.Method.DeclaringType.FullName + "." + slot.Method.Name);
        foreach (var slot in measured.OrderByDescending(s => s.MainSelfTicks).Take(10)) {
          report.AppendLine("    " + slot.MethodKind + " "
              + slot.Method.DeclaringType.FullName + "." + slot.Method.Name + " | "
              + Ms(slot.MainSelfTicks).ToString("F3") + " ms main-thread self | " + slot.Calls + " calls (all threads)");
        }
      }
      report.AppendLine("TIMED METHODS (main/worker CPU time; hot methods have only early, distorted samples)");
      foreach (var slot in Probes.Slots.OrderByDescending(s => s.SelfTicks).Take(100)) {
        report.AppendLine("  " + slot.Source + " | " + slot.MethodKind + " | "
            + slot.Method.DeclaringType.FullName + "." + slot.Method.Name
            + " | main self " + Ms(slot.MainSelfTicks).ToString("F3")
            + " ms | worker self " + Ms(Math.Max(0, slot.SelfTicks - slot.MainSelfTicks)).ToString("F3")
            + " ms | total " + Ms(slot.Ticks).ToString("F3")
            + " ms | " + slot.Calls + " calls");
      }
      report.AppendLine("BACKGROUND THREADS (CPU self time; not added to main frame time)");
      foreach (var slot in Probes.Slots.Where(s => !s.TooHot && s.SelfTicks > s.MainSelfTicks)
          .OrderByDescending(s => s.SelfTicks - s.MainSelfTicks).Take(20))
        report.AppendLine("  " + slot.Source + " | " + slot.Method.DeclaringType.FullName + "." + slot.Method.Name
            + " | " + Ms(slot.SelfTicks - slot.MainSelfTicks).ToString("F3") + " ms worker self");
      report.AppendLine("PATCH HOOKS WITH NO OBSERVED CALLS (may be inlined or conditionally skipped)");
      foreach (var slot in Probes.Slots.Where(Probes.PatchHookNotMeasurable))
        report.AppendLine("  " + slot.Source + " | " + slot.Method.DeclaringType.FullName + "." + slot.Method.Name);
      report.AppendLine("Hook failures: " + Probes.Failures);
      report.AppendLine("HOOK OVERHEAD (calibration estimate; not subtracted from method times)");
      report.AppendLine("  " + Probes.HookCostMs.ToString("F6") + " ms/call; "
          + Probes.Slots.Sum(slot => slot.Calls) + " observed calls; roughly "
          + (Probes.HookCostMs * Probes.Slots.Sum(slot => slot.Calls)).ToString("F1") + " ms probe overhead");
      report.AppendLine("TOO HOT TO TIME (over " + _hotMethodLimit + " calls per frame)");
      report.AppendLine("  " + Probes.CachedHotCount + " skipped from the previous recording's cache");
      foreach (var name in Probes.TooHot) report.AppendLine("  " + name);
      var folder = Path.Combine(Application.persistentDataPath, "TimberProfiler");
      Directory.CreateDirectory(folder);
      var stem = Path.Combine(folder, "TimberProfiler_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"));
      File.WriteAllText(stem + ".txt", report.ToString());
      if (_writeCsv) File.WriteAllText(stem + ".csv", _csv.ToString());
      LastReportPath = stem + ".txt";
      Debug.Log("[TimberProfiler] Report written to " + stem + ".txt");
    }

    private static double Ms(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;
  }

  public sealed class ProfilerFocusWatcher : MonoBehaviour {
    public Recorder Recorder;

    private void OnApplicationFocus(bool focused) {
      Recorder?.SetFocus(focused);
    }
  }
}

