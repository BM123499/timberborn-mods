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
  /// off or warming up (then fans add their fixed jets). Falls back to the height-only profile until the
  /// first field is computed. Exposed statically because Harmony patches are static.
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
    private readonly Dictionary<BlockObject, RotorPoint> _rotors = new();

    private sealed class RotorPoint {
      public readonly Vector3Int Coordinates;
      public readonly Vector3 Point;
      /// <summary>Middle of every rotor tile (windmills; null for other buildings until asked).</summary>
      public Vector3[] Tiles;

      public RotorPoint(Vector3Int coordinates, Vector3 point) {
        Coordinates = coordinates;
        Point = point;
      }
    }

    private float[] _tileBuffer = new float[32];

    private readonly EventBus _eventBus;
    private readonly AirFlowService _airFlowService;
    private readonly WindGridService _windGridService;
    private readonly BeaverBreezeSettings _settings;
    private readonly ConditionalWeakTable<BlockObject, object> _windmills = new();
    private static readonly object IsWindmill = new(), NotWindmill = new();

    // A windmill's rotor cells are porous (GameVoxelSource): its own readings divided by these keep a lone
    // windmill's power (RotorDrag), per rotor height (1 or 2 levels, 3x3). Measured on a worker when the
    // setting changes.
    private RotorDrag.Factors _selfFactors1 = RotorDrag.Factors.None, _selfFactors2 = RotorDrag.Factors.None;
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
        _selfFactors1 = _selfFactors2 = RotorDrag.Factors.None;
        _selfPorosity = 0f;
        return;
      }
      var sweep = _settings.ToSweepParams();
      var air = _settings.ToAirFlowParams();
      Task.Run(() => (RotorDrag.Measure(porosity, sweep, air, 3, 1), RotorDrag.Measure(porosity, sweep, air, 3, 2)))
          .ContinueWith(t => {
        if (t.IsFaulted) {
          Debug.LogError("[BeaverBreeze] Windmill resistance measure failed: " + t.Exception);
          return;
        }
        if (request != _selfRequest) {
          return;  // the setting changed again meanwhile
        }
        var (small, large) = t.Result;
        _selfFactors1 = small.Self;
        _selfFactors2 = large.Self;
        _selfPorosity = porosity;
        Debug.Log($"[BeaverBreeze] Windmill resistance {porosity:P0}: own reading x{small.Self.Live:F2} / "
                  + $"x{large.Self.Live:F2} live (1 / 2 rotor levels), compensated; wake 1/3/6 tiles behind "
                  + $"{small.Wake[0]:F2} / {small.Wake[2]:F2} / {small.Wake[5]:F2} (1 level), "
                  + $"{large.Wake[0]:F2} / {large.Wake[2]:F2} / {large.Wake[5]:F2} (2 levels)");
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
      var factors = WindmillRotor.Levels(blockObject) >= 2 ? _selfFactors2 : _selfFactors1;
      var factor = live ? factors.Live : factors.Sweep;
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
      var count = ReadRotor(blockObject);
      var sum = 0f;
      for (var i = 0; i < count; i++) {
        sum += _tileBuffer[i];
      }
      return count > 0 ? sum / count : 0f;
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
      var count = ReadRotor(blockObject);
      // Full power at a set strength (default 1.0, vanilla's strongest wind), not the one that would keep vanilla's
      // average (about 0.7): with that, every windmill on open ground ran at full power in strong weather.
      var (rated, cap) = PowerCurve();
      return WindmillPower.Fraction(_tileBuffer, count, cutIn, rated, _settings.RealisticWindmillPower.Value, cap);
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
    /// Fills _tileBuffer with the strength on each rotor tile; returns how many. Cached per windmill until the
    /// air changes: the live air only changes when a new flow arrives (AirFlowService.Version, every 0.5 s on the
    /// GPU), so the many reads per second (power every tick, animation every frame) reuse one reading. Without
    /// the live air the reading follows the weather's strength and the sweep, so those are in the key too.
    /// </summary>
    private int ReadRotor(BlockObject blockObject) {
      var tiles = RotorTilesOf(blockObject);
      if (_tileBuffer.Length < tiles.Length) {
        _tileBuffer = new float[tiles.Length];
      }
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
      if (cache.Values == null || cache.Values.Length != tiles.Length || !cache.Key.Equals(key)) {
        cache.Values ??= new float[tiles.Length];
        if (cache.Values.Length != tiles.Length) {
          cache.Values = new float[tiles.Length];
        }
        for (var i = 0; i < tiles.Length; i++) {
          cache.Values[i] = StrengthAt(blockObject, tiles[i]);
        }
        cache.Key = key;
      }
      Array.Copy(cache.Values, _tileBuffer, tiles.Length);
      return tiles.Length;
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
      var fans = FanService.Instance;
      var air = _airFlowService.SampleAirSpeed(point);
      if (air.HasValue) {
        var strength = air.Value / SelfFactor(blockObject, point, true) * FanService.AverageWindStrength;
        return strength;
      }
      var wind = _windService.WindStrength * SweepNormalized(point) / SelfFactor(blockObject, point, false);
      // A fan's fixed jet gives at least its strength; jets never add to the wind.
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

    /// <summary>Grid-space middle of every rotor tile: the footprint on the rotor's top levels (WindmillRotor).</summary>
    public Vector3[] RotorTilesOf(BlockObject blockObject) {
      RotorPointOf(blockObject);
      var rotor = _rotors[blockObject];
      if (rotor.Tiles != null) {
        return rotor.Tiles;
      }
      int minX = int.MaxValue, minY = int.MaxValue, maxX = int.MinValue, maxY = int.MinValue, maxZ = int.MinValue;
      foreach (var c in blockObject.PositionedBlocks.GetAllCoordinates()) {
        minX = Mathf.Min(minX, c.x);
        minY = Mathf.Min(minY, c.y);
        maxX = Mathf.Max(maxX, c.x);
        maxY = Mathf.Max(maxY, c.y);
        maxZ = Mathf.Max(maxZ, c.z);
      }
      var levels = WindmillRotor.Levels(blockObject);
      var tiles = new List<Vector3>();
      for (var z = maxZ - levels + 1; z <= maxZ; z++) {
        for (var y = minY; y <= maxY; y++) {
          for (var x = minX; x <= maxX; x++) {
            tiles.Add(new Vector3(x + 0.5f, y + 0.5f, z + 0.5f));
          }
        }
      }
      return rotor.Tiles = tiles.ToArray();
    }

    private float HeightProfile(float z) {
      var zMin = _terrainService.MinTerrainHeight;
      var zMax = _terrainService.MaxTerrainHeight + WindGridService.SkyMargin;
      return WindProfile.Target(1f, z - zMin, zMax - zMin);
    }

  }
}
