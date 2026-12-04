using BeaverBreeze.Core;
using BeaverBreeze.Core.AirFlow;
using Xunit;
using Xunit.Abstractions;

namespace BeaverBreeze.Tests {
  /// <summary>
  /// Fans in the air flow: pinned face flows in the same flow as the wind (real speeds, average-wind units;
  /// the reference wind scaled by the weather).
  /// </summary>
  public class FanAirTests {

    private readonly ITestOutputHelper _out;

    public FanAirTests(ITestOutputHelper output) => _out = output;

    private sealed class Voxels : IVoxelSource {
      private readonly Func<int, int, int, bool> _solid;
      public Voxels(Func<int, int, int, bool> solid) => _solid = solid;
      public bool IsSolid(int x, int y, int z) => _solid(x, y, z);
    }

    private static WindGrid Grid(int nx, int ny, int nz, Func<int, int, int, bool> solid) {
      var g = new WindGrid(nx, ny, nz, 1, 1, 0);
      SolidityRasterizer.Rasterize(g, new Voxels(solid), CellRegion.All(g));
      return g;
    }

    // Ground at z = 0; a 1x1x2 fan body at (9, 15, 1..2) blowing +x (outlet face x = 10).
    private const int FanX = 9, FanY = 15;
    private static bool Ground(int x, int y, int z) => z == 0;
    private static bool FanBody(int x, int y, int z) => x == FanX && y == FanY && z is 1 or 2;

    private static FanJet Fan(float speed = 1.5f) => FanJet.Axis(FanX + 1, FanY, 2, 1, 0, 10, speed);

    /// <param name="wind">The weather's wind (average-wind units), blowing at windAngle (radians, grid space)
    /// with the same speed everywhere above the ground.</param>
    private static AirFlowSimulation Run(WindGrid g, int steps = 800, float wind = 0f, float windAngle = 0f,
                                         params FanJet[] fans) {
      var p = AirFlowParams.Default;
      p.ReferenceScale = wind;
      var air = new AirFlowSimulation(g, p);
      air.SetReference((_, _, _) => 1f, windAngle, parallel: false);
      air.ResetToReference();
      air.SetPins(FanPins.Build(g, fans));
      for (var i = 0; i < steps; i++) {
        air.Step(parallel: false);
      }
      return air;
    }

    private static float Vx(AirFlowSimulation a, int x, int y, int z) {
      a.Velocity(x, y, z, out var vx, out _, out _);
      return vx;
    }

    private static float Vy(AirFlowSimulation a, int x, int y, int z) {
      a.Velocity(x, y, z, out _, out var vy, out _);
      return vy;
    }

    private static WindGrid Open() => Grid(60, 30, 8, (x, y, z) => Ground(x, y, z) || FanBody(x, y, z));

    [Fact]
    public void Fan_ReachesAboutTenTiles() {
      var a = Run(Open(), fans: Fan());
      const int outlet = FanX + 1;
      Assert.True(Vx(a, outlet, FanY, 1) > 1.3f, "at the outlet");
      Assert.True(Vx(a, outlet + 4, FanY, 1) > 0.8f, "4 tiles out");
      var at10 = Vx(a, outlet + 10, FanY, 1);
      Assert.InRange(at10, 0.25f, 0.7f);
      Assert.True(Vx(a, outlet + 15, FanY, 1) < 0.15f, "15 tiles out");
    }

    [Fact]
    public void Fan_PullsAirInBehind() {
      var a = Run(Open(), fans: Fan());
      Assert.True(Vx(a, FanX - 1, FanY, 1) > 0.6f, "just behind the fan, toward it");
      Assert.True(Vx(a, FanX - 2, FanY, 1) > 0.2f, "two behind, toward it");
    }

    [Fact]
    public void Fan_NothingWithoutFans() {
      var a = Run(Open(), steps: 50);
      for (var x = 0; x < 60; x += 5) {
        Assert.Equal(0f, Vx(a, x, FanY, 1));
      }
    }

    [Fact]
    public void Fan_FlowIsMassConserving() {
      var a = Run(Open(), fans: Fan());
      var g = a.Grid;
      var worst = 0f;
      for (var cz = 0; cz < g.Nz; cz++) {
        for (var cy = 0; cy < g.Ny; cy++) {
          for (var cx = 0; cx < g.Nx; cx++) {
            if (!a.IsSolid(g.Index(cx, cy, cz))) {
              worst = Math.Max(worst, Math.Abs(a.Divergence(cx, cy, cz)));
            }
          }
        }
      }
      _out.WriteLine($"largest divergence {worst:E2}");
      Assert.True(worst < 0.01f, $"divergence {worst}");
    }

