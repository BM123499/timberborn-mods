using BeaverBreeze.Core;
using BeaverBreeze.Core.AirFlow;
using Xunit;
using Xunit.Abstractions;

namespace BeaverBreeze.Tests {
  /// <summary>Porous cells (windbreak hedge), fan jets and smog carried by fans.</summary>
  public class BuildingTests {

    private readonly ITestOutputHelper _out;

    public BuildingTests(ITestOutputHelper output) => _out = output;

    private sealed class PorousVoxels : IPorousVoxelSource {
      private readonly Func<int, int, int, bool> _solid;
      private readonly Func<int, int, int, float> _porosity;
      public PorousVoxels(Func<int, int, int, bool> solid, Func<int, int, int, float> porosity) {
        _solid = solid;
        _porosity = porosity;
      }
      public bool IsSolid(int x, int y, int z) => _solid(x, y, z);
      public float Porosity(int x, int y, int z) => _porosity(x, y, z);
    }

    private static WindGrid Grid(int nx, int ny, int nz, Func<int, int, int, bool> solid,
                                 Func<int, int, int, float> porosity) {
      var g = new WindGrid(nx, ny, nz, 1, 1, 0);
      SolidityRasterizer.Rasterize(g, new PorousVoxels(solid, porosity), CellRegion.All(g));
      return g;
    }

    /// <summary>Air flow with the sweep as reference (like the game), wind toward +x.</summary>
    private static AirFlowSimulation SettleWithSweep(WindGrid g) {
      var bytes = new byte[g.CellCount];
      DirectionalSweep.Run(g, 1f, 0f, g.Nz, SweepParams.Default, bytes);
      var air = new AirFlowSimulation(g, AirFlowParams.Default);
      air.SetReference((x, y, z) => bytes[g.Index(x, y, z)] / 255f, 0f, parallel: false);
      air.ResetToReference();
      for (var i = 0; i < 1500; i++) {
        air.Step(parallel: false);
      }
      return air;
    }

    // A wall across the whole width, x = 20, 2 high (z = 1, 2), ground at z = 0.
    private static bool Ground(int x, int y, int z) => z == 0;
    private static bool Hedge(int x, int y, int z) => x == 20 && z is 1 or 2;

    [Fact]
    public void Porosity_ZeroLeavesTheFlowUnchanged() {
      var plain = SettleWithSweep(Grid(40, 12, 10, (x, y, z) => Ground(x, y, z) || Hedge(x, y, z), (_, _, _) => 0f));
      var porous0 = SettleWithSweep(Grid(40, 12, 10, (x, y, z) => Ground(x, y, z) || Hedge(x, y, z),
                                         (_, _, _) => 0f));
      for (var x = 0; x < 40; x++) {
        Assert.Equal(plain.Speed(x, 6, 1), porous0.Speed(x, 6, 1));
      }
      Assert.All(porous0.Grid.Drag, d => Assert.Equal(0, d));
    }

    [Fact]
    public void Hedge_SlowsTheWindBehindItWithoutStoppingIt() {
      var open = SettleWithSweep(Grid(40, 12, 10, Ground, (_, _, _) => 0f));
      var hedge = SettleWithSweep(Grid(40, 12, 10, Ground, (x, y, z) => Hedge(x, y, z) ? 0.6f : 0f));
      var wall = SettleWithSweep(Grid(40, 12, 10, (x, y, z) => Ground(x, y, z) || Hedge(x, y, z), (_, _, _) => 0f));
      for (var d = 1; d <= 8; d++) {
        hedge.Velocity(20 + d, 6, 1, out var vx, out _, out _);
        _out.WriteLine($"{d} behind: open {open.Speed(20 + d, 6, 1):F2}, hedge {hedge.Speed(20 + d, 6, 1):F2} "
                       + $"(vx {vx:F2}), wall {wall.Speed(20 + d, 6, 1):F2}");
      }
      var openSpeed = open.Speed(23, 6, 1);
      var hedgeSpeed = hedge.Speed(23, 6, 1);
      Assert.True(hedgeSpeed < 0.6f * openSpeed, $"hedge {hedgeSpeed} vs open {openSpeed}");
      Assert.True(hedgeSpeed > 0.3f * openSpeed, $"hedge {hedgeSpeed} vs open {openSpeed}");
      for (var d = 1; d <= 6; d++) {
        hedge.Velocity(20 + d, 6, 1, out var vx, out _, out _);
        Assert.True(vx > 0f, $"reverse flow {d} behind the hedge: {vx}");
      }
    }

