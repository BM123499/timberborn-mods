using System.Diagnostics;
using System.Text.Json;
using BeaverBreeze.Core;
using Xunit;
using Xunit.Abstractions;

namespace BeaverBreeze.Tests {
  /// <summary>
  /// The air shape (BuildingAirShape) of every building model in a models.json written by tools/model_viewer.py
  /// from the dev-panel dump: BREEZE_MODELS = that file. BREEZE_AIRSHAPE_OUT = where to write the shapes for the
  /// page (per building: size, then per tile in x, y, z order the value, the covered fraction across the wind and
  /// from above). Models are in Unity axes (x, y up, z); tiles in grid axes (x, y = Unity z, z up).
  /// </summary>
  [Trait("Category", "Report")]
  public class BuildingAirShapeReport {

    private readonly ITestOutputHelper _out;

    public BuildingAirShapeReport(ITestOutputHelper output) => _out = output;

    private static readonly string[] KeepsItsRules = { "Breeze", "WindTurbine", "LargeWindTurbine", "WeatherStation" };

    [Fact]
    public void Shapes() {
      var path = Environment.GetEnvironmentVariable("BREEZE_MODELS");
      if (string.IsNullOrEmpty(path) || !File.Exists(path)) {
        return;
      }
      using var doc = JsonDocument.Parse(File.ReadAllText(path));
      var result = new SortedDictionary<string, object>();
      var watch = Stopwatch.StartNew();
      long triangleTotal = 0;
      foreach (var model in doc.RootElement.EnumerateObject()) {
        // As in the game (GameVoxelSource): windmills keep their porous rotor, weather stations and our own
        // buildings keep their rules.
        if (KeepsItsRules.Any(prefix => model.Name.StartsWith(prefix, StringComparison.Ordinal))) {
          continue;
        }
        var m = model.Value;
        var size = m.GetProperty("size").EnumerateArray().Select(e => e.GetInt32()).ToArray();
        var v = m.GetProperty("v").EnumerateArray().Select(e => e.GetSingle()).ToArray();
        var positions = new float[v.Length];
        for (var i = 0; i + 2 < v.Length; i += 3) {
          positions[i] = v[i];
          positions[i + 1] = v[i + 2];
          positions[i + 2] = v[i + 1];
        }
        var triangles = new List<int>();
        foreach (var part in m.GetProperty("parts").EnumerateArray()) {
          if (part.TryGetProperty("off", out var off) && off.ValueKind == JsonValueKind.True) {
            continue;
          }
          if (part.GetProperty("path").GetString()!.Split('/').Skip(1).Any(BuildingAirShape.IsMovingPart)) {
            continue;
          }
          triangles.AddRange(part.GetProperty("t").EnumerateArray().Select(e => e.GetInt32()));
        }
        triangleTotal += triangles.Count / 3;
        var tiles = new List<(int, int, int)>();
        for (var z = 0; z < size[2]; z++) {
          for (var y = 0; y < size[1]; y++) {
            for (var x = 0; x < size[0]; x++) {
              tiles.Add((x, y, z));
            }
          }
        }
        var coverage = BuildingAirShape.Coverage(positions, triangles.ToArray(), tiles);
        var goods = BuildingAirShape.IsGoodsStorage(model.Name) ? BuildingAirShape.TypicalGoodsFill : 0f;
        BuildingAirShape.AddGoods(tiles, coverage, goods);
        var values = BuildingAirShape.Classify(tiles, coverage);
        int solid = values.Count(b => b == BuildingAirShape.Solid), open = values.Count(b => b == 0);
        _out.WriteLine($"{model.Name,-34} {size[0]}x{size[1]}x{size[2]}: solid {solid,3}, porous {values.Length - solid - open,3}, "
                       + $"open {open,3}");
        result[model.Name] = new {
            size, goods, values = values.Select(b => (int) b).ToArray(),
            across = coverage.Select(c => MathF.Round(c.Across, 2)).ToArray(),
            above = coverage.Select(c => MathF.Round(c.Z, 2)).ToArray(),
        };
      }
      _out.WriteLine($"{result.Count} buildings, {triangleTotal} triangles in {watch.Elapsed.TotalMilliseconds:F0} ms");
      var output = Environment.GetEnvironmentVariable("BREEZE_AIRSHAPE_OUT");
      if (!string.IsNullOrEmpty(output)) {
        File.WriteAllText(output, JsonSerializer.Serialize(result));
      }
    }
  }
}
