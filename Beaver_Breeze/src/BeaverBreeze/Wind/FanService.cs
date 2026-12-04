using System;
using System.Collections.Generic;
using BeaverBreeze.Buildings;
using BeaverBreeze.Core;
using BeaverBreeze.Core.AirFlow;
using BeaverBreeze.Settings;
using Timberborn.BlockSystem;
using Timberborn.Coordinates;
using Timberborn.MechanicalSystem;
using Timberborn.PowerGeneration;
using Timberborn.SingletonSystem;
using Timberborn.TickSystem;
using UnityEngine;

namespace BeaverBreeze.Wind {
  /// <summary>
  /// Tracks finished fans and windmill rotors and builds the fans' inputs to the air flow every few ticks:
  /// the fans as pinned face flows (FanPins), solved by AirFlowService in the same flow as the wind, and
  /// which windmill each fan may feed (FanWindmills). The fixed jets (FanField) remain the fallback while the
  /// live air flow is off.
  ///
  /// Balance: each fan feeds at most one windmill, and a windmill gets at most WindmillCap game wind
  /// strength from fans, so a fan (200 hp) always costs more than the windmill gains (large windmill:
  /// 300 hp x 0.6 = 180 hp). Other windmills near a fan get no more than the wind alone would give them.
  /// </summary>
  public class FanService : ILoadableSingleton, IUnloadableSingleton, ITickableSingleton {

    /// <summary>Most game wind strength a fan can give a windmill.</summary>
    public const float WindmillCap = 0.6f;

    /// <summary>Game wind strength of the average wind (fan speeds are in average-wind units).</summary>
    public const float AverageWindStrength = 0.5f;

    private const int RebuildInterval = 5;

    public static FanService Instance { get; private set; }

    private readonly EventBus _eventBus;
    private readonly WindGridService _windGridService;
    private readonly LocalWindService _localWindService;
    private readonly BeaverBreezeSettings _settings;
    private readonly AirFlowService _airFlowService;
    private readonly Dictionary<BlockObject, Fan> _fans = new();
    private readonly List<FacePin> _pins = new();
    private readonly HashSet<int> _grantedRotors = new();
    private readonly HashSet<int> _nearRotors = new();
    private readonly HashSet<BlockObject> _windmills = new();
    private readonly List<FanJet> _jets = new();
    private readonly HashSet<int> _rotorCells = new();
    private FanField _field;
    private int _ticks;
    private long _lastHash;
    private bool _dirty = true;

    private sealed class Fan {
      public BlockObject BlockObject;
      public BreezeFanSpec Spec;
      public MechanicalBuilding Mechanical;
      public FanAngle Angle;
      public float Blowing;  // 0..1 of the fan's full speed, as of the last collect
    }

    public FanService(EventBus eventBus, WindGridService windGridService, LocalWindService localWindService,
                      BeaverBreezeSettings settings, AirFlowService airFlowService) {
      _airFlowService = airFlowService;
      _eventBus = eventBus;
      _windGridService = windGridService;
      _localWindService = localWindService;
      _settings = settings;
    }

    /// <summary>The fans' air (null before the grid exists). Read by the smog; rebuilt on the main thread.</summary>
    public FanField Field => _field;

    /// <summary>The blowing fans' jets (outlet, direction, reach), as of the last collect.</summary>
    public IReadOnlyList<FanJet> Jets => _jets;

    /// <summary>The fans as pinned face flows for the air flow (empty when none blows).</summary>
    public IReadOnlyList<FacePin> Pins => _pins;

    /// <summary>Changes whenever Pins change.</summary>
    public int PinsVersion { get; private set; }

    /// <summary>The grid the pins were built for.</summary>
    public WindGrid PinGrid { get; private set; }

    /// <summary>Fans currently blowing (powered and active).</summary>
    public int BlowingFans { get; private set; }

    public void Load() {
      Instance = this;
      _eventBus.Register(this);
    }

    public void Unload() {
      if (Instance == this) {
        Instance = null;
      }
      _eventBus.Unregister(this);
      _fans.Clear();
      _windmills.Clear();
      _field = null;
    }

    [OnEvent]
    public void OnEnteredFinishedState(EnteredFinishedStateEvent e) {
      var blockObject = e.BlockObject;
      if (blockObject.GetComponent<BreezeFanSpec>() is { } spec) {
        _fans[blockObject] = new Fan {
            BlockObject = blockObject, Spec = spec, Mechanical = blockObject.GetComponent<MechanicalBuilding>(),
            Angle = blockObject.GetComponent<FanAngle>(),
        };
        _dirty = true;
      }
      if (blockObject.GetComponent<WindPoweredGenerator>() != null) {
        _windmills.Add(blockObject);
        _dirty = true;
      }
    }

