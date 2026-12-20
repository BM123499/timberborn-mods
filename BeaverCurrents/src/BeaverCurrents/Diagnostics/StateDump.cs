using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using BeaverCurrents.Overlay;
using BeaverCurrents.Patches;
using BeaverCurrents.Settings;
using BeaverCurrents.Water;
using HarmonyLib;
using Timberborn.BlockingSystem;
using Timberborn.BlockSystem;
using Timberborn.EntitySystem;
using Timberborn.MapIndexSystem;
using Timberborn.MechanicalSystem;
using Timberborn.PowerGeneration;
using Timberborn.SingletonSystem;
using Timberborn.TimeSystem;
using Timberborn.WaterBuildings;
using Timberborn.WaterObjects;
using Timberborn.WaterSystem;
using UnityEngine;

namespace BeaverCurrents.Diagnostics {
  /// <summary>
  /// Diagnostic dump for checking the mod from outside the game: while a game runs with "Diagnostic files" on (off by
  /// default), every <see cref="Interval"/> seconds it writes, next to Player.log:
  ///   - BeaverCurrents_dump.txt: the state now: settings, the outflow patch (applied, flows the wheels changed), the
  ///     drag map, the overlay and its buttons, every water wheel (tiles, resistance, rotation, power network,
  ///     flooded, blocked), every stream gauge, the water tick's time, and the depth/flow along x through each
  ///     wheel's row;
  ///   - BeaverCurrents_history.csv: one line per dump for the settings and each wheel and gauge, appended (started
  ///     afresh by the first dump of each game load). Columns a..h by kind:
  ///     settings: bed roughness n, full power current, torque limit %, drag on, realistic power on, time scale,
  ///     loading %, momentum %;
  ///     wheel: rotation, head loss, network supply, network demand, flooded, speed, wet height, load share;
  ///     gauge: water level, current;
  ///     water: the water tick's mean ms, longest ms, ticks timed (<see cref="WaterStepTimer"/>).
  ///     water_perf: median ms, P95 ms, samples, timing-only flag, momentum cache hits and misses,
  ///     spillways on, water momentum percent.
  /// Errors go to the log as "[BeaverCurrents] dump failed".
  /// </summary>
  internal class StateDump : ILoadableSingleton, IUpdatableSingleton, IUnloadableSingleton {

    private const float Interval = 10f;
    private const int ProfileReach = 20;  // tiles before and after a wheel in its row profile
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private readonly CurrentsSettings _settings;
    private readonly EntityRegistry _entityRegistry;
    private readonly IThreadSafeWaterMap _waterMap;
    private readonly MapIndexService _mapIndexService;
    private readonly WheelDragMap _dragMap;
    private readonly WaterFlowOverlay _overlay;
    private readonly IDayNightCycle _dayNightCycle;

    // Developer-only capture. Avoid detailed counters and map scans when timing the simulation.
    private readonly bool _timingOnly = Environment.GetEnvironmentVariable("BEAVERCURRENTS_TIMING_ONLY") == "1";
    private string _folder;
    private float _next;
    private int _count;
    private bool _failed;

    public StateDump(CurrentsSettings settings, EntityRegistry entityRegistry, IThreadSafeWaterMap waterMap,
                     MapIndexService mapIndexService, WheelDragMap dragMap, WaterFlowOverlay overlay,
                     IDayNightCycle dayNightCycle) {
      _settings = settings;
      _entityRegistry = entityRegistry;
      _waterMap = waterMap;
      _mapIndexService = mapIndexService;
      _dragMap = dragMap;
      _overlay = overlay;
      _dayNightCycle = dayNightCycle;
    }

    public void Load() {
      _folder = Path.GetDirectoryName(Application.consoleLogPath) ?? Application.persistentDataPath;
      _next = Time.unscaledTime + 5f;
    }

    public void Unload() {
      OutflowPatch.Diagnostics = WaterStepTimer.Enabled = false;
    }

