using System;
using System.Collections.Generic;
using BeaverBreeze.Buildings;
using BeaverBreeze.Core;
using BeaverBreeze.Core.AirFlow;
using BeaverBreeze.Settings;
using Timberborn.Attractions;
using Timberborn.BlockSystem;
using Timberborn.Coordinates;
using Timberborn.EnterableSystem;
using Timberborn.GoodConsumingBuildingSystem;
using Timberborn.MechanicalSystem;
using Timberborn.PowerGeneration;
using Timberborn.SingletonSystem;
using Timberborn.TemplateSystem;
using Timberborn.TickSystem;
using UnityEngine;

namespace BeaverBreeze.Wind {
  /// <summary>
  /// Tracks finished fans, running steam engines and windmill rotors, and builds the fans' inputs to the air
  /// flow every few ticks: the fans as pinned face flows (FanPins), solved by AirFlowService in the same flow as
  /// the wind. The fixed jets (FanField) remain the fallback while the live air flow is off.
  ///
  /// No balance rule between fans and windmills: windmills make power tile by tile from the cube of the speed
  /// on their 3x3 rotors (WindmillPower), so a fan's narrow jet gives back less than the fan's 200 hp
  /// (WindmillPowerReport: at most about 180 hp, a row of large windmills in light wind).
  ///
  /// Steam engines are a special kind of fan: while burning fuel they blow a weak exhaust out of their back
  /// (away from the door), as wide as the engine, at its top level and above its roof, at no power cost.
  ///
  /// Carousels in use (usable, a beaver riding) stir the air on the levels of their spinning top: a swirl around
  /// the rim and a gentle outward puff (CarouselPins), fading out as the weather's wind reaches the average wind.
  /// Live air flow only (no fixed-jet fallback).
  /// </summary>
  public class FanService : ILoadableSingleton, IUnloadableSingleton, ITickableSingleton {

    /// <summary>Game wind strength of the average wind (fan speeds are in average-wind units).</summary>
    public const float AverageWindStrength = 0.5f;

    private const int RebuildInterval = 5;

    // Steam engine exhaust: template name before the faction suffix, and its jet.
    private const string ExhaustTemplate = "SteamEngine";
    // 0.75 (about 3.75 m/s, half a fan): adds at most ~27 hp to a row of 3 large windmills behind it in light wind
    // (realistic power; ~53 hp vanilla), under 7% of the engine's 400 hp (WindmillPowerReport.EngineReport).
    private const float ExhaustSpeed = 0.75f;  // average-wind units at the outlet
    private const int ExhaustLength = 6;     // tiles
    private const int ExhaustLevels = 2;     // the top level and the one above the roof (where its smog leaves)

    // Carousel: template name before the faction suffix, and its breeze (average-wind units) in calm weather.
    // Calm: 0.29 one tile out, 0.17 two, 0.07 three (CarouselAirTests).
    private const string CarouselTemplate = "Carousel";
    private const float CarouselSwirl = 0.5f;
    private const float CarouselOutward = 0.35f;
    private const int CarouselSpinLevels = 2;  // its spinning top: the two levels above the base

    public static FanService Instance { get; private set; }

    private readonly EventBus _eventBus;
    private readonly WindGridService _windGridService;
    private readonly LocalWindService _localWindService;
    private readonly BeaverBreezeSettings _settings;
    private readonly AirFlowService _airFlowService;
    private readonly Dictionary<BlockObject, Fan> _fans = new();
    private readonly Dictionary<BlockObject, GoodConsumingBuilding> _engines = new();
    private readonly Dictionary<BlockObject, (Attraction Attraction, Enterable Enterable)> _carousels = new();
    private readonly List<CarouselSpin> _spins = new();
    private readonly List<FacePin> _pins = new();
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
      _engines.Clear();
      _carousels.Clear();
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
      if (IsTemplate(blockObject, ExhaustTemplate) && blockObject.TryGetComponent<GoodConsumingBuilding>(out var consumer)) {
        _engines[blockObject] = consumer;
        _dirty = true;
      }
      if (IsTemplate(blockObject, CarouselTemplate) && blockObject.TryGetComponent<Attraction>(out var attraction)
          && blockObject.TryGetComponent<Enterable>(out var enterable)) {
        _carousels[blockObject] = (attraction, enterable);
        _dirty = true;
      }
    }