    [OnEvent]
    public void OnExitedFinishedState(ExitedFinishedStateEvent e) {
      _dirty |= _fans.Remove(e.BlockObject);
      _dirty |= _windmills.Remove(e.BlockObject);
    }

    public void Tick() {
      if (_ticks++ % RebuildInterval != 0 && !_dirty) {
        return;
      }
      var force = _dirty;  // a fan or windmill was built or removed
      _dirty = false;
      var grid = _windGridService.Grid;
      if (grid == null) {
        return;
      }
      if (_field == null || _field.Grid != grid) {
        _field = new FanField(grid);
        _lastHash = 0;
      }
      CollectJets(grid);
      CollectRotors(grid);
      var air = _airFlowService.Simulation;
      if (air != null && air.Grid == grid) {
        FanWindmills.Assign(grid, _jets, _rotorCells, i => AddedSpeed(air, grid, i), _grantedRotors, _nearRotors);
      } else {
        _grantedRotors.Clear();
        _nearRotors.Clear();
      }
      var hash = Hash(grid);
      if (hash == _lastHash && !force) {
        return;
      }
      _lastHash = hash;
      var solidity = grid.Solidity;
      var drag = grid.Drag;
      _field.Rebuild(_jets, i => solidity[i] >= 128, i => _rotorCells.Contains(i), i => drag[i] / 255f);
      FanPins.Build(grid, _jets, _pins);
      PinGrid = grid;
      PinsVersion++;
    }

    /// <summary>How much faster the air is at a cell than the wind alone would be (average-wind units).</summary>
    private float AddedSpeed(AirFlowSimulation air, WindGrid g, int cell) {
      var rest = cell % (g.Nx * g.Ny);
      air.Velocity(rest % g.Nx, rest / g.Nx, cell / (g.Nx * g.Ny), out var vx, out var vy, out _);
      return Mathf.Sqrt(vx * vx + vy * vy) - _airFlowService.WindAloneAt(cell);
    }

    private void CollectJets(WindGrid grid) {
      _jets.Clear();
      var blowing = 0;
      var withoutPower = _settings.FansWithoutPower.Value;
      foreach (var fan in _fans.Values) {
        var blockObject = fan.BlockObject;
        fan.Blowing = 0f;
        if (!blockObject || !blockObject.Positioned) {
          continue;
        }
        float efficiency;
        if (withoutPower) {
          efficiency = 1f;
        } else if (fan.Mechanical == null || !fan.Mechanical.ActiveAndPowered) {
          continue;
        } else {
          efficiency = Mathf.Clamp01(fan.Mechanical.Efficiency);
        }
        if (efficiency <= 0f) {
          continue;
        }
        // Footprint (tiles) and the outlet: the middle of the front face, on the top level.
        int minX = int.MaxValue, minY = int.MaxValue, maxX = int.MinValue, maxY = int.MinValue, maxZ = int.MinValue;
        foreach (var c in blockObject.PositionedBlocks.GetAllCoordinates()) {
          minX = Math.Min(minX, c.x);
          minY = Math.Min(minY, c.y);
          maxX = Math.Max(maxX, c.x);
          maxY = Math.Max(maxY, c.y);
          maxZ = Math.Max(maxZ, c.z);
        }
        var front = blockObject.TransformDirection(Direction2D.Down).ToOffset();
        float midX = (minX + maxX + 1) * 0.5f, midY = (minY + maxY + 1) * 0.5f;
        float halfX = (maxX - minX + 1) * 0.5f, halfY = (maxY - minY + 1) * 0.5f;
        var outlet = new Vector2(midX + front.x * halfX, midY + front.y * halfY);
        var widthTiles = front.x != 0 ? maxY - minY + 1 : maxX - minX + 1;
        var depthTiles = front.x != 0 ? maxX - minX + 1 : maxY - minY + 1;
        var direction = fan.Angle != null ? fan.Angle.Direction : new Vector2(front.x, front.y);
        var cs = grid.CellSize;
        blowing++;
        fan.Blowing = efficiency;
        _jets.Add(new FanJet {
            Ox = outlet.x / cs, Oy = outlet.y / cs, Cz = grid.CellZ(maxZ),
            Levels = Math.Max(1, (Math.Max(1, fan.Spec.JetLevels) + grid.LayerHeight - 1) / grid.LayerHeight),
            Dx = direction.x, Dy = direction.y,
            Width = Math.Max(1, widthTiles / cs),
            Length = Math.Max(1, (fan.Spec.JetLength + cs - 1) / cs),
            Speed = fan.Spec.JetSpeed * efficiency,
            NormalX = front.x, NormalY = front.y, Depth = Math.Max(1, depthTiles / cs),
        });
      }
      BlowingFans = blowing;
    }

