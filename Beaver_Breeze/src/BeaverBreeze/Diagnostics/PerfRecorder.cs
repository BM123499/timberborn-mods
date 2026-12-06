using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using BeaverBreeze.Settings;
using BeaverBreeze.Wind;
using Timberborn.QuickNotificationSystem;
using Timberborn.SingletonSystem;
using Timberborn.TickSystem;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.InputSystem;
using Debug = UnityEngine.Debug;
using Kind = BeaverBreeze.Diagnostics.PerfProbes.Kind;

namespace BeaverBreeze.Diagnostics {
  /// <summary>
  /// Alt+Shift+P (or the dev menu): records where each frame's time goes, for the game and the mod, until pressed
  /// again (at most MaxSeconds). Ctrl+Alt+Shift+P records a baseline instead: Beaver Breeze is suspended meanwhile
  /// (PerfProbes.SuspendMod: vanilla game code, the mod's own updates skipped), then resumed. While recording, PerfProbes times every tick and update stage; at the end a report
  /// (.txt) and one row per frame (.csv) are written to the game's data folder (next to Player.log).
  /// Nothing is hooked outside a recording.
  /// </summary>
  public class PerfRecorder : ILoadableSingleton, ITickableSingleton, IUpdatableSingleton, ILateUpdatableSingleton,
                              IUnloadableSingleton {

    private const float MaxSeconds = 600f;
    private const int SpikeCount = 10;
    private const int SpikeContributors = 8;
    private const int TopCount = 30;
    private const int ChunkRows = 4096;

    public static PerfRecorder Instance { get; private set; }

    private readonly ISingletonRepository _singletons;
    private readonly BeaverBreezeSettings _settings;
    private readonly WindGridService _windGridService;
    private readonly AirFlowService _airFlowService;
    private readonly SmogService _smogService;
    private readonly PlantAirService _plantAirService;
    private readonly Visuals.TreeSwayService _treeSwayService;
    private readonly QuickNotificationService _notifications;

    private Ticker _ticker;
    private ITickableSingletonService _tickService;

    public PerfRecorder(ISingletonRepository singletons, BeaverBreezeSettings settings,
                        WindGridService windGridService, AirFlowService airFlowService, SmogService smogService,
                        PlantAirService plantAirService, QuickNotificationService notifications,
                        Visuals.TreeSwayService treeSwayService) {
      _treeSwayService = treeSwayService;
      _singletons = singletons;
      _settings = settings;
      _windGridService = windGridService;
      _airFlowService = airFlowService;
      _smogService = smogService;
      _plantAirService = plantAirService;
      _notifications = notifications;
    }

    public bool IsRecording { get; private set; }
    public float ElapsedSeconds => IsRecording ? (float) Seconds(Stopwatch.GetTimestamp() - _startTimestamp) : 0f;

    public void Load() {
      Instance = this;
      foreach (var loadable in _singletons.GetSingletons<ILoadableSingleton>()) {
        _ticker ??= loadable as Ticker;
        _tickService ??= loadable as ITickableSingletonService;
      }
    }

    public void Unload() {
      if (IsRecording) {
        Stop(write: true);
      }
      if (PerfProbes.Suspended) {
        PerfProbes.ResumeMod();  // the patches are global: the next game needs them
      }
      PerfProbes.Uninstall();
      Instance = null;
    }

    public void UpdateSingleton() {
      var keyboard = Keyboard.current;
      if (keyboard != null && (_settings.DevMode || IsRecording)  // dev mode only; a running recording can still stop
          && (keyboard.leftAltKey.isPressed || keyboard.rightAltKey.isPressed)
          && (keyboard.leftShiftKey.isPressed || keyboard.rightShiftKey.isPressed)
          && keyboard.pKey.wasPressedThisFrame) {
        Toggle(baseline: keyboard.leftCtrlKey.isPressed || keyboard.rightCtrlKey.isPressed);
      }
      if (IsRecording && ElapsedSeconds >= MaxSeconds) {
        Stop(write: true);
      }
    }

    /// <param name="baseline">When starting: suspend Beaver Breeze during the recording.</param>
    public void Toggle(bool baseline = false) {
      if (IsRecording) {
        Stop(write: true);
      } else if (!_resumePending) {
        Start(baseline);
      }
    }

    /// <summary>A baseline recording: suspend the mod (once safe), resume it after.</summary>
    private bool _baseline;
    private bool _resumePending;
    private int _skippedMethods;

    /// <summary>
    /// Suspends or resumes the mod when wanted, only while the game's parallel tasks are finished (inside the tick,
    /// or between ticks when paused): some of the patches removed or restored run in those tasks.
    /// </summary>
    private void ApplySuspension(bool insideTick) {
      if (!insideTick && _tickService != null && !_tickService.ParalleTicklIsFinished) {
        return;
      }
      if (_resumePending) {
        _resumePending = false;
        PerfProbes.ResumeMod();
      } else if (IsRecording && _baseline && !PerfProbes.Suspended) {
        _skippedMethods = PerfProbes.SuspendMod(_singletons, new[] { typeof(PerfRecorder), typeof(PerfPanel) });
      }
    }

    // ---- Per tick ----------------------------------------------------------------------------------------------

    private int _frameTicks;
    private long _totalTicks;
    private double _parallelSumMs;
    private double _parallelMaxMs;
    private double _frameParallelMs;

    public void Tick() {
      ApplySuspension(insideTick: true);
      if (!IsRecording || !_baselineTaken) {
        return;
      }
      _frameTicks++;
      _totalTicks++;
      if (_tickService != null) {
        var ms = _tickService.LastParallelTickDuration.Ticks * 1000.0 / Stopwatch.Frequency;
        _parallelSumMs += ms;
        _frameParallelMs = Math.Max(_frameParallelMs, ms);
        _parallelMaxMs = Math.Max(_parallelMaxMs, ms);
      }
    }

    // ---- Start / stop ------------------------------------------------------------------------------------------

    private string _context;
    private int _hooked;
    private double _installMs;
    private double _hookCostMs;
    private bool _baselineTaken;
    private int _framesBeforeBaseline;
    private long _startTimestamp;
    private long _lastTimestamp;
    private int[] _gcStart;
    private int[] _gcLast;
    private BreezePerf.Reading[] _mainStart;
    private double[] _mainLast;
    private BreezePerf.Reading[] _workerStart;
    private (long Calls, double Ms)[] _sampledStart;
    private long _airDroppedStart;
    private long _mainBytesLast;
    private long _heapLast;
    private long _heapMin;
    private long _heapMax;
    private long _smogDroppedStart;

    private ProfilerRecorder _mainThreadRecorder;
    private ProfilerRecorder _gcAllocRecorder;
    private ProfilerRecorder _batchesRecorder;
    private ProfilerRecorder _setPassRecorder;
    private ProfilerRecorder _trianglesRecorder;
    private readonly FrameTiming[] _frameTimings = new FrameTiming[1];

    private readonly List<float[]> _chunks = new();
    private int _rows;
    private readonly List<Spike> _spikes = new();
    private double[] _slotFrameMs;

    private void Start(bool baseline) {
      _baseline = baseline;
      _context = Context();
      BreezePerf.TakeEvents();
      BreezePerf.DetectAllocationCounter();
      BreezePerf.Recording = true;
      BreezePerf.TrackAllocations = true;
      var sw = Stopwatch.StartNew();
      try {
        _hooked = PerfProbes.Install(_singletons, new[] { typeof(PerfRecorder), typeof(PerfPanel) });
      } catch (Exception e) {
        Debug.LogError("[BeaverBreeze] Performance recording: hooking failed: " + e);
        PerfProbes.Uninstall();
        BreezePerf.Recording = false;
        BreezePerf.TrackAllocations = false;
        return;
      }
      _installMs = sw.Elapsed.TotalMilliseconds;
      _hookCostMs = PerfProbes.MeasureHookCostMs();
      _mainThreadRecorder = StartRecorder(ProfilerCategory.Internal, "Main Thread");
      _gcAllocRecorder = StartRecorder(ProfilerCategory.Memory, "GC Allocated In Frame");
      _batchesRecorder = StartRecorder(ProfilerCategory.Render, "Batches Count");
      _setPassRecorder = StartRecorder(ProfilerCategory.Render, "SetPass Calls Count");
      _trianglesRecorder = StartRecorder(ProfilerCategory.Render, "Triangles Count");
      _chunks.Clear();
      _rows = 0;
      _spikes.Clear();
      _slotFrameMs = new double[PerfProbes.Slots.Count];
      _totalTicks = 0;
      _parallelSumMs = _parallelMaxMs = 0;
      _baselineTaken = false;
      _framesBeforeBaseline = 0;
      IsRecording = true;
      Debug.Log($"[BeaverBreeze] Performance recording started: {_hooked} methods timed "
                + $"({PerfProbes.Skipped} skipped), hooked in {_installMs:F0} ms (not part of the data)");
      _notifications.SendNotification(baseline
          ? "Beaver Breeze: BASELINE recording started, the mod is suspended (Alt+Shift+P to stop and resume it)"
          : "Beaver Breeze: performance recording started (Alt+Shift+P to stop)");
    }

    private static ProfilerRecorder StartRecorder(ProfilerCategory category, string name) {
      try {
        return ProfilerRecorder.StartNew(category, name);
      } catch (Exception) {
        return default;
      }
    }

    /// <summary>Totals at the end of the first frame (the hooking hitch is left out).</summary>
    private void TakeBaseline() {
      _baselineTaken = true;
      _startTimestamp = _lastTimestamp = Stopwatch.GetTimestamp();
      foreach (var slot in PerfProbes.Slots) {
        slot.StartTicks = slot.FrameTicks = slot.Ticks;
        slot.StartCalls = slot.Calls;
        slot.StartBytes = slot.Bytes;
        slot.MaxTicks = 0;
        slot.MaxFrameMs = 0;
      }
      _gcStart = new[] { GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2) };
      _gcLast = (int[]) _gcStart.Clone();
      _mainBytesLast = BreezePerf.AllocatedBytes();
      _heapLast = GC.GetTotalMemory(false);
      _heapMin = long.MaxValue;
      _heapMax = 0;
      _mainStart = BreezePerf.MainThread.Select(c => c.Peek()).ToArray();
      _mainLast = _mainStart.Select(r => r.TotalMs).ToArray();
      _workerStart = BreezePerf.Workers.Select(c => c.Peek()).ToArray();
      _sampledStart = new[] { BreezePerf.SoilPatch.Read(), BreezePerf.WaterPatch.Read() };
      _airDroppedStart = BreezePerf.AirDroppedTicks;
      _smogDroppedStart = BreezePerf.SmogDroppedTicks;
      _frameTicks = 0;
      _frameParallelMs = 0;
    }

