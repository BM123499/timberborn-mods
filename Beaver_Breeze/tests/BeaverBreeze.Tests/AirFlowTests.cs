using System.Diagnostics;
using BeaverBreeze.Core;
using BeaverBreeze.Core.AirFlow;
using Xunit;
using Xunit.Abstractions;

namespace BeaverBreeze.Tests {
  public class AirFlowTests {

    private readonly ITestOutputHelper _out;

    public AirFlowTests(ITestOutputHelper output) => _out = output;

    private sealed class FuncVoxels : IVoxelSource {
      private readonly Func<int, int, int, bool> _f;
      public FuncVoxels(Func<int, int, int, bool> f) => _f = f;
      public bool IsSolid(int x, int y, int z) => _f(x, y, z);
    }

    private static WindGrid Build(int nx, int ny, int nz, Func<int, int, int, bool> solid) {
      var g = new WindGrid(nx, ny, nz, 1, 1, 0);
      SolidityRasterizer.Rasterize(g, new FuncVoxels(solid), CellRegion.All(g));
      return g;
    }

    /// <summary>Pure pipe behaviour: the reference wind is a uniform 1 everywhere (no shadows).</summary>
    private AirFlowSimulation SettleUniform(WindGrid g, float angle = 0f, AirFlowParams? p = null) {
      var sim = new AirFlowSimulation(g, p ?? AirFlowParams.PipeOnly);
      sim.SetReference((_, _, _) => 1f, angle, parallel: false);
      sim.ResetToReference();
      var steps = sim.Settle(parallel: false);
      _out.WriteLine($"settled in {steps} steps, residual {sim.LastResidual:E1}");
      return sim;
    }

    private static float MaxDivergence(AirFlowSimulation sim, WindGrid g) {
      var max = 0f;
      for (var z = 0; z < g.Nz; z++) {
        for (var y = 0; y < g.Ny; y++) {
          for (var x = 0; x < g.Nx; x++) {
            if (!g.IsSolid(x, y, z)) {
              max = Math.Max(max, Math.Abs(sim.Divergence(x, y, z)));
            }
          }
        }
      }
      return max;
    }

    [Fact]
    public void OpenGround_KeepsUniformWind() {
      var g = Build(40, 16, 10, (_, _, z) => z == 0);
      var sim = SettleUniform(g);
      Assert.Equal(1f, sim.Speed(20, 8, 5), 2);
      Assert.Equal(1f, sim.Speed(20, 8, 1), 2);
      Assert.True(MaxDivergence(sim, g) < 0.01f);
    }

    [Fact]
    public void Gap_ChannelsWind() {
      // Wall across the whole width except a 4-tile gap, up to z = 6 of 10.
      var g = Build(40, 32, 10, (x, y, z) => z == 0 || (x == 15 && (y < 14 || y > 17) && z <= 6));
      var sim = SettleUniform(g);
      var gap = sim.Speed(15, 15, 3);
      var open = sim.Speed(15, 15, 9);
      _out.WriteLine($"gap {gap:F2}, above wall {open:F2}, divergence {MaxDivergence(sim, g):E1}");
      Assert.True(gap > 1.3f, $"gap {gap}");
      Assert.True(MaxDivergence(sim, g) < 0.02f);
    }

    [Fact]
    public void Obstacle_FlowGoesAroundAndOver_AndSlowsInFront() {
      var g = Build(48, 32, 12, (x, y, z) => z == 0 || (x is >= 20 and <= 23 && y is >= 12 and <= 19 && z <= 5));
      var sim = SettleUniform(g);
      var beside = sim.Speed(21, 10, 3);
      var over = sim.Speed(21, 16, 7);
      var inFront = sim.Speed(18, 16, 3);
      _out.WriteLine($"beside {beside:F2}, over {over:F2}, in front {inFront:F2}");
      Assert.True(beside > 1.05f);
      Assert.True(over > 1.05f);
      Assert.True(inFront < 0.8f);
    }

    [Fact]
    public void Pressure_HighInFront_LowInTheLee() {
      // The overlay's pressure view relies on this sign: red on windward faces, blue behind.
      var g = Build(48, 32, 12, (x, y, z) => z == 0 || (x is >= 20 and <= 23 && y is >= 12 and <= 19 && z <= 5));
      var sim = SettleUniform(g);
      var front = sim.Pressure(19, 16, 3);
      var lee = sim.Pressure(24, 16, 3);
      var far = sim.Pressure(2, 16, 9);
      _out.WriteLine($"pressure in front {front:F3}, lee {lee:F3}, far upwind {far:F3}");
      Assert.True(front > 0f, $"front {front}");
      Assert.True(lee < 0f, $"lee {lee}");
      Assert.True(front > 3f * Math.Abs(far));
      Assert.Equal(front, sim.SamplePressure(19.5f, 16.5f, 3.5f), 4);
    }

    [Fact]
    public void WithSweepReference_ShadowsSurvive() {
      var g = Build(60, 24, 14, (x, y, z) => z == 0 || (x == 15 && y is >= 4 and <= 19 && z <= 6));
      var sweep = WindField.Compute(g, 10, SweepParams.Default, parallel: false);
      var sim = new AirFlowSimulation(g, AirFlowParams.PipeOnly);
      sim.SetReference(sweep, 0f, parallel: false);
      sim.ResetToReference();
      var steps = sim.Settle(parallel: false);
      var upstream = sim.Speed(5, 12, 3);
      var lee = sim.Speed(18, 12, 3);
      var side = sim.Speed(15, 2, 3);
      _out.WriteLine($"steps {steps}: upstream {upstream:F2}, lee {lee:F2} (sweep {sweep.Sample(18.5f, 12.5f, 3.5f, 0f):F2}), "
                     + $"beside wall end {side:F2} (sweep {sweep.Sample(15.5f, 2.5f, 3.5f, 0f):F2})");
      Assert.True(lee < 0.6f * upstream, "shadow behind the wall should survive");
      Assert.True(side > sweep.Sample(15.5f, 2.5f, 3.5f, 0f), "air pushed around the wall end speeds up");
    }

