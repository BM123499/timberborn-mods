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
  /// Diagnostic dump for checking the mod from outside the game: while a game runs (setting "Write diagnostic
  /// files", on by default for now), every <see cref="Interval"/> seconds it writes, next to Player.log:
  ///   - BeaverCurrents_dump.txt: the state now: settings, the drag patch (applied? calls, flows changed), the drag
  ///     map, the overlay and its button, every water wheel (tiles, resistance, rotation, power network, flooded,
  ///     blocked), every stream gauge, and the depth/flow along x through each wheel's row;
  ///   - BeaverCurrents_water.csv: every water column (x, y, slot, floor, depth, flow x/y, |flow|, drag);
  ///   - BeaverCurrents_history.csv: one line per dump and wheel/gauge, appended (cleared at each game load).
  /// Errors go to the log as "[BeaverCurrents] dump failed".
  /// </summary>
  internal class StateDump : ILoadableSingleton, IUpdatableSingleton {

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
      try {
        File.WriteAllText(HistoryPath, "dump,day,kind,x,y,z,a,b,c,d,e,f,g,h\n");
      } catch (Exception e) {
        Debug.LogWarning("[BeaverCurrents] dump: can't write " + HistoryPath + ": " + e.Message);
      }
      _next = Time.unscaledTime + 5f;
    }

    public void UpdateSingleton() {
      if (!_settings.WriteDiagnostics || Time.unscaledTime < _next) {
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
    private string WaterPath => Path.Combine(_folder, "BeaverCurrents_water.csv");
    private string HistoryPath => Path.Combine(_folder, "BeaverCurrents_history.csv");

    private void Write() {
      _count++;
      var day = _dayNightCycle.PartialDayNumber;
      var sb = new StringBuilder();
      var history = new StringBuilder();
      sb.AppendLine($"Beaver Currents dump #{_count} at {DateTime.Now:yyyy-MM-dd HH:mm:ss}, game day {F(day)}, "
                    + $"time scale {F(Time.timeScale)}");
      sb.AppendLine();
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
      var n = BedFrictionState.Roughness;
      // The settings each dump ran with, so a history can be read without guessing (a = bed roughness n,
      // b = full power current, c = torque limit %, d = wheel drag on, e = realistic power on, f = time scale,
      // g = wheel loading %, h = water momentum %).
      history.AppendLine(Csv(_count, day, "settings", 0, 0, 0, n, _settings.FullPowerCurrent,
                             _settings.TorqueLimitPercent, _settings.WheelDragOn ? 1 : 0,
                             _settings.RealisticPowerOn ? 1 : 0, Time.timeScale, _settings.WheelLoadingPercent,
                             _settings.WaterMomentumPercent));
      sb.AppendLine(n > 0f
          ? $"bed friction: n {F(n)}, columns known {BedFrictionState.ColumnCount}; loss per tile at 1 m/s in 0.5 m "
            + $"{F(Core.BedFriction.HeadLoss(0.5f, 0.5f, n))} m, at 2 m/s in 0.5 m {F(Core.BedFriction.HeadLoss(1f, 0.5f, n))} m; "
            + $"steady speed in 1 m on a 1:1000 slope {F(Core.BedFriction.SteadySpeed(0.001f, 1f, n))} m/s"
          : "bed friction: off");
      sb.AppendLine(WaterMomentumState.Strength > 0f
          ? $"water momentum: {_settings.WaterMomentumPercent}%, water step {WaterMomentumState.Step}, dt "
            + $"{F(WaterMomentumState.DeltaTime)} s, step patch {(ClearBuffersPatch.Target != null ? "found" : "MISSING")}"
          : $"water momentum: off (step patch {(ClearBuffersPatch.Target != null ? "found" : "MISSING")})");
      sb.AppendLine($"drag map current {WheelDragMap.Current != null}, tiles with drag {_dragMap.ActiveTiles}");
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
      WriteWater();
    }

    private (Vector3Int, string) DescribeWheel(EntityComponent entity, WaterPoweredGenerator generator,
                                              StringBuilder history, float day) {
      var block = entity.GetComponent<BlockObject>();
      var drag = entity.GetComponent<WheelDragComponent>();
      var node = entity.GetComponent<MechanicalNode>();
      var flood = entity.GetComponent<FloodableObject>();
      var blockable = entity.GetComponent<BlockableObject>();
      var cells = Traverse.Create(generator).Field("_groundedCoordinates").GetValue<List<Vector3Int>>();
      var graph = node != null ? node.Graph : null;
      var sb = new StringBuilder();
      var c = block.Coordinates;
      sb.AppendLine($"wheel at ({c.x}, {c.y}, {c.z}) {block.Orientation}, finished {block.IsFinished}, "
                    + $"generator enabled {generator.Enabled}, rotation {F(generator.GeneratorRotation)}");
      sb.AppendLine($"  drag component {(drag == null ? "MISSING" : $"enabled {drag.Enabled}, speed {F(drag.Speed)} m/s, U {F(Core.WheelBetz.FreeStream(drag.Speed, _settings.WheelInduction))} m/s, wet {F(drag.WetHeight)} m (share {F(drag.WetShare)}), head loss {F(drag.HeadLoss)} m, load {F(drag.LoadShare)} (a {F(drag.Induction)}), {F(drag.Rpm)} rpm")}"
                    + $", flooded {(flood != null ? flood.IsFlooded.ToString() : "-")}, "
                    + $"unblocked {(blockable != null ? blockable.IsUnblocked.ToString() : "-")}");
      sb.AppendLine($"  node active {node?.Active}, output multiplier {F(node?.OutputMultiplier ?? 0f)}, network "
                    + (graph == null ? "none" : $"supply {graph.PowerSupply} hp, demand {graph.PowerDemand} hp, "
                                                + $"{graph.NumberOfGenerators} generators"));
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

    private void WriteWater() {
      var size = _mapIndexService.TerrainSize;
      var stride = _mapIndexService.VerticalStride;
      var flows = _waterMap.FlowDirections;
      var sb = new StringBuilder("x,y,slot,floor,depth,flow_x,flow_y,strength,drag_loss\n");
      for (var y = 0; y < size.y; y++) {
        for (var x = 0; x < size.x; x++) {
          var index2D = _mapIndexService.CellToIndex(new Vector2Int(x, y));
          var count = _waterMap.ColumnCount(index2D);
          for (var slot = 0; slot < count; slot++) {
            var index3D = index2D + slot * stride;
            var depth = _waterMap.WaterDepth(index3D);
            if (depth <= 0f) {
              continue;
            }
            var flow = flows[index3D];
            sb.AppendLine(string.Join(",", x, y, slot, _waterMap.ColumnFloor(index3D), F(depth), F(flow.x), F(flow.y),
                                      F(flow.magnitude), F(_dragMap.LossAt(index2D))));
          }
        }
      }
      File.WriteAllText(WaterPath, sb.ToString());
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
