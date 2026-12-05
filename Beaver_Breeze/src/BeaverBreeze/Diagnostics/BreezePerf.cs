using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;

namespace BeaverBreeze.Diagnostics {
  /// <summary>
  /// Timing counters shown by the Alt+P performance panel. Main-thread code and worker jobs add
  /// to them; the panel reads and diffs them once per second. Cheap enough to stay always on.
  /// </summary>
  public static class BreezePerf {

    public sealed class Counter {
      public readonly string Name;
      private readonly object _lock = new();
      private double _totalMs;
      private long _calls;
      private double _maxMs;
      private long _bytes;

      public Counter(string name) {
        Name = name;
      }

      /// <param name="bytes">Allocated during the call (only measured while recording; see AllocatedBytes).</param>
      public void Add(double ms, long bytes = 0) {
        lock (_lock) {
          _totalMs += ms;
          _calls++;
          if (bytes > 0) {
            _bytes += bytes;
          }
          if (ms > _maxMs) {
            _maxMs = ms;
          }
        }
      }

      /// <summary>Totals since start, and the max since the previous read (then reset).</summary>
      public Reading Read() {
        lock (_lock) {
          var result = new Reading(_totalMs, _calls, _maxMs, _bytes);
          _maxMs = 0;
          return result;
        }
      }

      /// <summary>Totals since start, without resetting the max (the recorder; the panel uses Read).</summary>
      public Reading Peek() {
        lock (_lock) {
          return new Reading(_totalMs, _calls, _maxMs, _bytes);
        }
      }

      public Scope Measure() => new(this);
    }

    /// <summary>A counter's totals since start and its longest call since the previous read.</summary>
    public readonly struct Reading {
      public readonly double TotalMs;
      public readonly long Calls;
      public readonly double MaxMs;
      public readonly long Bytes;

      public Reading(double totalMs, long calls, double maxMs, long bytes = 0) {
        TotalMs = totalMs;
        Calls = calls;
        MaxMs = maxMs;
        Bytes = bytes;
      }
    }

    public readonly struct Scope : IDisposable {
      private readonly Counter _counter;
      private readonly long _start;
      private readonly long _startBytes;

      public Scope(Counter counter) {
        _counter = counter;
        _startBytes = TrackAllocations ? AllocatedBytes() : 0;
        _start = Stopwatch.GetTimestamp();
      }

      public void Dispose() {
        var ms = ElapsedMs(_start);
        _counter?.Add(ms, TrackAllocations && _startBytes != 0 ? AllocatedBytes() - _startBytes : 0);
      }
    }

    private static double ElapsedMs(long startTimestamp) =>
        (Stopwatch.GetTimestamp() - startTimestamp) * 1000.0 / Stopwatch.Frequency;

    // Main thread.
    public static readonly Counter WindmillWind = new("windmill local wind");
    public static readonly Counter AirSchedule = new("air flow scheduling");
    public static readonly Counter SmogSources = new("smog sources");
    public static readonly Counter SmogUpload = new("smog GPU upload");
    public static readonly Counter SmogSoilSnapshot = new("soil column snapshot");
    public static readonly Counter EvaporationRebuild = new("evaporation rebuild");
    public static readonly Counter EvaporationApply = new("evaporation apply");
    public static readonly Counter OverlayRedraw = new("overlay redraw");
    public static readonly Counter GpuReadback = new("GPU readback copy");
    public static readonly Counter AirVisuals = new("air visuals");
    public static readonly Counter TreeSway = new("tree sway");
    /// <summary>SmogBeaverPatch: the smog each beaver breathes, per beaver tick.</summary>
    public static readonly Counter SmogBeavers = new("smog on beavers");
    /// <summary>PlantAirService updating changed plants (smog cover, plant drag), without re-rasterising cells.</summary>
    public static readonly Counter PlantUpdate = new("plant updates");
    /// <summary>Solid / porous cells from terrain and buildings (on load, then for each changed area).</summary>
    public static readonly Counter WindGridRebuild = new("wind grid rebuild");
    /// <summary>Measuring building models (BuildingAirShapes), inside WindGridRebuild: not in MainThread.</summary>
    public static readonly Counter AirShapes = new("building air shapes");

    public static readonly Counter[] MainThread = {
        WindmillWind, AirSchedule, SmogSources, SmogUpload, SmogSoilSnapshot, EvaporationRebuild,
        EvaporationApply, OverlayRedraw, GpuReadback, AirVisuals, TreeSway, SmogBeavers, PlantUpdate,
        WindGridRebuild,
    };

    // Worker jobs.
    public static readonly Counter AirJob = new("air flow");
    public static readonly Counter SmogJob = new("smog");
    public static readonly Counter SoilJob = new("soil smog sampling");
    /// <summary>The wind sweep (WindFieldService): recomputed after every grid change.</summary>
    public static readonly Counter SweepJob = new("wind sweep");
    /// <summary>GPU backend: the host's solidity refresh / reference sampling before an upload.</summary>
    public static readonly Counter AirHostJob = new("air flow host update");