    private void Stop(bool write) {
      IsRecording = false;
      var seconds = _baselineTaken ? Seconds(_lastTimestamp - _startTimestamp) : 0;
      var events = BreezePerf.TakeEvents();
      string path = null;
      if (write && _rows > 0) {
        try {
          path = Write(seconds, events);
        } catch (Exception e) {
          Debug.LogError("[BeaverBreeze] Performance recording: writing the report failed: " + e);
        }
      }
      BreezePerf.Recording = false;
      BreezePerf.TrackAllocations = false;
      PerfProbes.Uninstall();
      if (_baseline) {
        _resumePending = true;  // at the next safe moment (ApplySuspension)
      }
      _mainThreadRecorder.Dispose();
      _gcAllocRecorder.Dispose();
      _batchesRecorder.Dispose();
      _setPassRecorder.Dispose();
      _trianglesRecorder.Dispose();
      _chunks.Clear();
      if (path != null) {
        Debug.Log($"[BeaverBreeze] Performance recording: {_rows} frames over {seconds:F0} s written to {path}");
      }
      try {
        _notifications.SendNotification(path != null ? $"Beaver Breeze: performance report written to {path}"
                                            : "Beaver Breeze: performance recording stopped (nothing recorded)");
      } catch (Exception) {
        // Unloading: no notifications any more.
      }
    }

