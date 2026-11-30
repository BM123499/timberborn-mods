using System.IO;
using System.Text;
using Timberborn.Debugging;
using Timberborn.QuickNotificationSystem;
using UnityEngine;

namespace BeaverBreeze.Wind {
  /// <summary>Dev-panel tools (Alt+Shift+Z): inspect the wind grid before the overlay exists.</summary>
  internal class WindDevModule : IDevModule {

    private readonly WindGridService _windGridService;
    private readonly QuickNotificationService _quickNotificationService;

    public WindDevModule(WindGridService windGridService, QuickNotificationService quickNotificationService) {
      _windGridService = windGridService;
      _quickNotificationService = quickNotificationService;
    }

    public DevModuleDefinition GetDefinition() {
      return new DevModuleDefinition.Builder()
          .AddMethod(DevMethod.Create("Beaver Breeze: grid stats", LogStats))
          .AddMethod(DevMethod.Create("Beaver Breeze: dump grid slices", DumpSlices))
          .AddMethod(DevMethod.Create("Beaver Breeze: rebuild grid", Rebuild))
          .Build();
    }

    private void LogStats() {
      var g = _windGridService.Grid;
      if (g == null) {
        return;
      }
      var message = $"Grid {g.Nx}x{g.Ny}x{g.Nz}, v{_windGridService.Version}, skyZ {_windGridService.SkyZ}, "
                    + $"last rebuild {_windGridService.LastRegion} in {_windGridService.LastBuildMs:F1} ms";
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
