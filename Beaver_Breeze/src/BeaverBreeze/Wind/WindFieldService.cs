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

    private readonly WindGridService _windGridService;
    private readonly WindService _windService;
    private Task<WindField> _job;
    private int _jobGridVersion = -1;

    private readonly BeaverBreezeSettings _settings;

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
    }

    private void OnSweepSettingChanged(object sender, int value) => Invalidate();

    public void UpdateSingleton() {
      if (_job != null) {
        if (!_job.IsCompleted) {
          return;
        }
        if (_job.IsFaulted) {
          Debug.LogError("[BeaverBreeze] Wind field compute failed: " + _job.Exception);
        } else {
          Current = _job.Result;
          Generation++;
          Debug.Log($"[BeaverBreeze] Wind field #{Generation} ready: {Current.Grid.Nx}x{Current.Grid.Ny}x"
                    + $"{Current.Grid.Nz} x {WindField.DirectionCount} dirs in {Current.ComputeMs:F0} ms");
        }
        _job = null;
      }

      var grid = _windGridService.Grid;
      if (grid != null && _windGridService.Version != _jobGridVersion) {
        _jobGridVersion = _windGridService.Version;
        var snapshot = grid.Clone();
        var skyZ = _windGridService.SkyZ;
        var p = Params = _settings.ToSweepParams();
        _job = Task.Run(() => WindField.Compute(snapshot, skyZ, p));
      }
    }

    public void Unload() {
      _settings.RecoveryPercent.ValueChanged -= OnSweepSettingChanged;
      _settings.LowWindPercent.ValueChanged -= OnSweepSettingChanged;
      _settings.GroundDragReductionPercent.ValueChanged -= OnSweepSettingChanged;
      Current = null;
    }

    /// <summary>Force a recompute (e.g. after changing Params).</summary>
    public void Invalidate() => _jobGridVersion = -1;

    /// <summary>Current flow angle (grid space) from the vanilla wind direction.</summary>
    public float CurrentFlowAngle() {
      var d = _windService.WindDirection;
      return WindField.AngleOf(d.x * DirectionToFlow.x, d.y * DirectionToFlow.y);
    }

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
