using System.IO;
using System.Text;
using Timberborn.Debugging;
using Timberborn.BlockObjectTools;
using Timberborn.TemplateSystem;
using Timberborn.QuickNotificationSystem;
using Timberborn.WindSystem;
using UnityEngine;

namespace BeaverBreeze.Wind {
  /// <summary>Dev-panel tools (Alt+Shift+Z): inspect the wind grid before the overlay exists.</summary>
  internal class WindDevModule : IDevModule {

    private readonly WindGridService _windGridService;
    private readonly WindFieldService _windFieldService;
    private readonly LocalWindService _localWindService;
    private readonly WindService _windService;
    private readonly QuickNotificationService _quickNotificationService;
    private readonly BeaverBreeze.Overlay.WindOverlay _windOverlay;
    private readonly AirFlowService _airFlowService;
    private readonly TemplateService _templateService;
    private readonly PreviewFactory _previewFactory;

    public WindDevModule(WindGridService windGridService, WindFieldService windFieldService,
                         LocalWindService localWindService, WindService windService,
                         QuickNotificationService quickNotificationService,
                         BeaverBreeze.Overlay.WindOverlay windOverlay, AirFlowService airFlowService,
                         TemplateService templateService, PreviewFactory previewFactory) {
      _templateService = templateService;
      _previewFactory = previewFactory;
      _windOverlay = windOverlay;
      _airFlowService = airFlowService;
      _windGridService = windGridService;
      _windFieldService = windFieldService;
      _localWindService = localWindService;
      _windService = windService;
      _quickNotificationService = quickNotificationService;
    }

    public DevModuleDefinition GetDefinition() {
      return new DevModuleDefinition.Builder()
          .AddMethod(DevMethod.Create("Beaver Breeze: grid stats", LogStats))
          .AddMethod(DevMethod.Create("Beaver Breeze: dump grid slices", DumpSlices))
          .AddMethod(DevMethod.Create("Beaver Breeze: dump wind slices", DumpWind))
          .AddMethod(DevMethod.Create("Beaver Breeze: windmill report", WindmillReport))
          .AddMethod(DevMethod.Create("Beaver Breeze: probe windmills", ProbeWindmills))
          .AddMethod(DevMethod.Create("Beaver Breeze: rebuild grid", Rebuild))
          .AddMethod(DevMethod.Create("Beaver Breeze: dump building models", DumpModels))
          .AddMethod(DevMethod.Create("Beaver Breeze: overlay toggle [Alt+O]", () => _windOverlay.Toggle()))
          .AddMethod(DevMethod.Create("Beaver Breeze: overlay level up [Alt+T]", () => _windOverlay.MoveLevel(+1)))
          .AddMethod(DevMethod.Create("Beaver Breeze: overlay level down [Alt+G]", () => _windOverlay.MoveLevel(-1)))
          .Build();
    }

    private void DumpModels() {
      var (count, folder) = Diagnostics.ModelDump.DumpBuildings(_templateService, _previewFactory);
      _quickNotificationService.SendNotification($"Beaver Breeze: {count} building models written to {folder}");
    }

    private string WindHeader() {
      var d = _windService.WindDirection;
      var flowDeg = _windFieldService.CurrentFlowAngle() * Mathf.Rad2Deg;
      return $"Global wind {_windService.WindStrength:P0}, direction ({d.x:F2}, {d.y:F2}), "
             + $"grid flow angle {flowDeg:F0} deg (0 = +x, 90 = +y), field #{_windFieldService.Generation}";
    }

    /// <summary>Logs every windmill seen so far with its local wind.</summary>
    private void WindmillReport() {
      var sb = new StringBuilder();
      sb.AppendLine(WindHeader());
      var count = 0;
      foreach (var blockObject in _localWindService.TrackedBuildings()) {
        try {
          var p = _localWindService.RotorPointOf(blockObject);
          var local = _localWindService.GetNormalized(blockObject);
          sb.AppendLine($"  {blockObject.Name} at {blockObject.Coordinates}: rotor ({p.x:F1}, {p.y:F1}, {p.z:F1}) "
                        + $"local {local:P0} of global -> {local * _windService.WindStrength:P0}");
          count++;
        } catch (System.Exception e) {
          sb.AppendLine($"  <error reading building: {e.Message}>");
        }
      }
      Debug.Log("[BeaverBreeze] Windmill report\n" + sb);
      _quickNotificationService.SendNotification($"Windmill report: {count} windmills logged to Player.log");
    }