    // ---- Fan jets ---------------------------------------------------------------------------------------

    private static FanField Jets(WindGrid g, Func<int, bool> rotor, params FanJet[] jets) {
      var field = new FanField(g);
      field.Rebuild(jets, i => g.Solidity[i] >= 128, rotor, i => g.Drag[i] / 255f);
      return field;
    }

    private static FanJet Jet(int x, int y, int z, int dx = 1, int dy = 0) =>
        FanJet.Axis(x, y, z, dx, dy, 10, 1.5f);

    [Fact]
    public void Fan_JetRunsItsLengthAndWidens() {
      var g = Grid(40, 12, 6, Ground, (_, _, _) => 0f);
      var f = Jets(g, _ => false, Jet(5, 6, 2));
      Assert.Equal(1.5f, f.Speed(g.Index(5, 6, 2)), 3);
      Assert.Equal(0.5f, f.Speed(g.Index(14, 6, 2)), 3);
      Assert.Equal(0f, f.Speed(g.Index(15, 6, 2)));
      Assert.True(f.Speed(g.Index(10, 6, 1)) > 0f, "level below");
      Assert.Equal(0f, f.Speed(g.Index(10, 6, 3)));
      Assert.Equal(0f, f.Speed(g.Index(6, 7, 2)));     // narrow at first
      Assert.True(f.Speed(g.Index(10, 7, 2)) > 0f);  // then 3 wide
      f.Velocity(g.Index(8, 6, 2), out var vx, out var vy, out _);
      Assert.True(vx > 0f && vy == 0f);
    }

    [Fact]
    public void Fan_JetStopsAtAWallAndAfterARotor() {
      var g = Grid(40, 12, 6, (x, y, z) => Ground(x, y, z) || (x == 9 && z is 1 or 2), (_, _, _) => 0f);
      var walled = Jets(g, _ => false, Jet(5, 6, 2));
      Assert.True(walled.Speed(g.Index(8, 6, 2)) > 0f);
      Assert.Equal(0f, walled.Speed(g.Index(10, 6, 2)));

      var open = Grid(40, 12, 6, Ground, (_, _, _) => 0f);
      var rotorCell = open.Index(8, 6, 2);
      var fed = Jets(open, i => i == rotorCell, Jet(5, 6, 2));
      Assert.True(fed.Speed(rotorCell) > 0f);
      Assert.Equal(0f, fed.Speed(open.Index(9, 6, 2)));
    }

    [Fact]
    public void Fan_JetsDoNotAddUp() {
      var g = Grid(40, 12, 6, Ground, (_, _, _) => 0f);
      var one = Jets(g, _ => false, Jet(5, 6, 2));
      var two = Jets(g, _ => false, Jet(5, 6, 2), Jet(5, 6, 2));
      for (var x = 5; x < 15; x++) {
        Assert.Equal(one.Speed(g.Index(x, 6, 2)), two.Speed(g.Index(x, 6, 2)));
      }
      var none = Jets(g, _ => false);
      Assert.False(none.Active);
      Assert.Equal(0f, none.Speed(g.Index(6, 6, 2)));
    }

    [Fact]
    public void Fan_SlantedJetFollowsItsAngle() {
      var g = Grid(40, 40, 6, Ground, (_, _, _) => 0f);
      var c = (float) Math.Cos(Math.PI / 4);
      var f = Jets(g, _ => false, new FanJet { Ox = 10f, Oy = 10f, Cz = 2, Dx = c, Dy = c, Length = 10, Speed = 1.5f });
      Assert.True(f.Speed(g.Index(10, 10, 2)) > 0f);
      Assert.True(f.Speed(g.Index(15, 15, 2)) > 0f, "along the diagonal");
      Assert.Equal(0f, f.Speed(g.Index(20, 10, 2)));  // not along x
      f.Velocity(g.Index(15, 15, 2), out var vx, out var vy, out _);
      Assert.Equal(vx, vy, 3);
      // No gaps on the centre line.
      for (var d = 0; d < 6; d++) {
        Assert.True(f.Speed(g.Index(10 + d, 10 + d, 2)) > 0f, $"gap at {d}");
      }
    }