    [Fact]
    public void Fan_JetBendsAroundAWall() {
      // A wall 4 tiles in front of the fan, 7 wide (y 12..18), 3 high: the jet turns along it and past its ends.
      bool Wall(int x, int y, int z) => x == FanX + 5 && y is >= 12 and <= 18 && z is >= 1 and <= 3;
      var g = Grid(60, 30, 8, (x, y, z) => Ground(x, y, z) || FanBody(x, y, z) || Wall(x, y, z));
      var a = Run(g, fans: Fan());
      var wallX = FanX + 5;
      _out.WriteLine($"in front of the wall: vy at +2 {Vy(a, wallX - 1, FanY + 2, 1):F2}, -2 {Vy(a, wallX - 1, FanY - 2, 1):F2};"
                     + $" past the ends: vx {Vx(a, wallX, 20, 1):F2} / {Vx(a, wallX, 10, 1):F2}; behind {Vx(a, wallX + 2, FanY, 1):F2}");
      Assert.True(Vy(a, wallX - 1, FanY + 2, 1) > 0.05f, "turns toward +y along the wall");
      Assert.True(Vy(a, wallX - 1, FanY - 2, 1) < -0.05f, "turns toward -y along the wall");
      Assert.True(Math.Abs(Vx(a, wallX + 2, FanY, 1)) < 0.3f, "little air straight behind the wall");
    }

    [Fact]
    public void Fan_JetPassesThroughAGapInLine() {
      // A wall across the whole map, as high as the grid, 4 tiles out, with a 1-tile gap in line with the jet.
      // (A gap off to the side gets little: the fan takes its air from this side of the wall, so the air
      // circles back to the intake instead of being forced through.)
      bool Wall(int x, int y, int z) => x == FanX + 5 && y != FanY && z >= 1;
      var g = Grid(60, 30, 8, (x, y, z) => Ground(x, y, z) || FanBody(x, y, z) || Wall(x, y, z));
      var a = Run(g, fans: Fan());
      var inGap = Vx(a, FanX + 5, FanY, 1);
      var beyond = Vx(a, FanX + 8, FanY, 1);
      _out.WriteLine($"in the gap {inGap:F2}, 3 beyond the wall {beyond:F2}");
      Assert.True(inGap > 0.6f, $"through the gap: {inGap}");
      Assert.True(beyond > 0.3f, $"beyond the wall: {beyond}");
    }

    [Fact]
    public void Fan_SlantedJetLeans() {
      var c = (float) Math.Cos(30 * Math.PI / 180);
      var s = (float) Math.Sin(30 * Math.PI / 180);
      var jet = Fan();
      jet.Dx = c;
      jet.Dy = s;
      var a = Run(Open(), fans: jet);
      float sumVy = 0f, sumUp = 0f, sumDown = 0f;
      for (var x = FanX + 2; x <= FanX + 8; x++) {
        sumVy += Vy(a, x, FanY, 1);
        sumUp += Vx(a, x, FanY + 2, 1);
        sumDown += Vx(a, x, FanY - 2, 1);
      }
      _out.WriteLine($"vy {sumVy:F2}; flow at +2 {sumUp:F2}, at -2 {sumDown:F2}");
      Assert.True(sumVy > 0.1f, "leans toward +y");
      Assert.True(sumUp > sumDown, "more air on the leaning side");
    }

    [Fact]
    public void Fan_CrosswindBendsTheJet() {
      // Wind 0.5 toward +y across a jet blowing +x: downstream the jet is carried toward +y.
      var calm = Run(Open(), fans: Fan());
      var windy = Run(Open(), wind: 0.5f, windAngle: (float) (Math.PI / 2), fans: Fan());
      float Centre(AirFlowSimulation a, int x) {
        float sum = 0f, weight = 0f;
        for (var y = FanY - 6; y <= FanY + 6; y++) {
          var vx = Math.Max(0f, Vx(a, x, y, 1));
          sum += vx * y;
          weight += vx;
        }
        return weight > 0f ? sum / weight : FanY;
      }
      var x6 = FanX + 7;
      _out.WriteLine($"jet centre 6 tiles out: calm {Centre(calm, x6):F2}, crosswind {Centre(windy, x6):F2} (fan row {FanY})");
      Assert.InRange(Centre(calm, x6), FanY - 0.2f, FanY + 0.2f);
      Assert.True(Centre(windy, x6) > FanY + 0.5f, "carried downwind");
    }

