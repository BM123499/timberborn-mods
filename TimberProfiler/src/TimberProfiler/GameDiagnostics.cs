using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using Timberborn.Beavers;
using Timberborn.BehaviorSystem;
using Timberborn.Metrics;
using Timberborn.Population;
using Timberborn.SingletonSystem;
using Timberborn.TickSystem;
using Timberborn.TimeSystem;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Profiling;

namespace TimberProfiler {
  internal readonly struct GameTimerReading {
    public readonly string Context;
    public readonly string Name;
    public readonly long Milliseconds;
    public GameTimerReading(string context, string name, long milliseconds) {
      Context = context; Name = name; Milliseconds = milliseconds;
    }
  }

  internal sealed class DiagnosticsSnapshot {
    public bool FrameTimingAvailable, GpuTimingAvailable, AllocationAvailable, GameTimersEnabled;
    public int FrameTimingSamples, GpuTimingSamples;
    public double CpuFrameMs, CpuMainMs, CpuPresentWaitMs, CpuRenderMs, GpuFrameMs;
    public long MonoUsedBytes, MonoHeapBytes, TotalAllocatedBytes;
    public double AllocationMiBPerSecond, ParallelTickMs;
    public int Gc0, Gc1, Gc2;
    public int Day, Beavers, Bots, SampledBeavers;
    public float Speed;
    public string[] Activities = Array.Empty<string>();
    public GameTimerReading[] GameTimers = Array.Empty<GameTimerReading>();
  }

  /// <summary>Optional game counters. Game timers are read by differences and are never reset here.</summary>
  public sealed class GameDiagnostics {
    private readonly PopulationService _population;
    private readonly BeaverPopulation _beaverPopulation;
    private readonly IDayNightCycle _dayNightCycle;
    private readonly SpeedManager _speed;
    private readonly IMetricsService _metrics;
    private readonly ISingletonRepository _singletons;
    private ITickableSingletonService _ticks;
    private readonly FieldInfo _beaverCollectionField;
    private readonly FrameTiming[] _frameTimings = new FrameTiming[1];
    private readonly Dictionary<string, long> _lastGameTimerMs = new Dictionary<string, long>();
    private readonly Dictionary<string, long> _gameTimerDeltas = new Dictionary<string, long>();
    private readonly List<string> _activities = new List<string>();
    private ProfilerRecorder _gcAllocated;
    private bool _allocationAvailable, _allocationRecorderCreated, _frameTimingAvailable, _collectGameTimers;
    private bool _active;
    private ulong _lastFrameTimestamp;
    private int _frameTimingSamples, _gpuTimingSamples, _sampledBeavers, _beaverOffset;
    private double _cpuFrameMs, _cpuMainMs, _cpuPresentWaitMs, _cpuRenderMs, _gpuFrameMs;
    private double _activeFrameSeconds, _parallelTickMs;
    private long _allocatedBytes, _monoUsedBytes, _monoHeapBytes, _totalAllocatedBytes;
    private int _gc0Start, _gc1Start, _gc2Start;
    private long _nextSlowSample;
    private long _nextBeaverSample;

    public GameDiagnostics(PopulationService population, BeaverPopulation beaverPopulation,
        IDayNightCycle dayNightCycle, SpeedManager speed, IMetricsService metrics,
        ISingletonRepository singletons) {
      _population = population;
      _beaverPopulation = beaverPopulation;
      _dayNightCycle = dayNightCycle;
      _speed = speed;
      _metrics = metrics;
      _singletons = singletons;
      _beaverCollectionField = typeof(BeaverPopulation).GetField("_beaverCollection",
          BindingFlags.Instance | BindingFlags.NonPublic);
    }