    public void UpdateSingleton() {
      var enabled = _settings.WriteDiagnostics;
      if (enabled != WaterStepTimer.Enabled) {
        WaterStepTimer.Take(out _, out _, out _, out _, out _, out _);
        OutflowPatch.TakeCacheCounts(out _, out _);
        WaterStepTimer.Enabled = enabled;
        OutflowPatch.Diagnostics = enabled && !_timingOnly;
      }
      if (!enabled || Time.unscaledTime < _next) {
        return;
      }
      _next = Time.unscaledTime + Interval;
      try {
        Write();
        _failed = false;
      } catch (Exception e) {
        if (!_failed) {
          Debug.LogError("[BeaverCurrents] dump failed: " + e);
          _failed = true;
        }
      }
    }

    private string DumpPath => Path.Combine(_folder, "BeaverCurrents_dump.txt");
    private string HistoryPath => Path.Combine(_folder, "BeaverCurrents_history.csv");

    private void Write() {
      if (_count == 0) {
        File.WriteAllText(HistoryPath, "dump,day,kind,x,y,z,a,b,c,d,e,f,g,h\n");
      }
      _count++;
      var day = _dayNightCycle.PartialDayNumber;
      var history = new StringBuilder();
      var n = FrictionState.Roughness;
      history.AppendLine(Csv(_count, day, "settings", 0, 0, 0, n, _settings.FullPowerCurrent,
                             _settings.TorqueLimitPercent, _settings.WheelDragOn ? 1 : 0,
                             _settings.RealisticPowerOn ? 1 : 0, Time.timeScale, _settings.WheelLoadingPercent,
                             _settings.WaterMomentumPercent));
      WaterStepTimer.Take(out var waterTicks, out var waterMean, out var waterMax,
                          out var median, out var p95, out var samples);
      OutflowPatch.TakeCacheCounts(out var hits, out var misses);
      history.AppendLine(Csv(_count, day, "water", 0, 0, 0, waterMean, waterMax, waterTicks));
      history.AppendLine(Csv(_count, day, "water_perf", 0, 0, 0, median, p95, samples, _timingOnly ? 1 : 0,
                             hits, misses, _settings.RealisticSpillwaysOn ? 1 : 0, _settings.WaterMomentumPercent));
      if (_timingOnly) {
        File.AppendAllText(HistoryPath, history.ToString());
        return;
      }
      var sb = new StringBuilder();
      sb.AppendLine($"Beaver Currents dump #{_count} at {DateTime.Now:yyyy-MM-dd HH:mm:ss}, game day {F(day)}, "
                    + $"time scale {F(Time.timeScale)}");
      sb.AppendLine();
      sb.AppendLine($"water tick median {F(median)} ms, P95 {F(p95)} ms over {samples} samples");
      sb.AppendLine($"momentum face cache: {hits} hits, {misses} misses");
      sb.AppendLine("== Settings");
      sb.AppendLine($"water wheel settings from {(_settings.PerGame ? "this save" : "this computer")}");
      sb.AppendLine($"drag on {_settings.WheelDragOn}, loading {_settings.WheelLoadingPercent}% (a {F(_settings.WheelInduction)}), realistic power {_settings.RealisticPowerOn}, full power at "
                    + $"{F(_settings.FullPowerCurrent)} m/s, torque limit {_settings.TorqueLimitPercent}%, overlay full scale "
                    + $"{F(_settings.OverlayFullScale)} m3/s, opacity {_settings.OverlayOpacityPercent}%");
      sb.AppendLine($"induction a {F(_settings.WheelInduction)} (Betz optimum {F(Core.WheelBetz.Induction)}), game flow factor {F(WheelDragMap.FlowFactor)}, "
                    + $"power patch {(WheelPowerPatch.Target != null ? "found" : "MISSING")}");
      sb.AppendLine();
      sb.AppendLine("== Outflow patch (OutflowsUpdateTask.GetOutflow postfix: wheel drag, bed friction)");
      var target = OutflowPatch.Target;
      var info = target != null ? Harmony.GetPatchInfo(target) : null;
      sb.AppendLine($"target found {target != null}, postfixes {info?.Postfixes.Count ?? 0} "
                    + $"(owners: {(info == null ? "-" : string.Join(", ", info.Owners))})");
      sb.AppendLine($"wheel drag: flows changed {OutflowPatch.Changed}, last change "
                    + $"{F(OutflowPatch.LastBefore)} -> {F(OutflowPatch.LastAfter)} (head loss per face {F(OutflowPatch.LastLoss)})");
      sb.AppendLine(n > 0f
          ? $"bed friction: n {F(n)}, columns known {FrictionState.ColumnCount}; loss per tile at 1 m/s in 0.5 m "
            + $"{F(Core.Friction.HeadLoss(0.5f, 0.5f, n))} m, at 2 m/s in 0.5 m {F(Core.Friction.HeadLoss(1f, 0.5f, n))} m; "
            + $"Manning-only speed in 1 m on a 1:1000 slope {F(Core.Friction.SteadySpeed(0.001f, 1f, n))} m/s"
          : "bed friction: off");
      sb.AppendLine(WaterMomentumState.Strength > 0f
          ? $"water momentum: {_settings.WaterMomentumPercent}%, water step {WaterMomentumState.Step}, dt "
            + $"{F(WaterMomentumState.DeltaTime)} s, step patch {(ClearBuffersPatch.Target != null ? "found" : "MISSING")}"
          : $"water momentum: off (step patch {(ClearBuffersPatch.Target != null ? "found" : "MISSING")})");
      sb.AppendLine($"drag map current {WheelDragMap.Current != null}, tiles with drag {_dragMap.ActiveTiles}");
      sb.AppendLine($"water step (game + mod, since the last dump): mean {F(waterMean)} ms, max {F(waterMax)} ms "
                    + $"over {waterTicks} ticks");
      sb.AppendLine();
      sb.AppendLine("== Overlay");
      sb.AppendLine($"mode {_overlay.Mode}, object active {_overlay.ObjectActive}, shader {_overlay.ShaderName}, "
                    + $"water tiles drawn {_overlay.LastWaterTiles}, vertices {_overlay.LastVertices}, "
                    + $"bounds {_overlay.MeshBounds}");
      sb.AppendLine($"buttons on screen {OverlayModeButton.Shown}, toggled {OverlayModeButton.Toggles} times");
      sb.AppendLine();

      var wheels = new List<(Vector3Int cell, string text)>();
      var gauges = new List<string>();
      foreach (var entity in _entityRegistry.Entities) {
        var generator = entity.GetComponent<WaterPoweredGenerator>();
        if (generator != null) {
          wheels.Add(DescribeWheel(entity, generator, history, day));
        }
        var gauge = entity.GetComponent<StreamGauge>();
        if (gauge != null) {
          var c = entity.GetComponent<BlockObject>().Coordinates;
          gauges.Add($"({c.x}, {c.y}, {c.z}) level {F(gauge.WaterLevel)}, current {F(gauge.WaterCurrent)}, "
                     + $"highest {F(gauge.HighestWaterLevel)}");
          history.AppendLine(Csv(_count, day, "gauge", c.x, c.y, c.z, gauge.WaterLevel, gauge.WaterCurrent));
        }
      }
      sb.AppendLine($"== Water wheels ({wheels.Count})");
      foreach (var (_, text) in wheels) {
        sb.Append(text);
      }
      sb.AppendLine();
      sb.AppendLine($"== Stream gauges ({gauges.Count})");
      foreach (var g in gauges) {
        sb.AppendLine(g);
      }
      sb.AppendLine();
      sb.AppendLine("== Row profiles through each wheel (x: depth / flow x / drag loss; '|' = wheel tile)");
      foreach (var (cell, _) in wheels) {
        AppendProfile(sb, cell);
      }

      File.WriteAllText(DumpPath, sb.ToString());
      File.AppendAllText(HistoryPath, history.ToString());
    }