    // ---- Per frame ---------------------------------------------------------------------------------------------

    private static readonly string[] Columns = {
        "time_s", "frame_ms", "ticks", "game_ticks_ms", "tick_singletons_game_ms", "tick_singletons_mod_ms",
        "tick_components_game_ms", "tick_components_mod_ms", "parallel_schedule_ms", "parallel_wait_ms",
        "parallel_tick_max_ms", "update_singletons_game_ms", "update_singletons_mod_ms",
        "late_update_singletons_game_ms", "late_update_singletons_mod_ms", "update_components_game_ms",
        "update_components_mod_ms", "late_update_components_ms", "unmeasured_ms", "gc_collections",
        "gc_alloc_kb", "main_thread_alloc_kb", "heap_growth_kb", "heap_mb", "unity_main_thread_ms", "cpu_frame_ms", "gpu_frame_ms", "batches", "setpass_calls",
        "triangles_k",
    };

    private enum C {
      Time, Frame, Ticks, GameTicks, TickSingletonsGame, TickSingletonsMod, TickComponentsGame, TickComponentsMod,
      ParallelSchedule, ParallelWait, ParallelTickMax, UpdateSingletonsGame, UpdateSingletonsMod,
      LateSingletonsGame, LateSingletonsMod, UpdateComponentsGame, UpdateComponentsMod, LateComponents, Unmeasured,
      GcCollections, GcAllocKb, MainAllocKb, HeapGrowthKb, HeapMb, UnityMainThread, CpuFrame, GpuFrame, Batches, SetPass, TrianglesK, Count,
    }

    private static int ColumnCount => (int) C.Count + BreezePerf.MainThread.Length;