    private void CollectRotors(WindGrid grid) {
      _rotorCells.Clear();
      foreach (var windmill in _windmills) {
        if (!windmill || !windmill.Positioned) {
          continue;
        }
        var p = _localWindService.RotorPointOf(windmill);
        _rotorCells.Add(grid.Index(grid.CellX(Mathf.FloorToInt(p.x)), grid.CellY(Mathf.FloorToInt(p.y)),
                                   grid.CellZ(Mathf.FloorToInt(p.z))));
      }
    }

    /// <summary>Changes when the jets, the windmills or the grid change (skip rebuilding otherwise).</summary>
    private long Hash(WindGrid grid) {
      unchecked {
        long h = 17;
        h = h * 31 + _windGridService.Version;
        h = h * 31 + _windmills.Count;
        foreach (var jet in _jets) {
          h = h * 31 + (long) (jet.Ox * 100f);
          h = h * 31 + (long) (jet.Oy * 100f);
          h = h * 31 + jet.Cz;
          h = h * 31 + jet.Levels;
          h = h * 31 + (long) (jet.Dx * 1000f);
          h = h * 31 + (long) (jet.Dy * 1000f);
          h = h * 31 + jet.Width;
          h = h * 31 + jet.Length;
          h = h * 31 + (long) (jet.Speed * 1000f);
        }
        return _jets.Count == 0 ? h * 31 + 1 : h;
      }
    }

    /// <summary>How fast a fan blows, 0..1 of its full speed (0 when off, unpowered or not a fan).</summary>
    public float BlowingFraction(BlockObject blockObject) =>
        blockObject != null && _fans.TryGetValue(blockObject, out var fan) ? fan.Blowing : 0f;

    /// <summary>
    /// Balance for the live air (fans in the same flow as the wind): a building's game wind strength from
    /// the air at its rotor, limited near fans. The windmill paired with a fan gets at most the wind alone or
    /// WindmillCap, whichever is more; other windmills near a fan get at most the wind alone. Anywhere else
    /// the air is unchanged.
    /// </summary>
    public float LimitLiveStrength(Vector3 gridPoint, float airStrength) {
      var g = _field?.Grid;
      if (_nearRotors.Count == 0 || g == null) {
        return airStrength;
      }
      var cell = g.Index(g.CellX(Mathf.FloorToInt(gridPoint.x)), g.CellY(Mathf.FloorToInt(gridPoint.y)),
                         g.CellZ(Mathf.FloorToInt(gridPoint.z)));
      if (!_nearRotors.Contains(cell)) {
        return airStrength;
      }
      var wind = _airFlowService.WindAloneAt(cell) * AverageWindStrength;
      var most = _grantedRotors.Contains(cell) ? Mathf.Max(wind, WindmillCap) : wind;
      return Mathf.Min(airStrength, most);
    }

    /// <summary>
    /// Fixed-jet fallback (live air flow off): fan wind at a grid-space point, as game wind strength (0
    /// outside jets) and the jet's direction in grid space (x, y), capped at WindmillCap.
    /// </summary>
    public float WindmillStrengthAt(Vector3 gridPoint, out Vector2 direction) {
      direction = Vector2.zero;
      var field = _field;
      if (field == null || !field.Active) {
        return 0f;
      }
      var g = field.Grid;
      var i = g.Index(g.CellX(Mathf.FloorToInt(gridPoint.x)), g.CellY(Mathf.FloorToInt(gridPoint.y)),
                      g.CellZ(Mathf.FloorToInt(gridPoint.z)));
      field.Velocity(i, out var vx, out var vy, out _);
      var speed = Mathf.Sqrt(vx * vx + vy * vy);
      if (speed <= 1e-4f) {
        return 0f;
      }
      direction = new Vector2(vx / speed, vy / speed);
      return Mathf.Min(WindmillCap, speed * AverageWindStrength);
    }

  }
}
