using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using BeaverBreeze.Core;
using BeaverBreeze.Core.AirFlow;
using BeaverBreeze.Settings;
using Timberborn.BaseComponentSystem;
using Timberborn.BlockSystem;
using Timberborn.PowerGeneration;
using Timberborn.SingletonSystem;
using Timberborn.TerrainSystem;
using Timberborn.WindSystem;
using UnityEngine;

namespace BeaverBreeze.Wind {
  /// <summary>
  /// Local wind strength at a building: the live air at the rotor (real speeds, weather and fans included,
  /// limited near fans by FanService), or global strength x the sweep's pattern while the live air flow is
  /// off or warming up (then fans add their fixed jets). Falls back to the height-only profile until the
  /// first field is computed. Exposed statically because Harmony patches are static.
  /// </summary>
  public class LocalWindService : ILoadableSingleton, IUnloadableSingleton {

    public static LocalWindService Instance { get; private set; }

    /// <summary>The game's (global) wind.</summary>
    public WindService WindService => _windService;

    private readonly WindService _windService;
    private readonly ITerrainService _terrainService;
    private readonly WindFieldService _windFieldService;
    private readonly ConditionalWeakTable<BaseComponent, BlockObject> _blockObjects = new();
    private readonly Dictionary<BlockObject, RotorPoint> _rotors = new();

    private readonly struct RotorPoint {
      public readonly Vector3Int Coordinates;
      public readonly Vector3 Point;

      public RotorPoint(Vector3Int coordinates, Vector3 point) {
        Coordinates = coordinates;
        Point = point;
      }
    }

    private readonly EventBus _eventBus;
    private readonly AirFlowService _airFlowService;
    private readonly WindGridService _windGridService;
    private readonly BeaverBreezeSettings _settings;
    private readonly ConditionalWeakTable<BlockObject, object> _windmills = new();
    private static readonly object IsWindmill = new(), NotWindmill = new();

    // A windmill's rotor cell is porous (GameVoxelSource): its own reading divided by these keeps a lone
    // windmill's power (RotorDrag). Measured on a worker when the setting changes.
    private RotorDrag.Factors _selfFactors = RotorDrag.Factors.None;
    private float _selfPorosity;
    private int _selfRequest;

    public LocalWindService(WindService windService, ITerrainService terrainService,
                            WindFieldService windFieldService, EventBus eventBus,
                            AirFlowService airFlowService, WindGridService windGridService,
                            BeaverBreezeSettings settings) {
      _windService = windService;
      _terrainService = terrainService;
      _windFieldService = windFieldService;
      _eventBus = eventBus;
      _airFlowService = airFlowService;
      _windGridService = windGridService;
      _settings = settings;
    }

    public void Load() {
      Instance = this;
      _eventBus.Register(this);
      _settings.WindmillResistancePercent.ValueChanged += OnWindmillResistanceChanged;
      MeasureSelfFactors();
    }

    public void Unload() {
      if (Instance == this) {
        Instance = null;
      }
      _settings.WindmillResistancePercent.ValueChanged -= OnWindmillResistanceChanged;
      _eventBus.Unregister(this);
      _rotors.Clear();
    }

    private void OnWindmillResistanceChanged(object sender, int percent) => MeasureSelfFactors();

    private void MeasureSelfFactors() {
      var porosity = _settings.WindmillResistancePercent.Value / 100f;
      var request = ++_selfRequest;
      if (porosity <= 0f) {
        _selfFactors = RotorDrag.Factors.None;
        _selfPorosity = 0f;
        return;
      }
      var sweep = _settings.ToSweepParams();
      var air = _settings.ToAirFlowParams();
      Task.Run(() => RotorDrag.Measure(porosity, sweep, air)).ContinueWith(t => {
        if (t.IsFaulted) {
          Debug.LogError("[BeaverBreeze] Windmill resistance measure failed: " + t.Exception);
          return;
        }
        if (request != _selfRequest) {
          return;  // the setting changed again meanwhile
        }
        var m = t.Result;
        _selfFactors = m.Self;
        _selfPorosity = porosity;
        Debug.Log($"[BeaverBreeze] Windmill resistance {porosity:P0}: own reading x{m.Self.Live:F2} live, "
                  + $"x{m.Self.Sweep:F2} sweep (compensated); wake 1/3/6 tiles behind "
                  + $"{m.Wake[0]:F2} / {m.Wake[2]:F2} / {m.Wake[5]:F2}");
      });
    }

