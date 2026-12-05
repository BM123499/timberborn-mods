using System.Text;
using BeaverBreeze.Core;
using BeaverBreeze.Core.AirFlow;
using Xunit;
using Xunit.Abstractions;

namespace BeaverBreeze.Tests {
  /// <summary>
  /// Balancing report, not a check: the smog / water feedback over game weeks. A source (a badwater pond held at
  /// contamination 1, or a smelter roof) and three clean ponds downwind in a row; the smog runs with the game's
  /// parameters and the ponds' contamination follows SmogService.BuildWater (absorption above the balance level, in
  /// still air, up to a third of the contamination that balances the smog above). No water flow or mixing between tiles (the game's
  /// flushing is left out: the worst case). Runs only with BREEZE_REPORT=1: dotnet test --filter Category=Report.
  /// </summary>
  [Trait("Category", "Report")]
  public class SmogWaterChainReport {

    private readonly ITestOutputHelper _out;

    public SmogWaterChainReport(ITestOutputHelper output) => _out = output;

    // SmogService constants and default settings ("From badwater" 100%, "Contaminates water" 100%).
    private const float EmissionPerTick = 1.5f, AdvectionPerTick = 2f, CalmSpeed = 0.3f, Settling = 0.30f;
    private const float VerticalMixing = 0.25f, WaterEmitPerTick = 0.15f, WaterAbsorbPerTick = 0.05f;
    private const float WaterContaminationPerSmog = 0.0026f, Balance = 1f, WaterSaturation = 1f / 3f;
    private const int Substeps = 2, TicksPerDay = 768, Days = 30;
    private const int Nx = 64, Ny = 20, Nz = 10, PondSize = 6, Gap = 4, FirstX = 4, PondY = 7;
    private static readonly int[] ReportDays = { 1, 3, 7, 14, 21, 30 };

    private sealed class Voxels : IVoxelSource {
      private readonly Func<int, int, int, bool> _solid;
      public Voxels(Func<int, int, int, bool> solid) => _solid = solid;
      public bool IsSolid(int x, int y, int z) => _solid(x, y, z);
    }

    private static int PondX(int k) => FirstX + k * (PondSize + Gap);

    [Fact]
    public void Report() {
      if (Environment.GetEnvironmentVariable("BREEZE_REPORT") != "1") {
        return;
      }
      (string, float)[] winds = { ("calm 0.05", 0.05f), ("light 0.15", 0.15f), ("average 0.5", 0.5f) };
      foreach (var smelter in new[] { false, true }) {
        foreach (var (windName, strength) in winds) {
          _out.WriteLine($"== {(smelter ? "smelter roof (1.0)" : "badwater pond held at 1.0")}, then 3 clean ponds "
                         + $"{Gap} tiles apart, wind {windName}: per pond contamination mean/max (smog over it mean)");
          Run(smelter, strength / 0.5f);
          _out.WriteLine("");
        }
      }
    }

    private void Run(bool smelter, float airScale) {
      // Smelter: 3 x 2, 3 high, in the middle of the first pond's place; its smog leaves above the roof.
      int sx = PondX(0) + 1, sy = PondY + 2;
      bool Solid(int x, int y, int z) =>
          z == 0 || smelter && x >= sx && x < sx + 3 && y >= sy && y < sy + 2 && z <= 3;
      var g = new WindGrid(Nx, Ny, Nz, 1, 1, 0);
      SolidityRasterizer.Rasterize(g, new Voxels(Solid), CellRegion.All(g));
      var bytes = new byte[g.CellCount];
      DirectionalSweep.Run(g, 1f, 0f, Nz, SweepParams.Default, bytes);
      var p = AirFlowParams.Default;
      p.ReferenceScale = airScale;
      var air = new AirFlowSimulation(g, p);
      air.SetReference((x, y, z) => bytes[g.Index(x, y, z)] / 255f, 0f);
      air.ResetToReference();
      for (var i = 0; i < 600; i++) {
        air.Step();
      }
      var perTick = SmogParams.Default;
      var inverse = 1f / Substeps;
      var smog = new SmogSimulation(air, new SmogParams {
          Advection = AdvectionPerTick * inverse, WindScale = 1f,
          Diffusion = 1f - MathF.Pow(1f - perTick.Diffusion, inverse),
          Decay = 1f - MathF.Pow(1f - perTick.Decay, inverse),
          SourceRate = EmissionPerTick * inverse, Settling = Settling * inverse,
          SettlingInvCalm2 = 1f / (CalmSpeed * CalmSpeed), VerticalMixing = VerticalMixing,
          WaterEmit = 1f - MathF.Pow(1f - WaterEmitPerTick, inverse),
          WaterAbsorb = 1f - MathF.Pow(1f - WaterAbsorbPerTick, inverse),
      });
      // Water contamination per pond tile (ponds 1..3 start clean; pond 0 is the badwater source).
      var water = new float[4, PondSize, PondSize];
      if (smelter) {
        smog.Sources[g.Index(sx + 1, sy + 1, 4)] = 1f;
      } else {
        for (var y = 0; y < PondSize; y++) {
          for (var x = 0; x < PondSize; x++) {
            water[0, x, y] = 1f;
          }
        }
      }
      var first = smelter ? 1 : 0;
      for (var day = 1; day <= Days; day++) {
        for (var t = 0; t < TicksPerDay; t++) {
          // Water cells: the balance levels of the current contamination (evaporation factor 1).
          for (var k = first; k < 4; k++) {
            for (var y = 0; y < PondSize; y++) {
              for (var x = 0; x < PondSize; x++) {
                var i = g.Index(PondX(k) + x, PondY + y, 1);
                smog.WaterTargets[i] = Math.Min(1f, Balance * water[k, x, y]);
                smog.WaterEvaporation[i] = 1f;
              }
            }
          }
          for (var s = 0; s < Substeps; s++) {
            smog.Step();
          }
          // Absorption into the clean ponds (SmogService.BuildWater, water 1 deep, per tick).
          for (var k = 1; k < 4; k++) {
            for (var y = 0; y < PondSize; y++) {
              for (var x = 0; x < PondSize; x++) {
                var a = smog.Concentration(PondX(k) + x, PondY + y, 1);
                var c = water[k, x, y];
                var target = Math.Min(1f, Balance * c);
                if (a <= target) {
                  continue;
                }
                var limit = Math.Min(1f, WaterSaturation * a / Balance);
                air.Velocity(PondX(k) + x, PondY + y, 1, out var vx, out var vy, out var vz);
                var still = 1f / (1f + (vx * vx + vy * vy + vz * vz) / (CalmSpeed * CalmSpeed));
                var gain = WaterAbsorbPerTick * still * (a - target) * WaterContaminationPerSmog;
                water[k, x, y] = c + Math.Min(gain, Math.Max(0f, limit - c));
              }
            }
          }
        }
        if (Array.IndexOf(ReportDays, day) < 0) {
          continue;
        }
        var sb = new StringBuilder($"day {day,2}");
        for (var k = first; k < 4; k++) {
          float sum = 0f, max = 0f, over = 0f;
          for (var y = 0; y < PondSize; y++) {
            for (var x = 0; x < PondSize; x++) {
              sum += water[k, x, y];
              max = Math.Max(max, water[k, x, y]);
              over += smog.Concentration(PondX(k) + x, PondY + y, 1);
            }
          }
          var n = PondSize * PondSize;
          sb.Append($" | pond {k}: {sum / n:F3}/{max:F3} (smog {over / n * 100:F0}%)");
        }
        _out.WriteLine(sb.ToString());
      }
    }
  }
}