    /// <summary>
    /// For each windmill: 11x11 window around the rotor for several levels
    /// ('#' solid cell, 'R' rotor column, digits = wind tenths), plus why the
    /// voxels next to the rotor are (not) solid.
    /// </summary>
    private void ProbeWindmills() {
      var field = _windFieldService.Current;
      var grid = _windGridService.Grid;
      if (field == null || grid == null) {
        _quickNotificationService.SendNotification("Wind field not ready yet");
        return;
      }
      const int r = 5;
      var angle = _windFieldService.CurrentFlowAngle();
      var sb = new StringBuilder();
      sb.AppendLine(WindHeader());
      sb.AppendLine("Window: x grows right, y grows up. '#' solid, 'R' rotor column, digit = tenths of global wind.");
      foreach (var blockObject in _localWindService.TrackedBuildings()) {
        var p = _localWindService.RotorPointOf(blockObject);
        int rx = Mathf.FloorToInt(p.x), ry = Mathf.FloorToInt(p.y), rz = Mathf.FloorToInt(p.z);
        sb.AppendLine();
        sb.AppendLine($"##### {blockObject.Name} at {blockObject.Coordinates}, rotor ({p.x:F1}, {p.y:F1}, {p.z:F1}), "
                      + $"local {_localWindService.GetNormalized(blockObject):P0}");
        for (var z = rz + 3; z >= Mathf.Max(0, rz - 8); z--) {
          sb.AppendLine($"  z={z}{(z == rz ? "  <- rotor level" : "")}");
          for (var y = ry + r; y >= ry - r; y--) {
            sb.Append("    ");
            for (var x = rx - r; x <= rx + r; x++) {
              if (x < 0 || y < 0 || x >= grid.MapX || y >= grid.MapY || z >= grid.MapZ) {
                sb.Append(' ');
              } else if (grid.IsSolid(grid.CellX(x), grid.CellY(y), grid.CellZ(z))) {
                sb.Append('#');
              } else if (x == rx && y == ry) {
                sb.Append('R');
              } else {
                var v = field.Sample(x + 0.5f, y + 0.5f, z + 0.5f, angle);
                sb.Append(v >= 0.95f ? 'X' : (char) ('0' + Mathf.Clamp((int) (v * 10f), 0, 9)));
              }
            }
            sb.AppendLine();
          }
        }
        sb.AppendLine("  Voxels along +x / -x / +y / -y from the rotor, at rotor level:");
        foreach (var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) }) {
          for (var d = 1; d <= 3; d++) {
            var c = new Vector3Int(rx + dx * d, ry + dy * d, rz);
            sb.AppendLine($"    {c}: {_windGridService.ExplainVoxel(c)}");
          }
        }
      }
      var path = Path.Combine(Application.persistentDataPath, "BeaverBreeze_probe.txt");
      File.WriteAllText(path, sb.ToString());
      Debug.Log("[BeaverBreeze] Windmill probe written to " + path);
      _quickNotificationService.SendNotification("Windmill probe written to BeaverBreeze_probe.txt");
    }

    /// <summary>
    /// Wind for the current direction per layer: '#' solid, '0'..'9' = 0..90%+ of global, 'X' >= 95%.
    /// </summary>
    private void DumpWind() {
      var field = _windFieldService.Current;
      if (field == null) {
        _quickNotificationService.SendNotification("Wind field not ready yet");
        return;
      }
      var g = field.Grid;
      var angle = _windFieldService.CurrentFlowAngle();
      var sb = new StringBuilder();
      sb.AppendLine(WindHeader());
      sb.AppendLine($"Grid {g.Nx}x{g.Ny}x{g.Nz}, cell {g.CellSize}, skyZ {field.SkyZ}. "
                    + "Legend: '#' solid, digit = tenths of global wind, 'X' >= 95%. Row y=0 printed last.");
      for (var cz = 0; cz < g.Nz; cz++) {
        var z0 = g.BaseZ + cz * g.LayerHeight;
        sb.AppendLine();
        sb.AppendLine($"=== layer {cz} (z {z0}..{z0 + g.LayerHeight - 1})");
        for (var cy = g.Ny - 1; cy >= 0; cy--) {
          for (var cx = 0; cx < g.Nx; cx++) {
            if (g.IsSolid(cx, cy, cz)) {
              sb.Append('#');
              continue;
            }
            var v = field.Sample((cx + 0.5f) * g.CellSize, (cy + 0.5f) * g.CellSize,
                                 g.BaseZ + (cz + 0.5f) * g.LayerHeight, angle);
            sb.Append(v >= 0.95f ? 'X' : (char) ('0' + Mathf.Clamp((int) (v * 10f), 0, 9)));
          }
          sb.AppendLine();
        }
      }
      var path = Path.Combine(Application.persistentDataPath, "BeaverBreeze_wind.txt");
      File.WriteAllText(path, sb.ToString());
      Debug.Log("[BeaverBreeze] Wind slices written to " + path);
      _quickNotificationService.SendNotification("Wind dumped to BeaverBreeze_wind.txt");
    }

    private void LogStats() {
      var g = _windGridService.Grid;
      if (g == null) {
        return;
      }
      var message = $"Grid {g.Nx}x{g.Ny}x{g.Nz}, v{_windGridService.Version}, skyZ {_windGridService.SkyZ}, "
                    + $"last rebuild {_windGridService.LastRegion} in {_windGridService.LastBuildMs:F1} ms; "
                    + $"air flow {(_airFlowService.IsReady ? "live" : "not ready")}: {_airFlowService.TotalSteps} steps, "
                    + $"residual {_airFlowService.LastResidual:E1}, last batch {_airFlowService.LastJobMs:F0} ms";
      Debug.Log("[BeaverBreeze] " + message);
      _quickNotificationService.SendNotification(message);
    }

    private void Rebuild() {
      _windGridService.RequestFullRebuild();
      _quickNotificationService.SendNotification("Wind grid rebuild requested");
    }

    /// <summary>
    /// Writes one ASCII map per layer: '#' >= 50% solid, '+' >= 25%, '.' > 0, ' ' empty.
    /// Row 0 printed last (y grows upward on screen).
    /// </summary>
    private void DumpSlices() {
      var g = _windGridService.Grid;
      if (g == null) {
        return;
      }
      var sb = new StringBuilder();
      sb.AppendLine($"Wind grid {g.Nx}x{g.Ny}x{g.Nz}, cell {g.CellSize}, layer {g.LayerHeight}, "
                    + $"baseZ {g.BaseZ}, skyZ {_windGridService.SkyZ}, version {_windGridService.Version}");
      for (var cz = 0; cz < g.Nz; cz++) {
        var z0 = g.BaseZ + cz * g.LayerHeight;
        sb.AppendLine();
        sb.AppendLine($"=== layer {cz} (z {z0}..{z0 + g.LayerHeight - 1})");
        for (var cy = g.Ny - 1; cy >= 0; cy--) {
          for (var cx = 0; cx < g.Nx; cx++) {
            var s = g.Solidity[g.Index(cx, cy, cz)];
            sb.Append(s >= 128 ? '#' : s >= 64 ? '+' : s > 0 ? '.' : ' ');
          }
          sb.AppendLine();
        }
      }
      var path = Path.Combine(Application.persistentDataPath, "BeaverBreeze_grid.txt");
      File.WriteAllText(path, sb.ToString());
      Debug.Log("[BeaverBreeze] Grid slices written to " + path);
      _quickNotificationService.SendNotification("Wind grid dumped to BeaverBreeze_grid.txt");
    }

  }
}