    /// <summary>
    /// What a windmill's own rotor drag takes from its reading (1 = nothing): the measured factor, scaled by
    /// the drag actually in its cell (several windmills share a coarse cell, or a partial one).
    /// </summary>
    private float SelfFactor(BlockObject blockObject, Vector3 point, bool live) {
      if (_selfPorosity <= 0f) {
        return 1f;
      }
      var windmill = _windmills.GetValue(blockObject,
                                         b => b.GetComponent<WindPoweredGenerator>() != null ? IsWindmill : NotWindmill);
      var grid = _windGridService.Grid;
      if (windmill != IsWindmill || grid == null) {
        return 1f;
      }
      var drag = grid.Drag[grid.Index(grid.CellX(Mathf.FloorToInt(point.x)), grid.CellY(Mathf.FloorToInt(point.y)),
                                      grid.CellZ(Mathf.FloorToInt(point.z)))] / 255f;
      if (drag <= 0f) {
        return 1f;
      }
      var factor = live ? _selfFactors.Live : _selfFactors.Sweep;
      return Mathf.Max(0.05f, 1f - (1f - factor) * Mathf.Min(1f, drag / _selfPorosity));
    }

    [OnEvent]
    public void OnExitedFinishedState(ExitedFinishedStateEvent e) => _rotors.Remove(e.BlockObject);

    /// <summary>Live buildings that asked for local wind (windmills), for debugging. Prunes destroyed ones.</summary>
    public List<BlockObject> TrackedBuildings() {
      var alive = new List<BlockObject>();
      var dead = new List<BlockObject>();
      foreach (var blockObject in _rotors.Keys) {
        // BaseComponent's implicit bool is false once its GameObject is destroyed.
        (blockObject && blockObject.Positioned && blockObject.IsFinished ? alive : dead).Add(blockObject);
      }
      foreach (var blockObject in dead) {
        _rotors.Remove(blockObject);
      }
      return alive;
    }

    /// <summary>Local strength for a component on a building (windmill, rotor animator, ...).</summary>
    public float GetStrength(BaseComponent component) {
      var blockObject = _blockObjects.GetValue(component, c => c.GetComponent<BlockObject>());
      if (blockObject == null || !blockObject.Positioned) {
        return _windService.WindStrength;
      }
      return StrengthAt(blockObject);
    }

    private float StrengthAt(BlockObject blockObject) {
      var point = RotorPointOf(blockObject);
      var fans = FanService.Instance;
      var air = _airFlowService.SampleAirSpeed(point);
      if (air.HasValue) {
        var strength = air.Value / SelfFactor(blockObject, point, true) * FanService.AverageWindStrength;
        return fans != null ? fans.LimitLiveStrength(point, strength) : strength;
      }
      var wind = _windService.WindStrength * SweepNormalized(point) / SelfFactor(blockObject, point, false);
      // A fan's fixed jet gives at least its (capped) strength; jets never add to the wind (FanService).
      return fans != null ? Mathf.Max(wind, fans.WindmillStrengthAt(point, out _)) : wind;
    }

    /// <summary>
    /// Below this local speed (a fraction of the weather's free stream) the head direction blends toward the
    /// global wind.
    /// </summary>
    private const float CalmSpeed = 0.3f;

    /// <summary>Floor of the calm speed (average-wind units), so fans turn heads in still weather.</summary>
    private const float MinCalmSpeed = 0.1f;

    /// <summary>Time constant (seconds) of the per-turbine direction smoothing.</summary>
    private const float DirectionSmoothingSeconds = 3f;

    private readonly ConditionalWeakTable<BaseComponent, DirectionState> _directions = new();

    private sealed class DirectionState {
      public Vector2 Direction;
      public bool Initialized;
    }

