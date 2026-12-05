using System.Text;
using BeaverBreeze.Core;
using BeaverBreeze.Core.AirFlow;
using Xunit;
using Xunit.Abstractions;

namespace BeaverBreeze.Tests {
  /// <summary>
  /// Balancing report, not a check: how far smog reaches at beaver height around typical sources, in several
  /// winds, with the game's live parameters (SmogService.StepParams on the GPU: 4 substeps per tick). Runs only
  /// with BREEZE_REPORT=1 (slow): dotnet test --filter Category=Report, with the variable set.
  /// </summary>
  [Trait("Category", "Report")]
  public class SmogScenarioReport {

    private readonly ITestOutputHelper _out;

    public SmogScenarioReport(ITestOutputHelper output) => _out = output;

    // SmogService constants and default settings.
    private const float EmissionPerTick = 1.5f;
    private const float AdvectionPerTick = 2f;
    private const float CalmSpeed = 0.3f;
    private const float Settling = 0.30f;
    private const float VerticalMixing = 0.25f;
    private const float WaterEmitPerTick = 0.15f;
    private const float WaterAbsorbPerTick = 0.05f;
    private const int Substeps = 4;
    private const int Ticks = 450;   // about 2.5 game hours: steady state everywhere in the grid
    private const int Nx = 110, Ny = 50, Nz = 14;
    private const int SourceX = 20, MidY = 25;
    private static readonly float[] Levels = { 0.02f, 0.05f, 0.10f, 0.15f, 0.20f, 0.30f };

    private sealed class Voxels : IVoxelSource {
      private readonly Func<int, int, int, bool> _solid;
      public Voxels(Func<int, int, int, bool> solid) => _solid = solid;
      public bool IsSolid(int x, int y, int z) => _solid(x, y, z);
    }

    /// <summary>A building as a solid box (x, y from-to inclusive, z 1..height).</summary>
    private readonly record struct Box(int X0, int Y0, int X1, int Y1, int Height) {
      public bool Contains(int x, int y, int z) => x >= X0 && x <= X1 && y >= Y0 && y <= Y1 && z >= 1 && z <= Height;
    }

    /// <summary>An industry source, or (Water) a water cell balancing at Strength.</summary>
    private readonly record struct Source(int X, int Y, int Z, float Strength, bool Water = false);

    private sealed record Scenario(string Name, Box[] Boxes, Source[] Sources);

    // Smelter-sized industry: 3 x 2 footprint, 3 high; smog from the cell above the roof's middle.
    private static Box Smelter(int x, int y) => new(x, y, x + 2, y + 1, 3);
    private static Source Roof(int x, int y, float strength) => new(x + 1, y + 1, 4, strength);

    private static IEnumerable<Scenario> Scenarios() {
      yield return new Scenario("Smelter (1.0) on its roof", new[] { Smelter(SourceX, MidY) },
                                new[] { Roof(SourceX, MidY, 1f) });
      yield return new Scenario("Metalsmith (0.3) on its roof", new[] { Smelter(SourceX, MidY) },
                                new[] { Roof(SourceX, MidY, 0.3f) });
      yield return new Scenario("Smelter through a 6-tall chimney", new[] { Smelter(SourceX, MidY) },
                                new[] { new Source(SourceX + 3, MidY + 1, 7, 1f) });
      yield return new Scenario("Cluster: smelter + refinery + explosives (2.2)",
                                new[] { Smelter(SourceX, MidY - 3), Smelter(SourceX, MidY), Smelter(SourceX, MidY + 3) },
                                new[] { Roof(SourceX, MidY - 3, 1f), Roof(SourceX, MidY, 0.6f),
                                        Roof(SourceX, MidY + 3, 0.6f) });
      var pond = new List<Source>();
      for (var x = SourceX; x < SourceX + 6; x++) {
        for (var y = MidY - 3; y < MidY + 3; y++) {
          pond.Add(new Source(x, y, 1, 0.5f, true));  // 50% badwater x "From badwater" 100% (default)
        }
      }
      yield return new Scenario("Badwater pond 6x6 at 50% (from badwater 100%)", Array.Empty<Box>(), pond.ToArray());
      yield return new Scenario("Smelter behind a 5-high wall (lee)",
                                new[] { Smelter(SourceX, MidY), new Box(SourceX - 3, MidY - 8, SourceX - 2, MidY + 8, 5) },
                                new[] { Roof(SourceX, MidY, 1f) });
    }