    public void LateUpdateSingleton() {
      ApplySuspension(insideTick: false);
      if (!IsRecording) {
        return;
      }
      FrameTimingManager.CaptureFrameTimings();
      if (_baseline && !PerfProbes.Suspended) {
        return;  // waiting for a safe moment to suspend the mod
      }
      if (!_baselineTaken) {
        // The first frames after hooking compile the hooks (first calls): start a few frames later.
        if (++_framesBeforeBaseline >= 3) {
          TakeBaseline();
        }
        return;
      }
      var now = Stopwatch.GetTimestamp();
      var row = NextRow();
      // Wall time since the previous frame's LateUpdate: the same span as the timed methods' deltas (Unity's delta
      // time describes the previous frame, so a hitch would show one frame late).
      var frameMs = Seconds(now - _lastTimestamp) * 1000.0;
      row[(int) C.Time] = (float) Seconds(now - _startTimestamp);
      row[(int) C.Frame] = (float) frameMs;
      row[(int) C.Ticks] = _frameTicks;
      row[(int) C.GameTicks] = _ticker != null ? (float) (_ticker.LengthOfLastTickInSeconds * 1000.0) : float.NaN;
      row[(int) C.ParallelTickMax] = (float) _frameParallelMs;
      _frameTicks = 0;
      _frameParallelMs = 0;

      var slots = PerfProbes.Slots;
      for (var i = 0; i < slots.Count; i++) {
        var slot = slots[i];
        var ticks = slot.Ticks;
        var ms = Seconds(ticks - slot.FrameTicks) * 1000.0;
        slot.FrameTicks = ticks;
        _slotFrameMs[i] = ms;
        if (ms > slot.MaxFrameMs) {
          slot.MaxFrameMs = ms;
        }
        var column = ColumnOf(slot);
        if (column >= 0) {
          row[column] += (float) ms;
        }
      }
      var measured = row[(int) C.GameTicks] + row[(int) C.UpdateSingletonsGame] + row[(int) C.UpdateSingletonsMod]
                     + row[(int) C.LateSingletonsGame] + row[(int) C.LateSingletonsMod]
                     + row[(int) C.UpdateComponentsGame] + row[(int) C.UpdateComponentsMod]
                     + row[(int) C.LateComponents];
      row[(int) C.Unmeasured] = (float) frameMs - (float.IsNaN(measured) ? 0f : measured);

      var collections = 0;
      for (var g = 0; g < 3; g++) {
        var count = GC.CollectionCount(g);
        collections += count - _gcLast[g];
        _gcLast[g] = count;
      }
      row[(int) C.GcCollections] = collections;
      // Main thread: exact bytes, or (heap mode) the heap's growth seen from here. Heap: all threads, skipping
      // frames with a collection (the heap shrinks).
      var mainBytes = BreezePerf.AllocatedBytes();
      row[(int) C.MainAllocKb] = BreezePerf.ExactAllocations ? (mainBytes - _mainBytesLast) / 1024f : float.NaN;
      _mainBytesLast = mainBytes;
      var heap = GC.GetTotalMemory(false);
      row[(int) C.HeapGrowthKb] = collections == 0 ? Math.Max(0, heap - _heapLast) / 1024f : float.NaN;
      row[(int) C.HeapMb] = heap / (1024f * 1024f);
      _heapLast = heap;
      _heapMin = Math.Min(_heapMin, heap);
      _heapMax = Math.Max(_heapMax, heap);
      row[(int) C.GcAllocKb] = Last(_gcAllocRecorder, 1f / 1024f);
      row[(int) C.UnityMainThread] = Last(_mainThreadRecorder, 1e-6f);
      row[(int) C.Batches] = Last(_batchesRecorder, 1f);
      row[(int) C.SetPass] = Last(_setPassRecorder, 1f);
      row[(int) C.TrianglesK] = Last(_trianglesRecorder, 1e-3f);
      if (FrameTimingManager.GetLatestTimings(1, _frameTimings) > 0) {
        row[(int) C.CpuFrame] = (float) _frameTimings[0].cpuFrameTime;
        row[(int) C.GpuFrame] = (float) _frameTimings[0].gpuFrameTime;
      } else {
        row[(int) C.CpuFrame] = row[(int) C.GpuFrame] = float.NaN;
      }
      for (var i = 0; i < BreezePerf.MainThread.Length; i++) {
        var total = BreezePerf.MainThread[i].Peek().TotalMs;
        row[(int) C.Count + i] = (float) (total - _mainLast[i]);
        _mainLast[i] = total;
      }
      _lastTimestamp = now;
      KeepSpike(row, frameMs);
      FlushRow();
    }

    private static int ColumnOf(PerfProbes.Slot slot) {
      return slot.Kind switch {
          Kind.TickSingleton => (int) (slot.IsMod ? C.TickSingletonsMod : C.TickSingletonsGame),
          Kind.TickComponent => (int) (slot.IsMod ? C.TickComponentsMod : C.TickComponentsGame),
          Kind.ParallelTickStart => (int) C.ParallelSchedule,
          Kind.ParallelTickWait => (int) C.ParallelWait,
          Kind.UpdateSingleton => (int) (slot.IsMod ? C.UpdateSingletonsMod : C.UpdateSingletonsGame),
          Kind.LateUpdateSingleton => (int) (slot.IsMod ? C.LateSingletonsMod : C.LateSingletonsGame),
          Kind.UpdateComponent => (int) (slot.IsMod ? C.UpdateComponentsMod : C.UpdateComponentsGame),
          Kind.LateUpdateComponent => (int) C.LateComponents,
          _ => -1,  // ModPatched: nested in the others
      };
    }

    private static float Last(ProfilerRecorder recorder, float scale) =>
        recorder.Valid && recorder.Count > 0 ? recorder.LastValue * scale : float.NaN;

    /// <summary>A cleared buffer for the next frame's row; FlushRow copies it into the chunks.</summary>
    private float[] NextRow() {
      if (_rows / ChunkRows == _chunks.Count) {
        _chunks.Add(new float[ChunkRows * ColumnCount]);
      }
      _rowBuffer ??= new float[ColumnCount];
      Array.Clear(_rowBuffer, 0, _rowBuffer.Length);
      return _rowBuffer;
    }

    private float[] _rowBuffer;

    private void FlushRow() {
      Array.Copy(_rowBuffer, 0, _chunks[_rows / ChunkRows], _rows % ChunkRows * ColumnCount, ColumnCount);
      _rows++;
    }

    private float Cell(int row, int column) =>
        _chunks[row / ChunkRows][row % ChunkRows * ColumnCount + column];