    [Fact]
    public void DiagonalWind_IsStable() {
      var g = Build(32, 32, 10, (x, y, z) => z == 0 || (x is >= 12 and <= 14 && y is >= 12 and <= 14 && z <= 4));
      var sim = SettleUniform(g, MathF.PI / 4);
      Assert.False(float.IsNaN(sim.Speed(5, 5, 3)));
      Assert.True(sim.LastResidual < AirFlowParams.Default.SettleTolerance);
    }

    // ---- Advection + wall friction (default params) ------------------------------------------------

    [Fact]
    public void Advection_UniformFlowStaysUniform() {
      var g = Build(40, 16, 10, (_, _, z) => z == 0);
      var sim = SettleUniform(g, 0f, AirFlowParams.Default);
      Assert.Equal(1f, sim.Speed(20, 8, 5), 2);
      Assert.Equal(1f, sim.Speed(20, 8, 1), 2);
      Assert.True(MaxDivergence(sim, g) < 0.01f);
    }

    [Fact]
    public void Advection_GroundFriction_SlowsOnlyTheLowestLayer() {
      var g = Build(40, 16, 10, (_, _, z) => z == 0);
      var p = AirFlowParams.Default;
      p.WallFriction = 0.02f;
      var sim = SettleUniform(g, 0f, p);
      var low = sim.Speed(20, 8, 1);
      var high = sim.Speed(20, 8, 6);
      _out.WriteLine($"near ground {low:F2}, high {high:F2}");
      Assert.True(low < high);
      Assert.True(low > 0.5f);
      Assert.True(high > 0.95f);
    }

    [Fact]
    public void Advection_BlockObstacle_HasRecirculationInLee() {
      var g = Build(64, 32, 12, (x, y, z) => z == 0 || (x is >= 20 and <= 23 && y is >= 10 and <= 21 && z <= 6));
      float LeeMinVx(AirFlowSimulation s) {
        var min = float.MaxValue;
        for (var x = 24; x <= 32; x++) {
          for (var z = 1; z <= 5; z++) {
            s.Velocity(x, 16, z, out var vx, out _, out _);
            min = Math.Min(min, vx);
          }
        }
        return min;
      }
      var pipe = SettleUniform(g);
      var advected = SettleUniform(g, 0f, AirFlowParams.Default);
      var pipeLee = pipe.Speed(26, 16, 3);
      var advLee = advected.Speed(26, 16, 3);
      _out.WriteLine($"lee speed: pipe {pipeLee:F2}, advection {advLee:F2}; "
                     + $"min lee vx: pipe {LeeMinVx(pipe):F2}, advection {LeeMinVx(advected):F2}");
      Assert.True(advLee < pipeLee, "advection should deepen the wake");
      Assert.True(LeeMinVx(advected) < 0.15f, "air should stall or flow back behind the block");
    }

    [Fact]
    public void Advection_DiagonalWind_IsStable() {
      var g = Build(32, 32, 10, (x, y, z) => z == 0 || (x is >= 12 and <= 14 && y is >= 12 and <= 14 && z <= 4));
      var sim = SettleUniform(g, MathF.PI / 4, AirFlowParams.Default);
      for (var z = 1; z < 10; z++) {
        for (var y = 0; y < 32; y++) {
          for (var x = 0; x < 32; x++) {
            var s = sim.Speed(x, y, z);
            Assert.False(float.IsNaN(s));
            Assert.True(s < 3f, $"speed {s} at {x},{y},{z}");
          }
        }
      }
      Assert.True(MaxDivergence(sim, g) < 0.05f, $"divergence {MaxDivergence(sim, g)}");
    }

    [Fact]
    public void StepCost_FullMap() {
      var g = Build(256, 256, 23, (x, y, z) => z < 4 + (int) (6 * (1 + Math.Sin(x * 0.05) * Math.Cos(y * 0.07))));
      Measure(g, AirFlowParams.PipeOnly, "pipe only");
      var withFriction = AirFlowParams.Default;
      withFriction.WallFriction = 0.02f;
      Measure(g, AirFlowParams.Default, "advection");
      Measure(g, withFriction, "advection + friction");
    }

    private void Measure(WindGrid g, AirFlowParams p, string label) {
      var sim = new AirFlowSimulation(g, p);
      sim.SetReference((_, _, _) => 1f, 0.3f);
      sim.ResetToReference();
      sim.Step();
      var sw = Stopwatch.StartNew();
      for (var i = 0; i < 20; i++) {
        sim.Step(parallel: false);
      }
      var single = sw.Elapsed.TotalMilliseconds / 20;
      sw.Restart();
      for (var i = 0; i < 20; i++) {
        sim.Step(parallel: true);
      }
      var parallel = sw.Elapsed.TotalMilliseconds / 20;
      _out.WriteLine($"256x256x23 step ({label}): {single:F1} ms single-thread, {parallel:F1} ms parallel");
    }

  }
}
