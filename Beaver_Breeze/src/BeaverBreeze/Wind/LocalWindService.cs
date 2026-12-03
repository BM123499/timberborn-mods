using System.Collections.Generic;
using System.Runtime.CompilerServices;
using BeaverBreeze.Core;
using Timberborn.BaseComponentSystem;
using Timberborn.BlockSystem;
using Timberborn.SingletonSystem;
using Timberborn.TerrainSystem;
using Timberborn.WindSystem;
using UnityEngine;

namespace BeaverBreeze.Wind {
  /// <summary>
  /// Local wind strength at a building = global strength x WindField sample at the rotor.
  /// Falls back to the height-only profile until the first field is computed.
  /// Exposed statically because Harmony patches are static.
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

    public LocalWindService(WindService windService, ITerrainService terrainService,
                            WindFieldService windFieldService, EventBus eventBus,
                            AirFlowService airFlowService) {
      _windService = windService;
      _terrainService = terrainService;
      _windFieldService = windFieldService;
      _eventBus = eventBus;
      _airFlowService = airFlowService;
    }

    public void Load() {
      Instance = this;
      _eventBus.Register(this);
    }

    public void Unload() {
      if (Instance == this) {
        Instance = null;
      }
      _eventBus.Unregister(this);
      _rotors.Clear();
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
      return _windService.WindStrength * GetNormalized(blockObject);
    }

    /// <summary>Below this local speed (free stream = 1) the head direction blends toward the global wind.</summary>
    private const float CalmSpeed = 0.3f;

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
          || !_airFlowService.TrySampleVelocity(RotorPointOf(blockObject), out var flow)) {
        return global;
      }
      var speed = flow.magnitude;
      var target = global;
      if (speed > 1e-4f) {
        // Grid flow = WindDirection * DirectionToFlow (per axis), so invert that mapping.
        var flowToDirection = WindFieldService.DirectionToFlow;
        var local = new Vector2(flow.x / flowToDirection.x, flow.y / flowToDirection.y).normalized;
        var weight = Mathf.Clamp01(speed / CalmSpeed);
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
    /// Local wind for a building as a multiple of the global wind (balance gain included,
    /// so 1.0 = vanilla, above 1 = windier than vanilla).
    /// </summary>
    public float GetNormalized(BlockObject blockObject) {
      var point = RotorPointOf(blockObject);
      var sample = _airFlowService.SampleNormalized(point) ?? _windFieldService.SampleNormalized(point);
      return sample.HasValue ? sample.Value * _windFieldService.Gain : HeightProfile(point.z);
    }

    /// <summary>
    /// Local wind at a grid-space point relative to the free stream (no balance gain), from the live
    /// air flow or the sweep; null before either is ready.
    /// </summary>
    public float? SampleRelative(Vector3 gridPoint) =>
        _airFlowService.SampleNormalized(gridPoint) ?? _windFieldService.SampleNormalized(gridPoint);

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