    // ---- Spikes -------------------------------------------------------------------------------------------------

    private sealed class Spike {
      public float Time;
      public double FrameMs;
      public float GameTicksMs;
      public int Ticks;
      public int GcCollections;
      public List<(string Name, double Ms)> Top;
    }

    private void KeepSpike(float[] row, double frameMs) {
      if (_spikes.Count >= SpikeCount && frameMs <= _spikes[_spikes.Count - 1].FrameMs) {
        return;
      }
      var candidates = new List<(string, double)>();
      var slots = PerfProbes.Slots;
      for (var i = 0; i < slots.Count; i++) {
        if (_slotFrameMs[i] > 0.05) {
          candidates.Add((Label(slots[i]), _slotFrameMs[i]));
        }
      }
      for (var i = 0; i < BreezePerf.MainThread.Length; i++) {
        var ms = row[(int) C.Count + i];
        if (ms > 0.05f) {
          candidates.Add(("[mod counter] " + BreezePerf.MainThread[i].Name, ms));
        }
      }
      var spike = new Spike {
          Time = row[(int) C.Time], FrameMs = frameMs, GameTicksMs = row[(int) C.GameTicks],
          Ticks = (int) row[(int) C.Ticks], GcCollections = (int) row[(int) C.GcCollections],
          Top = candidates.OrderByDescending(c => c.Item2).Take(SpikeContributors).ToList(),
      };
      _spikes.Add(spike);
      _spikes.Sort((a, b) => b.FrameMs.CompareTo(a.FrameMs));
      if (_spikes.Count > SpikeCount) {
        _spikes.RemoveAt(_spikes.Count - 1);
      }
    }

    private static string Label(PerfProbes.Slot slot) {
      var kind = slot.Kind switch {
          Kind.TickSingleton => "tick",
          Kind.ParallelTickStart => "parallel schedule",
          Kind.ParallelTickWait => "parallel wait",
          Kind.TickComponent => "tick component",
          Kind.UpdateSingleton => "update",
          Kind.LateUpdateSingleton => "late update",
          Kind.UpdateComponent => "update component",
          Kind.LateUpdateComponent => "late update component",
          _ => "patched by Beaver Breeze",
      };
      var source = slot.Source == PerfProbes.GameSource ? "" : $" <{slot.Source}>";
      var patched = slot.PatchedByMod && slot.Kind != Kind.ModPatched ? " (+Beaver Breeze patch)" : "";
      return $"[{kind}] {slot.Name}{source}{patched}";
    }

    // ---- Report -------------------------------------------------------------------------------------------------

    private string Write(double seconds, List<(long Timestamp, string Text)> events) {
      var stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
      var folder = Application.persistentDataPath;
      var csvPath = Path.Combine(folder, $"BeaverBreeze_perf_{stamp}.csv");
      var txtPath = Path.Combine(folder, $"BeaverBreeze_perf_{stamp}.txt");
      File.WriteAllText(csvPath, Csv());
      File.WriteAllText(txtPath, Report(seconds, events, Path.GetFileName(csvPath)));
      return txtPath;
    }

    private string Csv() {
      var inv = CultureInfo.InvariantCulture;
      var sb = new StringBuilder();
      sb.Append(string.Join(",", Columns));
      foreach (var counter in BreezePerf.MainThread) {
        sb.Append(",mod_").Append(counter.Name.Replace(' ', '_'));
      }
      sb.AppendLine();
      for (var r = 0; r < _rows; r++) {
        for (var c = 0; c < ColumnCount; c++) {
          if (c > 0) {
            sb.Append(',');
          }
          var v = Cell(r, c);
          sb.Append(float.IsNaN(v) ? "" : v.ToString(c == (int) C.Time ? "F3" : "0.###", inv));
        }
        sb.AppendLine();
      }
      return sb.ToString();
    }

    private double Mean(C column) => Mean((int) column);

    private double Mean(int column) {
      double sum = 0;
      var n = 0;
      for (var r = 0; r < _rows; r++) {
        var v = Cell(r, column);
        if (!float.IsNaN(v)) {
          sum += v;
          n++;
        }
      }
      return n == 0 ? double.NaN : sum / n;
    }

