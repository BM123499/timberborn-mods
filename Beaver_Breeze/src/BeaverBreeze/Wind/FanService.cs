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
  /// Fans don't power windmills: a windmill near a blowing fan (NearBlowingFan) reads at most the weather's wind
  /// (LocalWindService), so the fan can be strong enough to move smog without a free-power loop (unchecked, the
  /// 2.5x fan gave a row of large windmills up to ~330 hp for its 200 hp: WindmillPowerReport).
  ///
  /// Steam engines are a special kind of fan: while burning fuel they blow a weak exhaust out of their back
  /// (away from the door), as wide as the engine, at its top level and above its roof, at no power cost.
  ///
  /// Carousels in use (usable, a beaver riding) stir the air on the levels of their spinning top: a swirl around
  /// the rim and a gentle outward puff (CarouselPins), fading out as the weather's wind reaches the average wind.
  /// Live air flow only (no fixed-jet fallback).
  /// </summary>
  public class FanService : ILoadableSingleton, IUnloadableSingleton, ITickableSingleton {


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

    // Wind tunnel (Iron Teeth): while powered it blows up out of its roof like a fan blows out of its front: the
    // same speed, over the footprint inside its one-tile rim.
    private const string TunnelTemplate = "WindTunnel";
    private const float TunnelSpeed = 2.5f;  // average-wind units, a fan's JetSpeed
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
    private readonly Dictionary<BlockObject, MechanicalBuilding> _tunnels = new();
    private readonly List<UpJet> _upJets = new();
    private readonly Dictionary<BlockObject, (BreezeScrubberSpec Spec, MechanicalBuilding Mechanical)> _scrubbers = new();
    private readonly List<ScrubberDraw> _draws = new();
    private readonly List<FacePin> _pins = new();
    private readonly HashSet<BlockObject> _windmills = new();
    private readonly List<FanJet> _jets = new();
    private readonly List<Vector3> _blowingFans = new();  // top centres of the fans blowing now (tiles)
    private readonly List<RecentFan> _recentFans = new();
    // At the default 5% relaxation, 140 steps reduce a removed pin's direct contribution below 0.1%.
    private const int FanReleaseSteps = 140;

    private sealed class RecentFan {
      public BlockObject BlockObject;
      public Vector3 Center;
      public AirFlowSimulation Air;
      public int LastStep;
      public int ReleaseVersion = -1;
    }
    private readonly HashSet<int> _rotorCells = new();
    private FanField _field;
    private int _ticks;
    private long _lastHash;
    private bool _dirty = true;
    private bool _fieldStale;  // the jets changed since the field was built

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

    /// <summary>
    /// The fans' fixed jets (null before the grid exists): read by the overlay and by windmills while the live air
    /// flow is off or warming up. Rebuilt on the main thread.
    /// </summary>
    public FanField Field => _field;

    /// <summary>The fans as pinned face flows for the air flow (empty when none blows).</summary>
    public IReadOnlyList<FacePin> Pins => _pins;

    /// <summary>Changes whenever Pins change.</summary>
    public int PinsVersion { get; private set; }

    /// <summary>The grid the pins were built for.</summary>
    public WindGrid PinGrid { get; private set; }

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
      _tunnels.Clear();
      _scrubbers.Clear();
      _windmills.Clear();
      _recentFans.Clear();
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
      if (IsTemplate(blockObject, TunnelTemplate) && blockObject.TryGetComponent<MechanicalBuilding>(out var mechanical)) {
        _tunnels[blockObject] = mechanical;
        _dirty = true;
      }
      if (blockObject.GetComponent<BreezeScrubberSpec>() is { } scrubber) {
        _scrubbers[blockObject] = (scrubber, blockObject.GetComponent<MechanicalBuilding>());
        _dirty = true;
      }
      if (IsTemplate(blockObject, CarouselTemplate) && blockObject.TryGetComponent<Attraction>(out var attraction)
          && blockObject.TryGetComponent<Enterable>(out var enterable)) {
        _carousels[blockObject] = (attraction, enterable);
        _dirty = true;
      }
    }

    /// <summary>Whether the building's template name, before the faction suffix, is <paramref name="baseName"/>.</summary>
    private static bool IsTemplate(BlockObject blockObject, string baseName) =>
        blockObject.TryGetComponent<TemplateSpec>(out var template)
        && TemplateNames.BaseName(template.TemplateName) == baseName;

    [OnEvent]
    public void OnExitedFinishedState(ExitedFinishedStateEvent e) {
      _dirty |= _fans.Remove(e.BlockObject);
      _dirty |= _windmills.Remove(e.BlockObject);
      _dirty |= _engines.Remove(e.BlockObject);
      _dirty |= _carousels.Remove(e.BlockObject);
      _dirty |= _tunnels.Remove(e.BlockObject);
      _dirty |= _scrubbers.Remove(e.BlockObject);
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
      CollectTunnels(grid);
      CollectScrubbers(grid);
      CollectRotors(grid);
      var hash = Hash(grid);
      if (hash != _lastHash || force) {
        _lastHash = hash;
        FanPins.Build(grid, _jets, _pins);
        CarouselPins.Add(grid, _spins, _pins);
        UpJetPins.Add(grid, _upJets, _pins);
        ScrubberPins.Add(grid, _draws, _pins);
        PinGrid = grid;
        PinsVersion++;
        _fieldStale = true;
      }
      // The fixed jets are read only while the live air flow is not ready (off, or warming up).
      if (_fieldStale && !_airFlowService.IsReady) {
        _fieldStale = false;
        var solidity = grid.Solidity;
        var drag = grid.Drag;
        _field.Rebuild(_jets, i => solidity[i] >= WindGrid.SolidByte, i => _rotorCells.Contains(i),
                       i => drag[i] / 255f);
      }
    }

    private void CollectJets(WindGrid grid) {
      _jets.Clear();
      _blowingFans.Clear();
      var air = _airFlowService.Simulation;
      _recentFans.RemoveAll(f => f.Air != air || air == null || Released(f, air));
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
        fan.Blowing = efficiency;
        var center = BuildingBounds.Of(blockObject).TopCenter;
        _blowingFans.Add(center);
        if (air != null) {
          var recent = _recentFans.Find(f => f.BlockObject == blockObject);
          if (recent == null) {
            recent = new RecentFan { BlockObject = blockObject };
            _recentFans.Add(recent);
          }
          recent.Center = center;
          recent.Air = air;
          recent.LastStep = air.Steps;
          recent.ReleaseVersion = -1;
        }
        var side = FanAngle.OutletSide(front, direction);
        _jets.Add(WithTailwind(grid, JetOf(grid, blockObject, side, direction, fan.Spec.JetSpeed * efficiency,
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
      if (float.IsFinite(tail)) {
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
      var b = BuildingBounds.Of(blockObject);
      var middle = b.TopCenter;
      var outlet = new Vector2(middle.x + front.x * b.SizeX * 0.5f, middle.y + front.y * b.SizeY * 0.5f);
      var widthTiles = front.x != 0 ? b.SizeY : b.SizeX;
      var depthTiles = front.x != 0 ? b.SizeX : b.SizeY;
      var cs = grid.CellSize;
      return new FanJet {
          Ox = outlet.x / cs, Oy = outlet.y / cs, Cz = Math.Min(grid.Nz - 1, grid.CellZ(b.Max.z + above)),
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
        var b = BuildingBounds.Of(blockObject);
        var spin = new CarouselSpin {
            X0 = grid.CellX(b.Min.x), Y0 = grid.CellY(b.Min.y), X1 = grid.CellX(b.Max.x), Y1 = grid.CellY(b.Max.y),
            Z0 = grid.CellZ(b.Max.z - CarouselSpinLevels + 1), Z1 = grid.CellZ(b.Max.z),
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

    /// <summary>
    /// The air scrubbers that are powered: air drawn in at their sides and out of their roof. They are not fans
    /// for the windmill rule (their air is gentle and clean).
    /// </summary>
    private void CollectScrubbers(WindGrid grid) {
      _draws.Clear();
      if (!_settings.LiveAirFlow.Value) {
        return;
      }
      var withoutPower = _settings.Debug(_settings.FansWithoutPower);
      foreach (var (blockObject, (spec, mechanical)) in _scrubbers) {
        if (!blockObject || !blockObject.Positioned) {
          continue;
        }
        var efficiency = withoutPower ? 1f
            : mechanical != null && mechanical.ActiveAndPowered ? Mathf.Clamp01(mechanical.Efficiency) : 0f;
        var speed = Mathf.Round(spec.Draw * efficiency * 20f) / 20f;
        if (speed <= 0f) {
          continue;
        }
        var b = BuildingBounds.Of(blockObject);
        _draws.Add(new ScrubberDraw {
            Cx = grid.CellX(b.Min.x), Cy = grid.CellY(b.Min.y), Z0 = grid.CellZ(b.Max.z), Z1 = grid.CellZ(b.Max.z),
            Speed = speed,  // the upper level only: the base is the solid crate
        });
      }
    }

    /// <summary>The wind tunnels that are powered: an upward jet over each roof (and a source for windmills' fan rule).</summary>
    private void CollectTunnels(WindGrid grid) {
      _upJets.Clear();
      if (!_settings.LiveAirFlow.Value) {
        return;
      }
      var withoutPower = _settings.Debug(_settings.FansWithoutPower);
      foreach (var (blockObject, mechanical) in _tunnels) {
        if (!blockObject || !blockObject.Positioned) {
          continue;
        }
        var efficiency = withoutPower ? 1f
            : mechanical != null && mechanical.ActiveAndPowered ? Mathf.Clamp01(mechanical.Efficiency) : 0f;
        if (efficiency <= 0f) {
          continue;
        }
        var b = BuildingBounds.Of(blockObject);
        _blowingFans.Add(b.TopCenter);
        var inset = b.SizeX > 2 && b.SizeY > 2 ? 1 : 0;
        var x0 = grid.CellX(b.Min.x + inset);
        var y0 = grid.CellY(b.Min.y + inset);
        // The face line at the roof: the building's top level's upper side, rounded to the layer boundary.
        var face = Mathf.RoundToInt((b.Max.z + 1 - grid.BaseZ) / (float) grid.LayerHeight);
        _upJets.Add(new UpJet {
            X0 = x0, Y0 = y0, X1 = Mathf.Max(x0, grid.CellX(b.Max.x - inset)), Y1 = Mathf.Max(y0, grid.CellY(b.Max.y - inset)),
            Face = Mathf.Clamp(face, 1, grid.Nz - 1), Speed = Mathf.Round(TunnelSpeed * efficiency * 20f) / 20f,
        });
      }
    }

    private void CollectRotors(WindGrid grid) {
      _rotorCells.Clear();
      foreach (var windmill in _windmills) {
        if (!windmill || !windmill.Positioned) {
          continue;
        }
        _rotorCells.Add(grid.CellIndexAt(_localWindService.RotorPointOf(windmill)));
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
        foreach (var up in _upJets) {
          h = h * 31 + up.X0;
          h = h * 31 + up.Y0;
          h = h * 31 + up.X1;
          h = h * 31 + up.Y1;
          h = h * 31 + up.Face;
          h = h * 31 + (long) (up.Speed * 1000f);
        }
        foreach (var draw in _draws) {
          h = h * 31 + draw.Cx;
          h = h * 31 + draw.Cy;
          h = h * 31 + draw.Z0;
          h = h * 31 + draw.Z1;
          h = h * 31 + (long) (draw.Speed * 1000f);
        }
        foreach (var spin in _spins) {
          h = h * 31 + spin.X0;
          h = h * 31 + spin.Y0;
          h = h * 31 + spin.Z1;
          h = h * 31 + (long) (spin.WindX * 1000f);
          h = h * 31 + (long) (spin.WindY * 1000f);
        }
        return _jets.Count == 0 && _spins.Count == 0 && _upJets.Count == 0 && _draws.Count == 0 ? h * 31 + 1 : h;
      }
    }

    /// <summary>How fast a fan blows, 0..1 of its full speed (0 when off, unpowered or not a fan).</summary>
    public float BlowingFraction(BlockObject blockObject) =>
        blockObject != null && _fans.TryGetValue(blockObject, out var fan) ? fan.Blowing : 0f;

    /// <summary>
    /// How far from a fan (tiles, any direction) windmills get no power from its air: past its jet's reach
    /// (about 20 tiles in still air at 2.5x the average wind), with room for a jet bent by the wind.
    /// </summary>
    public const float WindmillReach = 24f;

    /// <summary>Levels above or below a fan's top within which windmills get no power from its air.</summary>
    public const float WindmillReachLevels = 5f;

    /// <summary>
    /// Whether a grid-space point (tiles) is within reach of a blowing fan or its fading airflow:
    /// windmills there read at most the weather's wind.
    /// </summary>
    public bool NearBlowingFan(Vector3 gridPoint) {
      foreach (var fan in _blowingFans) {
        float dx = gridPoint.x - fan.x, dy = gridPoint.y - fan.y;
        if (dx * dx + dy * dy <= WindmillReach * WindmillReach
            && Mathf.Abs(gridPoint.z - fan.z) <= WindmillReachLevels) {
          return true;
        }
      }
      var air = _airFlowService.Simulation;
      if (air != null) {
        foreach (var fan in _recentFans) {
          if (fan.Air != air || Released(fan, air)) {
            continue;
          }
          var dx = gridPoint.x - fan.Center.x;
          var dy = gridPoint.y - fan.Center.y;
          if (dx * dx + dy * dy <= WindmillReach * WindmillReach
              && Mathf.Abs(gridPoint.z - fan.Center.z) <= WindmillReachLevels) {
            return true;
          }
        }
      }
      return false;
    }

    private bool Released(RecentFan fan, AirFlowSimulation air) {
      if (air.Steps - fan.LastStep < FanReleaseSteps) {
        return false;
      }
      if (fan.ReleaseVersion < 0) {
        fan.ReleaseVersion = _airFlowService.Version;
        return false;
      }
      return _airFlowService.Version != fan.ReleaseVersion;
    }

  }
}