    private (Vector3Int, string) DescribeWheel(EntityComponent entity, WaterPoweredGenerator generator,
                                              StringBuilder history, float day) {
      var block = entity.GetComponent<BlockObject>();
      var drag = entity.GetComponent<WheelDragComponent>();
      var node = entity.GetComponent<MechanicalNode>();
      var flood = entity.GetComponent<FloodableObject>();
      var blockable = entity.GetComponent<BlockableObject>();
      var cells = WaterWheelFields.GroundedCoordinates(generator);
      var graph = node != null ? node.Graph : null;
      var sb = new StringBuilder();
      var c = block.Coordinates;
      sb.AppendLine($"wheel at ({c.x}, {c.y}, {c.z}) {block.Orientation}, finished {block.IsFinished}, "
                    + $"generator enabled {generator.Enabled}, rotation {F(generator.GeneratorRotation)}");
      sb.AppendLine($"  drag component {(drag == null ? "MISSING" : $"enabled {drag.Enabled}, speed {F(drag.Speed)} m/s, U {F(Core.WheelBetz.FreeStream(drag.Speed, _settings.WheelInduction))} m/s, wet {F(drag.WetHeight)} m (share {F(drag.WetShare)}), head loss {F(drag.HeadLoss)} m, load {F(drag.LoadShare)} (a {F(drag.Induction)}), {F(drag.Rpm)} rpm")}"
                    + $", flooded {(flood != null ? flood.IsFlooded.ToString() : "-")}, "
                    + $"unblocked {(blockable != null ? blockable.IsUnblocked.ToString() : "-")}");
      if (drag != null) {
        sb.AppendLine($"  demand share {F(drag.DemandShare)} (minimum {F(drag.MinimumShare)}): water gives {F(drag.AvailableOutput)} hp "
                      + $"(multiplier {F(drag.AvailableMultiplier)}), output {node?.Actuals.PowerOutput ?? 0} hp");
      }
      sb.AppendLine($"  node active {node?.Active}, output multiplier {F(node?.OutputMultiplier ?? 0f)}, network "
                    + (graph == null ? "none" : $"supply {graph.PowerSupply} hp, demand {graph.PowerDemand} hp, "
                                                + $"{graph.NumberOfGenerators} generators, batteries "
                                                + $"{graph.BatteryCharge}/{graph.BatteryCapacity} hph"));
      var first = c;
      if (cells != null) {
        foreach (var cell in cells) {
          var index = _mapIndexService.CellToIndex(new Vector2Int(cell.x, cell.y));
          var flow = _waterMap.WaterFlowDirection(cell);
          sb.AppendLine($"  water tile ({cell.x}, {cell.y}, {cell.z}): depth {F(_waterMap.WaterDepth(cell))}, "
                        + $"underwater {_waterMap.CellIsUnderwater(cell)}, flow ({F(flow.x)}, {F(flow.y)}), "
                        + $"loss per face {F(_dragMap.LossAt(index))}");
        }
        if (cells.Count > 0) {
          first = cells[0];
        }
      }
      history.AppendLine(Csv(_count, day, "wheel", c.x, c.y, c.z, generator.GeneratorRotation,
                             drag?.HeadLoss ?? -1f, graph?.PowerSupply ?? -1, graph?.PowerDemand ?? -1,
                             flood != null && flood.IsFlooded ? 1 : 0, drag?.Speed ?? -1f,
                             drag?.WetHeight ?? -1f, drag?.LoadShare ?? -1f));
      return (first, sb.ToString());
    }

