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
    /// <summary>Estimated main-thread ms/frame of its too-hot methods (from bursts), and how many have one.</summary>
    public readonly double EstimatedMs;
    public readonly int Estimated;
    /// <summary>A short note shown beside the name (the profiler's own row: its parts).</summary>
    public readonly string Note;

    public ModReading(string name, double mainMsPerFrame, int hotMethods, double estimatedMs = 0, int estimated = 0,
        string note = null) {
      Note = note;
      Name = name;
      MainMsPerFrame = mainMsPerFrame;
      HotMethods = hotMethods;
      EstimatedMs = estimatedMs;
      Estimated = estimated;
    }
  }

  public sealed class Recorder : ILoadableSingleton, IUnloadableSingleton, ITickableSingleton,
      IUpdatableSingleton, ILateUpdatableSingleton {
    private readonly ISingletonRepository _singletons;
    private readonly ModRepository _mods;
    private readonly AdvancedTimingSection _timing;
    private readonly RecordingSection _recordingSettings;
    private readonly GameDiagnostics _diagnostics;
    private readonly ModMetrics _modMetrics = new ModMetrics();
    private HotMethodCache _hotCache;
    private bool _writeCsv;
    private int _capSeconds;
    private int _hotMethodLimit;
    internal int HotMethodLimit => _hotMethodLimit;
    private int _deepHookLimit;
    private string _deepMod;
    private double _installMs;
    private bool _sampleHot;
    private bool _frameOnly;
    private bool _phaseMode;
    private SourceMap _sourceMap;
    private string _frameIncidents = "", _incidentCoverage = "disabled";
    private int _incidentHookCount;
    internal string IncidentCoverage => _incidentCoverage;
    internal string[] SourceEvidence => _sourceMap?.Evidence ?? Array.Empty<string>();
    private bool _phaseWorkers;
    internal bool PhaseMode => _phaseMode;
    internal bool PhaseWorkers => _phaseWorkers;
    private string CaptureName => _frameOnly ? "frame only" : !_phaseMode ? "methods"
        : _phaseWorkers ? "phases (experimental; workers on)" : "phases (experimental; workers off)";
    private bool _simulationProgressAvailable;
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
    private FrameIntervalLedger _intervals;
    private SimulationProgress _lastProgress = new SimulationProgress();
    private SimulationProgress _currentProgress = new SimulationProgress();
    private SimulationProgress _acceptedProgress = new SimulationProgress();
    private int _slotCount;
    internal LiveHistory Live { get; private set; } = new LiveHistory();
    private FrameHistory _history = new FrameHistory();
    private FrameHistory _idleFrames = new FrameHistory();
    private long _idleLastFrame;
    private long _idleSamplingStarted;
    private StutterLog _stutters = new StutterLog();
    private int _lastCollections;
    private long _ownRecorderTicks, _ownPanelTicks;
    private long _acceptedRecorderTicks, _acceptedPanelTicks;
    private string _selfName;
    private readonly StutterMethod[] _top = new StutterMethod[3];
    internal StutterLog Stutters => _stutters;
    /// <summary>A recording to a report file is wanted (the record button or key, or the setting at load).</summary>
    private bool _pendingRecord;
    private bool _pendingStop;
    private bool _pendingUninstall;
    /// <summary>The panel is open: measure live (no file, no time limit) when no recording runs.</summary>
    private bool _wantLive;
    private bool _loadHookRequested;
    /// <summary>The hook options the installed hooks were made with: a session with the same ones reuses them.</summary>
    private string _hookConfig;
    /// <summary>The deep mod and hook limit of the hooks installed (null: none).</summary>
    private string _deepConfig;
    /// <summary>Frames kept in a live session (older ones are dropped; the live results need only the last minute).</summary>
    private const int LiveKeptFrames = 40000;
    private bool _checkAutoStart;
    private readonly StringBuilder _csvChunk = new StringBuilder();
    private readonly Queue<FrameEvidence> _pendingCsvFrames = new Queue<FrameEvidence>();
    private FrameCsvSpool _csvSpool;
    private FrameEvidenceSummary _evidence = new FrameEvidenceSummary();
    private readonly Dictionary<string, int> _sourceColumnIndex = new Dictionary<string, int>();
    private long _lastEvidenceRecorderTicks, _lastEvidencePanelTicks, _lastEvidenceCalls;
    private int _lastEvidenceCoverageVersion = -1, _evidenceHookCount, _evidenceHotCount;
    private long _csvEnqueueTicks;
    private string _csvError;
    private readonly List<ModColumn> _modColumns = new List<ModColumn>();
    private sealed class ModColumn {
      public string Name;
      public string CsvName;
      public Probes.Slot[] Slots;
    }
    public static Recorder Instance { get; private set; }
    /// <summary>Measuring: a live session or a recording to a file.</summary>
    public bool IsRecording { get; private set; }
    /// <summary>The session is a recording that writes a report when it stops (else it is live only).</summary>
    public bool SavesReport { get; private set; }
    /// <summary>A recording to a file was asked for and starts at the next safe moment.</summary>
    public bool IsStarting => _pendingRecord;
    /// <summary>The panel asked for live measuring that has not started yet.</summary>
    public bool IsStartingLive => (_wantLive || _loadHookRequested) && !IsRecording;
    public string DeepMod => _deepMod;
    public long Frames => _frames;
    public long TicksRecorded => _intervals?.AcceptedVisits ?? 0;
    public double AverageFrameMs => _history.AverageMs;
    public double ElapsedSeconds => IsRecording ? ActiveSeconds(Stopwatch.GetTimestamp()) : 0;
    public double TicksPerSecond => _intervals == null || _intervals.AcceptedMilliseconds <= 0 ? 0
        : _intervals.AcceptedVisits * 1000.0 / _intervals.AcceptedMilliseconds;
    internal bool SimulationProgressAvailable => _simulationProgressAvailable;
    internal bool FrameOnly => _frameOnly;
    internal ReportPhase[] ReadPhases() => !_phaseMode ? Array.Empty<ReportPhase>()
        : Probes.Slots.Select(slot => new ReportPhase {
          Name = slot.Method.DeclaringType.Name + "." + slot.Method.Name,
          MainMs = Ms(slot.AcceptedMainTicks), WorkerMs = Ms(slot.AcceptedWorkerTicks),
          Calls = slot.AcceptedCalls
        }).ToArray();
    internal SimulationProgress AcceptedProgress => _acceptedProgress;
    internal FrameSummary RecentFrameSummary => _history.SummarizeRecent(_history.Count - Live.StartFrame);
    internal FrameSummary IdleFrameSummary => _idleFrames.SummarizeRecent(300);
    internal float[] IdleFrames => _idleFrames.Recent(300);
    internal float[] RecentFrames(int maximum) => _history.Recent(maximum);
    internal DiagnosticsSnapshot ReadDiagnostics() => _diagnostics.Snapshot();
    internal ModMetric[] ReadModMetrics() => _modMetrics.Snapshot();
    internal double ParallelWaitMsPerFrame => _frames == 0 ? 0
        : Ms(Probes.Slots.Where(slot => slot.MethodKind == Probes.Kind.ParallelTickWait)
            .Sum(slot => slot.AcceptedMainTicks)) / _frames;
    internal ModReading[] ReadSources() {
      var readings = _modColumns.Select(mod => ReadSource(mod.Name, mod.Slots)).ToList();
      readings.Add(ReadSource("Game", Probes.Slots.Where(slot => slot.Source == "Game")));
      var self = readings.FindIndex(reading => reading.Name == _selfName);
      if (self >= 0) {
        var frames = Math.Max(1, Frames - Live.StartFrame);
        var recorder = Ms(_acceptedRecorderTicks - Live.StartRecorder) / frames;
        var panel = Ms(_acceptedPanelTicks - Live.StartPanel) / frames;
        var hooks = Probes.HookCostMs * (Probes.Slots.Sum(s => s.AcceptedMainCalls) - Live.StartCalls) / frames;
        readings[self] = new ModReading(_selfName, recorder + panel + hooks, 0,
            note: "hooks ≈" + hooks.ToString(hooks >= 1 ? "F1" : "F2"));
      }
      return readings.OrderByDescending(source => source.MainMsPerFrame).ToArray();
    }

    private ModReading ReadSource(string name, IEnumerable<Probes.Slot> slots) {
      long ticks = 0;
      var hot = 0;
      var estimated = 0;
      double estimatedMs = 0;
      foreach (var slot in slots) {
        ticks += Live.Read(slot).Main;
        if (slot.TooHot) {
          hot++;
          if (Probes.TryEstimate(slot, out var estimate)) {
            estimated++;
            estimatedMs += estimate.MainMsPerFrame;
          }
        }
      }
      return new ModReading(name, _frames == 0 ? 0 : Ms(ticks) / Math.Max(1, Frames - Live.StartFrame), hot, estimatedMs, estimated);
    }
    public string LastReportPath { get; private set; }

    public Recorder(ISingletonRepository singletons, ModRepository mods, RecordingSection recordingSettings,
        GameDiagnostics diagnostics, AdvancedTimingSection timing) {
      _timing = timing;
      _singletons = singletons;
      _mods = mods;
      _recordingSettings = recordingSettings;
      _diagnostics = diagnostics;
      _diagnostics.StutterUpdated = stutter => _stutters.Reclassify(stutter);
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
      if (IsRecording) Stop(keepHooks: !SafeToUnpatch());
      if (SafeToUnpatch()) {
        try { UninstallHooks(); }
        catch (Exception e) { RetireHooks(false); Debug.LogWarning("[TimberProfiler] Hook removal failed on unload: " + e.Message); }
      } else RetireHooks(false);
      try { IncidentHooks.Uninstall(); }
      catch (Exception e) { Debug.LogWarning("[TimberProfiler] Incident hook removal failed: " + e.Message); }
      if (_focusWatcher != null) UnityEngine.Object.Destroy(_focusWatcher);
      Instance = null;
    }

    public void Tick() {
      var started = Stopwatch.GetTimestamp();
      var wasRecording = IsRecording;
      ApplyPending(insideTick: true);
      if (IsRecording && !_frameOnly && !_phaseMode) Probes.RemoveHotMethods(_frames, _hotMethodLimit);
      if (IsRecording && _sampleHot && !_frameOnly) Probes.StepBursts(_frames);
      if (IsRecording) _ticks++;
      if (wasRecording && IsRecording) _ownRecorderTicks += Stopwatch.GetTimestamp() - started;
    }

    /// <summary>The panel's own time while recording (reading the probes and updating its view).</summary>
    internal void AddPanelTicks(long ticks) {
      if (IsRecording) _ownPanelTicks += ticks;
    }

    /// <summary>
    /// What the profiler itself costs the main thread, ms per frame: its recorder (frame bookkeeping, CSV lines,
    /// stutter captures, bursts, unhooking too-hot methods), its panel, and its hooks (the calibrated cost of a
    /// hooked call, times the timed calls on the main thread; part of it lands inside the timed methods' times).
    /// None of it is hooked: the profiler never times its own methods.
    /// </summary>
    internal (double Recorder, double Panel, double Hooks) OwnCost() {
      if (_frames == 0) return (0, 0, 0);
      long calls = 0;
      foreach (var slot in Probes.Slots) calls += slot.AcceptedMainCalls;
      return (Ms(_acceptedRecorderTicks) / _frames, Ms(_acceptedPanelTicks) / _frames,
          Probes.HookCostMs * calls / _frames);
    }

    public void UpdateSingleton() {
      if (_pendingUninstall && (_wantLive || _loadHookRequested)) _pendingUninstall = false;
      if (_pendingUninstall && SafeToUnpatch()) {
        try {
          UninstallHooks();
          _pendingUninstall = false;
          _hookConfig = _deepConfig = null;
        } catch (Exception e) { Debug.LogWarning("[TimberProfiler] Hook removal deferred: " + e.Message); }
      }
      if (_checkAutoStart) {
        _checkAutoStart = false;
        if (_recordingSettings.AutoRecordOnLoad.Value) {
          _pendingRecord = true;
          Debug.Log("[TimberProfiler] Automatic recording queued after game load");
        }
      }
      if (IsRecording) SetFocus(Application.isFocused);
      if (IsRecording && SavesReport && ElapsedSeconds > _capSeconds) _pendingStop = true;
      ApplyPending(insideTick: false);
    }

    public void LateUpdateSingleton() {
      if (!IsRecording) {
        var now = Stopwatch.GetTimestamp();
        if (_idleLastFrame != 0) {
          var ms = Ms(now - _idleLastFrame);
          if (ms < 1000) {
            if (_idleSamplingStarted == 0) _idleSamplingStarted = _idleLastFrame;
            _idleFrames.Add(ms, 0);
            _idleFrames.Trim(300);
          }
        }
        _idleLastFrame = now;
        return;
      }
      _idleLastFrame = 0;
      var started = Stopwatch.GetTimestamp();
      MeasureFrame(started);
      if (IsRecording) _ownRecorderTicks += Stopwatch.GetTimestamp() - started;
    }

    private void MeasureFrame(long now) {
      Probes.SplitPhaseFrame(now);
      var excluded = _focus.BeforeFrame(now, _last, _ticks - _lastFrameTicks) || _last == 0;
      var interval = _intervals.Boundary(now, _ticks, excluded, Probes.MetadataVersion, Stopwatch.Frequency);
      _frameIncidents = IncidentHooks.ReadWindow(interval.StartedAt, interval.EndedAt);
      _last = now;
      _lastFrameTicks = _ticks;
      if (interval.Status != IntervalStatus.Accepted) {
        if (interval.Status == IntervalStatus.PartialStart) {
          Probes.BeginFrames();
          _ownRecorderTicks = _ownPanelTicks = 0;
        } else Probes.SkipInterval();
        SimulationHooks.CopyTo(_lastProgress);
        _modMetrics.DrainFrame();
        _lastCollections = GC.CollectionCount(0);
        Probes.NextFrame();
        return;
      }
      var ms = interval.Milliseconds(Stopwatch.Frequency);
      var tickDelta = (int)Math.Min(int.MaxValue, interval.SingletonVisits);
      var stutter = _history.Add(ms, tickDelta);
      if (!SavesReport) _history.Trim(LiveKeptFrames);
      _frames = interval.FrameId;
      var collections = GC.CollectionCount(0);
      var collectionsInFrame = collections - _lastCollections;
      _lastCollections = collections;
      _diagnostics.OnFrame(_frames, ms);
      Stutter stutterRecord = null;
      if (stutter) {
        stutterRecord = CaptureStutter(ms, tickDelta, collectionsInFrame);
        _diagnostics.Watch(stutterRecord);
      }
      Probes.AcceptFrame();
      SimulationHooks.CopyTo(_currentProgress);
      _acceptedProgress.AddDelta(_currentProgress, _lastProgress);
      _currentProgress.CopyInto(_lastProgress);
      _acceptedRecorderTicks = _ownRecorderTicks;
      _acceptedPanelTicks = _ownPanelTicks;
      var frameMetrics = _modMetrics.DrainFrame();
      var evidence = CaptureEvidence(interval, ms, stutterRecord, frameMetrics);
      _evidence.Add(evidence);
      if (_writeCsv) QueueCsv(evidence);
      Probes.NextFrame();
      if (Probes.Slots.Count != _slotCount) {
        // Callers of too-hot methods are hooked during the recording: keep the per-mod columns' lists current.
        _slotCount = Probes.Slots.Count;
        var known = new HashSet<string>(_modColumns.Where(column => column.Name != "Unknown/other")
            .Select(column => column.Name)) { "Game" };
        foreach (var mod in _modColumns)
          mod.Slots = Probes.Slots.Where(s => mod.Name == "Unknown/other"
              ? !known.Contains(s.Source) : s.Source == mod.Name).ToArray();
      }
      Live.Frame(ms, _history.Count, _intervals.AcceptedVisits, _acceptedRecorderTicks,
          _acceptedPanelTicks, Probes.Slots, _acceptedProgress.NaturalCycles, _acceptedProgress.ForcedCycles);
    }

    private FrameEvidence CaptureEvidence(FrameInterval interval, double frameMs, Stutter stutter,
        ModMetric[] metrics) {
      var frame = new FrameEvidence {
        CaptureMode = CaptureName,
        Interval = interval, FrameMs = frameMs, Stutter = stutter,
        Visits = _intervals.AcceptedVisits, NaturalCycles = _acceptedProgress.NaturalCycles,
        ForcedCycles = _acceptedProgress.ForcedCycles,
        SelectedSpeed = _diagnostics.SelectedSpeed, EffectiveSpeed = Time.timeScale,
        ExcludedTotalMs = _intervals.ExcludedMilliseconds,
        ModMs = _writeCsv ? new double[_modColumns.Count] : null,
        ModMetrics = _writeCsv ? string.Join("|", metrics.Select(m => m.Source + "/" + m.Kind + "/"
            + m.Name + "=" + m.Total.ToString("F4", CultureInfo.InvariantCulture))) : null,
        ProfilerWork = Probes.ProfilerWorkThisFrame, Focused = Application.isFocused,
        Incidents = _frameIncidents, BackgroundRunning = Application.runInBackground,
        VSync = QualitySettings.vSyncCount, TargetFps = Application.targetFrameRate
      };
      if (_lastEvidenceCoverageVersion != interval.CoverageVersion) {
        _lastEvidenceCoverageVersion = interval.CoverageVersion;
        _evidenceHookCount = Probes.Slots.Count(slot => !slot.TooHot)
            + (SimulationHooks.Active ? 4 : 0) + _incidentHookCount;
        _evidenceHotCount = Probes.Slots.Count(slot => slot.TooHot);
      }
      frame.HookCount = _evidenceHookCount;
      frame.HotCount = _evidenceHotCount;
      long calls = 0;
      foreach (var slot in Probes.Slots) {
        var mainTicks = ProbeAccounting.Delta(slot.AcceptedMainTicks, slot.LastEvidenceMainTicks);
        var workerTicks = ProbeAccounting.Delta(slot.AcceptedWorkerTicks, slot.LastEvidenceWorkerTicks);
        slot.LastEvidenceMainTicks = slot.AcceptedMainTicks;
        slot.LastEvidenceWorkerTicks = slot.AcceptedWorkerTicks;
        var mainMs = Ms(mainTicks);
        frame.WorkerMs += Ms(workerTicks);
        calls += slot.AcceptedMainCalls;
        if (slot.MethodKind == Probes.Kind.ParallelTickWait) frame.WaitMs += mainMs;
        if (slot.Source == "Game") frame.GameMs += mainMs;
        else if (_sourceColumnIndex.TryGetValue(slot.Source, out var index)) {
          frame.KnownModsMs += mainMs;
          if (frame.ModMs != null) frame.ModMs[index] += mainMs;
        } else {
          frame.UnknownMs += mainMs;
          if (frame.ModMs != null) frame.ModMs[frame.ModMs.Length - 1] += mainMs;
        }
      }
      frame.ResidualMs = frameMs - frame.GameMs - frame.KnownModsMs - frame.UnknownMs;
      frame.RecorderMs = Ms(ProbeAccounting.Delta(_acceptedRecorderTicks, _lastEvidenceRecorderTicks));
      frame.PanelMs = Ms(ProbeAccounting.Delta(_acceptedPanelTicks, _lastEvidencePanelTicks));
      frame.HookEstimateMs = Probes.HookCostMs * ProbeAccounting.Delta(calls, _lastEvidenceCalls);
      _lastEvidenceRecorderTicks = _acceptedRecorderTicks;
      _lastEvidencePanelTicks = _acceptedPanelTicks;
      _lastEvidenceCalls = calls;
      return frame;
    }

    private void QueueCsv(in FrameEvidence frame) {
      _pendingCsvFrames.Enqueue(frame);
      if (_pendingCsvFrames.Count > 9) WriteCsvFrame(_pendingCsvFrames.Dequeue());
    }

    private void WriteCsvFrame(in FrameEvidence frame) {
      if (!_writeCsv) return;
      FrameCsv.Write(_csvChunk, frame);
      if (_csvChunk.Length >= 65536) FlushCsvChunk();
    }

    private void FlushCsvChunk() {
      if (!_writeCsv || _csvChunk.Length == 0) return;
      var started = Stopwatch.GetTimestamp();
      try { _csvSpool.Submit(_csvChunk.ToString()); _csvChunk.Clear(); }
      catch (Exception e) {
        _csvError = e.Message;
        _writeCsv = false;
        Debug.LogWarning("[TimberProfiler] Frame CSV stopped: " + e.Message);
      } finally { _csvEnqueueTicks += Stopwatch.GetTimestamp() - started; }
    }

    /// <summary>
    /// Reads what the stutter frame measured: each timed method's main-thread self time in this frame (kept by the
    /// probes per frame stamp), the wait for the parallel tick, singleton visits, garbage collections, and whether the
    /// profiler itself patched methods. The list of methods is searched only for a stutter.
    /// </summary>
    private Stutter CaptureStutter(double ms, int ticks, int collections) {
      var stamp = Probes.FrameStamp;
      long measured = 0, wait = 0;
      var count = 0;
      foreach (var slot in Probes.Slots) {
        if (slot.FrameStamp != stamp || slot.FrameTicks <= 0) continue;
        measured += slot.FrameTicks;
        if (slot.MethodKind == Probes.Kind.ParallelTickWait) {
          wait += slot.FrameTicks;
          continue;
        }
        var slotMs = Ms(slot.FrameTicks);
        if (count == _top.Length && slotMs <= _top[count - 1].Ms) continue;
        var at = Math.Min(count, _top.Length - 1);
        while (at > 0 && _top[at - 1].Ms < slotMs) {
          if (at < _top.Length) _top[at] = _top[at - 1];
          at--;
        }
        _top[at] = new StutterMethod(slot.Method.DeclaringType?.Name + "." + slot.Method.Name, slot.Source, slotMs);
        if (count < _top.Length) count++;
      }
      var stutter = new Stutter {
        Frame = _frames, Seconds = ElapsedSeconds, FrameMs = ms, Ticks = ticks, Collections = collections,
        MethodTimingAvailable = !_frameOnly,
        ExactWait = _phaseMode,
        Incidents = _frameIncidents,
        Context = (Application.isFocused ? "focused" : "unfocused") + "; background "
            + Application.runInBackground + "; selected " + _diagnostics.SelectedSpeed.ToString("F1", CultureInfo.InvariantCulture)
            + "x; effective " + Time.timeScale.ToString("F1", CultureInfo.InvariantCulture) + "x; vSync "
            + QualitySettings.vSyncCount + "; frame cap " + Application.targetFrameRate,
        WaitMs = Ms(wait), MeasuredMs = Ms(measured), ProfilerWork = Probes.ProfilerWorkThisFrame, WorkDetail = Probes.WorkDetail,
        Top = _top.Take(count).ToArray()
      };
      _stutters.Add(stutter);
      return stutter;
    }

    /// <summary>The record button and key: start a recording to a file, cancel one about to start, or stop and save.</summary>
    public void Toggle() {
      if (SavesReport) _pendingStop = true;
      else _pendingRecord = !_pendingRecord;
    }

    /// <summary>Measure live while the panel is open; nothing is written and there is no time limit.</summary>
    internal void SetLive(bool live) { _wantLive = live; }

    internal void RequestLoadHook() { _loadHookRequested = true; }

    internal void ReleaseLoadHook() { _loadHookRequested = false; }

    internal void SetFocus(bool focused) {
      if (!IsRecording) return;
      if (_focus.SetFocus(focused, Stopwatch.GetTimestamp(), _last, _ticks - _lastFrameTicks)) _last = 0;
    }

    private double ActiveSeconds(long now) {
      return _focus.ActiveTicks(_start, now, _last, _ticks - _lastFrameTicks) / (double)Stopwatch.Frequency;
    }

    private void ApplyPending(bool insideTick) {
      var wantLive = _wantLive || _loadHookRequested;
      var startLive = wantLive && !IsRecording && !_pendingRecord;
      var stopLive = !wantLive && IsRecording && !SavesReport && !_pendingRecord;
      if (!_pendingRecord && !_pendingStop && !startLive && !stopLive) return;
      var safe = insideTick || SafeToUnpatch();
      var noHooksToChange = _recordingSettings.CaptureMode.Value == "Frame only"
          && !Probes.Active && !SimulationHooks.Active;
      if (!safe && !noHooksToChange && !_pendingStop && !stopLive) return;
      // Let the panel refresh with sampled FPS before installing hooks.
      if (!IsRecording && (_pendingRecord || startLive)
          && (_idleSamplingStarted == 0
              || Stopwatch.GetTimestamp() - _idleSamplingStarted < Stopwatch.Frequency * 3 / 2)) return;
      if (_pendingStop) {
        // Saving a recording: back to live measuring if the panel is open, on the same hooks.
        _pendingStop = false;
        if (!IsRecording) return;
        if (wantLive && safe) Start(false);
        else Stop(keepHooks: !safe);
      } else if (_pendingRecord) {
        _pendingRecord = false;
        Start(true);
      } else if (startLive) {
        Start(false);
      } else {
        Stop(keepHooks: !safe);
      }
    }

    private bool SafeToUnpatch() => _tickService == null || _tickService.ParalleTicklIsFinished;

    private static void RetireHooks(bool safe) { IncidentHooks.Retire(); SimulationHooks.Retire(); Probes.Retire(safe); }
    private static void UninstallHooks() {
      try { IncidentHooks.Uninstall(); }
      finally {
        try { SimulationHooks.Uninstall(); }
        finally { Probes.Uninstall(); }
      }
    }

    /// <summary>
    /// Starts a session: a recording to a file (<paramref name="save"/>) or live measuring. A running session ends
    /// first (a recording writes its report); its hooks are kept and their counters zeroed when the hook options
    /// are the same, so switching between live and recording does not stall the game while Harmony patches again.
    /// A deep recording adds its extra hooks on top of the live ones, and live measuring after it keeps them: every
    /// unhook and rehook rewrites the methods' entries, and a mod's own background thread may be running one of
    /// them (rewriting it under that thread crashed the game).
    /// </summary>
    private void Start(bool save) {
      if (_pendingUninstall) _pendingUninstall = false;
      _idleFrames = new FrameHistory();
      _idleLastFrame = 0;
      _idleSamplingStarted = 0;
      var frameOnlyChoice = _recordingSettings.CaptureMode.Value == "Frame only";
      var phaseChoice = _recordingSettings.CaptureMode.Value == "Phases (experimental)";
      var phaseWorkers = phaseChoice && _recordingSettings.PhaseWorkers.Value;
      var deepChoice = _timing.DeepScanMod?.Value;
      var deep = !frameOnlyChoice && !phaseChoice && save && deepChoice != null && deepChoice != "Off" ? deepChoice : null;
      var limit = Math.Max(1, _timing.HotMethodLimit.Value);
      var config = string.Join("|", frameOnlyChoice, phaseChoice, phaseWorkers, _timing.ProbeComponents.Value, _timing.ProbePatches.Value, limit);
      var deepConfig = deep == null ? null : deep + "|" + _timing.DeepHookLimit.Value;
      var keep = Probes.Active && config == _hookConfig && !_timing.RecheckHotMethods.Value
          // Another deep mod, or a plain recording after a deep one (its extra hooks would inflate the report).
          && (deepConfig == _deepConfig || _deepConfig == null || (deepConfig == null && !save));
      var addDeep = keep && deepConfig != null && _deepConfig == null;
      var reuse = keep && !addDeep;
      if (IsRecording) Stop(keepHooks: keep);
      _ticks = _frames = 0;
      _lastFrameTicks = 0;
      Live = new LiveHistory();
      _history = new FrameHistory();
      _stutters = new StutterLog();
      _lastCollections = GC.CollectionCount(0);
      _ownRecorderTicks = _ownPanelTicks = 0;
      _acceptedRecorderTicks = _acceptedPanelTicks = 0;
      _acceptedProgress = new SimulationProgress();
      _lastProgress = new SimulationProgress();
      _currentProgress = new SimulationProgress();
      _modColumns.Clear();
      _sourceColumnIndex.Clear();
      _pendingCsvFrames.Clear();
      _csvChunk.Clear();
      _csvSpool = null;
      _csvError = null;
      _csvEnqueueTicks = 0;
      _evidence = new FrameEvidenceSummary();
      _lastEvidenceRecorderTicks = _lastEvidencePanelTicks = _lastEvidenceCalls = 0;
      _lastEvidenceCoverageVersion = -1;
      if (save) LastReportPath = null;
      try {
        SavesReport = save;
        _frameOnly = frameOnlyChoice;
        _phaseMode = phaseChoice;
        _phaseWorkers = phaseWorkers;
        _writeCsv = save && _recordingSettings.WriteCsv.Value;
        _probeComponents = !_frameOnly && !_phaseMode && _timing.ProbeComponents.Value;
        _probePatches = !_frameOnly && !_phaseMode && _timing.ProbePatches.Value;
        _capSeconds = Math.Max(1, _recordingSettings.RecordCapMinutes.Value) * 60;
        _hotMethodLimit = limit;
        if (!keep) {
          _deepMod = deep;
          _deepHookLimit = _timing.DeepHookLimit.Value;
        }
        if (_sourceMap == null) _sourceMap = new SourceMap(_mods);
        else _sourceMap.Refresh();
        var sourceMap = _sourceMap;
        _selfName = sourceMap.Of(typeof(Recorder).Assembly);
        _sampleHot = !_frameOnly && !_phaseMode && _timing.SampleHot.Value;
        if (_frameOnly) {
          SimulationHooks.Uninstall();
          Probes.PrepareFrameOnly();
          _installMs = 0;
          _deepMod = _deepConfig = null;
          _hookConfig = config;
        } else if (reuse) {
          Probes.ResetCounters();
          SimulationHooks.Reset();
        } else if (addDeep) {
          var installStart = Stopwatch.GetTimestamp();
          Probes.AddDeep(sourceMap, deep, _timing.DeepHookLimit.Value);
          Probes.ResetCounters();
          SimulationHooks.Reset();
          _installMs = Ms(Stopwatch.GetTimestamp() - installStart);
          _deepMod = deep;
          _deepHookLimit = _timing.DeepHookLimit.Value;
          _deepConfig = deepConfig;
        } else {
          SimulationHooks.Uninstall();
          var cacheName = _hotMethodLimit == 2000 ? "hot-methods.txt"
              : "hot-methods-" + _hotMethodLimit + ".txt";
          _hotCache = new HotMethodCache(Path.Combine(Application.persistentDataPath,
              "TimberProfiler", cacheName));
          if (_timing.RecheckHotMethods.Value) {
            _hotCache.Clear();
            _timing.RecheckHotMethods.SetValue(false);
            Debug.Log("[TimberProfiler] Saved hot-method exclusions cleared");
          } else {
            _hotCache.Load();
          }
          var installStart = Stopwatch.GetTimestamp();
          Probes.Install(_singletons, sourceMap, _phaseMode ? null : _hotCache,
              _probeComponents, _probePatches, _deepMod, _deepHookLimit, _phaseMode, _phaseWorkers);
          SimulationHooks.Install();
          _installMs = Ms(Stopwatch.GetTimestamp() - installStart);
          _hookConfig = config;
          _deepConfig = deepConfig;
        }
        _simulationProgressAvailable = !_frameOnly && SimulationHooks.Active;
        IncidentHooks.Start(!_frameOnly && _recordingSettings.AnnotateIncidents.Value);
        _incidentCoverage = IncidentHooks.Status;
        _incidentHookCount = IncidentHooks.Count;
        _diagnostics.Start(_timing.ReadGameTimers.Value);
        if (!_frameOnly && _timing.CollectModMetrics.Value) _modMetrics.Start(sourceMap);
        var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var mod in _mods.EnabledMods) {
          var sourceLabel = sourceMap.Labels[mod];
          var baseName = "mod_" + new string(sourceLabel.ToLowerInvariant()
              .Select(c => char.IsLetterOrDigit(c) ? c : '_').ToArray()).Trim('_') + "_ms";
          var csvName = baseName;
          for (var suffix = 2; !usedNames.Add(csvName); suffix++) csvName = baseName + "_" + suffix;
          _modColumns.Add(new ModColumn {
            Name = sourceLabel,
            CsvName = csvName,
            Slots = Probes.Slots.Where(s => s.Source == sourceLabel).ToArray()
          });
        }
        var knownSources = new HashSet<string>(_modColumns.Select(column => column.Name)) { "Game" };
        _modColumns.Add(new ModColumn {
          Name = _phaseMode ? "Shared phases (game + mods)" : "Unknown/other", CsvName = "unknown_other_ms",
          Slots = Probes.Slots.Where(slot => !knownSources.Contains(slot.Source)).ToArray()
        });
        for (var i = 0; i < _modColumns.Count - 1; i++)
          _sourceColumnIndex[_modColumns[i].Name] = i;
        if (_writeCsv) {
          try {
            var folder = Path.Combine(Application.persistentDataPath, "TimberProfiler");
            Directory.CreateDirectory(folder);
            var pending = Path.Combine(folder, ".pending-" + Guid.NewGuid().ToString("N") + ".csv");
            FrameCsv.Header(_csvChunk, _modColumns.Select(mod => mod.CsvName));
            _csvSpool = new FrameCsvSpool(pending, _csvChunk.ToString());
            _csvChunk.Clear();
          } catch (Exception e) {
            _csvError = e.Message;
            _writeCsv = false;
            Debug.LogWarning("[TimberProfiler] Frame CSV unavailable: " + e.Message);
          }
        }
        _start = _last = Stopwatch.GetTimestamp();
        _intervals = new FrameIntervalLedger(_start);
        SimulationHooks.CopyTo(_lastProgress);
        _focus.Reset(Application.isFocused, _start);
        IsRecording = true;
        Debug.Log("[TimberProfiler] " + (save ? "Recording" : "Live measuring") + " started, "
            + (_frameOnly ? "frame-only capture, no method hooks"
                : _phaseMode ? "experimental shared phases, " + Probes.Slots.Count + " timing hooks"
                : reuse ? "on the hooks already installed"
                : addDeep ? "with " + Probes.DeepMod + "'s methods added to the hooks already installed, "
                    + (Probes.Slots.Count - Probes.CachedHotCount) + " methods hooked"
                : (Probes.Slots.Count - Probes.CachedHotCount)
                + " methods hooked, " + Probes.CachedHotCount + " previously hot methods skipped"));
      } catch (Exception e) {
        SavesReport = false;
        _hookConfig = _deepConfig = null;
        try { UninstallHooks(); }
        catch (Exception removal) { RetireHooks(false); Debug.LogWarning("[TimberProfiler] Hook removal failed after start error: " + removal.Message); }
        _modMetrics.Stop();
        _diagnostics.Stop();
        try { _csvSpool?.Dispose(); } catch (Exception disposal) { Debug.LogWarning("[TimberProfiler] CSV cleanup failed: " + disposal.Message); }
        _csvSpool = null;
        Debug.LogError("[TimberProfiler] Recording could not start: " + e);
      }
    }

    /// <summary>Ends the session; a recording writes its report. <paramref name="keepHooks"/>: the next session reuses them.</summary>
    private void Stop(bool keepHooks = false) {
      var stoppedAt = Stopwatch.GetTimestamp();
      Probes.SplitPhaseFrame(stoppedAt);
      var seconds = ActiveSeconds(stoppedAt);
      var excludedSeconds = _focus.ExcludedTicks(stoppedAt, _last, _ticks - _lastFrameTicks)
          / (double)Stopwatch.Frequency;
      _intervals?.Close(stoppedAt, _ticks, Probes.MetadataVersion, Stopwatch.Frequency);
      var save = SavesReport;
      IsRecording = false;
      SavesReport = false;
      _modMetrics.Stop();
      RetireHooks(SafeToUnpatch());
      if (!keepHooks && SafeToUnpatch()) {
        try { UninstallHooks(); }
        catch (Exception e) { Debug.LogWarning("[TimberProfiler] Hook removal deferred: " + e.Message); _pendingUninstall = true; }
        _hookConfig = _deepConfig = null;
      } else if (!keepHooks || !SafeToUnpatch() && !_wantLive && !_loadHookRequested)
        _pendingUninstall = true;
      _diagnostics.Stop();
      if (_writeCsv) {
        while (_pendingCsvFrames.Count > 0) WriteCsvFrame(_pendingCsvFrames.Dequeue());
        FlushCsvChunk();
      }
      try { _hotCache?.Save(); }
      catch (Exception e) { Debug.LogWarning("[TimberProfiler] Could not save hot-method exclusions: " + e.Message); }
      if (!save) {
        try { _csvSpool?.Dispose(); } catch (Exception e) { Debug.LogWarning("[TimberProfiler] CSV cleanup failed: " + e.Message); }
        _csvSpool = null;
        Debug.Log("[TimberProfiler] Live measuring stopped");
        return;
      }
      try {
        var frameStats = _history.Summarize();
        var folder = Path.Combine(Application.persistentDataPath, "TimberProfiler");
        Directory.CreateDirectory(folder);
        var stem = Path.Combine(folder, "TimberProfiler_" + DateTime.Now.ToString("yyyyMMdd_HHmmss")
            + "_" + Guid.NewGuid().ToString("N").Substring(0, 8));
        if (_writeCsv) {
          try { _csvSpool.CompleteTo(stem + ".csv"); }
          catch (Exception csvFailure) {
            _csvError = csvFailure.Message;
            _writeCsv = false;
            Debug.LogWarning("[TimberProfiler] Frame CSV could not be finalized: " + csvFailure.Message);
          }
        }
        var buildStarted = Stopwatch.GetTimestamp();
        var report = BuildReport(seconds, excludedSeconds, frameStats);
        var buildMs = Ms(Stopwatch.GetTimestamp() - buildStarted);
        var formatStarted = Stopwatch.GetTimestamp();
        var text = RunReportWriter.Write(report, Stopwatch.Frequency);
        var formatMs = Ms(Stopwatch.GetTimestamp() - formatStarted);
        text += "Report build " + buildMs.ToString("F2", CultureInfo.InvariantCulture)
            + " ms; TXT formatting " + formatMs.ToString("F2", CultureInfo.InvariantCulture) + " ms.\n";
        using (var writer = new StreamWriter(new FileStream(stem + ".txt", FileMode.CreateNew))) writer.Write(text);
        LastReportPath = stem + ".txt";
        Debug.Log("[TimberProfiler] Report written to " + stem + ".txt");
      } catch (Exception e) {
        Debug.LogError("[TimberProfiler] Report could not be saved: " + e);
      } finally {
        try { _csvSpool?.Dispose(); } catch (Exception e) { Debug.LogWarning("[TimberProfiler] CSV cleanup failed: " + e.Message); }
        _csvSpool = null;
      }
    }

    private RunReport BuildReport(double seconds, double excludedSeconds, FrameSummary frameStats) {
      var game = _diagnostics.Snapshot();
      var own = OwnCost();
      var allSlots = Probes.Slots.ToArray();
      var sources = _modColumns.Select(mod => new { mod.Name, Slots = mod.Slots })
          .Concat(new[] { new { Name = "Game", Slots = allSlots.Where(s => s.Source == "Game").ToArray() } });
      return new RunReport {
        ActiveSeconds = seconds, ExcludedSeconds = excludedSeconds,
        ScreenWidth = Screen.width, ScreenHeight = Screen.height,
        VSyncCount = QualitySettings.vSyncCount, TargetFrameRate = Application.targetFrameRate,
        Evidence = _evidence, CsvError = _csvError, CsvQueueMs = Ms(_csvEnqueueTicks),
        CsvWriterMs = _csvSpool == null ? 0 : Ms(_csvSpool.WriteTicks),
        AcceptedSeconds = (_intervals?.AcceptedMilliseconds ?? 0) / 1000.0,
        PartialStartMs = _intervals?.PartialStartMilliseconds ?? 0,
        PartialEndMs = _intervals?.PartialEndMilliseconds ?? 0,
        ExcludedIntervalMs = _intervals?.ExcludedMilliseconds ?? 0,
        ExcludedIntervals = _intervals?.ExcludedIntervals ?? 0,
        CoverageChanges = _intervals?.CoverageChanges ?? 0,
        SessionId = _intervals?.SessionId ?? 0,
        PartialStartVisits = _intervals?.PartialStartVisits ?? 0,
        PartialEndVisits = _intervals?.PartialEndVisits ?? 0,
        ExcludedVisits = _intervals?.ExcludedVisits ?? 0,
        FrameOnly = _frameOnly, PhaseMode = _phaseMode, PhaseWorkers = _phaseWorkers,
        SimulationProgressAvailable = SimulationProgressAvailable,
        Phases = ReadPhases(),
        RequestedBuckets = _acceptedProgress.RequestedBuckets,
        NormalBuckets = _acceptedProgress.NormalBuckets, NaturalCycles = _acceptedProgress.NaturalCycles,
        NormalSingletonBuckets = _acceptedProgress.NormalSingletonBuckets,
        NormalEntityBuckets = _acceptedProgress.NormalEntityBuckets,
        ForcedBuckets = _acceptedProgress.ForcedBuckets, ForcedCycles = _acceptedProgress.ForcedCycles,
        ForcedSingletonBuckets = _acceptedProgress.ForcedSingletonBuckets,
        ForcedEntityBuckets = _acceptedProgress.ForcedEntityBuckets,
        TickOnceCalls = _acceptedProgress.TickOnceCalls,
        FinishFullTickCalls = _acceptedProgress.FinishFullTickCalls,
        FailedBatches = _acceptedProgress.FailedBatches,
        TickerUpdates = _acceptedProgress.UpdateCalls,
        TickerUpdateTicks = _acceptedProgress.UpdateTimeTicks,
        ScaledInputSeconds = _acceptedProgress.ScaledInputSeconds,
        CapMinutes = _capSeconds / 60, HotMethodLimit = _hotMethodLimit,
        CachedHotCount = Probes.CachedHotCount, HookFailures = Probes.Failures,
        CsvEnabled = _writeCsv, ComponentHooks = _probeComponents, PatchHooks = _probePatches,
        TicksRecorded = _ticks, TicksInFrames = _intervals?.AcceptedVisits ?? 0,
        InstallMs = _installMs, SampleHot = _sampleHot, ObservedCalls = allSlots.Sum(slot => slot.AcceptedCalls), HookCostMs = Probes.HookCostMs,
        OwnRecorderMs = own.Recorder, OwnPanelMs = own.Panel, OwnHooksMs = own.Hooks,
        Frames = frameStats, SlowestFrames = _history.Slowest(10), Stutters = _stutters,
        EnabledMods = _mods.EnabledMods.Select(mod => mod.DisplayName + " " + mod.Manifest.Version.Full).ToArray(),
        OwnershipEvidence = SourceEvidence,
        IncidentCoverage = _incidentCoverage, DroppedIncidents = IncidentHooks.Dropped,
        Diagnostics = new ReportDiagnostics {
          Day = game.Day, Beavers = game.Beavers, Bots = game.Bots, Speed = game.Speed,
          EffectiveSpeed = Time.timeScale,
          FrameSamples = game.FrameTimingSamples, GpuSamples = game.GpuTimingSamples,
          Gc0 = game.Gc0, Gc1 = game.Gc1, Gc2 = game.Gc2, SampledBeavers = game.SampledBeavers,
          FrameTimingAvailable = game.FrameTimingAvailable, GpuTimingAvailable = game.GpuTimingAvailable,
          AllocationAvailable = game.AllocationAvailable, GameTimersEnabled = game.GameTimersEnabled,
          CpuFrameMs = game.CpuFrameMs, CpuMainMs = game.CpuMainMs, CpuRenderMs = game.CpuRenderMs,
          CpuPresentWaitMs = game.CpuPresentWaitMs, GpuFrameMs = game.GpuFrameMs,
          ParallelTickMs = game.ParallelTickMs, ParallelWaitMsPerFrame = ParallelWaitMsPerFrame,
          WaterMeshMs = game.WaterMeshMs, WaterTexturesMs = game.WaterTexturesMs,
          AllocationMiBPerSecond = game.AllocationMiBPerSecond,
          MonoUsedBytes = game.MonoUsedBytes, MonoHeapBytes = game.MonoHeapBytes,
          TotalAllocatedBytes = game.TotalAllocatedBytes, Activities = game.Activities,
          GameTimers = game.GameTimers.Select(timer => new ReportTimer(
              timer.Context, timer.Name, timer.Milliseconds)).ToArray()
        },
        ModMetrics = _modMetrics.Snapshot().Select(m => new ReportModMetric {
          Source = m.Source, Name = m.Name, Kind = m.Kind, Unit = m.Unit,
          Total = m.Total, Latest = m.Latest, Maximum = m.Maximum, Calls = m.Calls
        }).ToArray(),
        Sources = sources.Select(source => {
          var measured = source.Slots;
          var hot = source.Slots.Where(slot => slot.TooHot).ToArray();
          return new ReportSource {
            Name = source.Name,
            MainSelfTicks = measured.Sum(slot => slot.AcceptedMainTicks),
            WorkerSelfTicks = measured.Sum(slot => slot.AcceptedWorkerTicks),
            PatchSelfTicks = measured.Where(slot => slot.IsPatchCode).Sum(slot => slot.AcceptedMainTicks),
            HotMethods = hot.Length,
            UnmeasuredMethods = hot.Select(slot => MethodName(slot)).ToArray(),
            TopMethods = measured.OrderByDescending(slot => slot.AcceptedMainTicks).Take(10)
                .Select(ToReportMethod).ToArray()
          };
        }).ToArray(),
        TimedMethods = allSlots.OrderByDescending(slot => slot.AcceptedSelfTicks).Take(100)
            .Select(ToReportMethod).ToArray(),
        WorkerMethods = allSlots.Where(slot => slot.AcceptedWorkerTicks > 0)
            .OrderByDescending(slot => slot.AcceptedWorkerTicks).Take(20)
            .Select(ToReportMethod).ToArray(),
        UnmeasurablePatches = allSlots.Where(Probes.PatchHookNotMeasurable)
            .Select(ToReportMethod).ToArray(),
        HotMethodNames = allSlots.Where(slot => slot.TooHot).Select(HotLine).ToArray(),
        Bursts = Probes.BurstCount, CallerHooks = Probes.CallerHooks,
        CallersNotFound = Probes.CallersNotFound.ToArray(),
        InitialHookCounts = allSlots.GroupBy(slot => slot.MethodKind).OrderBy(group => group.Key)
            .Select(group => group.Key + ": " + group.Count() + " methods").ToArray(),
        DeepMod = Probes.DeepMod, DeepCandidates = Probes.DeepCandidates,
        DeepHookLimit = _deepHookLimit, DeepLimitSkipped = Probes.DeepLimitSkipped,
        DeepShortSkipped = Probes.DeepShortSkipped,
        DeepHooked = allSlots.Count(slot => slot.MethodKind == Probes.Kind.DeepMethod && !slot.CachedHot),
        DeepSkipped = Probes.DeepSkipped.ToArray(),
        DeepUncalled = allSlots.Where(slot => slot.MethodKind == Probes.Kind.DeepMethod
            && slot.AcceptedCalls == 0 && !slot.CachedHot).Select(MethodName).ToArray()
      };
    }

    private static ReportMethod ToReportMethod(Probes.Slot slot) => new ReportMethod {
      Source = slot.Source, Kind = slot.MethodKind.ToString(), Name = MethodName(slot),
      PatchTargets = slot.PatchedMethods == null ? null : string.Join(", ",
          slot.PatchedMethods.Select(method => method.DeclaringType?.FullName + "." + method.Name)),
      MainSelfTicks = slot.AcceptedMainTicks,
      WorkerSelfTicks = slot.AcceptedWorkerTicks,
      Calls = slot.AcceptedCalls, WorstTicks = slot.AcceptedWorstTicks,
      TooHot = slot.TooHot, IsPatchCode = slot.IsPatchCode
    };

    private static string HotLine(Probes.Slot slot) {
      var name = MethodName(slot);
      if (!Probes.TryEstimate(slot, out var e)) return name + " | no burst yet";
      return name + " | estimated: main " + e.MainMsPerFrame.ToString("F3", CultureInfo.InvariantCulture)
          + " ms/frame, workers " + e.WorkerMsPerFrame.ToString("F3", CultureInfo.InvariantCulture)
          + " ms/frame, " + (e.MsPerCall * 1000).ToString("F3", CultureInfo.InvariantCulture) + " us/call, "
          + e.CallsPerFrame.ToString("F0", CultureInfo.InvariantCulture) + " calls/frame (" + e.Bursts + " bursts)";
    }

    private static string MethodName(Probes.Slot slot) =>
        slot.Method.DeclaringType?.FullName + "." + slot.Method.Name;

    private static double Ms(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;
  }

  public sealed class ProfilerFocusWatcher : MonoBehaviour {
    public Recorder Recorder;

    private void OnApplicationFocus(bool focused) {
      Recorder?.SetFocus(focused);
    }
  }
}