    internal void Start(bool collectGameTimers) {
      Stop();
      _active = true;
      _ticks = _singletons.GetSingletons<ILoadableSingleton>()
          .OfType<ITickableSingletonService>().FirstOrDefault();
      _collectGameTimers = collectGameTimers && _metrics.MetricsEnabled;
      _lastGameTimerMs.Clear();
      _gameTimerDeltas.Clear();
      _activities.Clear();
      _frameTimingSamples = _gpuTimingSamples = _sampledBeavers = 0;
      _lastFrameTimestamp = 0;
      _cpuFrameMs = _cpuMainMs = _cpuPresentWaitMs = _cpuRenderMs = _gpuFrameMs = 0;
      _activeFrameSeconds = _parallelTickMs = 0;
      _allocatedBytes = 0;
      _gc0Start = GC.CollectionCount(0);
      _gc1Start = GC.CollectionCount(1);
      _gc2Start = GC.CollectionCount(2);
      try { _frameTimingAvailable = FrameTimingManager.IsFeatureEnabled(); }
      catch { _frameTimingAvailable = false; }
      try {
        _gcAllocated = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC Allocated In Frame");
        _allocationRecorderCreated = true;
        _allocationAvailable = _gcAllocated.Valid;
      } catch { _allocationAvailable = false; }
      CaptureMemory();
      TrySampleBeavers();
      if (_collectGameTimers) ReadGameTimers(accumulate: false);
      _nextSlowSample = Stopwatch.GetTimestamp() + Stopwatch.Frequency;
      _nextBeaverSample = Stopwatch.GetTimestamp() + 5 * Stopwatch.Frequency;
    }

    internal void OnFrame(long frame, double frameMs) {
      if (!_active) return;
      _activeFrameSeconds += Math.Max(0, frameMs) / 1000.0;
      if (_allocationAvailable) {
        try { _allocatedBytes += Math.Max(0, _gcAllocated.LastValue); }
        catch { _allocationAvailable = false; }
      }
      if (_frameTimingAvailable && frame % 4 == 0) {
        try {
          if (FrameTimingManager.GetLatestTimings(1, _frameTimings) > 0) {
            var timing = _frameTimings[0];
            if ((timing.frameStartTimestamp == 0 || timing.frameStartTimestamp != _lastFrameTimestamp)
                && timing.cpuFrameTime > 0) {
              _lastFrameTimestamp = timing.frameStartTimestamp;
              _frameTimingSamples++;
              _cpuFrameMs += timing.cpuFrameTime;
              _cpuMainMs += timing.cpuMainThreadFrameTime;
              _cpuPresentWaitMs += timing.cpuMainThreadPresentWaitTime;
              _cpuRenderMs += timing.cpuRenderThreadFrameTime;
              if (timing.gpuFrameTime > 0) { _gpuTimingSamples++; _gpuFrameMs += timing.gpuFrameTime; }
            }
          }
          FrameTimingManager.CaptureFrameTimings();
        } catch { _frameTimingAvailable = false; }
      }
      if (_ticks != null) _parallelTickMs = _ticks.LastParallelTickDuration.TotalMilliseconds;
      if (Stopwatch.GetTimestamp() < _nextSlowSample) return;
      CaptureMemory();
      if (_collectGameTimers) ReadGameTimers(accumulate: true);
      if (Stopwatch.GetTimestamp() >= _nextBeaverSample) {
        TrySampleBeavers();
        _nextBeaverSample = Stopwatch.GetTimestamp() + 5 * Stopwatch.Frequency;
      }
      _nextSlowSample = Stopwatch.GetTimestamp() + Stopwatch.Frequency;
    }

    internal DiagnosticsSnapshot Snapshot() {
      var data = _population.GlobalPopulationData;
      return new DiagnosticsSnapshot {
        FrameTimingAvailable = _frameTimingSamples > 0,
        GpuTimingAvailable = _gpuTimingSamples > 0,
        AllocationAvailable = _allocationAvailable,
        GameTimersEnabled = _collectGameTimers,
        FrameTimingSamples = _frameTimingSamples,
        GpuTimingSamples = _gpuTimingSamples,
        CpuFrameMs = _frameTimingSamples == 0 ? 0 : _cpuFrameMs / _frameTimingSamples,
        CpuMainMs = _frameTimingSamples == 0 ? 0 : _cpuMainMs / _frameTimingSamples,
        CpuPresentWaitMs = _frameTimingSamples == 0 ? 0 : _cpuPresentWaitMs / _frameTimingSamples,
        CpuRenderMs = _frameTimingSamples == 0 ? 0 : _cpuRenderMs / _frameTimingSamples,
        GpuFrameMs = _gpuTimingSamples == 0 ? 0 : _gpuFrameMs / _gpuTimingSamples,
        MonoUsedBytes = _monoUsedBytes, MonoHeapBytes = _monoHeapBytes,
        TotalAllocatedBytes = _totalAllocatedBytes,
        AllocationMiBPerSecond = _activeFrameSeconds <= 0 ? 0
            : _allocatedBytes / 1048576.0 / _activeFrameSeconds,
        ParallelTickMs = _parallelTickMs,
        Gc0 = GC.CollectionCount(0) - _gc0Start,
        Gc1 = GC.CollectionCount(1) - _gc1Start,
        Gc2 = GC.CollectionCount(2) - _gc2Start,
        Day = _dayNightCycle.DayNumber, Speed = _speed.CurrentSpeed,
        Beavers = data?.NumberOfBeavers ?? 0, Bots = data?.NumberOfBots ?? 0,
        SampledBeavers = _sampledBeavers, Activities = _activities.ToArray(),
        GameTimers = _gameTimerDeltas.OrderByDescending(pair => pair.Value).Take(20)
            .Select(pair => {
              var split = pair.Key.IndexOf('|');
              return new GameTimerReading(pair.Key.Substring(0, split), pair.Key.Substring(split + 1), pair.Value);
            }).ToArray()
      };
    }