    private void AppendProfile(StringBuilder sb, Vector3Int wheelCell) {
      var size = _mapIndexService.TerrainSize;
      sb.AppendLine($"row y {wheelCell.y} around x {wheelCell.x}:");
      for (var x = Math.Max(0, wheelCell.x - ProfileReach); x <= Math.Min(size.x - 1, wheelCell.x + ProfileReach); x++) {
        var cell = new Vector3Int(x, wheelCell.y, wheelCell.z);
        var index = _mapIndexService.CellToIndex(new Vector2Int(x, wheelCell.y));
        var loss = _dragMap.LossAt(index);
        var flow = _waterMap.WaterFlowDirection(cell);
        sb.AppendLine($"  {(loss > 0f ? '|' : ' ')} x {x}: depth {F(_waterMap.WaterDepth(cell))}, flow x {F(flow.x)}"
                      + (loss > 0f ? $", loss {F(loss)}" : ""));
      }
    }

    private static string F(float v) => v.ToString("0.####", Inv);

    private static string Csv(params object[] values) {
      var parts = new string[values.Length];
      for (var i = 0; i < values.Length; i++) {
        parts[i] = values[i] is float f ? F(f) : Convert.ToString(values[i], Inv);
      }
      return string.Join(",", parts);
    }
  }
}