    /// <summary>Whether the building's template name, before the faction suffix, is <paramref name="baseName"/>.</summary>
    private static bool IsTemplate(BlockObject blockObject, string baseName) {
      if (!blockObject.TryGetComponent<TemplateSpec>(out var template)) {
        return false;
      }
      var name = template.TemplateName ?? "";
      var dot = name.IndexOf('.');
      return (dot >= 0 ? name.Substring(0, dot) : name) == baseName;
    }

    [OnEvent]
    public void OnExitedFinishedState(ExitedFinishedStateEvent e) {
      _dirty |= _fans.Remove(e.BlockObject);
      _dirty |= _windmills.Remove(e.BlockObject);
      _dirty |= _engines.Remove(e.BlockObject);
      _dirty |= _carousels.Remove(e.BlockObject);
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
      CollectSpins(grid);
      CollectRotors(grid);
      var hash = Hash(grid);
      if (hash == _lastHash && !force) {
        return;
      }
      _lastHash = hash;
      var solidity = grid.Solidity;
      var drag = grid.Drag;
      _field.Rebuild(_jets, i => solidity[i] >= 128, i => _rotorCells.Contains(i), i => drag[i] / 255f);
      FanPins.Build(grid, _jets, _pins);
      foreach (var spin in _spins) {
        CarouselPins.Add(grid, spin, _pins);
      }
      PinGrid = grid;
      PinsVersion++;
    }