    private string Report(double seconds, List<(long Timestamp, string Text)> events, string csvName) {
      var inv = CultureInfo.InvariantCulture;
      var sb = new StringBuilder();
      var frames = _rows;
      var frameMs = new double[frames];
      for (var r = 0; r < frames; r++) {
        frameMs[r] = Cell(r, (int) C.Frame);
      }
      var avgFrame = frameMs.Average();
      Array.Sort(frameMs);
      double Pct(double p) => frameMs[Math.Min(frames - 1, (int) (p * (frames - 1)))];
      string F(double v, string format = "F2") => double.IsNaN(v) ? "n/a" : v.ToString(format, inv);

      sb.AppendLine(_baseline ? "BEAVER BREEZE PERFORMANCE RECORDING: BASELINE (MOD SUSPENDED)"
                        : "BEAVER BREEZE PERFORMANCE RECORDING");
      if (_baseline) {
        sb.AppendLine($"Beaver Breeze was suspended: its game patches removed (vanilla wind, windmills, evaporation, "
                      + $"no smog on soil/water/beavers) and {_skippedMethods} of its update methods skipped. Its "
                      + "memory stays allocated and the smog haze keeps its last picture.");
      }
      sb.AppendLine($"Written {DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", inv)}; per-frame data in {csvName}");
      sb.AppendLine($"Recorded {seconds:F1} s, {frames} frames, {_totalTicks} game ticks "
                    + $"({_totalTicks / Math.Max(seconds, 0.001):F1} ticks/s)");
      sb.AppendLine($"Timed {_hooked} methods ({PerfProbes.Skipped} could not be timed); hooking took {_installMs:F0} ms "
                    + "before the recording (left out)");
      sb.AppendLine();
      sb.AppendLine("== CONTEXT (at the start) ==");
      sb.Append(_context);
      sb.AppendLine($"  at the end: {_treeSwayService.Describe()}, plant cells {_plantAirService.Covers.Count:N0}");
      sb.AppendLine();

      sb.AppendLine("== FRAMES ==");
      sb.AppendLine($"  average {avgFrame:F2} ms = {1000.0 / avgFrame:F1} FPS");
      sb.AppendLine($"  p50 {Pct(0.5):F2} ms, p90 {Pct(0.9):F2}, p95 {Pct(0.95):F2}, p99 {Pct(0.99):F2}, "
                    + $"max {frameMs[frames - 1]:F2}");
      var gc = _gcLast.Select((c, g) => c - _gcStart[g]).ToArray();
      sb.AppendLine($"  GC collections: gen0 {gc[0]}, gen1 {gc[1]}, gen2 {gc[2]}; "
                    + $"allocated {F(Mean(C.GcAllocKb), "F1")} KB/frame (Unity counter; n/a = not exposed)");
      sb.AppendLine($"  memory: heap {_heapMin / 1048576.0:F0}..{_heapMax / 1048576.0:F0} MB; grows "
                    + $"{F(Mean(C.HeapGrowthKb), "F1")} KB/frame = {F(Mean(C.HeapGrowthKb) * frames / seconds / 1024, "F1")} MB/s "
                    + $"(all threads; frames with a collection left out)"
                    + (BreezePerf.ExactAllocations ? $"; main thread allocates {F(Mean(C.MainAllocKb), "F1")} KB/frame" : ""));
      sb.AppendLine($"  allocation counting: {(BreezePerf.ExactAllocations ? "exact, per thread" : "heap size only (a method's bytes also hold other threads' allocations made meanwhile)")}");
      sb.AppendLine($"  Unity main thread {F(Mean(C.UnityMainThread))} ms; FrameTimingManager CPU frame "
                    + $"{F(Mean(C.CpuFrame))} ms, GPU frame {F(Mean(C.GpuFrame))} ms (0 or n/a = not available)");
      sb.AppendLine($"  rendering: {F(Mean(C.Batches), "F0")} batches, {F(Mean(C.SetPass), "F0")} SetPass calls, "
                    + $"{F(Mean(C.TrianglesK), "F0")}k triangles per frame");
      sb.AppendLine();

      sb.AppendLine("== WHERE THE AVERAGE FRAME GOES (ms/frame, share of the frame) ==");
      void Line(string name, double ms, string indent = "  ") =>
          sb.AppendLine($"{indent}{name,-52} {F(ms),8} {(double.IsNaN(ms) ? "" : $"{100 * ms / avgFrame,5:F1}%")}");
      Line("game ticks (all tick work run in the frame)", Mean(C.GameTicks));
      Line("tick singletons, game + other mods", Mean(C.TickSingletonsGame), "    ");
      Line("tick singletons, Beaver Breeze", Mean(C.TickSingletonsMod), "    ");
      Line("entity tick components, game + other mods", Mean(C.TickComponentsGame), "    ");
      Line("entity tick components, Beaver Breeze", Mean(C.TickComponentsMod), "    ");
      Line("scheduling the game's parallel tasks", Mean(C.ParallelSchedule), "    ");
      Line("waiting for the game's parallel tasks", Mean(C.ParallelWait), "    ");
      Line("update singletons, game + other mods", Mean(C.UpdateSingletonsGame));
      Line("update singletons, Beaver Breeze", Mean(C.UpdateSingletonsMod));
      Line("late update singletons, game + other mods", Mean(C.LateSingletonsGame));
      Line("late update singletons, Beaver Breeze", Mean(C.LateSingletonsMod));
      Line("entity update components, game + other mods", Mean(C.UpdateComponentsGame));
      Line("entity update components, Beaver Breeze", Mean(C.UpdateComponentsMod));
      Line("entity late update components", Mean(C.LateComponents));
      Line("everything else (rendering, UI, Unity, GPU waits)", Mean(C.Unmeasured));
      sb.AppendLine();
      var modInGame = new[] { BreezePerf.WindmillWind, BreezePerf.SmogBeavers, BreezePerf.EvaporationApply,
                              BreezePerf.GpuReadback };
      var modInGameMs = modInGame.Sum(c => Mean((int) C.Count + Array.IndexOf(BreezePerf.MainThread, c)));
      var modTotal = Mean(C.TickSingletonsMod) + Mean(C.TickComponentsMod) + Mean(C.UpdateSingletonsMod)
                     + Mean(C.LateSingletonsMod) + Mean(C.UpdateComponentsMod) + modInGameMs;
      Line("BEAVER BREEZE ON THE MAIN THREAD, in all", modTotal);
      sb.AppendLine("    (its singletons and components, plus its code inside game methods: windmill local wind, "
                    + "smog on beavers, evaporation apply, GPU readback copy)");
      sb.AppendLine();

