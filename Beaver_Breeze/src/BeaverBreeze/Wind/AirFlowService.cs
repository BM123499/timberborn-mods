using System;
using System.Diagnostics;
using System.Threading.Tasks;
using BeaverBreeze.Core;
using BeaverBreeze.Core.AirFlow;
using BeaverBreeze.Diagnostics;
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
        if (_warmedUp && _pendingTicks >= MaxCatchUpTicks) {
          BreezePerf.AirTickDropped();  // the previous job is still running: this tick's steps are lost
        }
        _pendingTicks = Math.Min(_pendingTicks + 1, MaxCatchUpTicks);
      }
    }

    public void UpdateSingleton() {
      using var perf = BreezePerf.AirSchedule.Measure();
      if (_job != null) {
        if (!_job.IsCompleted) {
          return;
        }
        if (_job.IsFaulted) {
          Debug.LogError("[BeaverBreeze] Air flow step failed: " + _job.Exception);
          _simulation = null;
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

      // New or rebuilt grid (load, cell size change, full rebuild): start over.
      if (_simulation == null || _simulatedGrid != grid) {
        StartSimulation(grid, sweep);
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

    private void StartSimulation(WindGrid grid, WindField sweep) {
      _warmedUp = false;
      _liveJobs = 0;
      _simulatedGrid = grid;
      _solidityVersion = _windGridService.Version;
      _referenceGeneration = _windFieldService.Generation;
      _referenceAngle = _windFieldService.CurrentFlowAngle();
      // Warm up with the cheap pipe model (settles fast); momentum (advection) takes over live,
      // so wakes and eddies form during the first seconds of play.
      var simulation = new AirFlowSimulation(grid, AirFlowParams.PipeOnly) {
          MaxParallelism = Math.Max(1, Environment.ProcessorCount / 2),
      };
      _simulation = simulation;
      var angle = _referenceAngle;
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
      _simulation = null;
      _simulatedGrid = null;
    }

  }
}