    // Weather wind (game strength 0..1) -> air scale (average-wind units, gain 1): strength / 0.5.
    private static readonly (string Name, float Strength)[] Winds = {
        ("calm 0.05", 0.05f), ("light 0.25", 0.25f), ("average 0.5", 0.5f), ("strong 0.9", 0.9f),
    };

    [Fact]
    public void Report() {
      if (Environment.GetEnvironmentVariable("BREEZE_REPORT") != "1") {
        return;
      }
      foreach (var scenario in Scenarios()) {
        _out.WriteLine($"== {scenario.Name}");
        _out.WriteLine("wind          peak@z1  peak  " + string.Join("  ", Levels.Select(l => $"{l * 100,3:F0}%: reach/area")));
        foreach (var (windName, strength) in Winds) {
          var smog = Run(scenario, strength / 0.5f);
          _out.WriteLine(Row(windName, smog, scenario));
        }
        _out.WriteLine("");
      }
    }

    private static SmogSimulation Run(Scenario s, float airScale) {
      var g = new WindGrid(Nx, Ny, Nz, 1, 1, 0);
      SolidityRasterizer.Rasterize(g, new Voxels((x, y, z) => z == 0 || s.Boxes.Any(b => b.Contains(x, y, z))),
                                   CellRegion.All(g));
      var bytes = new byte[g.CellCount];
      DirectionalSweep.Run(g, 1f, 0f, Nz, SweepParams.Default, bytes);
      var p = AirFlowParams.Default;
      p.ReferenceScale = airScale;
      var air = new AirFlowSimulation(g, p);
      air.SetReference((x, y, z) => bytes[g.Index(x, y, z)] / 255f, 0f);
      air.ResetToReference();
      for (var i = 0; i < 1200; i++) {
        air.Step();
      }
      var perTick = SmogParams.Default;
      var inverse = 1f / Substeps;
      var smog = new SmogSimulation(air, new SmogParams {
          Advection = AdvectionPerTick * inverse,
          WindScale = 1f,
          Diffusion = 1f - MathF.Pow(1f - perTick.Diffusion, inverse),
          Decay = 1f - MathF.Pow(1f - perTick.Decay, inverse),
          SourceRate = EmissionPerTick * inverse,
          Settling = Settling * inverse,
          SettlingInvCalm2 = 1f / (CalmSpeed * CalmSpeed),
          VerticalMixing = VerticalMixing,
          WaterEmit = 1f - MathF.Pow(1f - WaterEmitPerTick, inverse),
          WaterAbsorb = 1f - MathF.Pow(1f - WaterAbsorbPerTick, inverse),
      });
      foreach (var source in s.Sources) {
        var i = g.Index(source.X, source.Y, source.Z);
        if (source.Water) {
          smog.WaterTargets[i] = source.Strength;
          smog.WaterEvaporation[i] = 1f;
        } else {
          smog.Sources[i] = Math.Max(smog.Sources[i], source.Strength);
        }
      }
      for (var t = 0; t < Ticks * Substeps; t++) {
        smog.Step();
      }
      return smog;
    }

    /// <summary>
    /// Beaver height (z 1, where beavers and soil sample): peak, and per level the farthest tile downwind of
    /// the source at or above it and the number of tiles at or above it.
    /// </summary>
    private static string Row(string wind, SmogSimulation smog, Scenario s) {
      var g = smog.Grid;
      var peak1 = 0f;
      var peak = 0f;
      var reach = new int[Levels.Length];
      var area = new int[Levels.Length];
      Array.Fill(reach, -1);
      for (var z = 1; z < Nz; z++) {
        for (var y = 0; y < Ny; y++) {
          for (var x = 0; x < Nx; x++) {
            var c = smog.Concentration(x, y, z);
            peak = Math.Max(peak, c);
            if (z != 1 || smog.Air.IsSolid(g.Index(x, y, z))) {
              continue;
            }
            peak1 = Math.Max(peak1, c);
            for (var k = 0; k < Levels.Length; k++) {
              if (c >= Levels[k]) {
                area[k]++;
                reach[k] = Math.Max(reach[k], x - SourceX);
              }
            }
          }
        }
      }
      var sb = new StringBuilder($"{wind,-12}  {peak1 * 100,5:F1}%  {peak * 100,4:F0}%");
      for (var k = 0; k < Levels.Length; k++) {
        sb.Append(reach[k] < 0 ? "           -   " : $"   {reach[k],4} / {area[k],4} ");
      }
      return sb.ToString();
    }

  }
}
