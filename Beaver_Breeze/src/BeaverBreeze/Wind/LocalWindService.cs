using System;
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
  /// Local wind strength at a building: the live air at the rotor (real speeds, weather and fans included), or global strength x the sweep's pattern while the live air flow is
  /// off or warming up. Falls back to the height-only profile until the first field is computed. Exposed statically
  /// because Harmony patches are static. Fans don't power windmills: near a blowing fan
  /// (FanService.NearBlowingFan) a windmill reads at most the weather's wind (global strength x the sweep).
  /// Windmills read every tile of their rotor (WindmillRotor): their strength is the rotor's average, and their
  /// power comes tile by tile (PowerFraction, WindmillPower).
  /// </summary>
  public class LocalWindService : ILoadableSingleton, IUnloadableSingleton {

    public static LocalWindService Instance { get; private set; }

    /// <summary>The game's (global) wind.</summary>
    public WindService WindService => _windService;

    private readonly WindService _windService;
    private readonly ITerrainService _terrainService;
    private readonly WindFieldService _windFieldService;
    private readonly ConditionalWeakTable<BaseComponent, BlockObject> _blockObjects = new();
    /// <summary>Buildings that asked for local wind (windmills, turning heads) -> their rotor tiles (null until read).</summary>
    private readonly Dictionary<BlockObject, Rotor> _rotors = new();

    private sealed class Rotor {
      public Vector3Int Coordinates;
      public Vector3[] Tiles;
    }

    private readonly EventBus _eventBus;
    private readonly AirFlowService _airFlowService;
    private readonly WindGridService _windGridService;
    private readonly BeaverBreezeSettings _settings;
    private readonly ConditionalWeakTable<BlockObject, object> _windmills = new();
    private static readonly object IsWindmill = new(), NotWindmill = new();

    // A windmill's rotor cells are porous (GameVoxelSource): its own readings divided by these keep a lone
    // windmill's power (RotorDrag), per rotor height (1 or 2 levels, 3x3), by wind speed (the live air's drag
    // takes less of strong wind). Measured on a worker when the setting changes.
    private RotorDrag.SelfCurve _selfCurve1 = RotorDrag.SelfCurve.None, _selfCurve2 = RotorDrag.SelfCurve.None;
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
        _selfCurve1 = _selfCurve2 = RotorDrag.SelfCurve.None;
        _selfPorosity = 0f;
        return;
      }
      var sweep = _settings.ToSweepParams();
      var air = _settings.ToAirFlowParams();
      Task.Run(() => {
        var c1 = RotorDrag.MeasureCurve(porosity, sweep, air, 3, 1, out var m1);
        var c2 = RotorDrag.MeasureCurve(porosity, sweep, air, 3, 2, out var m2);
        return (c1, m1, c2, m2);
      }).ContinueWith(t => {
        if (t.IsFaulted) {
          Debug.LogError("[BeaverBreeze] Windmill resistance measure failed: " + t.Exception);
          return;
        }
        if (request != _selfRequest) {
          return;  // the setting changed again meanwhile
        }
        var (curve1, small, curve2, large) = t.Result;
        _selfCurve1 = curve1;
        _selfCurve2 = curve2;
        _selfPorosity = porosity;
        Debug.Log($"[BeaverBreeze] Windmill resistance {porosity:P0}: own reading live x"
                  + string.Join("/", Array.ConvertAll(curve1.Live, f => f.ToString("F2")))
                  + " (1 rotor level, light to strong wind), x"
                  + string.Join("/", Array.ConvertAll(curve2.Live, f => f.ToString("F2")))
                  + " (2 levels), compensated; wake 1/3/6 tiles behind "
                  + $"{small.Wake[0]:F2} / {small.Wake[2]:F2} / {small.Wake[5]:F2} (1 level), "
                  + $"{large.Wake[0]:F2} / {large.Wake[2]:F2} / {large.Wake[5]:F2} (2 levels)");
      });
    }

    /// <summary>
    /// What a windmill's own rotor drag takes from its reading (1 = nothing): the measured factor, scaled by
    /// the drag actually in its cell (several windmills share a coarse cell, or a partial one). Live: by the speed
    /// read (`reading`, flow units), as the drag takes less of strong wind (RotorDrag.SelfCurve).
    /// </summary>
    private float SelfFactor(BlockObject blockObject, Vector3 point, bool live, float reading = 0f) {
      if (_selfPorosity <= 0f) {
        return 1f;
      }
      var grid = _windGridService.Grid;
      if (grid == null || !IsWindmillObject(blockObject)) {
        return 1f;
      }
      var drag = grid.Drag[grid.CellIndexAt(point)] / 255f;
      if (drag <= 0f) {
        return 1f;
      }
      var curve = WindmillRotor.Levels(blockObject) >= 2 ? _selfCurve2 : _selfCurve1;
      var factor = live ? curve.LiveForReading(reading) : curve.Sweep;
      // The loss scales with the share of a full rotor's drag the cell holds (drag / _selfPorosity, at most 1):
      // a coarse cell partly covered by a rotor slows the air less. The floor keeps the division sane.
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
      if (!IsWindmillObject(blockObject)) {
        return StrengthAt(blockObject, RotorPointOf(blockObject));
      }
      var tiles = ReadRotor(blockObject);
      var sum = 0f;
      foreach (var tile in tiles) {
        sum += tile;
      }
      return tiles.Length > 0 ? sum / tiles.Length : 0f;
    }

    /// <summary>
    /// Fraction of a windmill's max power from the wind on its rotor: tile by tile with the cube rule
    /// ("Realistic windmill power", up to "Windmill max output", so above 1 for high rotors in strong wind), else
    /// the rotor's average strength as vanilla (0..1); nothing below the minimum.
    /// </summary>
    public float PowerFraction(BaseComponent component, float cutIn) {
      var blockObject = _blockObjects.GetValue(component, c => c.GetComponent<BlockObject>());
      if (blockObject == null || !blockObject.Positioned) {
        var s = _windService.WindStrength;
        return s > cutIn ? s : 0f;
      }
      var tiles = ReadRotor(blockObject);
      // Full power at a set strength (default 1.0, vanilla's strongest wind), not the one that would keep vanilla's
      // average (about 0.7): with that, every windmill on open ground ran at full power in strong weather.
      var (rated, cap) = PowerCurve();
      return WindmillPower.Fraction(tiles, tiles.Length, cutIn, rated, _settings.RealisticWindmillPower.Value, cap);
    }

    /// <summary>"Realistic windmill power": the cube rule (else vanilla's straight line).</summary>
    public bool RealisticPower => _settings.RealisticWindmillPower.Value;

    /// <summary>
    /// Strength of full power ("Full power at wind", m/s, as a game strength) and the cap of the cube rule
    /// ("Windmill max output").
    /// </summary>
    public (float Rated, float Cap) PowerCurve() =>
        (Mathf.Max(0.05f, WindUnits.ToStrength(_settings.WindmillFullPowerSpeed.Value)),
         Mathf.Max(1f, _settings.WindmillMaxOutputPercent.Value / 100f));

    /// <summary>
    /// The strength on each rotor tile (the cached array: read only). Cached per windmill until the
    /// air changes: the live air only changes when a new flow arrives (AirFlowService.Version, every 0.5 s on the
    /// GPU), so the many reads per second (power every tick, animation every frame) reuse one reading. Without
    /// the live air the reading follows the weather's strength and the sweep, so those are in the key too.
    /// </summary>
    private float[] ReadRotor(BlockObject blockObject) {
      var tiles = RotorTilesOf(blockObject);
      var live = _airFlowService.IsReady;
      var key = new RotorKey {
          Live = live,
          AirVersion = _airFlowService.Version,
          Strength = live ? 0f : _windService.WindStrength,
          FieldGeneration = _windFieldService.Generation,
          Coordinates = blockObject.Coordinates,
          Fans = FanService.Instance?.PinsVersion ?? 0,
      };
      var cache = _rotorReadings.GetValue(blockObject, _ => new RotorReading());
      if (cache.Values?.Length != tiles.Length || !cache.Key.Equals(key)) {
        if (cache.Values?.Length != tiles.Length) {
          cache.Values = new float[tiles.Length];
        }
        for (var i = 0; i < tiles.Length; i++) {
          cache.Values[i] = StrengthAt(blockObject, tiles[i]);
        }
        cache.Key = key;
      }
      return cache.Values;
    }

    private struct RotorKey : IEquatable<RotorKey> {
      public bool Live;
      public int AirVersion, FieldGeneration, Fans;
      public float Strength;
      public Vector3Int Coordinates;

      public bool Equals(RotorKey o) => Live == o.Live && AirVersion == o.AirVersion && Fans == o.Fans
                                        && FieldGeneration == o.FieldGeneration && Strength == o.Strength
                                        && Coordinates == o.Coordinates;
    }

    private sealed class RotorReading {
      public RotorKey Key;
      public float[] Values;
    }

    private readonly ConditionalWeakTable<BlockObject, RotorReading> _rotorReadings = new();

    private bool IsWindmillObject(BlockObject blockObject) =>
        _windmills.GetValue(blockObject, b => b.GetComponent<WindPoweredGenerator>() != null ? IsWindmill : NotWindmill)
        == IsWindmill;

    private float StrengthAt(BlockObject blockObject, Vector3 point) {
      var air = _airFlowService.SampleAirSpeed(point);
      if (!air.HasValue) {
        return WeatherWindAt(blockObject, point);  // the fans' fixed jets don't reach windmills either
      }
      var strength = air.Value / SelfFactor(blockObject, point, true, air.Value) * WindUnits.AverageStrength;
      // Fans don't power windmills: near a blowing fan a windmill reads at most the weather's wind there.
      var fans = FanService.Instance;
      return fans != null && IsWindmillObject(blockObject) && fans.NearBlowingFan(point)
          ? Mathf.Min(strength, WeatherWindAt(blockObject, point))
          : strength;
    }

    /// <summary>The weather's wind alone at a point (global strength x the sweep), no fans.</summary>
    private float WeatherWindAt(BlockObject blockObject, Vector3 point) =>
        _windService.WindStrength * SweepNormalized(point) / SelfFactor(blockObject, point, false);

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
        var from = Mathf.Atan2(state.Direction.y, state.Direction.x) * Mathf.Rad2Deg;
        var to = Mathf.Atan2(target.y, target.x) * Mathf.Rad2Deg;
        var angle = Mathf.LerpAngle(from, to, t) * Mathf.Deg2Rad;
        state.Direction = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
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
      RotorOf(blockObject);
      return BuildingBounds.Of(blockObject).TopCenter;
    }

    /// <summary>Grid-space middle of every rotor tile: the footprint on the rotor's top levels (WindmillRotor).</summary>
    public Vector3[] RotorTilesOf(BlockObject blockObject) {
      var rotor = RotorOf(blockObject);
      return rotor.Tiles ??= BuildingBounds.Of(blockObject).TopTiles(WindmillRotor.Levels(blockObject));
    }

    private Rotor RotorOf(BlockObject blockObject) {
      if (!_rotors.TryGetValue(blockObject, out var rotor) || rotor.Coordinates != blockObject.Coordinates) {
        _rotors[blockObject] = rotor = new Rotor { Coordinates = blockObject.Coordinates };
      }
      return rotor;
    }

    private float HeightProfile(float z) {
      var zMin = _terrainService.MinTerrainHeight;
      var zMax = _terrainService.MaxTerrainHeight + WindGridService.SkyMargin;
      return WindProfile.Target(1f, z - zMin, zMax - zMin);
    }

  }
}
