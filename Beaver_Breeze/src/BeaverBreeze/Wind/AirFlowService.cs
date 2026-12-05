using System;
using System.Diagnostics;
using System.Threading.Tasks;
using BeaverBreeze.Core;
using BeaverBreeze.Core.AirFlow;
using BeaverBreeze.Diagnostics;
using BeaverBreeze.Gpu;
using BeaverBreeze.Settings;
using Timberborn.SingletonSystem;
using Timberborn.TickSystem;
using Timberborn.WindSystem;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace BeaverBreeze.Wind {
  /// <summary>
  /// Runs the water-like air-flow model live: a few steps per game tick on a worker task, for the
  /// current wind only. Starts from the sweep's wind (its reference) and warms up after load with the
  /// pipe-only model; advection / wall friction (settings) apply from the first live step.
  /// Wind changes update the reference without resetting (the flow adapts over time); building /
  /// terrain changes refresh solid cells. Until warmed up, callers fall back to the sweep.
  ///
  /// One flow for everything, in real speeds (average-wind units: 1 = the average weather wind): the
  /// sweep's pattern is scaled by the weather (AirScale) and the fans are pinned face flows in the same
  /// flow (FanService.Pins), so jets bend in a crosswind, a headwind pushes back and fans pull air in.
  /// </summary>
  public class AirFlowService : ITickableSingleton, IUpdatableSingleton, IUnloadableSingleton {

    private const int WarmupSteps = 300;
    private const int MaxCatchUpTicks = 2;

    private readonly WindGridService _windGridService;
    private readonly WindFieldService _windFieldService;
    private readonly BeaverBreezeSettings _settings;
    private readonly WindService _windService;

    private AirFlowSimulation _simulation;
    private WindGrid _simulatedGrid;
    private Task _job;
    private bool _warmedUp;
    private int _pendingTicks;
    private int _referenceGeneration = -1;
    private float _referenceAngle = float.NaN;

    /// <summary>
    /// Degrees the weather's direction must turn before the reference wind is sampled again (gusts wobble the
    /// direction a little all the time; each new reference costs a pass over the grid on a worker).
    /// </summary>
    private const float ReferenceAngleStep = 2f;
    private int _solidityVersion = -1;
    private int _dragVersion = -1;
    private int _liveJobs;
    private int _pinsVersion = -1;

    public AirFlowService(WindGridService windGridService, WindFieldService windFieldService,
                          BeaverBreezeSettings settings, WindService windService) {
      _windGridService = windGridService;
      _windFieldService = windFieldService;
      _settings = settings;
      _windService = windService;
    }

    /// <summary>
    /// The weather's wind in the flow's units: the sweep's pattern (free stream = 1) times this is the wind
    /// the flow relaxes toward (balance gain x weather strength / average strength). Main thread.
    /// </summary>
    public float AirScale {
      get {
        var scale = _windFieldService.Gain * _windService.WindStrength / WindUnits.AverageStrength;
        return float.IsFinite(scale) ? scale : 0f;
      }
    }

    /// <summary>The live parameters: the settings with the weather's scale.</summary>
    private AirFlowParams LiveParams() {
      var p = _settings.ToAirFlowParams();
      p.ReferenceScale = AirScale;
      return p;
    }

    /// <summary>Warm-up parameters: the pipe-only model with the weather's scale.</summary>
    private AirFlowParams WarmupParams() {
      var p = AirFlowParams.PipeOnly;
      p.ReferenceScale = AirScale;
      return p;
    }

    /// <summary>
    /// The fans' pinned face flows for this grid (empty when none blows), if they changed since the last
    /// call; null when unchanged.
    /// </summary>
    private FacePin[] TakeNewPins(WindGrid grid) {
      var fans = FanService.Instance;
      // -2: no pins for this grid (no fan service, or pins built for another grid); never a real version, and
      // unlike the initial -1 it is remembered, so the empty set is handed over once.
      var version = fans != null && fans.PinGrid == grid ? fans.PinsVersion : -2;
      if (version == _pinsVersion) {
        return null;
      }
      _pinsVersion = version;
      if (version == -2) {
        return Array.Empty<FacePin>();
      }
      var source = fans.Pins;
      var pins = new FacePin[source.Count];
      for (var i = 0; i < pins.Length; i++) {
        pins[i] = source[i];
      }
      return pins;
    }

    /// <summary>True when the live flow is warmed up and enabled.</summary>
    public bool IsReady => _settings.LiveAirFlow.Value && _warmedUp && _simulation != null;

    /// <summary>Incremented after every finished batch of steps (for overlay refresh).</summary>
    public int Version { get; private set; }

    public int TotalSteps => _simulation?.Steps ?? 0;
    public float LastResidual => _simulation?.LastResidual ?? 0f;
    public double LastJobMs { get; private set; }

    public void Tick() {
      if (_settings.LiveAirFlow.Value) {
        if (_gpu == null && _warmedUp && _pendingTicks >= MaxCatchUpTicks) {
          BreezePerf.AirTickDropped();  // the previous job is still running: this tick's steps are lost
        }
        _pendingTicks = Math.Min(_pendingTicks + 1, MaxCatchUpTicks);
      }
    }

    public void UpdateSingleton() {
      using var perf = BreezePerf.AirSchedule.Measure();
      if (_job != null) {
        if (!_job.IsCompleted) {
          if (_gpu != null && _warmedUp) {
            StepGpu();  // host-side reference / solidity update running: the GPU keeps stepping meanwhile
          }
          return;
        }
        if (_job.IsFaulted) {
          Debug.LogError("[BeaverBreeze] Air flow step failed: " + _job.Exception);
          DisposeGpu();
          _simulation = null;
        } else if (_gpu != null) {
          ApplyGpuUploads();
        } else if (!RestartIfBroken()) {
          Version++;
          LogState();
        }
        _job = null;
      }
      if (!_settings.LiveAirFlow.Value) {
        return;
      }
      var grid = _windGridService.Grid;
      var sweep = _windFieldService.Current;
      if (grid == null || sweep == null || sweep.Grid.Nx != grid.Nx || sweep.Grid.Nz != grid.Nz) {
        return;
      }

      // New or rebuilt grid (load, cell size change, full rebuild) or backend switched: start over.
      var wantGpu = _settings.UseGpu.Value && GpuShaders.Available;
      if (_simulation == null || _simulatedGrid != grid || wantGpu != (_gpu != null)) {
        StartSimulation(grid, sweep, wantGpu);
        return;
      }
      if (_gpu != null) {
        UpdateGpu(sweep);
      } else {
        UpdateCpu(grid, sweep);
      }
    }

    /// <summary>
    /// What changed since the flow was last updated: a new reference is due with a new sweep or once the weather's
    /// direction turned ReferenceAngleStep degrees; solidity with a grid or plant (drag) change. Marks them done.
    /// </summary>
    private void DetectChanges(out float angle, out bool newReference, out bool refreshSolidity) {
      angle = _windFieldService.CurrentFlowAngle();
      // Written as !(turn < step) so that it also holds while _referenceAngle is NaN.
      newReference = _windFieldService.Generation != _referenceGeneration
                     || !(Mathf.Abs(Mathf.DeltaAngle(angle * Mathf.Rad2Deg, _referenceAngle * Mathf.Rad2Deg))
                          < ReferenceAngleStep);
      refreshSolidity = _windGridService.Version != _solidityVersion || _windGridService.DragVersion != _dragVersion;
      if (newReference) {
        _referenceGeneration = _windFieldService.Generation;
        _referenceAngle = angle;
      }
      if (refreshSolidity) {
        _solidityVersion = _windGridService.Version;
        _dragVersion = _windGridService.DragVersion;
      }
      if (BreezePerf.Recording && (newReference || refreshSolidity)) {
        BreezePerf.Event("air flow update:" + (newReference ? " new reference (new sweep or wind turned)" : "")
                         + (refreshSolidity ? " solidity refresh (grid or plant drag changed)" : ""));
      }
    }

    /// <summary>CPU backend: the ticks' steps, with any new pins, solidity and reference, in one job on a worker.</summary>
    private void UpdateCpu(WindGrid grid, WindField sweep) {
      if (_pendingTicks == 0 && _warmedUp) {
        return;
      }
      var steps = _warmedUp ? _pendingTicks * Math.Max(1, _settings.AirStepsPerTick.Value) : 0;
      _pendingTicks = 0;
      DetectChanges(out var angle, out var newReference, out var refreshSolidity);
      if (steps == 0 && !newReference && !refreshSolidity) {
        return;
      }
      var simulation = _simulation;
      var airParams = LiveParams();
      var logCost = _warmedUp && steps > 0 && ++_liveJobs == 20;
      var pins = TakeNewPins(grid);
      _job = Task.Run(() => {
        var sw = Stopwatch.StartNew();
        var bytes = BreezePerf.JobBytesStart();
        simulation.Params = airParams;
        if (pins != null) {
          simulation.SetPins(pins);
        }
        if (refreshSolidity) {
          simulation.RefreshSolidity();
        }
        if (newReference) {
          simulation.SetReference(sweep, angle);
        }
        for (var s = 0; s < steps; s++) {
          simulation.Step();
        }
        LastJobMs = sw.Elapsed.TotalMilliseconds;
        BreezePerf.AirJob.Add(LastJobMs, BreezePerf.JobBytes(bytes));
        BreezePerf.AddAirSteps(steps);
        if (logCost) {
          Debug.Log($"[BeaverBreeze] Air flow live: {steps} steps in {LastJobMs:F0} ms "
                    + $"(advection {airParams.Advection:F2}, wall friction {airParams.WallFriction:F2})");
        }
      });
    }

    private void StartSimulation(WindGrid grid, WindField sweep, bool useGpu) {
      BreezePerf.Event($"air flow restart ({(useGpu ? "GPU" : "CPU")}): warm-up begins");
      DisposeGpu();
      _warmedUp = false;
      _pinsVersion = -1;
      _liveJobs = 0;
      _simulatedGrid = grid;
      _solidityVersion = _windGridService.Version;
      _dragVersion = _windGridService.DragVersion;
      _referenceGeneration = _windFieldService.Generation;
      _referenceAngle = _windFieldService.CurrentFlowAngle();
      var angle = _referenceAngle;
      if (useGpu) {
        StartGpu(grid, sweep, angle);
        return;
      }
      // Warm up with the cheap pipe model (settles fast); momentum (advection) takes over live,
      // so wakes and eddies form during the first seconds of play.
      var simulation = new AirFlowSimulation(grid, WarmupParams()) {
          MaxParallelism = Math.Max(1, Environment.ProcessorCount / 2),
      };
      _simulation = simulation;
      _job = Task.Run(() => {
        var sw = Stopwatch.StartNew();
        simulation.SetReference(sweep, angle);
        simulation.ResetToReference();
        var p = simulation.Params;
        p.MaxSettleSteps = WarmupSteps;
        simulation.Params = p;
        var steps = simulation.Settle();
        LastJobMs = sw.Elapsed.TotalMilliseconds;
        BreezePerf.WarmupMs = LastJobMs;
        BreezePerf.Event($"air flow warm-up done on the CPU: {LastJobMs:F0} ms");
        _warmedUp = true;
        Debug.Log($"[BeaverBreeze] Air flow warmed up: {grid.Nx}x{grid.Ny}x{grid.Nz} cells, {steps} steps "
                  + $"in {LastJobMs:F0} ms (residual {simulation.LastResidual:E1})");
      });
    }

    /// <summary>The live simulation once warmed up (null otherwise). Read-only use; it steps on a worker.</summary>
    public AirFlowSimulation Simulation => IsReady ? _simulation : null;

    /// <summary>
    /// Live air speed (average-wind units, weather and fans included) at a grid-space point, or null if not
    /// ready. Game wind strength = this x WindUnits.AverageStrength.
    /// </summary>
    public float? SampleAirSpeed(Vector3 gridPoint) =>
        Simulation?.SampleSpeed(gridPoint.x, gridPoint.y, gridPoint.z);

    /// <summary>
    /// Set by the overlay while its pressure view is shown: the GPU backend then also reads the pressure back
    /// (the CPU backend always has it).
    /// </summary>
    public bool WantPressure { get; set; }

    /// <summary>
    /// Live air pressure at a grid-space point (average-wind units, relative to the open sky: high where air
    /// is pushed against something, low in the lee), or null if not ready.
    /// </summary>
    public float? SamplePressure(Vector3 gridPoint) =>
        Simulation?.SamplePressure(gridPoint.x, gridPoint.y, gridPoint.z);

    /// <summary>
    /// Speed of the weather's wind alone at a cell (average-wind units): the sweep's reference times AirScale,
    /// what the cell would have without fans. 0 when not ready. Main thread.
    /// </summary>
    private float WindAloneAt(int cellIndex) => (Simulation?.ReferenceSpeedAt(cellIndex) ?? 0f) * AirScale;

    /// <summary>
    /// The weather's wind alone at a cell along a horizontal grid direction (average-wind units; negative =
    /// against it). 0 when not ready. Main thread.
    /// </summary>
    public float TailwindAt(int cellIndex, Vector2 direction) {
      var speed = WindAloneAt(cellIndex);
      if (speed <= 0f || direction.sqrMagnitude < 1e-8f) {
        return 0f;
      }
      var angle = _windFieldService.CurrentFlowAngle();
      return speed * Vector2.Dot(new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)), direction.normalized);
    }

    /// <summary>
    /// Live horizontal air (grid space, average-wind units) at a grid-space point.
    /// False if not ready or the point is inside a solid cell.
    /// </summary>
    public bool TrySampleAir(Vector3 gridPoint, out Vector2 horizontal) {
      var found = TrySampleAir3(gridPoint, out var velocity);
      horizontal = velocity;
      return found;
    }

    /// <summary>Live 3D air (grid space: x, y horizontal, z up; average-wind units). False if not ready or solid.</summary>
    public bool TrySampleAir3(Vector3 gridPoint, out Vector3 velocity) {
      var simulation = Simulation;
      if (simulation == null
          || !simulation.SampleVelocity(gridPoint.x, gridPoint.y, gridPoint.z, out var vx, out var vy, out var vz)) {
        velocity = Vector3.zero;
        return false;
      }
      velocity = new Vector3(vx, vy, vz);
      return true;
    }

    /// <summary>
    /// The air at a grid-space point (grid space: x, y horizontal, z up; average-wind units): the live air flow
    /// (weather and fans), or while it isn't ready the sweep's pattern x AirScale along the weather's direction
    /// (no fans). False inside a solid cell of the live flow, or before either exists.
    /// </summary>
    public bool TrySampleWind(Vector3 gridPoint, out Vector3 velocity) {
      if (IsReady) {
        return TrySampleAir3(gridPoint, out velocity);
      }
      var pattern = _windFieldService.SampleNormalized(gridPoint);
      if (!pattern.HasValue) {
        velocity = Vector3.zero;
        return false;
      }
      var angle = _windFieldService.CurrentFlowAngle();
      velocity = new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0f) * (pattern.Value * AirScale);
      return true;
    }

    /// <summary>
    /// Wind speed at a grid-space point (average-wind units), smooth across cells: the live air flow, or the sweep's
    /// pattern x AirScale while it isn't ready; null before either exists.
    /// </summary>
    public float? SampleWindSpeed(Vector3 gridPoint) =>
        SampleAirSpeed(gridPoint) ?? _windFieldService.SampleNormalized(gridPoint) * AirScale;

    public void Unload() {
      DisposeGpu();
      _simulation = null;
      _simulatedGrid = null;
    }

    // ---- GPU backend ---------------------------------------------------------------------------------------
    //
    // The CPU AirFlowSimulation is kept as the host (solidity + reference speeds in, sampled flows out);
    // the GPU does the steps. Warm-up: the host samples the reference on a worker, then the GPU runs the
    // pipe-only warm-up over a few frames and the first readback marks the flow ready.

    private const int GpuWarmupStepsPerFrame = 30;

    private GpuAirFlow _gpu;
    private int _gpuWarmupLeft;
    private bool _gpuUploadSolidity, _gpuUploadReference, _gpuReset;
    private float _lastGpuReadback;
    private Stopwatch _gpuWarmupWatch;

    /// <summary>The GPU backend once warmed up (null on the CPU backend or before ready). Main thread only.</summary>
    public GpuAirFlow Gpu => IsReady ? _gpu : null;

    /// <summary>Which backend runs the air flow, for the performance panel.</summary>
    public string Backend => !_settings.LiveAirFlow.Value ? "off"
        : _gpu != null ? "GPU"
        : _settings.UseGpu.Value ? "CPU (GPU unavailable: " + GpuShaders.Status + ")" : "CPU (GPU off in settings)";

    private void StartGpu(WindGrid grid, WindField sweep, float angle) {
      _gpuWarmupWatch = Stopwatch.StartNew();
      // Host: no CPU face data (the GPU builds its own); the reference is sampled on a worker.
      var simulation = new AirFlowSimulation(grid, WarmupParams(), buildFaceData: false);
      _simulation = simulation;
      _gpu = new GpuAirFlow(GpuShaders.AirFlow, simulation);
      Debug.Log($"[BeaverBreeze] Air flow on the GPU: {grid.Nx}x{grid.Ny}x{grid.Nz} cells, "
                + $"{_gpu.MemoryMb:F0} MB of GPU memory");
      _gpuUploadSolidity = _gpuUploadReference = _gpuReset = true;
      _job = Task.Run(() => simulation.SetReference(sweep, angle));
    }

    private void ApplyGpuUploads() {
      if (_gpuUploadSolidity) {
        _gpu.UploadSolidity();
      }
      if (_gpuUploadReference) {
        _gpu.UploadReference();
      }
      if (_gpuUploadSolidity || _gpuUploadReference) {
        _gpu.BuildFaces();
      }
      if (_gpuReset) {
        _gpu.ResetToReference(AirScale);
        _gpuWarmupLeft = WarmupSteps;
      }
      _gpuUploadSolidity = _gpuUploadReference = _gpuReset = false;
    }

    private void UpdateGpu(WindField sweep) {
      if (_gpuWarmupLeft > 0) {
        var n = Math.Min(GpuWarmupStepsPerFrame, _gpuWarmupLeft);
        _gpu.Step(n, WarmupParams());
        _gpuWarmupLeft -= n;
        if (_gpuWarmupLeft == 0) {
          var gpu = _gpu;
          gpu.RequestFlowReadback(() => {
            if (_gpu != gpu) {
              return;
            }
            _warmedUp = true;
            _pendingTicks = 0;
            Version++;
            LastJobMs = _gpuWarmupWatch.Elapsed.TotalMilliseconds;
            BreezePerf.WarmupMs = LastJobMs;
            BreezePerf.Event($"air flow warm-up done on the GPU: {LastJobMs:F0} ms");
            Debug.Log($"[BeaverBreeze] Air flow warmed up on the GPU: {WarmupSteps} steps, {LastJobMs:F0} ms "
                      + "(including the reference sampling on the CPU)");
          });
        }
        return;
      }
      if (!_warmedUp) {
        return;  // waiting for the first readback
      }
      DetectChanges(out var angle, out var newReference, out var refreshSolidity);
      if (newReference || refreshSolidity) {
        // The host updates solidity / samples the new reference on a worker; uploaded when done.
        _gpuUploadSolidity = refreshSolidity;
        _gpuUploadReference = newReference;
        var simulation = _simulation;
        _job = Task.Run(() => {
          var sw = Stopwatch.StartNew();
          var bytes = BreezePerf.JobBytesStart();
          if (refreshSolidity) {
            simulation.RefreshSolidity();
          }
          if (newReference) {
            simulation.SetReference(sweep, angle);
          }
          BreezePerf.AirHostJob.Add(sw.Elapsed.TotalMilliseconds, BreezePerf.JobBytes(bytes));
        });
      }
      StepGpu();
    }

    private void StepGpu() {
      var steps = _pendingTicks * Math.Max(1, _settings.AirStepsPerTick.Value);
      _pendingTicks = 0;
      var pins = TakeNewPins(_simulatedGrid);
      if (pins != null) {
        _simulation.SetPins(pins);
        _gpu.UploadPins(_simulation.Pins);
      }
      if (steps > 0) {
        _gpu.Step(steps, LiveParams());
        BreezePerf.AddAirSteps(steps);
      }
      if (Time.unscaledTime - _lastGpuReadback >= _settings.AirReadbackInterval && !_gpu.FlowReadbackPending) {
        _lastGpuReadback = Time.unscaledTime;
        var gpu = _gpu;
        gpu.RequestFlowReadback(() => {
          if (_gpu == gpu && !RestartIfBroken()) {
            Version++;
            LogState();
          }
        }, WantPressure);
      }
    }

    private int _restarts;
    private float _lastStateLog = -100f;
    private const float StateLogInterval = 20f;

    /// <summary>Diagnostics: the wind and the flow's mean speeds every StateLogInterval seconds (real time).</summary>
    private void LogState() {
      var simulation = _simulation;
      if (simulation == null || Time.unscaledTime - _lastStateLog < StateLogInterval) {
        return;
      }
      _lastStateLog = Time.unscaledTime;
      simulation.MeanAbsFlows(out var x, out var y, out var z);
      var weather = WindWeatherService.Current?.WeatherStrength ?? float.NaN;
      Debug.Log($"[BeaverBreeze] Air state: wind strength {_windService.WindStrength:F3} (weather {weather:F3}, "
                + $"forced {_windService.IsForcedWind}), direction {_windService.WindDirection}, flow angle "
                + $"{_windFieldService.CurrentFlowAngle() * Mathf.Rad2Deg:F0} deg, air scale {AirScale:F2}; mean |flow| "
                + $"x {x:F3} / y {y:F3} / z {z:F3}; pins {simulation.PinCount}, steps {simulation.Steps}, "
                + $"{(_gpu != null ? "GPU" : "CPU")}; " + simulation.VerticalReport());
    }

    /// <summary>
    /// Watchdog: if the flow holds NaN / infinite values (they spread everywhere and never leave), logs what fed
    /// it and starts the air flow over from the reference. Main thread, with no job running on the simulation.
    /// </summary>
    private bool RestartIfBroken() {
      var simulation = _simulation;
      if (simulation == null || !simulation.HasNonFinite()) {
        return false;
      }
      if (_restarts++ < 5) {
        var pins = simulation.Pins;
        Debug.LogWarning($"[BeaverBreeze] Air flow went non-finite after {simulation.Steps} steps: restarting it. "
                         + $"Wind strength {_windService.WindStrength}, direction {_windService.WindDirection}, "
                         + $"flow angle {_windFieldService.CurrentFlowAngle()}, gain {_windFieldService.Gain}, "
                         + $"air scale {AirScale}, bad reference cells {simulation.NonFiniteReferenceCount()}, "
                         + $"pins {pins.Length} (max {MaxAbsFlow(pins):F2}), backend {(_gpu != null ? "GPU" : "CPU")}");
      }
      DisposeGpu();
      _simulation = null;
      _warmedUp = false;
      Version++;
      return true;
    }

    private static float MaxAbsFlow(FacePin[] pins) {
      var max = 0f;
      foreach (var pin in pins) {
        max = Math.Max(max, Math.Abs(pin.Flow));
      }
      return max;
    }

    private void DisposeGpu() {
      _gpu?.Dispose();
      _gpu = null;
      _gpuWarmupLeft = 0;
    }

  }
}
