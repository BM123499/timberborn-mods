using System;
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

      public Counter(string name) {
        Name = name;
      }

      public void Add(double ms) {
        lock (_lock) {
          _totalMs += ms;
          _calls++;
          if (ms > _maxMs) {
            _maxMs = ms;
          }
        }
      }

      /// <summary>Totals since start, and the max since the previous read (then reset).</summary>
      public Reading Read() {
        lock (_lock) {
          var result = new Reading(_totalMs, _calls, _maxMs);
          _maxMs = 0;
          return result;
        }
      }

      public Scope Measure() => new(this);
    }

    /// <summary>A counter's totals since start and its longest call since the previous read.</summary>
    public readonly struct Reading {
      public readonly double TotalMs;
      public readonly long Calls;
      public readonly double MaxMs;

      public Reading(double totalMs, long calls, double maxMs) {
        TotalMs = totalMs;
        Calls = calls;
        MaxMs = maxMs;
      }
    }

    public readonly struct Scope : IDisposable {
      private readonly Counter _counter;
      private readonly long _start;

      public Scope(Counter counter) {
        _counter = counter;
        _start = Stopwatch.GetTimestamp();
      }

      public void Dispose() => _counter?.Add(ElapsedMs(_start));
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
    /// <summary>PlantAirService updating changed plants (smog cover, plant drag), without re-rasterising cells.</summary>
    public static readonly Counter PlantUpdate = new("plant updates");
    /// <summary>Solid / porous cells from terrain and buildings (on load, then for each changed area).</summary>
    public static readonly Counter WindGridRebuild = new("wind grid rebuild");
    /// <summary>Measuring building models (BuildingAirShapes), inside WindGridRebuild: not in MainThread.</summary>
    public static readonly Counter AirShapes = new("building air shapes");

    public static readonly Counter[] MainThread = {
        WindmillWind, AirSchedule, SmogSources, SmogUpload, SmogSoilSnapshot, EvaporationRebuild,
        EvaporationApply, OverlayRedraw, GpuReadback, AirVisuals, TreeSway, PlantUpdate, WindGridRebuild,
    };

    // Worker jobs.
    public static readonly Counter AirJob = new("air flow");
    public static readonly Counter SmogJob = new("smog");
    public static readonly Counter SoilJob = new("soil smog sampling");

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

  }
}
