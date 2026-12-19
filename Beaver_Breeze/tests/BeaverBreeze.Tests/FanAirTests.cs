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

    [Fact]
    public void FacingFans_GiveEachFaceOneFlow_InAnyOrder() {
      // Front to front with no gap: both outlets are the same face, pushed opposite ways.
      var g = Grid(30, 30, 6, Ground);
      FanJet left = FanJet.Axis(11, 10, 2, 1, 0, 10, 2.5f), right = FanJet.Axis(10, 10, 2, -1, 0, 10, 1.5f);
      Dictionary<(uint, uint), float> Pinned(params FanJet[] fans) {
        var air = new AirFlowSimulation(g, AirFlowParams.Default);
        air.SetPins(FanPins.Build(g, fans));
        return air.Pins.ToDictionary(p => (p.Axis, p.Face), p => p.Flow);  // throws on a face pinned twice
      }
      var one = Pinned(left, right);
      var other = Pinned(right, left);
      Assert.Equal(one.OrderBy(p => p.Key), other.OrderBy(p => p.Key));
      Assert.Contains(0.5f, one.Values);  // the shared face: the mean of +2.5 and -1.5
    }

    // A roofed room, walls one cell thick (x, y 15..25, roof at z = 4), on the ground.
    private static bool Room(int x, int y, int z) =>
        z == 0 || x is >= 15 and <= 25 && y is >= 15 and <= 25 && z <= 4 && (x is 15 or 25 || y is 15 or 25 || z == 4);

    private static float MeanRoomPressure(AirFlowSimulation air) {
      float sum = 0f;
      var n = 0;
      for (var z = 1; z < 4; z++) {
        for (var y = 16; y < 25; y++) {
          for (var x = 16; x < 25; x++) {
            if (air.IsOpen(x, y, z)) {
              sum += air.Pressure(x, y, z);
              n++;
            }
          }
        }
      }
      return sum / n;
    }

    [Theory]
    [InlineData(16, 1)]   // inside the room, its back against the west wall (draws from beside)
    [InlineData(15, -1)]  // in the wall, blowing out: it would suck the room empty
    [InlineData(15, 1)]   // in the wall, blowing into the room, taking air from outside
    public void SealedRoom_AOneWayFan_DoesNotBuildUpPressure(int fanX, int direction) {
      var g = Grid(40, 40, 8, (x, y, z) => Room(x, y, z) || x == fanX && y == 20 && z is 1 or 2);
      var fan = FanJet.Axis(fanX + direction, 20, 2, direction, 0, 10, 2.5f);
      var air = Run(g, 2000, fans: fan);
      Assert.InRange(MeanRoomPressure(air), -0.1f, 0.1f);
    }

    [Fact]
    public void SealedRoom_AFanWithSpaceBehindIt_StillStirsTheAir() {
      var g = Grid(40, 40, 8, (x, y, z) => Room(x, y, z) || x == 19 && y == 20 && z is 1 or 2);
      var air = Run(g, 800, fans: FanJet.Axis(20, 20, 2, 1, 0, 10, 2.5f));
      Assert.True(Vx(air, 20, 20, 1) > 1f, $"in front {Vx(air, 20, 20, 1):F2}");
      Assert.InRange(MeanRoomPressure(air), -0.1f, 0.1f);
    }

    [Fact]
    public void SealedRoom_AFanWithItsBackToAWall_DrawsFromBesideAndAbove() {
      var g = Grid(40, 40, 8, (x, y, z) => Room(x, y, z) || x == 16 && y == 20 && z is 1 or 2);
      var air = Run(g, 800, fans: FanJet.Axis(17, 20, 2, 1, 0, 10, 2.5f));
      Assert.True(Vx(air, 17, 20, 1) > 1f, $"in front {Vx(air, 17, 20, 1):F2}");
      Assert.True(Vy(air, 16, 19, 1) > 0f, $"beside {Vy(air, 16, 19, 1):F2}");  // toward the fan
      Assert.InRange(MeanRoomPressure(air), -0.1f, 0.1f);
    }

    [Fact]
    public void OpenAir_AFanWithItsBackToAWall_KeepsOnlyItsOutlet() {
      var g = Grid(40, 40, 8, (x, y, z) => z == 0 || x == 15 || x == 16 && y == 20 && z is 1 or 2);
      var air = new AirFlowSimulation(g, AirFlowParams.Default);
      air.SetPins(FanPins.Build(g, new[] { FanJet.Axis(17, 20, 2, 1, 0, 10, 2.5f) }));
      Assert.Equal(2, air.PinCount);
    }

    [Fact]
    public void SealedRoom_IntakeAndExtractFans_StillBlow() {
      var g = Grid(40, 40, 8, (x, y, z) => Room(x, y, z) || x is 15 or 25 && y == 20 && z is 1 or 2);
      var air = Run(g, 800, fans: new[] { FanJet.Axis(16, 20, 2, 1, 0, 10, 2.5f), FanJet.Axis(26, 20, 2, 1, 0, 10, 2.5f) });
      Assert.True(Vx(air, 20, 20, 1) > 0.5f, $"through the room {Vx(air, 20, 20, 1):F2}");
      Assert.InRange(MeanRoomPressure(air), -0.1f, 0.1f);
    }

    [Fact]
    public void SealingAndOpeningARoom_StopsAndRestartsItsFan() {
      var door = true;
      var voxels = new Voxels((x, y, z) => Room(x, y, z) && !(door && x == 25 && y == 20 && z < 3 && z > 0)
                                           || x == 16 && y == 20 && z is 1 or 2);
      var g = new WindGrid(40, 40, 8, 1, 1, 0);
      SolidityRasterizer.Rasterize(g, voxels, CellRegion.All(g));
      var air = Run(g, 300, fans: FanJet.Axis(17, 20, 2, 1, 0, 10, 2.5f));
      var open = Vx(air, 17, 20, 1);
      void Set(bool isOpen) {
        door = isOpen;
        SolidityRasterizer.Rasterize(g, voxels, CellRegion.All(g));
        air.RefreshSolidity();
        air.SetReference((_, _, _) => 1f, 0f, parallel: false);
        for (var i = 0; i < 2000; i++) {
          air.Step(parallel: false);
        }
      }
      Set(false);
      Assert.InRange(MeanRoomPressure(air), -1f, 1f);
      Set(true);
      Assert.True(open > 1f && Vx(air, 17, 20, 1) > 1f, $"open {open:F2}, open again {Vx(air, 17, 20, 1):F2}");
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
    public void Report_FanReach_TwoLevelsBeforeOneLevelNow() {
      WindGrid Long() => Grid(100, 30, 8, (x, y, z) => Ground(x, y, z) || FanBody(x, y, z));
      FanJet Jet(int levels, float speed) {
        var j = FanJet.Axis(FanX + 1, FanY, 2, 1, 0, 15, speed);
        j.Levels = levels;
        return j;
      }
      var before = Run(Long(), 1500, fans: Jet(2, 2.5f));
      var now = Run(Long(), 1500, fans: Jet(1, 3.5f));
      const int outlet = FanX + 1;
      _out.WriteLine("distance  before(2 lv, 2.5)  now(1 lv, 3.5)   speed on the fan's head level, average-wind units");
      foreach (var d in new[] { 0, 2, 4, 6, 8, 10, 15, 20, 25, 30, 40 }) {
        _out.WriteLine($"{d,5}  {Vx(before, outlet + d, FanY, 2),12:F2}  {Vx(now, outlet + d, FanY, 2),16:F2}");
      }
      foreach (var (name, air) in new[] { ("before", before), ("now", now) }) {
        var reach = 0;
        for (var d = 0; d < 80; d++) {
          if (Vx(air, outlet + d, FanY, 2) >= 0.5f) {
            reach = d;
          }
        }
        _out.WriteLine($"{name}: still at least 0.5 (3 m/s) {reach} tiles out");
        var wide = 0;
        for (var dy = 0; dy < 10; dy++) {
          if (Vx(air, outlet + 8, FanY + dy, 2) >= 0.25f) {
            wide = dy;
          }
        }
        _out.WriteLine($"{name}: 8 tiles out, at least 0.25 up to {wide} tiles to the side; "
                       + $"height: z=1 {Vx(air, outlet + 8, FanY, 1):F2}, z=2 {Vx(air, outlet + 8, FanY, 2):F2}, "
                       + $"z=3 {Vx(air, outlet + 8, FanY, 3):F2}, z=4 {Vx(air, outlet + 8, FanY, 4):F2}");
      }
    }

    [Fact]
    public void Report_FanReach_InWind() {
      WindGrid Long() => Grid(110, 40, 8, (x, y, z) => Ground(x, y, z) || FanBody(x, y, z));
      const int outlet = FanX + 1;
      // The fan never slows a tailwind (FanService.WithTailwind): its outlet is pinned at the larger of its own
      // speed and the weather's wind along it.
      FanJet Jet(int levels, float speed, float wind, float angle) {
        var j = FanJet.Axis(outlet, FanY, 2, 1, 0, 15, Math.Max(speed, (float) Math.Round(wind * Math.Cos(angle) * 20) / 20));
        j.Levels = levels;
        return j;
      }
      foreach (var (name, wind, angle) in new[] {
          ("tailwind 1.0 (6 m/s)", 1f, 0f), ("headwind 1.0 (6 m/s)", 1f, (float) Math.PI),
          ("crosswind 1.0 (6 m/s)", 1f, (float) Math.PI / 2), ("headwind 2.0 (12 m/s)", 2f, (float) Math.PI) }) {
        var runs = new[] {
            ("before", Run(Long(), 1500, wind, angle, Jet(2, 2.5f, wind, angle))),
            ("now", Run(Long(), 1500, wind, angle, Jet(1, 3.5f, wind, angle))) };
        _out.WriteLine($"--- {name}: speed along the jet axis on the head level (what the wind alone gives there: "
                       + $"{Vx(runs[0].Item2, outlet + 70, FanY, 2):F2})");
        foreach (var (label, air) in runs) {
          var ambient = Vx(air, outlet + 70, FanY, 2);
          var row = string.Join("  ", new[] { 0, 5, 10, 15, 20, 25, 30, 40 }
              .Select(d => $"{d}:{Vx(air, outlet + d, FanY, 2):F2}"));
          var gain = 0;
          for (var d = 0; d < 70; d++) {
            if (Vx(air, outlet + d, FanY, 2) - ambient >= 0.5f) {
              gain = d;
            }
          }
          _out.WriteLine($"{label,7}: {row}   -> 3 m/s above the wind's until {gain} tiles");
        }
      }
    }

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
    public void Exhaust_BlowsOutOfASolidBuilding() {
      // A steam engine: a solid 3x3x3 box, its exhaust out of its +x side at its top level and above the roof.
      const int x0 = 10, y0 = 14;
      var g = Grid(60, 30, 8, (x, y, z) => Ground(x, y, z) || (x >= x0 && x <= x0 + 2 && y >= y0 && y <= y0 + 2 && z is >= 1 and <= 3));
      var exhaust = new FanJet {
          Ox = x0 + 3, Oy = y0 + 1.5f, Cz = 4, Levels = 2, Dx = 1, Dy = 0, Width = 3, Length = 6, Speed = 1f,
          NormalX = 1, NormalY = 0, Depth = 3,
      };
      var a = Run(g, fans: new[] { exhaust });
      var still = Run(g, fans: Array.Empty<FanJet>());
      var rotor = g.Index(x0 + 6, y0 + 1, 3);
      _out.WriteLine($"behind the engine: {HorizontalSpeed(a, rotor):F2} with the exhaust, {HorizontalSpeed(still, rotor):F2} without");
      Assert.True(HorizontalSpeed(a, rotor) > HorizontalSpeed(still, rotor) + 0.2f, "the exhaust moves the air behind it");
    }

    [Fact]
    public void Scrubber_DrawsAirInAtOpenSidesAndOutOfTheRoof() {
      var g = Grid(20, 20, 8, (x, y, z) => z == 0);
      var s = new ScrubberDraw { Cx = 10, Cy = 10, Z0 = 2, Z1 = 2, Speed = 0.8f };
      var pins = new List<FacePin>();
      ScrubberPins.Add(g, new[] { s }, pins);
      Assert.Equal(5, pins.Count);  // 4 sides, and the roof
      Assert.Equal(3.2f, pins.Find(p => p.Axis == 2u).Flow, 3);

      // A wall on one side: that side draws nothing, and the roof's flow follows.
      var walled = Grid(20, 20, 8, (x, y, z) => z == 0 || x == 9 && z == 2);
      pins.Clear();
      ScrubberPins.Add(walled, new[] { s }, pins);
      Assert.Equal(4, pins.Count);
      Assert.Equal(2.4f, pins.Find(p => p.Axis == 2u).Flow, 3);

      // A blocked roof stops it altogether; so does a scrubber with no open side.
      var roofed = Grid(20, 20, 8, (x, y, z) => z == 0 || z == 3);
      pins.Clear();
      ScrubberPins.Add(roofed, new[] { s }, pins);
      Assert.Empty(pins);
    }

    [Fact]
    public void Scrubber_BlowsAnUpdraftAbove() {
      var g = Grid(30, 30, 12, (x, y, z) => z == 0);
      var pins = new List<FacePin>();
      ScrubberPins.Add(g, new[] { new ScrubberDraw { Cx = 15, Cy = 15, Z0 = 2, Z1 = 2, Speed = 0.8f } }, pins);
      var p = AirFlowParams.Default;
      p.ReferenceScale = 0f;
      var air = new AirFlowSimulation(g, p);
      air.SetReference((_, _, _) => 1f, 0f, parallel: false);
      air.ResetToReference();
      air.SetPins(pins);
      for (var k = 0; k < 800; k++) {
        air.Step(parallel: false);
      }
      air.Velocity(15, 15, 5, out _, out _, out var up);
      air.Velocity(12, 15, 2, out var inward, out _, out _);
      _out.WriteLine($"3 cells above: {up:F2} up; 3 cells to the left at the intake level: {inward:F2} toward it");
      Assert.True(up > 0.5f, $"up {up:F2}");
      Assert.True(inward > 0f, $"inward {inward:F2}");
    }

    [Fact]
    public void UpJet_BlowsAirUpOutOfARoof() {
      // A 5 x 5 x 4 block on the ground (a wind tunnel); the jet leaves its roof over the 3 x 3 inside its rim.
      var g = Grid(40, 40, 16, (x, y, z) => z == 0 || x is >= 10 and <= 14 && y is >= 10 and <= 14 && z <= 4);
      var pins = new List<FacePin>();
      UpJetPins.Add(g, new[] { new UpJet { X0 = 11, Y0 = 11, X1 = 13, Y1 = 13, Face = 5, Speed = 2.5f } }, pins);
      Assert.Equal(9, pins.Count);
      var p = AirFlowParams.Default;
      p.ReferenceScale = 0f;
      var air = new AirFlowSimulation(g, p);
      air.SetReference((_, _, _) => 1f, 0f, parallel: false);
      air.ResetToReference();
      air.SetPins(pins);
      for (var k = 0; k < 800; k++) {
        air.Step(parallel: false);
      }
      air.Velocity(12, 12, 8, out _, out _, out var vz);
      _out.WriteLine($"3 cells above the roof: {vz:F2} up");
      Assert.True(vz > 0.5f, $"up {vz:F2}");
    }
  }
}
