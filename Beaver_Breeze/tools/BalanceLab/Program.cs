using System.Globalization;
using System.Text.RegularExpressions;
using BeaverBreeze.Core;
using BeaverBreeze.Core.AirFlow;

// Usage: dotnet run -c Release --project tools/BalanceLab -- [<grid dump>] [--air <outDir>] [Param=value ...]
// Loads a "dump grid slices" file (dev-mode wind tools), runs the air flow on it with the given AirFlowParams fields
// and writes the pictures and the windmill numbers of AirLab.Run to outDir (default tools/out/air).

CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
var path = args.Length > 0 && !args[0].StartsWith("--") && !args[0].Contains('=') ? args[0] : "tools/data/testmap_grid.txt";
var (grid, skyZ) = GridDump.Load(path);
Console.WriteLine($"Map {grid.MapX}x{grid.MapY}x{grid.MapZ}, skyZ {skyZ}");

var p = AirFlowParams.Default;
foreach (var kv in args.Where(a => a.Contains('='))) {
  var parts = kv.Split('=');
  var field = typeof(AirFlowParams).GetField(parts[0])
              ?? throw new ArgumentException("Unknown air-flow parameter " + parts[0]);
  object boxed = p;
  field.SetValue(boxed, Convert.ChangeType(parts[1], field.FieldType, CultureInfo.InvariantCulture));
  p = (AirFlowParams) boxed;
}
var air = Array.IndexOf(args, "--air");
var outDir = air >= 0 && air + 1 < args.Length && !args[air + 1].Contains('=') ? args[air + 1] : "tools/out/air";
AirLab.Run(grid, skyZ, outDir, p);

static class GridDump {

  public static (WindGrid, int) Load(string path) {
    var lines = File.ReadAllLines(path);
    var header = Regex.Match(lines[0], @"Wind grid (\d+)x(\d+)x(\d+), cell (\d+), layer (\d+), baseZ (\d+), skyZ (\d+)");
    int nx = int.Parse(header.Groups[1].Value), ny = int.Parse(header.Groups[2].Value),
        nz = int.Parse(header.Groups[3].Value), cell = int.Parse(header.Groups[4].Value),
        layer = int.Parse(header.Groups[5].Value), baseZ = int.Parse(header.Groups[6].Value),
        skyZ = int.Parse(header.Groups[7].Value);
    if (cell != 1 || layer != 1) {
      throw new InvalidOperationException("BalanceLab expects a tile-resolution dump (cell 1, layer 1)");
    }
    var grid = new WindGrid(nx, ny, baseZ + nz, 1, 1, baseZ);
    var i = 1;
    for (var cz = 0; cz < nz; cz++) {
      while (!lines[i].StartsWith("=== layer " + cz + " ")) {
        i++;
      }
      i++;
      for (var cy = ny - 1; cy >= 0; cy--, i++) {
        var row = lines[i];
        for (var cx = 0; cx < nx; cx++) {
          var c = cx < row.Length ? row[cx] : ' ';
          grid.Solidity[grid.Index(cx, cy, cz)] = c switch { '#' => 255, '+' => 96, '.' => 32, _ => 0 };
        }
      }
    }
    return (grid, skyZ);
  }

}
