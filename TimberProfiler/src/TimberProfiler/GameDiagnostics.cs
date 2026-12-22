using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using Timberborn.Beavers;
using Timberborn.BehaviorSystem;
using Timberborn.Bots;
using Timberborn.Characters;
using Timberborn.Metrics;
using Timberborn.Population;
using Timberborn.SingletonSystem;
using Timberborn.TickSystem;
using Timberborn.TimeSystem;
using Timberborn.WaterSystemRendering;
using TimberProfiler.Core;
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
    public long WaterMeshMs = -1, WaterTexturesMs = -1;
    public int Gc0, Gc1, Gc2;
    public int Day, Beavers, Bots, SampledBeavers;
    public float Speed;
    public string[] Activities = Array.Empty<string>();
    public GameTimerReading[] GameTimers = Array.Empty<GameTimerReading>();
  }

  /// <summary>Optional game counters. Game timers are read by differences and are never reset here.</summary>
  public sealed class GameDiagnostics {
    private readonly PopulationService _population;
    private readonly CharacterPopulation _characters;
    private readonly IDayNightCycle _dayNightCycle;
    private readonly SpeedManager _speed;
    internal float SelectedSpeed => _speed.CurrentSpeed;
    private readonly IMetricsService _metrics;
    private readonly ISingletonRepository _singletons;
    private ITickableSingletonService _ticks;
    private IWaterRenderer _water;
    private readonly FrameTiming[] _frameTimings = new FrameTiming[1];
    private readonly Dictionary<string, long> _lastGameTimerMs = new Dictionary<string, long>();
    private readonly Dictionary<string, long> _gameTimerDeltas = new Dictionary<string, long>();
    private readonly List<string> _activities = new List<string>();
    private ProfilerRecorder _gcAllocated;
    private bool _allocationAvailable, _allocationRecorderCreated, _frameTimingAvailable, _collectGameTimers;
    private bool _active;
    private ulong _lastFrameTimestamp;
    private int _frameTimingSamples, _gpuTimingSamples, _sampledBeavers, _beaverIndex = -1;
    private double _cpuFrameMs, _cpuMainMs, _cpuPresentWaitMs, _cpuRenderMs, _gpuFrameMs;
    private double _activeFrameSeconds, _parallelTickMs;
    private long _allocatedBytes, _monoUsedBytes, _monoHeapBytes, _totalAllocatedBytes;
    private int _gc0Start, _gc1Start, _gc2Start;
    private long _nextSlowSample;
    private long _nextBeaverSample;
    private const int BeaversPerFrame = 64;
    private const string BotPrefix = "Bot · ";
    private readonly Dictionary<string, int> _beaverPass = new(StringComparer.Ordinal);
    private readonly FrameTiming[] _recentTimings = new FrameTiming[8];
    private sealed class PendingStutter {
      public Stutter Stutter;
      public int FramesLeft;
      public bool AllocationRead;
    }
    private readonly List<PendingStutter> _pending = new List<PendingStutter>();
    /// <summary>Called when a watched stutter got its allocation or Unity frame timings.</summary>
    internal Action<Stutter> StutterUpdated;

    /// <summary>
    /// Completes a stutter over the next frames: the allocation counter gives a frame's value one frame later,
    /// and Unity's frame timings (CPU, GPU, present wait) arrive a few frames late. The timing whose CPU frame time
    /// is closest to the stutter's (within 20%) is taken as its own.
    /// </summary>
    internal void Watch(Stutter stutter) {
      if (!_active) return;
      stutter.TimingStatus = TimingEvidenceStatus.Pending;
      _pending.Add(new PendingStutter { Stutter = stutter, FramesLeft = 8 });
    }

    private void ResolvePending() {
      var timings = 0;
      if (_frameTimingAvailable) {
        try { timings = (int)FrameTimingManager.GetLatestTimings((uint)_recentTimings.Length, _recentTimings); }
        catch { timings = 0; }
      }
      for (var i = _pending.Count - 1; i >= 0; i--) {
        var pending = _pending[i];
        var stutter = pending.Stutter;
        var changed = false;
        if (!pending.AllocationRead) {
          pending.AllocationRead = true;
          if (_allocationAvailable) {
            try {
              stutter.AllocatedKiB = Math.Max(0, _gcAllocated.LastValue) / 1024.0;
              changed = true;
            } catch { _allocationAvailable = false; }
          }
        }
        var best = -1;
        var bestError = 0.2;
        for (var t = 0; t < timings; t++) {
          var cpu = _recentTimings[t].cpuFrameTime;
          if (cpu <= 0) continue;
          var error = Math.Abs(cpu - stutter.FrameMs) / stutter.FrameMs;
          if (error < bestError) { bestError = error; best = t; }
        }
        if (best >= 0) {
          var timing = _recentTimings[best];
          stutter.CpuMainMs = timing.cpuMainThreadFrameTime;
          stutter.PresentWaitMs = timing.cpuMainThreadPresentWaitTime;
          stutter.GpuMs = timing.gpuFrameTime > 0 ? timing.gpuFrameTime : -1;
          changed = true;
        }
        var expired = --pending.FramesLeft <= 0;
        if (best >= 0 || expired || !_frameTimingAvailable) {
          stutter.TimingStatus = best >= 0 ? TimingEvidenceStatus.HeuristicMatch
              : _frameTimingAvailable ? TimingEvidenceStatus.Unmatched : TimingEvidenceStatus.Unavailable;
          changed = true;
          _pending.RemoveAt(i);
        }
        if (changed) StutterUpdated?.Invoke(stutter);
      }
    }

    public GameDiagnostics(PopulationService population, CharacterPopulation characters,
        IDayNightCycle dayNightCycle, SpeedManager speed, IMetricsService metrics,
        ISingletonRepository singletons) {
      _population = population;
      _characters = characters;
      _dayNightCycle = dayNightCycle;
      _speed = speed;
      _metrics = metrics;
      _singletons = singletons;
    }

    internal void Start(bool collectGameTimers) {
      Stop();
      _active = true;
      _pending.Clear();
      _ticks =_singletons.GetSingletons<ILoadableSingleton>()
          .OfType<ITickableSingletonService>().FirstOrDefault();
      _water = _singletons.GetSingletons<IWaterRenderer>().FirstOrDefault();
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
      _beaverIndex = -1;
      _beaverPass.Clear();
      if (_collectGameTimers) ReadGameTimers(accumulate: false);
      _nextSlowSample = Stopwatch.GetTimestamp() + Stopwatch.Frequency;
      _nextBeaverSample = Stopwatch.GetTimestamp();
    }

    internal void OnFrame(long frame, double frameMs) {
      if (!_active) return;
      _activeFrameSeconds += Math.Max(0, frameMs) / 1000.0;
      if (_allocationAvailable) {
        try { _allocatedBytes += Math.Max(0, _gcAllocated.LastValue); }
        catch { _allocationAvailable = false; }
      }
      if (_pending.Count > 0) ResolvePending();
      if (_frameTimingAvailable && (frame % 4 == 0 || _pending.Count > 0)) {
        try {
          if (frame % 4 == 0 && FrameTimingManager.GetLatestTimings(1, _frameTimings) > 0) {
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
      StepBeavers();
      if (Stopwatch.GetTimestamp() < _nextSlowSample) return;
      CaptureMemory();
      if (_collectGameTimers) ReadGameTimers(accumulate: true);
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
        WaterMeshMs = _water?.UpdateMeshTime ?? -1,
        WaterTexturesMs = _water?.UpdateTexturesTime ?? -1,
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
      FinalizePending();
      CaptureMemory();
      if (_collectGameTimers) ReadGameTimers(accumulate: true);
      if (_allocationRecorderCreated) {
        _gcAllocated.Dispose();
        _allocationRecorderCreated = false;
      }
      _active = false;
    }

    internal void FinalizePending() {
      if (_pending.Count == 0) return;
      ResolvePending();
      foreach (var pending in _pending) {
        pending.Stutter.TimingStatus = _frameTimingAvailable
            ? TimingEvidenceStatus.Unmatched : TimingEvidenceStatus.Unavailable;
        StutterUpdated?.Invoke(pending.Stutter);
      }
      _pending.Clear();
    }

    private void CaptureMemory() {
      try {
        _monoUsedBytes = Profiler.GetMonoUsedSizeLong();
        _monoHeapBytes = Profiler.GetMonoHeapSizeLong();
        _totalAllocatedBytes = Profiler.GetTotalAllocatedMemoryLong();
      } catch { _monoUsedBytes = _monoHeapBytes = _totalAllocatedBytes = 0; }
    }

    /// <summary>
    /// Counts what every beaver and bot is doing, <see cref="BeaversPerFrame"/> characters a frame so a large colony
    /// never costs one long frame. A finished count replaces the shown one; the next starts 5 seconds later.
    /// Bots' activities are counted apart, as "Bot · activity".
    /// </summary>
    private void StepBeavers() {
      if (_beaverIndex < 0) {
        if (Stopwatch.GetTimestamp() < _nextBeaverSample) return;
        _beaverPass.Clear();
        _beaverIndex = 0;
      }
      try {
        var characters = _characters.Characters;
        var end = Math.Min(characters.Count, _beaverIndex + BeaversPerFrame);
        for (; _beaverIndex < end; _beaverIndex++) {
          var character = characters[_beaverIndex];
          if (character == null) continue;
          string name;
          try {
            var behavior = character.GetComponent<BehaviorManager>();
            name = behavior?.RunningExecutor.Name;
            if (string.IsNullOrEmpty(name)) name = behavior?.RunningBehavior.Name;
            if (string.IsNullOrEmpty(name)) name = "No active behavior";
            if (character.GetComponent<BotSpec>() != null) name = BotPrefix + name;
          } catch { continue; }
          _beaverPass.TryGetValue(name, out var value);
          _beaverPass[name] = value + 1;
        }
        if (_beaverIndex >= characters.Count) EndBeaverPass(true);
      } catch (Exception e) {
        UnityEngine.Debug.LogWarning("[TimberProfiler] Activity count unavailable: " + e.Message);
        EndBeaverPass(false);
      }
    }

    private void EndBeaverPass(bool publish) {
      if (publish) {
        _sampledBeavers = _beaverPass.Values.Sum();
        _activities.Clear();
        _activities.AddRange(_beaverPass.OrderBy(pair => pair.Key.StartsWith(BotPrefix, StringComparison.Ordinal))
            .ThenByDescending(pair => pair.Value).Select(pair => pair.Key + ": " + pair.Value));
      }
      _beaverIndex = -1;
      _nextBeaverSample = Stopwatch.GetTimestamp() + 5 * Stopwatch.Frequency;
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
