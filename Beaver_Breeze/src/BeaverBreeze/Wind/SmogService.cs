using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using BeaverBreeze.Core.AirFlow;
using BeaverBreeze.Diagnostics;
using BeaverBreeze.Gpu;
using BeaverBreeze.Settings;
using Timberborn.BlockSystem;
using Timberborn.GoodConsumingBuildingSystem;
using Timberborn.MapIndexSystem;
using Timberborn.SingletonSystem;
using Timberborn.SoilBarrierSystem;
using Timberborn.TemplateSystem;
using Timberborn.TerrainSystem;
using Timberborn.TickSystem;
using Timberborn.WaterSystem;
using Timberborn.Workshops;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace BeaverBreeze.Wind {
  /// <summary>
  /// Smog carried by the live air flow. Sources: contaminated water surfaces and working industry.
  /// Steps once per game tick on a worker task. Publishes, for the game's parallel soil task, the
  /// smog level per terrain column (SoilSmog) and samples smog for beavers (SampleAt).
  /// </summary>
  public class SmogService : ILoadableSingleton, IUnloadableSingleton, ITickableSingleton {

    /// <summary>Emission per industry building (template name before the faction suffix), while working.</summary>
    private static readonly Dictionary<string, float> EmitterStrengths = new() {
        { "Smelter", 1f },
        { "SteamEngine", 1f },
        { "ExplosivesFactory", 0.6f },
        { "Refinery", 0.6f },
        { "GreaseFactory", 0.6f },
        { "Metalsmith", 0.3f },
        { "IndustrialLumberMill", 0.3f },
    };

    private const float MinWaterContamination = 0.05f;
    private const int SourceInterval = 5;   // ticks between source / soil rebuilds
    private const int MaxCatchUpSteps = 2;

    public static SmogService Instance { get; private set; }

    /// <summary>
    /// Smog contamination per terrain column (index2D + column * VerticalStride), already scaled by the
    /// soil setting; null when off. Read by worker threads during the game's parallel tick.
    /// </summary>
    public static volatile float[] SoilSmog;

    private sealed class Emitter {
      public BlockObject BlockObject;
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
    private readonly Dictionary<BlockObject, Emitter> _emitters = new();

    private SmogSimulation _smog;
    private Task _job;
    private int _pendingSteps;
    private int _ticks;
    private float[] _soilSpare;

    public SmogService(AirFlowService airFlowService, LocalWindService localWindService,
                       IThreadSafeWaterMap waterMap, IThreadSafeColumnTerrainMap terrainMap,
                       SoilBarrierMap soilBarrierMap, MapIndexService mapIndexService, EventBus eventBus,
                       BeaverBreezeSettings settings) {
      _airFlowService = airFlowService;
      _localWindService = localWindService;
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

    /// <summary>Beaver contamination rate relative to badwater (0 = off).</summary>
    public float BeaverRate => _settings.SmogEnabled.Value ? _settings.SmogBeaverRatePercent.Value / 100f : 0f;

    public void Load() {
      Instance = this;
      _eventBus.Register(this);
    }

    public void Unload() {
      if (Instance == this) {
        Instance = null;
      }
      SoilSmog = null;
      _eventBus.Unregister(this);
      _emitters.Clear();
      _smog = null;
    }

    [OnEvent]
    public void OnEnteredFinishedState(EnteredFinishedStateEvent e) {
      var blockObject = e.BlockObject;
      if (!blockObject.TryGetComponent<TemplateSpec>(out var template)) {
        return;
      }
      var name = template.TemplateName ?? "";
      var dot = name.IndexOf('.');
      if (!EmitterStrengths.TryGetValue(dot >= 0 ? name.Substring(0, dot) : name, out var strength)) {
        return;
      }
      blockObject.TryGetComponent<GoodConsumingBuilding>(out var consumer);
      blockObject.TryGetComponent<Manufactory>(out var manufactory);
      _emitters[blockObject] = new Emitter {
          BlockObject = blockObject, Strength = strength, Consumer = consumer, Manufactory = manufactory,
      };
    }

    [OnEvent]
    public void OnExitedFinishedState(ExitedFinishedStateEvent e) => _emitters.Remove(e.BlockObject);

    /// <summary>Smog at a grid-space point (0 when off / not ready).</summary>
    public float SampleAt(Vector3 gridPoint) {
      var smog = Simulation;
      return smog == null ? 0f : smog.Sample(gridPoint.x, gridPoint.y, gridPoint.z);
    }

    public void Tick() {
      if (!_settings.SmogEnabled.Value) {
        _smog = null;
        SoilSmog = null;
        return;
      }
      if (_job == null && _airFlowService.Gpu != null) {
        TickGpu(_airFlowService.Gpu);
        return;
      }
      if (_pendingSteps >= MaxCatchUpSteps) {
        BreezePerf.SmogTickDropped();  // the previous job is still running: this tick's step is lost
      }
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
        return;
      }
      if (_smog == null || _smog.Air != air) {
        _smog = new SmogSimulation(air, SmogParams.Default) {
            MaxParallelism = Math.Max(1, Environment.ProcessorCount / 4),
        };
        _ticks = 0;
      }
      if (_ticks++ % SourceInterval == 0) {
        using var perf = BreezePerf.SmogSources.Measure();
        _smog.Sources = BuildSources(_smog);
        PublishSoil(_smog);
      }
      var smog = _smog;
      var steps = _pendingSteps;
      _pendingSteps = 0;
      var log = _ticks == 50;
      _job = Task.Run(() => {
        var sw = Stopwatch.StartNew();
        for (var i = 0; i < steps; i++) {
          smog.Step();
        }
        BreezePerf.SmogJob.Add(sw.Elapsed.TotalMilliseconds);
        if (log) {
          Debug.Log($"[BeaverBreeze] Smog: {steps} step(s) in {sw.Elapsed.TotalMilliseconds:F1} ms, "
                    + $"{ActiveEmitters} working industry emitter(s)");
        }
      });
    }

    // ---- GPU backend: same sources and soil on the CPU; the steps run on the GPU next to the air flow,
    // and the concentration is read back twice a second for soil, beavers and the overlay. --------------

    private const float GpuReadbackInterval = 0.5f;
    private GpuAirFlow _smogGpu;
    private float _lastGpuReadback;

    private void TickGpu(GpuAirFlow gpu) {
      _pendingSteps = 0;
      if (_smog == null || _smog.Air != gpu.Host || _smogGpu != gpu) {
        _smog = new SmogSimulation(gpu.Host, SmogParams.Default);
        _smogGpu = gpu;
        gpu.ClearSmog();
        _ticks = 0;
      }
      if (_ticks++ % SourceInterval == 0) {
        using var perf = BreezePerf.SmogSources.Measure();
        _smog.Sources = BuildSources(_smog);
        gpu.UploadSmogSources(_smog.Sources);
        PublishSoil(_smog);
      }
      gpu.SmogStep(1, _smog.Params);
      if (Time.unscaledTime - _lastGpuReadback >= GpuReadbackInterval && !gpu.SmogReadbackPending) {
        _lastGpuReadback = Time.unscaledTime;
        gpu.RequestSmogReadback(_smog.Concentrations, null);
      }
    }

    private float[] BuildSources(SmogSimulation smog) {
      // No smog job runs while this is called (Tick waits for it), so the array is reused.
      var sources = smog.Sources != null && smog.Sources.Length == smog.Grid.CellCount
          ? smog.Sources : new float[smog.Grid.CellCount];
      Array.Clear(sources, 0, sources.Length);
      var water = _settings.BadwaterSmogPercent.Value / 100f;
      if (water > 0f) {
        var verticalStride = _mapIndexService.VerticalStride;
        var stride = _mapIndexService.Stride;
        var counts = _waterMap.ColumnCounts;
        var columns = _waterMap.WaterColumns;
        var enumerator = _mapIndexService.Indices2D.GetEnumerator();
        while (enumerator.MoveNext()) {
          var index2D = enumerator.Current;
          int count = counts[index2D];
          for (var c = 0; c < count; c++) {
            var column = columns[index2D + c * verticalStride];
            if (column.WaterDepth <= 0f || column.Contamination < MinWaterContamination) {
              continue;
            }
            var i = smog.CellIndexAt(index2D % stride - 1 + 0.5f, index2D / stride - 1 + 0.5f,
                                     column.Floor + column.WaterDepth + 0.5f);
            sources[i] = Mathf.Max(sources[i], column.Contamination * water);
          }
        }
      }
      var industry = _settings.IndustrySmogPercent.Value / 100f;
      var active = 0;
      if (industry > 0f) {
        var dead = (List<BlockObject>) null;
        foreach (var emitter in _emitters.Values) {
          var blockObject = emitter.BlockObject;
          if (!blockObject) {
            (dead ??= new List<BlockObject>()).Add(blockObject);
            continue;
          }
          if (!IsWorking(emitter)) {
            continue;
          }
          active++;
          var roof = _localWindService.RotorPointOf(blockObject) + Vector3.forward;  // grid z + 1
          var i = smog.CellIndexAt(roof.x, roof.y, roof.z);
          sources[i] = Mathf.Max(sources[i], emitter.Strength * industry);
        }
        if (dead != null) {
          foreach (var blockObject in dead) {
            _emitters.Remove(blockObject);
          }
        }
      }
      ActiveEmitters = active;
      return sources;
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

    private void PublishSoil(SmogSimulation smog) {
      var factor = _settings.SmogSoilPercent.Value / 100f;
      if (factor <= 0f) {
        SoilSmog = null;
        return;
      }
      var verticalStride = _mapIndexService.VerticalStride;
      var stride = _mapIndexService.Stride;
      var size = verticalStride * Mathf.Max(1, _terrainMap.MaxColumnCount);
      // Alternate two arrays: the one published SourceInterval ticks ago is no longer read.
      var soil = _soilSpare != null && _soilSpare.Length == size ? _soilSpare : new float[size];
      Array.Clear(soil, 0, soil.Length);
      var counts = _terrainMap.ColumnCounts;
      var columns = _terrainMap.TerrainColumns;
      var barriers = _soilBarrierMap.ContaminationBarriers.AsSpan;
      var enumerator = _mapIndexService.Indices2D.GetEnumerator();
      while (enumerator.MoveNext()) {
        var index2D = enumerator.Current;
        int count = counts[index2D];
        float x = index2D % stride - 1 + 0.5f, y = index2D / stride - 1 + 0.5f;
        for (var c = 0; c < count; c++) {
          var index3D = index2D + c * verticalStride;
          var ceiling = columns[index3D].Ceiling;
          var barrierIndex = ceiling * verticalStride + index2D;
          if (barrierIndex < barriers.Length && barriers[barrierIndex]) {
            continue;
          }
          var value = smog.Sample(x, y, ceiling + 0.5f) * factor;
          soil[index3D] = value > 1f ? 1f : value;
        }
      }
      _soilSpare = SoilSmog;
      SoilSmog = soil;
    }

  }
}