      sb.AppendLine($"== TOP {TopCount} TIMED METHODS (ms/frame over the recording) ==");
      sb.AppendLine($"  {"what",-84} {"ms/frame",9} {"calls/frame",12} {"max call ms",12} {"max frame ms",13}");
      var slots = PerfProbes.Slots;
      foreach (var slot in slots.OrderByDescending(s => s.Ticks - s.StartTicks).Take(TopCount)) {
        var ms = Seconds(slot.Ticks - slot.StartTicks) * 1000.0 / frames;
        var calls = (double) (slot.Calls - slot.StartCalls) / frames;
        sb.AppendLine($"  {Label(slot),-84} {ms,9:F3} {calls,12:F1} {Seconds(slot.MaxTicks) * 1000.0,12:F2} "
                      + $"{slot.MaxFrameMs,13:F2}");
      }
      sb.AppendLine();
      sb.AppendLine("== BEAVER BREEZE: EVERY TIMED METHOD AND COUNTER ==");
      foreach (var slot in slots.Where(s => s.IsMod || s.PatchedByMod)
                                .OrderByDescending(s => s.Ticks - s.StartTicks)) {
        var ms = Seconds(slot.Ticks - slot.StartTicks) * 1000.0 / frames;
        var calls = (double) (slot.Calls - slot.StartCalls) / frames;
        sb.AppendLine($"  {Label(slot),-84} {ms,9:F3} {calls,12:F1} {Seconds(slot.MaxTicks) * 1000.0,12:F2} "
                      + $"{slot.MaxFrameMs,13:F2}");
      }
      for (var i = 0; i < BreezePerf.MainThread.Length; i++) {
        var reading = BreezePerf.MainThread[i].Peek();
        var calls = (double) (reading.Calls - _mainStart[i].Calls) / frames;
        sb.AppendLine($"  {"[mod counter] " + BreezePerf.MainThread[i].Name,-84} {Mean((int) C.Count + i),9:F3} "
                      + $"{calls,12:F1}");
      }
      sb.AppendLine();

      sb.AppendLine("== WHO ALLOCATES MEMORY (main thread; what the garbage collector later has to clean up) ==");
      sb.AppendLine($"  {"what",-84} {"KB/frame",9} {"MB/min",8} {"bytes/call",11}");
      var minutes = seconds / 60.0;
      foreach (var slot in slots.Where(s => s.Bytes - s.StartBytes > 0)
                                .OrderByDescending(s => s.Bytes - s.StartBytes).Take(TopCount)) {
        var bytes = slot.Bytes - slot.StartBytes;
        var calls = Math.Max(1L, slot.Calls - slot.StartCalls);
        sb.AppendLine($"  {Label(slot),-84} {bytes / 1024.0 / frames,9:F2} {bytes / 1048576.0 / minutes,8:F2} "
                      + $"{bytes / (double) calls,11:F0}");
      }
      for (var i = 0; i < BreezePerf.MainThread.Length; i++) {
        var bytes = BreezePerf.MainThread[i].Peek().Bytes - _mainStart[i].Bytes;
        if (bytes > 0) {
          sb.AppendLine($"  {"[mod counter] " + BreezePerf.MainThread[i].Name,-84} {bytes / 1024.0 / frames,9:F2} "
                        + $"{bytes / 1048576.0 / minutes,8:F2}");
        }
      }
      sb.AppendLine("  (nested: a method's bytes include what the methods it calls allocate)");
      sb.AppendLine();

      sb.AppendLine("== BACKGROUND THREADS ==");
      for (var i = 0; i < BreezePerf.Workers.Length; i++) {
        var now = BreezePerf.Workers[i].Peek();
        var calls = now.Calls - _workerStart[i].Calls;
        var total = now.TotalMs - _workerStart[i].TotalMs;
        sb.AppendLine(calls == 0
            ? $"  {BreezePerf.Workers[i].Name}: no job"
            : $"  {BreezePerf.Workers[i].Name}: {calls} jobs, {total / calls:F1} ms/job, "
              + $"{total / 1000.0 / seconds * 100:F0}% of one core's time on average, allocates "
              + $"{(now.Bytes - _workerStart[i].Bytes) / 1048576.0 / minutes:F2} MB/min");
      }
      sb.AppendLine($"  ticks skipped because a job was still running: air {BreezePerf.AirDroppedTicks - _airDroppedStart}, "
                    + $"smog {BreezePerf.SmogDroppedTicks - _smogDroppedStart}");
      sb.AppendLine($"  game's parallel tick (schedule to last task done): average "
                    + $"{(_totalTicks > 0 ? _parallelSumMs / _totalTicks : double.NaN):F2} ms, max {_parallelMaxMs:F2} ms "
                    + "(grows when the game's workers share the cores with ours)");
      var sampled = new[] { BreezePerf.SoilPatch, BreezePerf.WaterPatch };
      for (var i = 0; i < sampled.Length; i++) {
        var (calls, ms) = sampled[i].Read();
        calls -= _sampledStart[i].Calls;
        ms -= _sampledStart[i].Ms;
        sb.AppendLine($"  {sampled[i].Name}: ~{calls / Math.Max(1L, _totalTicks):N0} calls/tick, "
                      + $"~{ms / Math.Max(1L, _totalTicks):F3} ms/tick of worker time (sampled 1 in "
                      + $"{BreezePerf.SampledCounter.SampleEvery}; includes the timer's own cost)");
      }
      sb.AppendLine();