    private void CollectJets(WindGrid grid) {
      _jets.Clear();
      var blowing = 0;
      var withoutPower = _settings.Debug(_settings.FansWithoutPower);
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
        var front = blockObject.TransformDirection(Direction2D.Down).ToOffset();
        var direction = fan.Angle != null ? fan.Angle.Direction : new Vector2(front.x, front.y);
        blowing++;
        fan.Blowing = efficiency;
        _jets.Add(WithTailwind(grid, JetOf(grid, blockObject, front, direction, fan.Spec.JetSpeed * efficiency,
                                           fan.Spec.JetLength, fan.Spec.JetLevels, 0)));
      }
      foreach (var (blockObject, consumer) in _engines) {
        if (!blockObject || !blockObject.Positioned || consumer == null || !consumer.IsConsuming) {
          continue;
        }
        var back = blockObject.TransformDirection(Direction2D.Up).ToOffset();  // the door is on the Down side
        var jet = JetOf(grid, blockObject, back, new Vector2(back.x, back.y), ExhaustSpeed, ExhaustLength,
                        ExhaustLevels, 1);
        _jets.Add(WithTailwind(grid, jet));
      }
      BlowingFans = blowing;
    }

    /// <summary>
    /// A fan never slows the wind: its outlet is pinned at its own speed or the weather's wind through it, whichever
    /// is more (pinned slower than a tailwind it would act as a brake). Rounded to 0.05 so gusts rarely rebuild the pins.
    /// </summary>
    private FanJet WithTailwind(WindGrid g, FanJet jet) {
      jet.Normal(out var nx, out var ny);
      var cx = Mathf.Clamp(Mathf.FloorToInt(jet.Ox + nx * 0.5f), 0, g.Nx - 1);
      var cy = Mathf.Clamp(Mathf.FloorToInt(jet.Oy + ny * 0.5f), 0, g.Ny - 1);
      var tail = _airFlowService.TailwindAt(g.Index(cx, cy, Mathf.Clamp(jet.Cz, 0, g.Nz - 1)), new Vector2(jet.Dx, jet.Dy));
      if (!float.IsNaN(tail) && !float.IsInfinity(tail)) {
        jet.Speed = Mathf.Max(jet.Speed, Mathf.Round(tail * 20f) / 20f);
      }
      return jet;
    }

    /// <summary>
    /// A building's jet: out of the middle of its side facing <paramref name="front"/>, as wide as that side,
    /// from its top level (plus <paramref name="above"/> levels) down <paramref name="levels"/> levels.
    /// </summary>
    private static FanJet JetOf(WindGrid grid, BlockObject blockObject, Vector3Int front, Vector2 direction,
                                float speed, int length, int levels, int above) {
      int minX = int.MaxValue, minY = int.MaxValue, maxX = int.MinValue, maxY = int.MinValue, maxZ = int.MinValue;
      foreach (var c in blockObject.PositionedBlocks.GetAllCoordinates()) {
        minX = Math.Min(minX, c.x);
        minY = Math.Min(minY, c.y);
        maxX = Math.Max(maxX, c.x);
        maxY = Math.Max(maxY, c.y);
        maxZ = Math.Max(maxZ, c.z);
      }
      float midX = (minX + maxX + 1) * 0.5f, midY = (minY + maxY + 1) * 0.5f;
      float halfX = (maxX - minX + 1) * 0.5f, halfY = (maxY - minY + 1) * 0.5f;
      var outlet = new Vector2(midX + front.x * halfX, midY + front.y * halfY);
      var widthTiles = front.x != 0 ? maxY - minY + 1 : maxX - minX + 1;
      var depthTiles = front.x != 0 ? maxX - minX + 1 : maxY - minY + 1;
      var cs = grid.CellSize;
      return new FanJet {
          Ox = outlet.x / cs, Oy = outlet.y / cs, Cz = Math.Min(grid.Nz - 1, grid.CellZ(maxZ + above)),
          Levels = Math.Max(1, (Math.Max(1, levels) + grid.LayerHeight - 1) / grid.LayerHeight),
          Dx = direction.x, Dy = direction.y,
          Width = Math.Max(1, widthTiles / cs),
          Length = Math.Max(1, (length + cs - 1) / cs),
          Speed = speed,
          NormalX = front.x, NormalY = front.y, Depth = Math.Max(1, depthTiles / cs),
      };
    }

    /// <summary>The carousels in use, with the weather's wind alone around their rim (rounded like the fans').</summary>
    private void CollectSpins(WindGrid grid) {
      _spins.Clear();
      if (!_settings.LiveAirFlow.Value) {
        return;
      }
      foreach (var (blockObject, (attraction, enterable)) in _carousels) {
        if (!blockObject || !blockObject.Positioned || attraction == null || enterable == null
            || !attraction.IsUsable || enterable.NumberOfEnterersInside == 0) {
          continue;
        }
        int minX = int.MaxValue, minY = int.MaxValue, maxX = int.MinValue, maxY = int.MinValue, maxZ = int.MinValue;
        foreach (var c in blockObject.PositionedBlocks.GetAllCoordinates()) {
          minX = Math.Min(minX, c.x);
          minY = Math.Min(minY, c.y);
          maxX = Math.Max(maxX, c.x);
          maxY = Math.Max(maxY, c.y);
          maxZ = Math.Max(maxZ, c.z);
        }
        var spin = new CarouselSpin {
            X0 = grid.CellX(minX), Y0 = grid.CellY(minY), X1 = grid.CellX(maxX), Y1 = grid.CellY(maxY),
            Z0 = grid.CellZ(maxZ - CarouselSpinLevels + 1), Z1 = grid.CellZ(maxZ),
            Swirl = CarouselSwirl, Outward = CarouselOutward,
        };
        // The weather's wind alone (no fans, so no feedback), averaged over the rim cells of the spinning top.
        float wx = 0f, wy = 0f;
        var n = 0;
        for (var cz = spin.Z0; cz <= spin.Z1; cz++) {
          for (var cx = spin.X0; cx <= spin.X1; cx++) {
            for (var cy = spin.Y0; cy <= spin.Y1; cy++) {
              if (cx == spin.X0 || cx == spin.X1 || cy == spin.Y0 || cy == spin.Y1) {
                var i = grid.Index(cx, cy, cz);
                wx += _airFlowService.TailwindAt(i, Vector2.right);
                wy += _airFlowService.TailwindAt(i, Vector2.up);
                n++;
              }
            }
          }
        }
        if (n > 0) {
          spin.WindX = Mathf.Round(wx / n * 20f) / 20f;
          spin.WindY = Mathf.Round(wy / n * 20f) / 20f;
        }
        _spins.Add(spin);
      }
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
        foreach (var spin in _spins) {
          h = h * 31 + spin.X0;
          h = h * 31 + spin.Y0;
          h = h * 31 + spin.Z1;
          h = h * 31 + (long) (spin.WindX * 1000f);
          h = h * 31 + (long) (spin.WindY * 1000f);
        }
        return _jets.Count == 0 && _spins.Count == 0 ? h * 31 + 1 : h;
      }
    }

    /// <summary>How fast a fan blows, 0..1 of its full speed (0 when off, unpowered or not a fan).</summary>
    public float BlowingFraction(BlockObject blockObject) =>
        blockObject != null && _fans.TryGetValue(blockObject, out var fan) ? fan.Blowing : 0f;

    /// <summary>
    /// Fixed-jet fallback (live air flow off): fan wind at a grid-space point, as game wind strength (0
    /// outside jets) and the jet's direction in grid space (x, y), at most 1.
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
      return Mathf.Min(1f, speed * AverageWindStrength);
    }

  }
}
