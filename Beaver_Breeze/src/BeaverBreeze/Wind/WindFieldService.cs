using System;
using System.Threading.Tasks;
using BeaverBreeze.Core;
using BeaverBreeze.Settings;
using Timberborn.SingletonSystem;
using Timberborn.WindSystem;
using UnityEngine;

namespace BeaverBreeze.Wind {
  /// <summary>
  /// Keeps a WindField (16 precomputed directions) in sync with the WindGrid.
  /// Recomputes on a worker thread whenever the grid version changes; the main thread
  /// only swaps in finished results. Runs per frame, so it also works while paused.
  /// </summary>
  public class WindFieldService : ILoadableSingleton, IUpdatableSingleton, IUnloadableSingleton {

    /// <summary>
    /// Maps WindService.WindDirection (dx, dy) to the grid-space direction the wind blows TOWARD.
    /// From vanilla WindParticleController: world force = (dx, ., -dy), world z = grid y
    /// => grid flow = (dx, -dy). Flip here if the shelter shows up on the wrong side in game.
    /// </summary>
    public static readonly Vector2 DirectionToFlow = new(1f, -1f);

    public SweepParams Params { get; private set; } = SweepParams.Default;

    /// <summary>Latest finished field, or null until the first compute finishes.</summary>
    public WindField Current { get; private set; }

    public int Generation { get; private set; }

    /// <summary>
    /// Balance gain: local wind = global x field x Gain. Calibrated per map so the median
    /// buildable spot matches the "Wind strength" target (100% = vanilla). Frozen during play:
    /// recalibrated only after load, terrain changes and settings changes, never for buildings.
    /// </summary>
    public float Gain { get; private set; } = 1f;

    private readonly WindGridService _windGridService;
    private readonly WindService _windService;
    private readonly BeaverBreezeSettings _settings;
    private Task<(WindField Field, float? Gain)> _job;
    private int _jobGridVersion = -1;
    private int _calibratedTerrainVersion = -1;
    private bool _forceCalibration = true;

    public WindFieldService(WindGridService windGridService, WindService windService,
                            BeaverBreezeSettings settings) {
      _windGridService = windGridService;
      _windService = windService;
      _settings = settings;
    }

    public void Load() {
      _settings.RecoveryPercent.ValueChanged += OnSweepSettingChanged;
      _settings.LowWindPercent.ValueChanged += OnSweepSettingChanged;
      _settings.GroundDragReductionPercent.ValueChanged += OnSweepSettingChanged;
      _settings.WindStrengthPercent.ValueChanged += OnSweepSettingChanged;
    }

    private void OnSweepSettingChanged(object sender, int value) {
      _forceCalibration = true;
      Invalidate();
    }

    public void UpdateSingleton() {
      if (_job != null) {
        if (!_job.IsCompleted) {
          return;
        }
        if (_job.IsFaulted) {
          Debug.LogError("[BeaverBreeze] Wind field compute failed: " + _job.Exception);
        } else {
          var (field, gain) = _job.Result;
          Current = field;
          Generation++;
          if (gain.HasValue) {
            Gain = gain.Value;
          }
          Debug.Log($"[BeaverBreeze] Wind field #{Generation} ready: {field.Grid.Nx}x{field.Grid.Ny}x"
                    + $"{field.Grid.Nz} x {WindField.DirectionCount} dirs in {field.ComputeMs:F0} ms"
                    + (gain.HasValue ? $", calibrated gain {gain.Value:F2}" : $", gain {Gain:F2} (kept)"));
        }
        _job = null;
      }

      var grid = _windGridService.Grid;
      if (grid != null && _windGridService.Version != _jobGridVersion) {
        _jobGridVersion = _windGridService.Version;
        var calibrate = _forceCalibration || _windGridService.TerrainVersion != _calibratedTerrainVersion;
        _forceCalibration = false;
        _calibratedTerrainVersion = _windGridService.TerrainVersion;
        var snapshot = grid.Clone();
        var skyZ = _windGridService.SkyZ;
        var p = Params = _settings.ToSweepParams();
        var target = _settings.WindStrengthPercent.Value / 100f;
        _job = Task.Run(() => {
          var field = WindField.Compute(snapshot, skyZ, p);
          float? gain = calibrate ? GainCalibrator.Solve(field, target) : null;
          return (field, gain);
        });
      }
    }

    public void Unload() {
      _settings.RecoveryPercent.ValueChanged -= OnSweepSettingChanged;
      _settings.LowWindPercent.ValueChanged -= OnSweepSettingChanged;
      _settings.GroundDragReductionPercent.ValueChanged -= OnSweepSettingChanged;
      _settings.WindStrengthPercent.ValueChanged -= OnSweepSettingChanged;
      Current = null;
    }

    /// <summary>Force a recompute (e.g. after changing Params).</summary>
    private void Invalidate() => _jobGridVersion = -1;

    /// <summary>Current flow angle (grid space) from the vanilla wind direction (computed once per direction).</summary>
    public float CurrentFlowAngle() {
      var d = _windService.WindDirection;
      if (d.x == _angleOf.x && d.y == _angleOf.y) {
        return _lastGoodAngle;
      }
      var angle = WindField.AngleOf(d.x * DirectionToFlow.x, d.y * DirectionToFlow.y);
      if (!float.IsFinite(angle)) {
        return _lastGoodAngle;  // a broken direction must not poison the air flow
      }
      _angleOf = d;
      _lastGoodAngle = angle;
      return angle;
    }

    private Vector2 _angleOf = new(float.NaN, float.NaN);
    private float _lastGoodAngle;

    /// <summary>Normalised local wind (0..1) at a grid-space point, or null if no field yet.</summary>
    public float? SampleNormalized(Vector3 gridPoint) {
      var field = Current;
      if (field == null) {
        return null;
      }
      return field.Sample(gridPoint.x, gridPoint.y, gridPoint.z, CurrentFlowAngle());
    }

  }
}