      sb.AppendLine($"== THE {SpikeCount} SLOWEST FRAMES ==");
      var eventTimes = events.Select(e => (Time: Seconds(e.Timestamp - _startTimestamp), e.Text)).ToList();
      foreach (var spike in _spikes) {
        sb.AppendLine($"  t={spike.Time:F2} s: {spike.FrameMs:F1} ms, {spike.Ticks} tick(s) taking "
                      + $"{F(spike.GameTicksMs, "F1")} ms, GC collections {spike.GcCollections}");
        foreach (var (name, ms) in spike.Top) {
          sb.AppendLine($"      {ms,8:F2} ms  {name}");
        }
        foreach (var e in eventTimes.Where(e => e.Time <= spike.Time + 0.05
                                                && e.Time >= spike.Time - spike.FrameMs / 1000.0 - 0.5)) {
          sb.AppendLine($"      event at t={e.Time:F2} s: {e.Text}");
        }
      }
      sb.AppendLine();

      sb.AppendLine("== EVENTS ==");
      if (eventTimes.Count == 0) {
        sb.AppendLine("  none");
      }
      foreach (var e in eventTimes.Take(400)) {
        sb.AppendLine($"  t={e.Time,8:F2} s  {e.Text}");
      }
      if (eventTimes.Count > 400) {
        sb.AppendLine($"  ... and {eventTimes.Count - 400} more");
      }
      sb.AppendLine();

      sb.AppendLine("== HOOK OVERHEAD ==");
      var hookCalls = slots.Sum(s => s.Calls - s.StartCalls) / (double) frames;
      sb.AppendLine($"  {hookCalls:F0} timed calls per frame x ~{_hookCostMs * 1000:F2} us = "
                    + $"~{hookCalls * _hookCostMs:F2} ms/frame added by the recording itself (spread over the timed "
                    + "methods, mostly the per-entity components)");
      return sb.ToString();
    }

    private string Context() {
      var sb = new StringBuilder();
      var grid = _windGridService.Grid;
      sb.AppendLine($"  air grid: {(grid == null ? "none" : $"{grid.Nx}x{grid.Ny}x{grid.Nz} = {grid.Nx * grid.Ny * grid.Nz:N0} cells")}, "
                    + $"cell size {_settings.CellSize.Value}");
      sb.AppendLine($"  air flow backend: {_airFlowService.Backend}; steps/tick {_settings.AirStepsPerTick.Value}, "
                    + $"momentum {_settings.AirAdvection.Value}, readbacks/s {_settings.AirReadbacksPerSecond.Value}");
      sb.AppendLine($"  smog: {_settings.SmogEnabled.Value}, steps/tick setting {_settings.SmogStepsPerTick.Value} "
                    + $"(0 = automatic), working industry emitters {_smogService.ActiveEmitters}, "
                    + $"plant cells {_plantAirService.Covers.Count:N0}");
      sb.AppendLine($"  visuals: level {_settings.AirVisualsLevel}, particles {_settings.AirParticlePercent.Value}%, "
                    + $"streaks {_settings.WindStreaks.Value}, leaves {_settings.WindLeaves.Value}, "
                    + $"smog haze {_settings.SmogHaze.Value}, tree sway {_settings.TreeSway.Value}, "
                    + $"overlay {_settings.Debug(_settings.ShowOverlay)}");
      sb.AppendLine($"  machine: {SystemInfo.processorType} ({SystemInfo.processorCount} threads), "
                    + $"{SystemInfo.systemMemorySize} MB RAM; {SystemInfo.graphicsDeviceName} "
                    + $"({SystemInfo.graphicsDeviceType}, {SystemInfo.graphicsMemorySize} MB)");
      sb.AppendLine($"  screen {Screen.width}x{Screen.height}, vSync {QualitySettings.vSyncCount}, "
                    + $"target FPS {Application.targetFrameRate}, quality level {QualitySettings.GetQualityLevel()}");
      sb.AppendLine($"  game objects found: Ticker {(_ticker != null ? "yes" : "NO")}, tick service "
                    + $"{(_tickService != null ? "yes" : "NO")}");
      return sb.ToString();
    }

    private static double Seconds(long stopwatchTicks) => stopwatchTicks / (double) Stopwatch.Frequency;

  }
}
