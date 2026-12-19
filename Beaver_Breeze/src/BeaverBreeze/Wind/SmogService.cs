using System;
using TimberProfiler.Metrics;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using BeaverBreeze.Buildings;
using BeaverBreeze.Core;
using BeaverBreeze.Core.AirFlow;
using BeaverBreeze.Diagnostics;
using BeaverBreeze.Gpu;
using BeaverBreeze.Settings;
using Timberborn.BlockSystem;
using Timberborn.GoodConsumingBuildingSystem;
using Timberborn.MapIndexSystem;
using Timberborn.MechanicalSystem;
using Timberborn.Persistence;
using Timberborn.SingletonSystem;
using Timberborn.SoilBarrierSystem;
using Timberborn.TemplateSystem;
using Timberborn.TerrainSystem;
using Timberborn.TickSystem;
using Timberborn.TimeSystem;
using Timberborn.WaterSystem;
using Timberborn.WorldPersistence;
using Timberborn.Workshops;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace BeaverBreeze.Wind {
  /// <summary>
  /// Smog carried by the live air flow and the fans' jets. Sources: working industry (vented from a tall chimney
  /// touching it, if any) and water surfaces, which trade smog with the air: contaminated water gives off smog
  /// (faster where it evaporates faster) until the air above it reaches its balance level ("From badwater" x its
  /// contamination), and takes in smog above that level, which contaminates the water (WaterDeposit, added by
  /// SmogWaterPatch in the game's water simulation; setting "Contaminates water").
  /// Steps once per game tick on a worker task. Publishes, for the game's parallel soil task, the
  /// smog level per terrain column (SoilSmog) and samples smog for beavers (SampleAt).
  /// The smog is saved with the game (SmogSnapshot) and restored when it first starts after a load.
  /// </summary>
  public class SmogService : ILoadableSingleton, IUnloadableSingleton, ITickableSingleton, ISaveableSingleton {

    private static readonly SingletonKey SmogKey = new("BeaverBreeze.Smog");
    private static readonly PropertyKey<string> LevelsKey = new("Levels");

    /// <summary>Emission per industry building (template name before the faction suffix), while working.</summary>
    private static readonly Dictionary<string, float> EmitterStrengths = new() {
        { "Smelter", 1f },
        { "SteamEngine", 1f },
        { "ExplosivesFactory", 0.6f },
        { "Refinery", 0.6f },
        { "GreaseFactory", 0.6f },
        { "Metalsmith", 0.3f },
    };

    // Rates per tick, and how a tick splits into steps: Core/AirFlow/SmogTuning.

    // Evaporation factor: the wind evaporation multiplier, x10 for water shallower than the game's fast-evaporation
    // depth (0.02), clamped so drying puddles do not become smog machines.
    private const float FastEvaporationDepth = 0.02f;
    private const float FastEvaporationFactor = 10f;
    private const float MinEvaporationFactor = 0.05f;
    private const float MaxEvaporationFactor = 3f;
    private const float MinDilutionDepth = 0.25f;  // shallower water is diluted as if this deep
    private const int WaterSubsteps = 2;            // the game's water simulation substeps per tick
    // Water cells with nothing to trade (clean, or a balance level and smog both below these) are skipped.
    private const float MinWaterTarget = 0.002f;
    private const float MinWaterSmog = 0.005f;
    /// <summary>
    /// Cells below a water surface that the smog treats as solid (the air grid lets air below the water): two,
    /// the reach of the smog's backtrace, so nothing gets past them into deeper water.
    /// </summary>
    private const int UnderwaterLayers = 2;
    private const int SourceInterval = 5;   // ticks between source / soil rebuilds
    private const int MaxCatchUpSteps = 2;

    // Steps per tick: setting "Smog steps per tick", automatic = as many as the air flow's on the GPU, 2 on the CPU.
    private const int CpuSubsteps = 2;

    public static SmogService Instance { get; private set; }

    /// <summary>
    /// Smog contamination per terrain column (index2D + column * VerticalStride), already scaled by the
    /// soil setting; null when off. Read by worker threads during the game's parallel tick.
    /// </summary>
    public static volatile float[] SoilSmog;

    /// <summary>
    /// Water contamination added per water-simulation substep per water column (index3D of the game's water
    /// columns), from smog settling into it; null when off. Read by worker threads (SmogWaterPatch).
    /// </summary>
    public static volatile float[] WaterDeposit;

    private float[] _deposit;
    private List<int> _depositCells = new();

    private sealed class Emitter {
      public BlockObject BlockObject;
      public BlockObject Chimney;  // the chimney it vents through (null = its own roof, or its door when covered)
      public float Strength;
      public GoodConsumingBuilding Consumer;
      public Manufactory Manufactory;
      public float LastProgress = -1f;
    }

    private readonly AirFlowService _airFlowService;
    private readonly LocalWindService _localWindService;
    private readonly IThreadSafeWaterMap _waterMap;
    private readonly IThreadSafeColumnTerrainMap _terrainMap;
    private readonly SoilBarrierMap _soilBarrierMap;
    private readonly MapIndexService _mapIndexService;
    private readonly EventBus _eventBus;
    private readonly BeaverBreezeSettings _settings;
    private readonly IDayNightCycle _dayNightCycle;
    private readonly Dictionary<BlockObject, Emitter> _emitters = new();

    // Tall chimneys (finished) and, per chimney, the emitters venting through it (rebuilt with the sources).
    private readonly Dictionary<BlockObject, BreezeChimneySpec> _chimneys = new();
    private readonly Dictionary<BlockObject, List<BlockObject>> _vented = new();
    private readonly Dictionary<int, float> _chimneyLoads = new();

    // Air scrubbers (finished), and the share of its power each works at (rebuilt with the sources).
    private readonly Dictionary<BlockObject, Scrubber> _scrubbers = new();
    private bool _scrubbing;

    private sealed class Scrubber {
      public BreezeScrubberSpec Spec;
      public MechanicalBuilding Mechanical;
      /// <summary>Share of its power it works at; open sides it draws from; smog it takes in (µg/m³) and takes out (µg/s).</summary>
      public float Working, Intake, Rate;
      public int Sides;
    }
    private static readonly List<BlockObject> NoEmitters = new();

    private SmogSimulation _smog;
    private Task _job;
    private int _pendingSteps;
    private int _ticks;
    private float[] _soilSpare;

    // Sources are sparse (badwater surfaces + roofs): track the cells set in the dense array so clearing
    // and the GPU upload touch only those, not the whole grid.
    private List<int> _sourceCells = new();
    private List<int> _previousSourceCells = new();

    // Soil: column snapshot (rebuilt on the main thread now and then), sampled on a worker.
    private const int SoilSnapshotEvery = 12;  // soil updates between snapshots (terrain / barriers rarely change)
    private int[] _soilIndex = Array.Empty<int>();
    private float[] _soilX = Array.Empty<float>(), _soilY = Array.Empty<float>(), _soilZ = Array.Empty<float>();
    private int _soilColumns;
    private int _soilSize;
    private int _soilUpdates;
    private Task<float[]> _soilJob;

    private readonly PlantAirService _plantAirService;
    private readonly ISingletonLoader _singletonLoader;

    /// <summary>The smog read from the save, until the smog first starts (then restored, or dropped).</summary>
    private string _savedSmog;

    public SmogService(AirFlowService airFlowService, LocalWindService localWindService, PlantAirService plantAirService,
                       IThreadSafeWaterMap waterMap, IThreadSafeColumnTerrainMap terrainMap,
                       SoilBarrierMap soilBarrierMap, MapIndexService mapIndexService, EventBus eventBus,
                       BeaverBreezeSettings settings, IDayNightCycle dayNightCycle, ISingletonLoader singletonLoader) {
      _singletonLoader = singletonLoader;
      _dayNightCycle = dayNightCycle;
      _airFlowService = airFlowService;
      _localWindService = localWindService;
      _plantAirService = plantAirService;
      _waterMap = waterMap;
      _terrainMap = terrainMap;
      _soilBarrierMap = soilBarrierMap;
      _mapIndexService = mapIndexService;
      _eventBus = eventBus;
      _settings = settings;
    }

    /// <summary>The smog simulation (null when off or not ready). For the overlay.</summary>
    public SmogSimulation Simulation => _settings.SmogEnabled.Value ? _smog : null;

    public int ActiveEmitters { get; private set; }

    /// <summary>
    /// Smog level from which it harms (Fresh air, illness, soil) and shows clearly (setting "Harmful from", in µg/m³).
    /// </summary>
    /// <summary>Smog level from which it contaminates soil (setting "Soil contaminated from", µg/m³).</summary>
    public float SoilLevel => Mathf.Clamp(SmogUnits.ToLevel(_settings.SmogSoilLevel.Value), 0.01f, 0.99f);

    public float HarmfulLevel => Mathf.Clamp(SmogUnits.ToLevel(_settings.SmogHarmfulLevel.Value), 0.01f, 0.99f);

    /// <summary>Beaver contamination rate relative to badwater (0 = off).</summary>
    public float BeaverRate => _settings.SmogEnabled.Value ? _settings.SmogBeaverRatePercent.Value / 100f : 0f;

    /// <summary>
    /// "Fresh air" need points used up per game hour in smog of level 1 at 100%. The bar keeps refilling at 1.5
    /// a day (0.0625 an hour), so the 1.0 buffer above the not-fine line lasts about 4 hours in thick smog, about
    /// 11 hours in smog of 0.5 and 36 in smog of 0.3; below about 0.21 the refill wins. Back from the bottom (-1)
    /// to fine takes 16 hours.
    /// </summary>
    private const float DiscomfortPerHour = 0.3f;

    /// <summary>"Fresh air" points used up per tick per unit of smog (0 = off).</summary>
    public float DiscomfortPerTick =>
        _settings.SmogEnabled.Value
            ? _settings.SmogDiscomfortPercent.Value / 100f * DiscomfortPerHour * _dayNightCycle.FixedDeltaTimeInHours
            : 0f;

    public void Load() {
      Instance = this;
      _eventBus.Register(this);
      if (_singletonLoader.TryGetSingleton(SmogKey, out var loader) && loader.Has(LevelsKey)) {
        _savedSmog = loader.Get(LevelsKey);
      }
    }

    public void Save(ISingletonSaver singletonSaver) {
      var sw = Stopwatch.StartNew();
      var text = SmogToSave();
      if (text == null) {
        return;
      }
      singletonSaver.GetSingleton(SmogKey).Set(LevelsKey, text);
      Debug.Log($"[BeaverBreeze] Smog saved: {text.Length / 1024} KB in {sw.Elapsed.TotalMilliseconds:F0} ms");
    }

    /// <summary>
    /// The smog as save text (null: none). Before the smog starts after a load (air flow warming up) the loaded
    /// smog is kept as it was. On the GPU the last readback is saved (at most "Air data refreshes" old).
    /// </summary>
    private string SmogToSave() {
      if (!_settings.SmogEnabled.Value) {
        return null;
      }
      var smog = _smog;
      if (smog == null) {
        return _savedSmog;
      }
      if (_job != null && !_job.IsCompleted) {
        try {
          _job.Wait();  // a step in progress writes the array being saved
        } catch (AggregateException) {
          return null;  // the step failed: Tick reports it and restarts the smog
        }
      }
      return SmogSnapshot.Encode(smog.Grid, smog.Concentrations);
    }

    /// <summary>Fills a new simulation from a load or restart snapshot. True if restored.</summary>
    private bool Restore(SmogSimulation smog) {
      var text = _savedSmog;
      _savedSmog = null;
      if (text == null) {
        return false;
      }
      if (!SmogSnapshot.TryDecode(text, smog.Grid, smog.Concentrations, out var problem)) {
        Array.Clear(smog.Concentrations, 0, smog.Concentrations.Length);
        Debug.LogWarning($"[BeaverBreeze] Smog snapshot not restored, starting with clean air: {problem}");
        return false;
      }
      Debug.Log("[BeaverBreeze] Smog restored from a snapshot");
      return true;
    }

    public void Unload() {
      if (Instance == this) {
        Instance = null;
      }
      SoilSmog = null;
      WaterDeposit = null;
      _savedSmog = null;
      _eventBus.Unregister(this);
      _emitters.Clear();
      _chimneys.Clear();
      _vented.Clear();
      _scrubbers.Clear();
      _smog = null;
    }

    [OnEvent]
    public void OnEnteredFinishedState(EnteredFinishedStateEvent e) {
      _linksDirty = true;
      var blockObject = e.BlockObject;
      if (blockObject.GetComponent<BreezeChimneySpec>() is { } chimney) {
        _chimneys[blockObject] = chimney;
        return;
      }
      if (blockObject.GetComponent<BreezeScrubberSpec>() is { } scrubber) {
        _scrubbers[blockObject] = new Scrubber {
            Spec = scrubber, Mechanical = blockObject.GetComponent<MechanicalBuilding>(),
        };
        return;
      }
      if (!blockObject.TryGetComponent<TemplateSpec>(out var template)) {
        return;
      }
      if (!EmitterStrengths.TryGetValue(TemplateNames.BaseName(template.TemplateName), out var strength)) {
        return;
      }
      blockObject.TryGetComponent<GoodConsumingBuilding>(out var consumer);
      blockObject.TryGetComponent<Manufactory>(out var manufactory);
      _emitters[blockObject] = new Emitter {
          BlockObject = blockObject, Strength = strength, Consumer = consumer, Manufactory = manufactory,
      };
    }

    [OnEvent]
    public void OnExitedFinishedState(ExitedFinishedStateEvent e) {
      _linksDirty = true;
      _emitters.Remove(e.BlockObject);
      _chimneys.Remove(e.BlockObject);
      _scrubbers.Remove(e.BlockObject);
      _vented.Remove(e.BlockObject);
    }

    private bool _linksDirty = true;  // ConnectChimneys due

    /// <summary>Changes whenever an emitter's chimney link changes (main thread).</summary>
    public int LinksVersion { get; private set; }

    /// <summary>The chimney an industry building vents through (null if none). Main thread.</summary>
    public BlockObject ChimneyOf(BlockObject emitter) =>
        emitter && _emitters.TryGetValue(emitter, out var e) && e.Chimney ? e.Chimney : null;

    /// <summary>Industry buildings venting their smog through a chimney (empty if none). Main thread.</summary>
    public IReadOnlyList<BlockObject> VentedThrough(BlockObject chimney) =>
        _vented.TryGetValue(chimney, out var list) ? list : NoEmitters;

    /// <summary>
    /// Smog breathed inside a building: a share of the smog on its doorstep (it gets in through the door; a
    /// tall chimney keeps it away by venting high up). 0 for buildings without a door.
    /// </summary>
    public float IndoorSmog(BlockObject building) {
      if (Simulation == null || !building || !building.HasEntrance) {
        return 0f;
      }
      var door = building.PositionedEntrance.Coordinates;  // the tile outside the door (the doorway is inside)
      var share = _settings.SmogIndoorPercent.Value / 100f;
      return share <= 0f ? 0f : share * SampleAt(new Vector3(door.x + 0.5f, door.y + 0.5f, door.z + 0.5f));
    }

    /// <summary>Smog at a grid-space point (0 when off / not ready).</summary>
    public float SampleAt(Vector3 gridPoint) {
      var smog = Simulation;
      return smog == null ? 0f : smog.Sample(gridPoint.x, gridPoint.y, gridPoint.z);
    }

    public void Tick() {
      if (!_settings.SmogEnabled.Value) {
        StopSmog();
        _savedSmog = null;  // turned on later: start clean, not with smog from the load
        return;
      }
      if (_job == null && _airFlowService.Gpu != null) {
        TickGpu(_airFlowService.Gpu);
        return;
      }
      if (_pendingSteps == MaxCatchUpSteps) PerfKit.Count("Smog ticks dropped");
      _pendingSteps = Math.Min(_pendingSteps + 1, MaxCatchUpSteps);
      if (_job != null) {
        if (!_job.IsCompleted) {
          return;
        }
        if (_job.IsFaulted) {
          Debug.LogError("[BeaverBreeze] Smog step failed: " + _job.Exception);
          _smog = null;
        }
        _job = null;
      }
      var air = _airFlowService.Simulation;
      if (air == null) {
        // No live air flow (setting off, or warming up after a load / grid rebuild): no smog at all, so
        // nothing frozen keeps contaminating soil and beavers. The current smog is saved for a restart.
        StopSmog();
        return;
      }
      if (_smog == null || _smog.Air != air) {
        Start(new SmogSimulation(air, SmogParams.Default) {
            MaxParallelism = Math.Max(1, Environment.ProcessorCount / 4),
        });
      }
      SourcesOrSoil();
      var smog = _smog;
      var substeps = SmogSubsteps(false);
      var steps = _pendingSteps * substeps;
      _pendingSteps = 0;
      smog.Params = StepParams(substeps);
      var log = _ticks == 50;
      _job = Task.Run(() => {
        using var metric = PerfKit.Measure("Smog worker job", worker: true);
        var sw = Stopwatch.StartNew();
        for (var i = 0; i < steps; i++) {
          smog.Step();
        }
        if (log) {
          Debug.Log($"[BeaverBreeze] Smog: {steps} step(s) in {sw.Elapsed.TotalMilliseconds:F1} ms, "
                    + $"{ActiveEmitters} working industry emitter(s)");
        }
      });
    }

    /// <summary>Drops the smog and its soil values (soil and beavers see clean air).</summary>
    private void StopSmog() {
      if (_smog != null && _settings.SmogEnabled.Value && _savedSmog == null) {
        _savedSmog = SmogSnapshot.Encode(_smog.Grid, _smog.Concentrations);
      }
      _job = null;
      _smog = null;
      _smogGpu = null;
      SoilSmog = null;
      WaterDeposit = null;
      // A soil job still running may write into the spare array: forget both, start fresh next time.
      _soilJob = null;
      _soilSpare = null;
    }

    /// <summary>
    /// A new simulation (new air flow): restores a load or restart snapshot when available, then rebuilds sources.
    /// </summary>
    private bool Start(SmogSimulation smog) {
      var restored = Restore(smog);
      _smog = smog;
      _sourceCells.Clear();
      _previousSourceCells.Clear();
      _ticks = 0;
      return restored;
    }

    /// <summary>Every SourceInterval ticks rebuilds the sources (returns true), half-way between updates the soil.</summary>
    private bool SourcesOrSoil() {
      var phase = _ticks++ % SourceInterval;
      if (phase == 0) {
        BuildSources(_smog);
        return true;
      }
      if (phase == SourceInterval / 2) {
        UpdateSoil(_smog);
      }
      return false;
    }

    // ---- GPU backend: same sources and soil on the CPU; the steps run on the GPU next to the air flow, and the
    // concentration is read back ("Air data refreshes per second") for soil, beavers and the overlay. ----------

    private GpuAirFlow _smogGpu;
    private float _lastGpuReadback;

    private void TickGpu(GpuAirFlow gpu) {
      _pendingSteps = 0;
      if (_smog == null || _smog.Air != gpu.Host || _smogGpu != gpu) {
        _smogGpu = gpu;
        gpu.ClearSmog();
        if (Start(new SmogSimulation(gpu.Host, SmogParams.Default, gpuOnly: true))) {
          gpu.SetSmog(_smog.Concentrations);
        }
      }
      if (SourcesOrSoil()) {
        UploadSourceChanges(gpu);
      }
      var substeps = SmogSubsteps(true);
      gpu.SmogStep(substeps, StepParams(substeps));
      if (Time.unscaledTime - _lastGpuReadback >= _settings.AirReadbackInterval && !gpu.SmogReadbackPending) {
        _lastGpuReadback = Time.unscaledTime;
        gpu.RequestSmogReadback(_smog.Concentrations, null);
      }
    }

    /// <summary>Smog steps per tick: the setting, or automatic (the air flow's steps on the GPU, 2 on the CPU).</summary>
    public int SmogSubsteps(bool gpu) {
      var setting = _settings.SmogStepsPerTick.Value;
      if (setting > 0) {
        return setting;
      }
      return gpu ? Math.Max(1, _settings.AirStepsPerTick.Value) : CpuSubsteps;
    }

    private SmogParams StepParams(int substeps) =>
        SmogTuning.StepParams(substeps, _settings.SmogSpeedPercent.Value / 100f,
                              _settings.SmogSettlingPercent.Value / 100f,
                              _settings.SmogVerticalMixingPercent.Value / 100f, UptakeScale,
                              _smog.Grid.CellSize, _smog.Grid.LayerHeight);

    /// <summary>Sets a source cell to at least `value`, remembering newly set cells.</summary>
    private void AddSource(SmogSimulation smog, int i, float value) {
      if (value <= 0f) {
        return;
      }
      Track(smog, i);
      smog.Sources[i] = Mathf.Max(smog.Sources[i], value);
    }

    /// <summary>Makes a cell a water cell (several water columns in one cell: the highest values).</summary>
    private void AddWater(SmogSimulation smog, int i, float target, float evaporation) {
      Track(smog, i);
      smog.WaterTargets[i] = Mathf.Max(smog.WaterTargets[i], target);
      smog.WaterEvaporation[i] = Mathf.Max(smog.WaterEvaporation[i], evaporation);
    }

    /// <summary>
    /// Marks the cells just below a water surface cell as under water (down to the water's floor), unless they are
    /// water surface cells of another column (coarse cells) or solid.
    /// </summary>
    private void AddUnderwater(SmogSimulation smog, int surface, int floor) {
      var layer = smog.Grid.Nx * smog.Grid.Ny;
      for (var k = 1; k <= UnderwaterLayers; k++) {
        var j = surface - k * layer;
        if (j < floor) {
          return;
        }
        if (smog.WaterEvaporation[j] != 0f || smog.Air.IsSolid(j)) {
          continue;
        }
        Track(smog, j);
        smog.WaterEvaporation[j] = SmogSimulation.Underwater;
      }
    }

    private static bool IsSet(SmogSimulation smog, int i) => smog.Sources[i] != 0f || smog.WaterEvaporation[i] != 0f;

    /// <summary>Remembers a cell about to be set (once), so the next rebuild clears it.</summary>
    private void Track(SmogSimulation smog, int i) {
      if (!IsSet(smog, i)) {
        _sourceCells.Add(i);
      }
    }

    /// <summary>"Plants take in smog" as a multiplier (0 = off).</summary>
    private float PlantUptakeScale => _settings.PlantSmogUptakePercent.Value / 100f;

    /// <summary>
    /// The uptake the smog takes in per fully covered cell: the plants' setting, but at least 100% while a scrubber
    /// works, so scrubbers keep cleaning with "Plants take in smog" off (the plants' covers are scaled down to
    /// their own setting, see BuildPlants).
    /// </summary>
    private float UptakeScale => Mathf.Max(PlantUptakeScale, _scrubbing ? 1f : 0f);

    /// <summary>
    /// Working air scrubbers (FanService pins their airflow: in at the open sides, out of the roof): the smog in
    /// their own cells is taken out every step (a source so negative the cell empties), so the air that leaves is
    /// clean. Also measures, from the smog beside the open sides and the speed of the air drawn in, what each one
    /// takes out (Scrubber.Intake, Rate) for its panel.
    /// </summary>
    private void BuildScrubbers(SmogSimulation smog) {
      _scrubbing = false;
      if (_scrubbers.Count == 0) {
        return;
      }
      var grid = smog.Grid;
      var withoutPower = _settings.Debug(_settings.FansWithoutPower);
      var live = _settings.LiveAirFlow.Value;
      foreach (var pair in _scrubbers) {
        var blockObject = pair.Key;
        var scrubber = pair.Value;
        scrubber.Working = 0f;
        scrubber.Sides = 0;
        scrubber.Intake = scrubber.Rate = 0f;
        if (!live || !blockObject || !blockObject.Positioned) {
          continue;
        }
        var power = withoutPower ? 1f
            : scrubber.Mechanical != null && scrubber.Mechanical.ActiveAndPowered
                ? Mathf.Clamp01(scrubber.Mechanical.Efficiency) : 0f;
        var speed = Mathf.Round(scrubber.Spec.Draw * power * 20f) / 20f;
        if (speed <= 0f) {
          continue;
        }
        var b = BuildingBounds.Of(blockObject);
        var draw = new ScrubberDraw {
            Cx = grid.CellX(b.Min.x), Cy = grid.CellY(b.Min.y), Z0 = grid.CellZ(b.Max.z), Z1 = grid.CellZ(b.Max.z),
            Speed = speed,
        };
        ScrubberPins.Intakes(grid, draw, _intakes);
        scrubber.Working = power;
        if (_intakes.Count == 0) {
          continue;  // every side blocked, or the roof: no air goes through
        }
        _scrubbing = true;
        var levels = draw.Z1 - draw.Z0 + 1;
        scrubber.Sides = _intakes.Count / levels;
        var metersPerSecond = speed * WindUnits.AverageStrength * WindUnits.MetersPerSecondAtFullStrength;
        var area = grid.CellSize * grid.LayerHeight;
        var sum = 0f;
        foreach (var (x, y, z) in _intakes) {
          sum += SmogUnits.ToMicrograms(smog.Concentration(x, y, z));
        }
        scrubber.Intake = sum / _intakes.Count;
        scrubber.Rate = sum * metersPerSecond * area;
        for (var cz = draw.Z0; cz <= draw.Z1; cz++) {
          var i = grid.Index(draw.Cx, draw.Cy, cz);
          if (smog.Air.IsSolid(i) || smog.WaterEvaporation[i] != 0f || smog.WaterTargets[i] != 0f) {
            continue;
          }
          Track(smog, i);
          smog.Sources[i] = EmptyCell;
        }
      }
    }

    /// <summary>A source so negative that its cell is emptied each step, whatever the uptake setting.</summary>
    private const float EmptyCell = -1000f;

    private readonly List<(int X, int Y, int Z)> _intakes = new();

    /// <summary>The share (0..1) of its power an air scrubber works at (0 = no power). Main thread.</summary>
    public float ScrubbingFraction(BlockObject blockObject) =>
        blockObject && _scrubbers.TryGetValue(blockObject, out var scrubber) ? scrubber.Working : 0f;

    /// <summary>What a working air scrubber takes out: open sides, smog going in (µg/m³), smog taken out (µg/s).</summary>
    public (int Sides, float Intake, float Rate) ScrubbingOf(BlockObject blockObject) =>
        blockObject && _scrubbers.TryGetValue(blockObject, out var scrubber)
            ? (scrubber.Sides, scrubber.Intake, scrubber.Rate) : (0, 0f, 0f);

    /// <summary>Plant cells (negative source = cover), except where a source or water already is.</summary>
    private void BuildPlants(SmogSimulation smog) {
      if (PlantUptakeScale <= 0f) {
        return;
      }
      var factor = PlantUptakeScale / UptakeScale;
      var sources = smog.Sources;
      if (_plantAirService.CoversGrid != smog.Grid) {
        return;  // no scan yet, or for an older grid
      }
      foreach (var pair in _plantAirService.Covers) {
        var i = pair.Key;
        if (IsSet(smog, i)) {
          continue;
        }
        _sourceCells.Add(i);
        sources[i] = -Mathf.Min(1f, pair.Value) * factor;
      }
    }

    /// <summary>
    /// Rebuilds the smog sources in place. Only the cells set last time are cleared (sources are sparse).
    /// No smog job runs while this is called (Tick waits for it), so the array is reused.
    /// </summary>
    private void BuildSources(SmogSimulation smog) {
      var sources = smog.Sources;
      (_previousSourceCells, _sourceCells) = (_sourceCells, _previousSourceCells);
      _sourceCells.Clear();
      foreach (var i in _previousSourceCells) {
        sources[i] = 0f;
        smog.WaterTargets[i] = 0f;
        smog.WaterEvaporation[i] = 0f;
      }
      BuildWater(smog);
      BuildScrubbers(smog);
      BuildPlants(smog);
      if (_linksDirty) {
        _linksDirty = false;
        ConnectChimneys();
      }
      ActiveEmitters = BuildIndustry(smog);
    }

    /// <summary>Working industry: sources at its outlet or its chimney's top. Returns how many emit.</summary>
    private int BuildIndustry(SmogSimulation smog) {
      var industry = _settings.IndustrySmogPercent.Value / 100f;
      if (industry <= 0f) {
        return 0;
      }
      var active = 0;
      var dead = (List<BlockObject>) null;
      _chimneyLoads.Clear();
      foreach (var emitter in _emitters.Values) {
        var blockObject = emitter.BlockObject;
        if (!blockObject) {
          (dead ??= new List<BlockObject>()).Add(blockObject);
          continue;
        }
        if (!IsWorking(emitter) && !_settings.Debug(_settings.IdleIndustryEmits)) {
          continue;
        }
        active++;
        var strength = emitter.Strength * industry;
        if (emitter.Chimney) {
          // Vented from the chimney's top; emitters sharing a chimney add up (capped at 1 below). A chimney
          // capped by something solid vents nothing: the emitter falls back to its own outlet.
          var top = BuildingBounds.Of(emitter.Chimney).TopCenter + Vector3.forward;
          var cell = smog.CellIndexAt(top.x, top.y, top.z);
          if (!smog.Air.IsSolid(cell)) {
            _chimneyLoads[cell] = (_chimneyLoads.TryGetValue(cell, out var load) ? load : 0f) + strength;
            continue;
          }
        }
        var outlet = OutletCell(smog, blockObject);
        if (outlet >= 0) {
          AddSource(smog, outlet, strength);
        }
      }
      foreach (var load in _chimneyLoads) {
        AddSource(smog, load.Key, Mathf.Min(1f, load.Value));
      }
      if (dead != null) {
        foreach (var blockObject in dead) {
          _emitters.Remove(blockObject);
        }
        _linksDirty = true;
      }
      return active;
    }

    /// <summary>
    /// Where a building's own smog leaves: just above its roof (the middle of its footprint, one level up), or,
    /// when something solid sits there (a deck or a building stacked over it), out of its door (the tile
    /// in front of its entrance, where beavers stand). -1 when both are solid: the smog has nowhere to go (solid
    /// cells hold none).
    /// </summary>
    private int OutletCell(SmogSimulation smog, BlockObject blockObject) {
      var roof = BuildingBounds.Of(blockObject).TopCenter + Vector3.forward;  // grid z + 1
      var cell = smog.CellIndexAt(roof.x, roof.y, roof.z);
      if (!smog.Air.IsSolid(cell)) {
        return cell;
      }
      if (blockObject.HasEntrance) {
        var door = blockObject.PositionedEntrance.Coordinates;  // the tile outside the door (the doorway is inside)
        var doorCell = smog.CellIndexAt(door.x + 0.5f, door.y + 0.5f, door.z + 0.5f);
        if (!smog.Air.IsSolid(doorCell)) {
          return doorCell;
        }
      }
      return -1;
    }

    /// <summary>
    /// Links each emitter to a finished chimney touching it along a side (BuildingBounds.ShareSide; corners do not
    /// count) with bases at most 2 levels apart (a chimney on a low platform next to the building still counts),
    /// idle emitters included (for the panel and the highlight). With several touching chimneys the first one found
    /// is used. LinksVersion changes when any link changes. Only after a building came or went (_linksDirty).
    /// </summary>
    private void ConnectChimneys() {
      foreach (var list in _vented.Values) {
        list.Clear();
      }
      var changed = false;
      foreach (var emitter in _emitters.Values) {
        var before = emitter.Chimney;
        emitter.Chimney = null;
        var blockObject = emitter.BlockObject;
        if (_chimneys.Count > 0 && blockObject && blockObject.Positioned) {
          var a = BuildingBounds.Of(blockObject);
          foreach (var chimney in _chimneys.Keys) {
            if (!chimney || !chimney.Positioned) {
              continue;
            }
            var b = BuildingBounds.Of(chimney);
            if (Math.Abs(a.Min.z - b.Min.z) <= 2 && a.ShareSide(b)) {
              emitter.Chimney = chimney;
              break;
            }
          }
        }
        changed |= before != emitter.Chimney;
        if (emitter.Chimney) {
          if (!_vented.TryGetValue(emitter.Chimney, out var list)) {
            _vented[emitter.Chimney] = list = new List<BlockObject>();
          }
          list.Add(blockObject);
        }
      }
      if (changed) {
        LinksVersion++;
      }
    }

    /// <summary>GPU: uploads only the source cells that changed (cleared old ones, then the current ones).</summary>
    private void UploadSourceChanges(GpuAirFlow gpu) {
      var smog = _smog;
      gpu.BeginSourceChanges();
      foreach (var i in _previousSourceCells) {
        if (!IsSet(smog, i)) {
          gpu.AddSourceChange(i, 0f);  // no longer a source (cells still set are written below)
        }
      }
      foreach (var i in _sourceCells) {
        gpu.AddSourceChange(i, smog.Sources[i], smog.WaterTargets[i], smog.WaterEvaporation[i]);
      }
      gpu.UploadSourceChanges();
    }

    /// <summary>
    /// Water surfaces: the cells below them hold no smog (AddUnderwater); each becomes a water cell of the smog
    /// (balance level = "From badwater" x contamination, evaporation factor from the wind evaporation and the depth)
    /// where there is something to trade, and smog above the balance level is turned into water contamination for
    /// the game's water simulation (WaterDeposit): at most up to the contamination that balances with that smog,
    /// spread over the next source interval.
    /// </summary>
    private void BuildWater(SmogSimulation smog) {
      foreach (var index in _depositCells) {
        _deposit[index] = 0f;
      }
      _depositCells.Clear();
      var balance = SmogUnits.ToLevel(_settings.BadwaterSmogBalance.Value);  // level above contamination 1
      var dirties = _settings.SmogWaterPercent.Value / 100f;
      var verticalStride = _mapIndexService.VerticalStride;
      var size = verticalStride * Mathf.Max(1, _waterMap.MaxColumnCount);
      if (dirties > 0f && (_deposit == null || _deposit.Length != size)) {
        _deposit = new float[size];
      }
      var multipliers = WindEvaporationService.Instance?.Multipliers;
      var concentrations = smog.Concentrations;
      var counts = _waterMap.ColumnCounts;
      var columns = _waterMap.WaterColumns;
      var enumerator = _mapIndexService.Indices2D.GetEnumerator();
      while (enumerator.MoveNext()) {
        var index2D = enumerator.Current;
        int count = counts[index2D];
        for (var c = 0; c < count; c++) {
          var index3D = index2D + c * verticalStride;
          var column = columns[index3D];
          var depth = column.WaterDepth;
          if (depth <= 0f) {
            continue;
          }
          var tile = _mapIndexService.TileCenter(index2D);
          var i = smog.CellIndexAt(tile.x, tile.y, column.Floor + depth + 0.5f);
          AddUnderwater(smog, i, smog.CellIndexAt(tile.x, tile.y, column.Floor + 0.5f));
          if (smog.Air.IsSolid(i)) {
            continue;  // covered water: no air above it
          }
          var contamination = column.Contamination;
          var target = Mathf.Min(1f, balance * contamination);
          var air = concentrations[i];
          if (target < MinWaterTarget && air < MinWaterSmog) {
            continue;
          }
          var evaporation = multipliers != null && index3D < multipliers.Length ? multipliers[index3D] : 1f;
          if (depth < FastEvaporationDepth) {
            evaporation *= FastEvaporationFactor;
          }
          AddWater(smog, i, target, Mathf.Clamp(evaporation, MinEvaporationFactor, MaxEvaporationFactor));
          if (dirties > 0f && air > target && index3D < size) {
            var deposit = DepositPerSubstep(smog, i, air, target, contamination, depth, balance, dirties);
            if (deposit > 0f) {
              _deposit[index3D] = deposit;
              _depositCells.Add(index3D);
            }
          }
        }
      }
      WaterDeposit = dirties > 0f ? _deposit : null;
    }

    /// <summary>
    /// Water contamination a water column takes in per water substep from the smog above its balance level (x
    /// "Contaminates water"), diluted by its depth; no more than closes the gap to the contamination that balances
    /// with that smog (a share, WaterSaturation) over the next source interval.
    /// </summary>
    private static float DepositPerSubstep(SmogSimulation smog, int cell, float air, float target, float contamination,
                                           float depth, float balance, float dirties) {
      // The limit never rises above the thickest smog's (balance level 1): a lower "From badwater" must not let industry
      // smog contaminate water more than the setting says.
      var limit = balance > 0f ? Mathf.Min(1f, SmogTuning.WaterSaturation * air / Mathf.Max(balance, 1f))
                               : SmogTuning.WaterSaturation;
      var gap = limit - contamination;
      if (gap <= 0f) {
        return 0f;
      }
      var perTick = SmogTuning.WaterAbsorbPerTick * StillAir(smog, cell) * (air - target)
                    * SmogTuning.WaterContaminationPerSmog
                    * dirties / Mathf.Max(depth, MinDilutionDepth);
      return Mathf.Min(perTick, gap / SourceInterval) / WaterSubsteps;
    }

    /// <summary>SmogTuning.StillAir at a cell (as SmogSimulation.Exchange).</summary>
    private static float StillAir(SmogSimulation smog, int i) {
      var g = smog.Grid;
      int cx = i % g.Nx, rest = i / g.Nx, cy = rest % g.Ny, cz = rest / g.Ny;
      smog.Air.Velocity(cx, cy, cz, out var vx, out var vy, out var vz);
      return SmogTuning.StillAir(vx * vx + vy * vy + vz * vz);
    }

    private static bool IsWorking(Emitter emitter) {
      if (emitter.Consumer != null && emitter.Consumer.IsConsuming) {
        return true;
      }
      if (emitter.Manufactory != null) {
        var progress = emitter.Manufactory.ProductionProgress;
        var working = emitter.LastProgress >= 0f && !Mathf.Approximately(progress, emitter.LastProgress);
        emitter.LastProgress = progress;
        return working;
      }
      return false;
    }

    /// <summary>
    /// Soil smog per terrain column. The previous worker result is published; then a new one starts:
    /// sampling the smog at every soil surface runs on a worker from a snapshot of the columns (terrain
    /// height, barriers), rebuilt on the main thread only every few updates.
    /// </summary>
    private void UpdateSoil(SmogSimulation smog) {
      var factor = _settings.SmogSoilPercent.Value / 100f;
      if (factor <= 0f) {
        SoilSmog = null;
        return;
      }
      if (_soilJob != null) {
        if (!_soilJob.IsCompleted) {
          return;  // still sampling: keep the current soil values one more round
        }
        if (_soilJob.IsFaulted) {
          Debug.LogError("[BeaverBreeze] Soil smog update failed: " + _soilJob.Exception);
        } else {
          // Alternate two arrays: the one published before is no longer read by the game's soil task.
          _soilSpare = SoilSmog;
          SoilSmog = _soilJob.Result;
        }
        _soilJob = null;
      }
      var size = _mapIndexService.VerticalStride * Mathf.Max(1, _terrainMap.MaxColumnCount);
      if (_soilUpdates++ % SoilSnapshotEvery == 0 || size != _soilSize) {
        SnapshotSoilColumns(size);
      }
      var soil = _soilSpare != null && _soilSpare.Length == size && _soilSpare != SoilSmog
          ? _soilSpare : new float[size];
      int columns = _soilColumns;
      int[] index = _soilIndex;
      float[] xs = _soilX, ys = _soilY, zs = _soilZ;
      // Threshold like badwater's: smog below the soil level leaves soil clean, above it scales from 0 to 1.
      var threshold = SoilLevel;
      var scale = factor / (1f - threshold);
      _soilJob = Task.Run(() => {
        Array.Clear(soil, 0, soil.Length);
        for (var k = 0; k < columns; k++) {
          var excess = smog.Sample(xs[k], ys[k], zs[k]) - threshold;
          if (excess <= 0f) {
            continue;
          }
          var value = excess * scale;
          soil[index[k]] = value > 1f ? 1f : value;
        }
        return soil;
      });
    }

    /// <summary>Lists the soil surfaces (terrain column tops without a contamination barrier).</summary>
    private void SnapshotSoilColumns(int size) {
      _soilSize = size;
      var verticalStride = _mapIndexService.VerticalStride;
      var counts = _terrainMap.ColumnCounts;
      var terrain = _terrainMap.TerrainColumns;
      var barriers = _soilBarrierMap.ContaminationBarriers.AsSpan;
      var n = 0;
      var enumerator = _mapIndexService.Indices2D.GetEnumerator();
      while (enumerator.MoveNext()) {
        var index2D = enumerator.Current;
        int count = counts[index2D];
        var tile = _mapIndexService.TileCenter(index2D);
        for (var c = 0; c < count; c++) {
          var index3D = index2D + c * verticalStride;
          var ceiling = terrain[index3D].Ceiling;
          var barrierIndex = ceiling * verticalStride + index2D;
          if (barrierIndex < barriers.Length && barriers[barrierIndex]) {
            continue;
          }
          if (n == _soilIndex.Length) {
            var capacity = Math.Max(1024, n * 2);
            Array.Resize(ref _soilIndex, capacity);
            Array.Resize(ref _soilX, capacity);
            Array.Resize(ref _soilY, capacity);
            Array.Resize(ref _soilZ, capacity);
          }
          _soilIndex[n] = index3D;
          _soilX[n] = tile.x;
          _soilY[n] = tile.y;
          _soilZ[n] = ceiling + 0.5f;
          n++;
        }
      }
      _soilColumns = n;
    }

  }
}