    public static readonly Counter[] Workers = { AirJob, SmogJob, SoilJob, SweepJob, AirHostJob };

    private static long _airSteps;
    private static long _airDroppedTicks;
    private static long _smogDroppedTicks;

    public static long AirSteps => Interlocked.Read(ref _airSteps);
    public static long AirDroppedTicks => Interlocked.Read(ref _airDroppedTicks);
    public static long SmogDroppedTicks => Interlocked.Read(ref _smogDroppedTicks);

    public static void AddAirSteps(int steps) => Interlocked.Add(ref _airSteps, steps);
    public static void AirTickDropped() => Interlocked.Increment(ref _airDroppedTicks);
    public static void SmogTickDropped() => Interlocked.Increment(ref _smogDroppedTicks);

    /// <summary>Last air-flow warm-up (after load or a grid rebuild), in ms; negative = none yet.</summary>
    public static double WarmupMs = -1;

    // ---- Allocations (while recording) ----

    /// <summary>Allocations are measured (scopes, jobs, the recorder's hooks): only while recording.</summary>
    public static volatile bool TrackAllocations;

    /// <summary>
    /// True when the runtime counts bytes allocated per thread (exact, per method and job); false when only the
    /// heap's size is known (then a method's bytes also hold what other threads allocated meanwhile, and a garbage
    /// collection in between shows as negative, which is dropped).
    /// </summary>
    public static bool ExactAllocations { get; private set; }

    /// <summary>Checks once whether the per-thread allocation counter works here.</summary>
    public static void DetectAllocationCounter() {
      try {
        var before = GC.GetAllocatedBytesForCurrentThread();
        var probe = new byte[256 * 1024];
        GC.KeepAlive(probe);
        ExactAllocations = GC.GetAllocatedBytesForCurrentThread() - before >= probe.Length;
      } catch (Exception) {
        ExactAllocations = false;
      }
    }

    /// <summary>Bytes allocated so far by this thread (exact mode), else the heap in use.</summary>
    public static long AllocatedBytes() =>
        ExactAllocations ? GC.GetAllocatedBytesForCurrentThread() : GC.GetTotalMemory(false);

    /// <summary>Start of an allocation measurement in a job (0 when not recording).</summary>
    public static long JobBytesStart() => TrackAllocations ? AllocatedBytes() : 0;

    /// <summary>Bytes since JobBytesStart (0 when not measured).</summary>
    public static long JobBytes(long start) => start != 0 && TrackAllocations ? AllocatedBytes() - start : 0;

    // ---- Performance recording (PerfRecorder): only while one runs. ----

    /// <summary>A recording is running: events are kept and the worker-thread patches are sampled.</summary>
    public static volatile bool Recording;

    private static readonly List<(long Timestamp, string Text)> EventList = new();

    /// <summary>Notes an event (grid rebuild, warm-up, ...) with its time; any thread. Only while recording.</summary>
    public static void Event(string text) {
      if (!Recording) {
        return;
      }
      lock (EventList) {
        EventList.Add((Stopwatch.GetTimestamp(), text));
      }
    }

    /// <summary>The events noted so far (then forgotten).</summary>
    public static List<(long Timestamp, string Text)> TakeEvents() {
      lock (EventList) {
        var events = new List<(long, string)>(EventList);
        EventList.Clear();
        return events;
      }
    }

    /// <summary>
    /// Time of a patch that runs on the game's worker threads, very often: while recording, one call in
    /// SampleEvery per thread is timed (the rest run untimed), so the totals are estimates (x SampleEvery).
    /// </summary>
    public sealed class SampledCounter {
      public const int SampleEvery = 32;
      public readonly string Name;
      private long _ticks;
      private long _samples;

      [ThreadStatic] private static int _callIndex;

      public SampledCounter(string name) {
        Name = name;
      }

      /// <summary>True for the calls to time (only while recording).</summary>
      public static bool ShouldSample() => Recording && ++_callIndex % SampleEvery == 0;

      public void AddSample(long startTimestamp) {
        Interlocked.Add(ref _ticks, Stopwatch.GetTimestamp() - startTimestamp);
        Interlocked.Increment(ref _samples);
      }

      /// <summary>Estimated calls and total ms (both x SampleEvery) since start.</summary>
      public (long Calls, double Ms) Read() =>
          (Interlocked.Read(ref _samples) * SampleEvery,
           Interlocked.Read(ref _ticks) * SampleEvery * 1000.0 / Stopwatch.Frequency);
    }

    public static readonly SampledCounter SoilPatch = new("smog-on-soil patch (game soil task)");
    public static readonly SampledCounter WaterPatch = new("smog-on-water patch (game water task)");

  }
}