    /// <summary>
    /// Wind direction at a building in vanilla's WindDirection convention: the live air flow at the
    /// rotor (bent around obstacles), blended toward the global wind in calm spots and smoothed over time.
    /// </summary>
    public Vector2 GetWindDirection(BaseComponent component) {
      var global = _windService.WindDirection;
      var blockObject = _blockObjects.GetValue(component, c => c.GetComponent<BlockObject>());
      if (blockObject == null || !blockObject.Positioned
          || !_airFlowService.TrySampleAir(RotorPointOf(blockObject), out var flow)) {
        return global;
      }
      // The live air includes the fans: in a jet the head turns to the jet.
      var speed = flow.magnitude;
      var target = global;
      if (speed > 1e-4f) {
        // Grid flow = WindDirection * DirectionToFlow (per axis), so invert that mapping.
        var flowToDirection = WindFieldService.DirectionToFlow;
        var local = new Vector2(flow.x / flowToDirection.x, flow.y / flowToDirection.y).normalized;
        var calm = Mathf.Max(CalmSpeed * _airFlowService.AirScale, MinCalmSpeed);
        var weight = Mathf.Clamp01(speed / calm);
        target = (global * (1f - weight) + local * weight).normalized;
        if (target.sqrMagnitude < 1e-6f) {
          target = global;
        }
      }
      var state = _directions.GetValue(component, _ => new DirectionState());
      if (!state.Initialized) {
        state.Direction = target;
        state.Initialized = true;
      } else {
        var t = 1f - Mathf.Exp(-Time.deltaTime / DirectionSmoothingSeconds);
        var smoothed = Vector2.Lerp(state.Direction, target, t);
        state.Direction = smoothed.sqrMagnitude > 1e-6f ? smoothed.normalized : target;
      }
      return state.Direction;
    }

    /// <summary>
    /// Local wind for a building as a multiple of the global wind (balance gain and fans included,
    /// so 1.0 = vanilla, above 1 = windier than vanilla). In still weather: the sweep's pattern.
    /// </summary>
    public float GetNormalized(BlockObject blockObject) {
      var global = _windService.WindStrength;
      if (global > 0.01f) {
        return StrengthAt(blockObject) / global;
      }
      var point = RotorPointOf(blockObject);
      return SweepNormalized(point) / SelfFactor(blockObject, point, false);
    }

    /// <summary>The sweep's pattern x the balance gain at a point (height profile before the first field).</summary>
    private float SweepNormalized(Vector3 point) {
      var sample = _windFieldService.SampleNormalized(point);
      return sample.HasValue ? sample.Value * _windFieldService.Gain : HeightProfile(point.z);
    }

    /// <summary>
    /// Local wind at a grid-space point, only for comparing places with each other: the live air's speed
    /// (fans included), or the sweep's pattern while the live air flow isn't ready or the weather is nearly
    /// still (then the live air is mostly leftovers); null before either is ready.
    /// </summary>
    public float? SampleRelative(Vector3 gridPoint) =>
        (_airFlowService.AirScale >= MinRelativeScale ? _airFlowService.SampleAirSpeed(gridPoint) : null)
        ?? _windFieldService.SampleNormalized(gridPoint);

    /// <summary>Weather wind (average-wind units) below which SampleRelative uses the sweep's pattern.</summary>
    private const float MinRelativeScale = 0.2f;

    /// <summary>
    /// Grid-space point at the centre of the building's footprint, in its top block (the rotor).
    /// Wind generators are not solid in the grid, so this samples the air the rotor sits in.
    /// </summary>
    public Vector3 RotorPointOf(BlockObject blockObject) {
      if (_rotors.TryGetValue(blockObject, out var cached) && cached.Coordinates == blockObject.Coordinates) {
        return cached.Point;
      }
      int minX = int.MaxValue, minY = int.MaxValue, maxX = int.MinValue, maxY = int.MinValue, maxZ = int.MinValue;
      foreach (var c in blockObject.PositionedBlocks.GetAllCoordinates()) {
        minX = Mathf.Min(minX, c.x);
        minY = Mathf.Min(minY, c.y);
        maxX = Mathf.Max(maxX, c.x);
        maxY = Mathf.Max(maxY, c.y);
        maxZ = Mathf.Max(maxZ, c.z);
      }
      var point = new Vector3((minX + maxX + 1) * 0.5f, (minY + maxY + 1) * 0.5f, maxZ + 0.5f);
      _rotors[blockObject] = new RotorPoint(blockObject.Coordinates, point);
      return point;
    }

    private float HeightProfile(float z) {
      var zMin = _terrainService.MinTerrainHeight;
      var zMax = _terrainService.MaxTerrainHeight + WindGridService.SkyMargin;
      return WindProfile.Target(1f, z - zMin, zMax - zMin);
    }

  }
}