    [Fact]
    public void Fan_WideJetCoversItsOutletAndLevels() {
      var g = Grid(40, 12, 6, Ground, (_, _, _) => 0f);
      var f = Jets(g, _ => false, new FanJet {
          Ox = 5f, Oy = 6f, Cz = 3, Dx = 1f, Dy = 0f, Width = 2, Levels = 3, Length = 10, Speed = 1.5f });
      Assert.Equal(1.5f, f.Speed(g.Index(5, 5, 3)), 3);
      Assert.Equal(1.5f, f.Speed(g.Index(5, 6, 3)), 3);
      Assert.Equal(0f, f.Speed(g.Index(5, 7, 3)));      // narrow first
      Assert.True(f.Speed(g.Index(10, 7, 3)) > 0f);  // then one more each side
      Assert.True(f.Speed(g.Index(10, 4, 3)) > 0f);
      Assert.True(f.Speed(g.Index(7, 5, 1)) > 0f, "third level");
      Assert.Equal(0f, f.Speed(g.Index(7, 5, 0)));
    }

    [Fact]
    public void Fan_HedgeThinsTheJet() {
      var g = Grid(40, 12, 6, Ground, (x, y, z) => x == 8 ? 0.6f : 0f);
      var f = Jets(g, _ => false, Jet(5, 6, 2));
      var clear = Jets(Grid(40, 12, 6, Ground, (_, _, _) => 0f), _ => false, Jet(5, 6, 2));
      Assert.True(f.Speed(g.Index(10, 6, 2)) < 0.5f * clear.Speed(g.Index(10, 6, 2)));
      Assert.True(f.Speed(g.Index(10, 6, 2)) > 0f);
    }

    [Fact]
    public void Smog_FanBlowsItAwayInCalmAir() {
      var g = Grid(40, 12, 6, Ground, (_, _, _) => 0f);
      AirFlowSimulation Air(bool fan) {
        var air = new AirFlowSimulation(g, new AirFlowParams { ReferenceScale = 0f, PressureToFlow = 0.25f,
            FlowToPressure = 0.25f, Relaxation = 0.05f, Advection = 0.5f, AdvectEvery = 1, PorousDrag = 0.4f });
        air.SetReference((_, _, _) => 1f, 0f, parallel: false);
        air.ResetToReference();  // still weather: no wind at all
        if (fan) {
          air.SetPins(FanPins.Build(g, new[] { Jet(6, 6, 2) }));
          for (var i = 0; i < 600; i++) {
            air.Step(parallel: false);
          }
        }
        return air;
      }
      var p = SmogParams.Default;
      p.SourceRate = 0.1f;
      SmogSimulation Run(AirFlowSimulation air) {
        var smog = new SmogSimulation(air, p);
        smog.Sources[g.Index(8, 6, 1)] = 1f;
        for (var i = 0; i < 200; i++) {
          smog.Step(parallel: false);
        }
        return smog;
      }
      var still = Run(Air(false));
      var blown = Run(Air(true));
      _out.WriteLine($"at the source: still {still.Concentration(8, 6, 1):F3}, fan {blown.Concentration(8, 6, 1):F3}; "
                     + $"6 downstream: still {still.Concentration(14, 6, 1):F3}, fan {blown.Concentration(14, 6, 1):F3}");
      Assert.True(blown.Concentration(8, 6, 1) < 0.7f * still.Concentration(8, 6, 1));
      Assert.True(blown.Concentration(14, 6, 1) > still.Concentration(14, 6, 1));
      Assert.True(blown.Concentration(14, 6, 1) > blown.Concentration(2, 6, 1));
    }

  }
}
