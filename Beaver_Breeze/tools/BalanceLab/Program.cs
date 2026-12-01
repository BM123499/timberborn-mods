using System.Globalization;
using System.Text.RegularExpressions;
using BeaverBreeze.Core;

// Usage: dotnet run --project tools/BalanceLab -- <grid dump> [rotorHeights...]
// Loads a "dump grid slices" file, runs the wind model for several parameter sets and reports,
// for every open surface tile, the expected windmill output relative to vanilla
// (vanilla wind: strength uniform 0..1, direction uniform; output = nominal * strength above cutoff).

CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
var path = args.Length > 0 ? args[0] : "tools/data/testmap_grid.txt";
var (grid, skyZ) = GridDump.Load(path);
Console.WriteLine($"Map {grid.MapX}x{grid.MapY}x{grid.MapZ}, skyZ {skyZ}");

// Air-flow mode: dotnet run -c Release --project tools/BalanceLab -- <dump> --air [outDir] [Param=value ...]
if (args.Contains("--air")) {
  var p = BeaverBreeze.Core.AirFlow.AirFlowParams.Default;
  foreach (var kv in args.Where(a => a.Contains('='))) {
    var parts = kv.Split('=');
    var field = typeof(BeaverBreeze.Core.AirFlow.AirFlowParams).GetField(parts[0])
                ?? throw new ArgumentException("Unknown air-flow parameter " + parts[0]);
    object boxed = p;
    field.SetValue(boxed, Convert.ChangeType(parts[1], field.FieldType, CultureInfo.InvariantCulture));
    p = (BeaverBreeze.Core.AirFlow.AirFlowParams) boxed;
  }
  var outIndex = Array.IndexOf(args, "--air") + 1;
  var outDir = outIndex < args.Length && !args[outIndex].Contains('=') ? args[outIndex] : "tools/out/air";
  AirLab.Run(grid, skyZ, outDir, p);
  return;
}

// Building height in blocks: rotor = top block. Large Wind Turbine measured in game: 5 (z 7 -> rotor 11).
var turbines = new (string Name, int Height, float Cutoff)[] { ("Windmill(h4)", 4, 0.3f), ("LargeTurbine(h5)", 5, 0.2f) };

var variants = new List<(string Name, SweepParams P)>();
void Add(string name, float recovery, float baseFraction, float drag) {
  var p = SweepParams.Default;
  p.RecoveryPerTile = recovery;
  p.BaseFraction = baseFraction;
  p.SolidNeighbourFactor = drag;
  variants.Add((name, p));
}
Add("current  R=.08 base=.45 drag=0", 0.08f, 0.45f, 0f);
Add("R=.08 base=.45 drag=.5", 0.08f, 0.45f, 0.5f);
Add("R=.08 base=.45 drag=1", 0.08f, 0.45f, 1f);
Add("R=.12 base=.45 drag=.5", 0.12f, 0.45f, 0.5f);
Add("R=.12 base=.60 drag=.5", 0.12f, 0.60f, 0.5f);
Add("R=.15 base=.60 drag=1", 0.15f, 0.60f, 1f);

var surface = Surface(grid);
var targetMedian = args.Length > 1 ? float.Parse(args[1]) : 1.0f;
foreach (var (name, p) in variants) {
  var field = WindField.Compute(grid, skyZ, p);
  Console.WriteLine();
  Console.WriteLine($"=== {name}   ({field.ComputeMs:F0} ms)");
  // Per-tile, per-direction local factors for the small windmill: used to calibrate the gain S.
  var windmillSamples = Samples(field, surface, turbines[0].Height);
  var gain = SolveGain(windmillSamples, turbines[0].Cutoff, targetMedian);
  Console.WriteLine($"  gain S for median windmill = {targetMedian:P0} of vanilla: {gain:F2} "
                    + $"(in-game GainCalibrator: {GainCalibrator.Solve(field, targetMedian):F2})");
  foreach (var (tName, height, cutoff) in turbines) {
    var samples = height == turbines[0].Height ? windmillSamples : Samples(field, surface, height);
    Console.WriteLine($"  {tName,-17} raw power/vanilla    {Pct(Power(samples, cutoff, 1f))}");
    Console.WriteLine($"  {"",-17} with gain power/van. {Pct(Power(samples, cutoff, gain))}");
  }
}

static List<float[]> Samples(WindField field, int[,] surface, int height) {
  var g = field.Grid;
  var result = new List<float[]>();
  for (var y = 0; y < g.MapY; y++) {
    for (var x = 0; x < g.MapX; x++) {
      var rotorZ = surface[x, y] + height - 1;
      if (rotorZ >= g.MapZ) {
        continue;
      }
      var f = new float[WindField.DirectionCount];
      for (var k = 0; k < f.Length; k++) {
        f[k] = field.Trilinear(field.Fields[k], x + 0.5f, y + 0.5f, rotorZ + 0.5f);
      }
      result.Add(f);
    }
  }
  return result;
}

static List<float> Power(List<float[]> samples, float cutoff, float gain) =>
    samples.Select(f => f.Average(v => Expected(v * gain, cutoff)) / Expected(1f, cutoff)).ToList();

static float SolveGain(List<float[]> samples, float cutoff, float targetMedian) {
  float lo = 0.5f, hi = 4f;
  for (var i = 0; i < 30; i++) {
    var mid = (lo + hi) / 2;
    var power = Power(samples, cutoff, mid);
    power.Sort();
    if (power[power.Count / 2] < targetMedian) {
      lo = mid;
    } else {
      hi = mid;
    }
  }
  return (lo + hi) / 2;
}

// E[f*s * 1(f*s > c)] for s ~ U(0,1)
static float Expected(float f, float c) => f <= c ? 0f : f * (1f - c / f * (c / f)) / 2f;

static string Pct(List<float> v) {
  v.Sort();
  float P(double q) => v[(int) Math.Clamp(q * (v.Count - 1), 0, v.Count - 1)];
  return $"p10 {P(.1):F2}  p25 {P(.25):F2}  median {P(.5):F2}  p75 {P(.75):F2}  p90 {P(.9):F2}  max {v[^1]:F2}  mean {v.Average():F2}";
}

// First air level above the highest solid voxel of each column.
static int[,] Surface(WindGrid g) {
  var s = new int[g.MapX, g.MapY];
  for (var y = 0; y < g.MapY; y++) {
    for (var x = 0; x < g.MapX; x++) {
      var top = -1;
      for (var z = 0; z < g.Nz; z++) {
        if (g.IsSolid(x, y, z)) {
          top = z;
        }
      }
      s[x, y] = top + 1;
    }
  }
  return s;
}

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
