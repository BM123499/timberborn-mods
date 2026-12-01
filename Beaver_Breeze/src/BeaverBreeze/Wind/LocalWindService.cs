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
