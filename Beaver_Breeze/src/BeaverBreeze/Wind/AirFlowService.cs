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
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace BeaverBreeze.Wind {
  /// <summary>
  /// Runs the water-like air-flow model live: a few steps per game tick on a worker task, for the
  /// current wind only. Starts from the sweep's wind (its reference) and warms up after load with the
  /// pipe-only model; advection / wall friction (settings) apply from the first live step.
  /// Wind changes update the reference without resetting (the flow adapts over time); building /
  /// terrain changes refresh solid cells. Until warmed up, callers fall back to the sweep.
  /// </summary>
  public class AirFlowService : ITickableSingleton, IUpdatableSingleton, IUnloadableSingleton {

    private const int WarmupSteps = 300;
    private const int MaxCatchUpTicks = 2;

    private readonly WindGridService _windGridService;
    private readonly WindFieldService _windFieldService;
    private readonly BeaverBreezeSettings _settings;

    private AirFlowSimulation _simulation;
    private WindGrid _simulatedGrid;
    private Task _job;
    private bool _warmedUp;
    private int _pendingTicks;
    private int _referenceGeneration = -1;
    private float _referenceAngle = float.NaN;
    private int _solidityVersion = -1;
    private int _liveJobs;

    public AirFlowService(WindGridService windGridService, WindFieldService windFieldService,
                          BeaverBreezeSettings settings) {
      _windGridService = windGridService;
      _windFieldService = windFieldService;
      _settings = settings;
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
        } else {
          Version++;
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
        return;
      }

      if (_pendingTicks == 0 && _warmedUp) {
        return;
      }
      var steps = _warmedUp ? _pendingTicks * Math.Max(1, _settings.AirStepsPerTick.Value) : 0;
      _pendingTicks = 0;
      var angle = _windFieldService.CurrentFlowAngle();
      var newReference = _windFieldService.Generation != _referenceGeneration
                         || !(Mathf.Abs(Mathf.DeltaAngle(angle * Mathf.Rad2Deg, _referenceAngle * Mathf.Rad2Deg)) < 0.5f);
      var refreshSolidity = _windGridService.Version != _solidityVersion;
      if (newReference) {
        _referenceGeneration = _windFieldService.Generation;
        _referenceAngle = angle;
      }
      if (refreshSolidity) {
        _solidityVersion = _windGridService.Version;
      }
      if (steps == 0 && !newReference && !refreshSolidity) {
        return;
      }
      var simulation = _simulation;
      var airParams = _settings.ToAirFlowParams();
      var logCost = _warmedUp && steps > 0 && ++_liveJobs == 20;
      _job = Task.Run(() => {
        var sw = Stopwatch.StartNew();
        simulation.Params = airParams;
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
        BreezePerf.AirJob.Add(LastJobMs);
        BreezePerf.AddAirSteps(steps);
        if (logCost) {
          Debug.Log($"[BeaverBreeze] Air flow live: {steps} steps in {LastJobMs:F0} ms "
                    + $"(advection {airParams.Advection:F2}, wall friction {airParams.WallFriction:F2})");
        }
      });
    }

    private void StartSimulation(WindGrid grid, WindField sweep, bool useGpu) {
      DisposeGpu();
      _warmedUp = false;
      _liveJobs = 0;
      _simulatedGrid = grid;
      _solidityVersion = _windGridService.Version;
      _referenceGeneration = _windFieldService.Generation;
      _referenceAngle = _windFieldService.CurrentFlowAngle();
      var angle = _referenceAngle;
      if (useGpu) {
        StartGpu(grid, sweep, angle);
        return;
      }
      // Warm up with the cheap pipe model (settles fast); momentum (advection) takes over live,
      // so wakes and eddies form during the first seconds of play.
      var simulation = new AirFlowSimulation(grid, AirFlowParams.PipeOnly) {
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
        _warmedUp = true;
        Debug.Log($"[BeaverBreeze] Air flow warmed up: {grid.Nx}x{grid.Ny}x{grid.Nz} cells, {steps} steps "
                  + $"in {LastJobMs:F0} ms (residual {simulation.LastResidual:E1})");
      });
    }

    /// <summary>The live simulation once warmed up (null otherwise). Read-only use; it steps on a worker.</summary>
    public AirFlowSimulation Simulation => IsReady ? _simulation : null;

    /// <summary>Live normalised wind speed (free stream = 1) at a grid-space point, or null if not ready.</summary>
    public float? SampleNormalized(Vector3 gridPoint) {
      var simulation = _simulation;
      if (!IsReady || simulation == null) {
        return null;
      }
      return simulation.SampleSpeed(gridPoint.x, gridPoint.y, gridPoint.z);
    }

    /// <summary>
    /// Live horizontal wind (grid space, free stream = 1) at a grid-space point.
    /// False if not ready or the point is inside a solid cell.
    /// </summary>
    public bool TrySampleVelocity(Vector3 gridPoint, out Vector2 horizontal) {
      var simulation = _simulation;
      if (!IsReady || simulation == null
          || !simulation.SampleVelocity(gridPoint.x, gridPoint.y, gridPoint.z, out var vx, out var vy, out _)) {
        horizontal = Vector2.zero;
        return false;
      }
      horizontal = new Vector2(vx, vy);
      return true;
    }

    /// <summary>Live 3D wind (grid space: x, y horizontal, z up; free stream = 1). False if not ready or solid.</summary>
    public bool TrySampleVelocity3(Vector3 gridPoint, out Vector3 velocity) {
      var simulation = _simulation;
      if (!IsReady || simulation == null
          || !simulation.SampleVelocity(gridPoint.x, gridPoint.y, gridPoint.z, out var vx, out var vy, out var vz)) {
        velocity = Vector3.zero;
        return false;
      }
      velocity = new Vector3(vx, vy, vz);
      return true;
    }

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
    private const float GpuReadbackInterval = 0.5f;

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
      var simulation = new AirFlowSimulation(grid, AirFlowParams.PipeOnly, buildFaceData: false);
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
        _gpu.ResetToReference();
        _gpuWarmupLeft = WarmupSteps;
      }
      _gpuUploadSolidity = _gpuUploadReference = _gpuReset = false;
    }

    private void UpdateGpu(WindField sweep) {
      if (_gpuWarmupLeft > 0) {
        var n = Math.Min(GpuWarmupStepsPerFrame, _gpuWarmupLeft);
        _gpu.Step(n, AirFlowParams.PipeOnly);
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
            Debug.Log($"[BeaverBreeze] Air flow warmed up on the GPU: {WarmupSteps} steps, {LastJobMs:F0} ms "
                      + "(including the reference sampling on the CPU)");
          });
        }
        return;
      }
      if (!_warmedUp) {
        return;  // waiting for the first readback
      }
      var angle = _windFieldService.CurrentFlowAngle();
      var newReference = _windFieldService.Generation != _referenceGeneration
                         || !(Mathf.Abs(Mathf.DeltaAngle(angle * Mathf.Rad2Deg, _referenceAngle * Mathf.Rad2Deg)) < 0.5f);
      var refreshSolidity = _windGridService.Version != _solidityVersion;
      if (newReference || refreshSolidity) {
        // The host updates solidity / samples the new reference on a worker; uploaded when done.
        _referenceGeneration = _windFieldService.Generation;
        _referenceAngle = angle;
        _solidityVersion = _windGridService.Version;
        _gpuUploadSolidity = refreshSolidity;
        _gpuUploadReference = newReference;
        var simulation = _simulation;
        _job = Task.Run(() => {
          if (refreshSolidity) {
            simulation.RefreshSolidity();
          }
          if (newReference) {
            simulation.SetReference(sweep, angle);
          }
        });
      }
      StepGpu();
    }

    private void StepGpu() {
      var steps = _pendingTicks * Math.Max(1, _settings.AirStepsPerTick.Value);
      _pendingTicks = 0;
      if (steps > 0) {
        _gpu.Step(steps, _settings.ToAirFlowParams());
        BreezePerf.AddAirSteps(steps);
      }
      if (Time.unscaledTime - _lastGpuReadback >= GpuReadbackInterval && !_gpu.FlowReadbackPending) {
        _lastGpuReadback = Time.unscaledTime;
        var gpu = _gpu;
        gpu.RequestFlowReadback(() => {
          if (_gpu == gpu) {
            Version++;
          }
        });
      }
    }

    private void DisposeGpu() {
      _gpu?.Dispose();
      _gpu = null;
      _gpuWarmupLeft = 0;
    }

  }
}