    internal void Stop() {
      if (!_active) return;
      CaptureMemory();
      if (_collectGameTimers) ReadGameTimers(accumulate: true);
      if (_allocationRecorderCreated) {
        _gcAllocated.Dispose();
        _allocationRecorderCreated = false;
      }
      _active = false;
    }

    private void CaptureMemory() {
      try {
        _monoUsedBytes = Profiler.GetMonoUsedSizeLong();
        _monoHeapBytes = Profiler.GetMonoHeapSizeLong();
        _totalAllocatedBytes = Profiler.GetTotalAllocatedMemoryLong();
      } catch { _monoUsedBytes = _monoHeapBytes = _totalAllocatedBytes = 0; }
    }

    private void TrySampleBeavers() {
      try { SampleBeavers(); }
      catch (Exception e) {
        UnityEngine.Debug.LogWarning("[TimberProfiler] Beaver activity sample unavailable: " + e.Message);
      }
    }

    private void SampleBeavers() {
      if (_beaverCollectionField?.GetValue(_beaverPopulation) is not BeaverCollection collection) return;
      var beavers = collection.Beavers;
      var count = Math.Min(64, beavers.Count);
      var activities = new Dictionary<string, int>(StringComparer.Ordinal);
      for (var i = 0; i < count; i++) {
        var beaver = beavers[(_beaverOffset + i) % beavers.Count];
        if (beaver == null) continue;
        string name;
        try {
          var behavior = beaver.GetComponent<BehaviorManager>();
          name = behavior?.RunningExecutor.Name;
          if (string.IsNullOrEmpty(name)) name = behavior?.RunningBehavior.Name;
        } catch { continue; }
        if (string.IsNullOrEmpty(name)) name = "No active behavior";
        activities.TryGetValue(name, out var value);
        activities[name] = value + 1;
      }
      _beaverOffset = beavers.Count == 0 ? 0 : (_beaverOffset + count) % beavers.Count;
      _sampledBeavers = count;
      _activities.Clear();
      _activities.AddRange(activities.OrderByDescending(pair => pair.Value).Take(8)
          .Select(pair => pair.Key + ": " + pair.Value));
    }

    private void ReadGameTimers(bool accumulate) {
      try {
        var repository = _metrics.GetType().GetField("_metricsRepository",
            BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(_metrics);
        if (repository == null) return;
        var contexts = repository.GetType().GetMethod("GetAllContexts")?.Invoke(repository, null) as IEnumerable;
        if (contexts == null) return;
        foreach (var context in contexts) {
          var contextName = context.GetType().GetProperty("Name")?.GetValue(context) as string;
          var timers = context.GetType().GetMethod("GetAllTimers")?.Invoke(context, null) as IEnumerable;
          if (contextName == null || timers == null) continue;
          foreach (var timer in timers) {
            var type = timer.GetType();
            var name = type.GetProperty("Name")?.GetValue(timer) as string;
            var elapsed = type.GetProperty("ElapsedMilliseconds")?.GetValue(timer);
            if (name == null || elapsed is not long milliseconds) continue;
            var key = contextName + "|" + name;
            if (accumulate && _lastGameTimerMs.TryGetValue(key, out var prior) && milliseconds >= prior) {
              _gameTimerDeltas.TryGetValue(key, out var total);
              _gameTimerDeltas[key] = total + milliseconds - prior;
            }
            _lastGameTimerMs[key] = milliseconds;
          }
        }
      } catch (Exception e) {
        UnityEngine.Debug.LogWarning("[TimberProfiler] Game timers unavailable: " + e.Message);
        _collectGameTimers = false;
      }
    }
  }
}