    [Fact]
    public void Fan_HeadwindPushesBack_TailwindCarries() {
      // The fan's push on top of the wind, 8 tiles out: less against the wind, more with it.
      var calm = Run(Open(), fans: Fan());
      var head = Run(Open(), wind: 0.5f, windAngle: (float) Math.PI, fans: Fan());
      var tail = Run(Open(), wind: 0.5f, fans: Fan());
      var x = FanX + 9;
      float added(AirFlowSimulation a, float w) => Vx(a, x, FanY, 1) - w;
      _out.WriteLine($"added 8 out: calm {added(calm, 0f):F2}, headwind {added(head, -0.5f):F2}, tailwind {added(tail, 0.5f):F2}");
      Assert.True(added(head, -0.5f) < added(calm, 0f), "a headwind shortens the jet");
      Assert.True(Vx(tail, x, FanY, 1) > Vx(calm, x, FanY, 1), "a tailwind carries it");
    }

    [Fact]
    public void Wind_ScalesWithTheWeather() {
      // Without momentum the flow is linear: twice the weather, twice the air everywhere.
      var g = Grid(30, 20, 6, (x, y, z) => Ground(x, y, z) || (x == 12 && y is >= 6 and <= 12 && z <= 2));
      AirFlowSimulation At(float scale) {
        var p = AirFlowParams.PipeOnly;
        p.ReferenceScale = scale;
        var a = new AirFlowSimulation(g, p);
        a.SetReference((_, _, _) => 1f, 0.3f, parallel: false);
        a.ResetToReference();
        for (var i = 0; i < 300; i++) {
          a.Step(parallel: false);
        }
        return a;
      }
      var one = At(1f);
      var two = At(2f);
      foreach (var (x, y, z) in new[] { (5, 9, 1), (11, 9, 1), (14, 9, 1), (12, 9, 3), (20, 3, 2) }) {
        Assert.Equal(2f * one.Speed(x, y, z), two.Speed(x, y, z), 3);
      }
    }

    // ---- One windmill per fan ---------------------------------------------------------------------------

    /// <summary>Speed the fans add at a cell (the air's horizontal speed above the wind alone).</summary>
    private static float Added(AirFlowSimulation a, int cell, float wind = 0f) => HorizontalSpeed(a, cell) - wind;

    private static float HorizontalSpeed(AirFlowSimulation a, int cell) {
      var g = a.Grid;
      var rest = cell % (g.Nx * g.Ny);
      a.Velocity(rest % g.Nx, rest / g.Nx, cell / (g.Nx * g.Ny), out var vx, out var vy, out _);
      return (float) Math.Sqrt(vx * vx + vy * vy);
    }

    [Fact]
    public void Windmills_AFanFeedsOnlyOne_FrontOrBehind() {
      var g = Open();
      var front = g.Index(FanX + 4, FanY, 2);
      var behind = g.Index(FanX - 1, FanY, 2);  // strong suction right behind the fan
      var a = Run(g, fans: Fan());
      var granted = new HashSet<int>();
      var near = new HashSet<int>();
      FanWindmills.Assign(g, new[] { Fan() }, new[] { front, behind }, i => Added(a, i), granted, near);
      _out.WriteLine($"front {HorizontalSpeed(a, front):F2}, behind {HorizontalSpeed(a, behind):F2}, granted {granted.Count}");
      Assert.Single(granted);
      Assert.Equal(2, near.Count);
    }

    [Fact]
    public void Windmills_TwoFansFeedTwo_ButNeverMoreThanFans() {
      var g = Grid(60, 30, 8, (x, y, z) => Ground(x, y, z) || FanBody(x, y, z) || (x == FanX && y == FanY + 8 && z is 1 or 2));
      var second = FanJet.Axis(FanX + 1, FanY + 8, 2, 1, 0, 10, 1.5f);
      var a = Run(g, fans: new[] { Fan(), second });
      var rotors = new[] {
          g.Index(FanX + 3, FanY, 2), g.Index(FanX + 6, FanY, 2), g.Index(FanX + 3, FanY + 8, 2),
          g.Index(FanX + 6, FanY + 8, 2), g.Index(FanX - 1, FanY, 2),
      };
      var granted = new HashSet<int>();
      FanWindmills.Assign(g, new[] { Fan(), second }, rotors, i => Added(a, i), granted, new HashSet<int>());
      Assert.Equal(2, granted.Count);
      Assert.Contains(rotors[0], granted);  // the fastest of each fan's
      Assert.Contains(rotors[2], granted);
    }

    [Fact]
    public void Windmills_NoneFedByTheWindAlone() {
      var g = Open();
      // Strong wind, no fan blowing: the air is fast but nothing of it comes from a fan.
      var a = Run(g, steps: 200, wind: 1.5f);
      var granted = new HashSet<int>();
      var near = new HashSet<int>();
      var rotor = g.Index(FanX + 4, FanY, 2);
      FanWindmills.Assign(g, new[] { Fan() }, new[] { rotor }, i => Added(a, i, 1.5f), granted, near);
      _out.WriteLine($"air at the rotor {HorizontalSpeed(a, rotor):F2} in a 1.5 wind");
      Assert.Empty(granted);
      Assert.Single(near);
    }
  }
}
