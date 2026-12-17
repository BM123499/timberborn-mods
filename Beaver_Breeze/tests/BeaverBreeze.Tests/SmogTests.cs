using System.Diagnostics;
using BeaverBreeze.Core;
using BeaverBreeze.Core.AirFlow;
using Xunit;
using Xunit.Abstractions;

namespace BeaverBreeze.Tests {
  public class SmogTests {

    [Fact]
    public void FastWindCarriesAnIsolatedPlumeTwoCells() {
      var grid = new WindGrid(9, 3, 3, 1, 1, 0);
      var air = new AirFlowSimulation(grid, AirFlowParams.PipeOnly);
      air.SetReference((_, _, _) => 2f, 0f, parallel: false);
      air.ResetToReference();
      var smog = new SmogSimulation(air, new SmogParams { Advection = 1f, WindScale = 1f });
      smog.Concentrations[grid.Index(2, 1, 2)] = 1f;

      smog.Step(parallel: false);

      Assert.Equal(1f, smog.Concentration(4, 1, 2), 5);
    }

    [Fact]
    public void FastDiagonalWindCarriesAnIsolatedPlume() {
      var grid = new WindGrid(9, 9, 3, 1, 1, 0);
      var air = new AirFlowSimulation(grid, AirFlowParams.PipeOnly);
      Array.Fill(air.FlowsX, 2f);
      Array.Fill(air.FlowsY, 2f);
      var smog = new SmogSimulation(air, new SmogParams { Advection = 1f, WindScale = 1f });
      smog.Concentrations[grid.Index(2, 2, 1)] = 1f;

      smog.Step(parallel: false);

      Assert.Equal(1f, smog.Concentration(4, 4, 1), 5);
    }

    [Fact]
    public void SolidRoofReflectsDiffusion() {
      var grid = new WindGrid(9, 3, 3, 1, 1, 0);
      for (var y = 0; y < 3; y++) {
        for (var x = 0; x < 9; x++) {
          grid.Solidity[grid.Index(x, y, 2)] = 255;
        }
      }
      var air = new AirFlowSimulation(grid, AirFlowParams.PipeOnly);
      air.SetReference((_, _, _) => 0f, 0f, parallel: false);
      air.ResetToReference();
      var smog = new SmogSimulation(air, new SmogParams { Diffusion = 0.08f, VerticalMixing = 1f });
      for (var i = 0; i < grid.CellCount; i++) {
        if (!air.IsSolid(i)) {
          smog.Concentrations[i] = 1f;
        }
      }

      smog.Step(parallel: false);

      Assert.Equal(1f, smog.Concentration(4, 1, 1), 5);
    }

    [Fact]
    public void SmogDriftUsesWorldTileDistanceOnCoarseGrids() {
      Assert.Equal(1f, SmogTuning.StepParams(1, cellSize: 1).Advection);
      Assert.Equal(0.25f, SmogTuning.StepParams(1, cellSize: 4).Advection);
      Assert.Equal(0.0625f, SmogTuning.StepParams(4, cellSize: 4).Advection);
    }

    [Fact]
    public void VerticalDriftStillMovesOneLayerOnCoarseHorizontalGrid() {
      var grid = new WindGrid(36, 12, 4, 4, 1, 0);
      var air = new AirFlowSimulation(grid, AirFlowParams.PipeOnly);
      Array.Fill(air.FlowsZ, 1f);
      var p = SmogTuning.StepParams(1, cellSize: 4, layerHeight: 1);
      p.Diffusion = p.Decay = p.Settling = 0f;
      var smog = new SmogSimulation(air, p);
      smog.Concentrations[grid.Index(4, 1, 1)] = 1f;

      smog.Step(parallel: false);

      Assert.Equal(1f, smog.Concentration(4, 1, 2), 5);
    }

    private readonly ITestOutputHelper _out;

    public SmogTests(ITestOutputHelper output) => _out = output;

    private sealed class FuncVoxels : IVoxelSource {
      private readonly Func<int, int, int, bool> _f;
      public FuncVoxels(Func<int, int, int, bool> f) => _f = f;
      public bool IsSolid(int x, int y, int z) => _f(x, y, z);
    }

    private static AirFlowSimulation Air(int nx, int ny, int nz, Func<int, int, int, bool> solid, float angle = 0f) {
      var g = new WindGrid(nx, ny, nz, 1, 1, 0);
      SolidityRasterizer.Rasterize(g, new FuncVoxels(solid), CellRegion.All(g));
      var air = new AirFlowSimulation(g, AirFlowParams.PipeOnly);
      air.SetReference((_, _, _) => 1f, angle, parallel: false);
      air.ResetToReference();
      air.Settle(parallel: false);
      return air;
    }

    /// <summary>Default smog whose sources fill their cell each step (source 1 holds it at 1).</summary>
    private static SmogParams Filling {
      get {
        var p = SmogParams.Default;
        p.SourceRate = 1f;
        return p;
      }
    }

    private static SmogSimulation Run(AirFlowSimulation air, int sx, int sy, int sz, int steps, float source = 1f) {
      var smog = new SmogSimulation(air, Filling);
      smog.Sources[air.Grid.Index(sx, sy, sz)] = source;
      for (var i = 0; i < steps; i++) {
        smog.Step(parallel: false);
      }
      return smog;
    }

    [Fact]
    public void Smog_BlowsDownwind() {
      var air = Air(60, 20, 8, (_, _, z) => z == 0);
      var smog = Run(air, 20, 10, 1, 200);
      var down = smog.Concentration(30, 10, 1);
      var up = smog.Concentration(10, 10, 1);
      var side = smog.Concentration(20, 18, 1);
      _out.WriteLine($"downwind {down:F3}, upwind {up:F3}, side {side:F3}");
      Assert.True(down > 0.1f, $"downwind {down}");
      Assert.True(down > 5 * up);
      Assert.True(down > side);
    }

    [Fact]
    public void Plants_TakeInSmog() {
      // A source upwind and a band of plant cells (x 25..34, levels 1-2) across the plume.
      var air = Air(60, 20, 8, (_, _, z) => z == 0);
      float Downwind(bool plants) {
        var p = Filling;
        p.PlantUptake = 0.04f;
        var smog = new SmogSimulation(air, p);
        var g = air.Grid;
        smog.Sources[g.Index(20, 10, 1)] = 1f;
        if (plants) {
          for (var x = 25; x < 35; x++) {
            for (var y = 0; y < 20; y++) {
              smog.Sources[g.Index(x, y, 1)] = -0.5f;
              smog.Sources[g.Index(x, y, 2)] = -1f;
            }
          }
        }
        for (var i = 0; i < 200; i++) {
          smog.Step(parallel: false);
        }
        return smog.Concentration(40, 10, 1);
      }
      var bare = Downwind(false);
      var forest = Downwind(true);
      _out.WriteLine($"downwind of the band: {bare:F3} without plants, {forest:F3} with");
      Assert.True(forest < 0.85f * bare, $"{forest} vs {bare}");
      Assert.True(forest > 0f);
    }

    [Fact]
    public void Smog_FollowsTheWindDirection() {
      var air = Air(40, 40, 8, (_, _, z) => z == 0, MathF.PI / 2);  // wind toward +y
      var smog = Run(air, 20, 10, 1, 200);
      Assert.True(smog.Concentration(20, 20, 1) > 5 * smog.Concentration(30, 10, 1));
    }

    [Fact]
    public void Smog_BlockedBySolidWall() {
      // A tall wall across the whole map downwind of the source: almost nothing gets behind it at ground level.
      var air = Air(50, 20, 10, (x, _, z) => z == 0 || (x == 25 && z <= 8));
      var smog = Run(air, 20, 10, 1, 300);
      var before = smog.Concentration(23, 10, 1);
      var behind = smog.Concentration(27, 10, 1);
      _out.WriteLine($"before wall {before:F3}, behind {behind:F3}");
      Assert.Equal(0f, smog.Concentration(25, 10, 1));
      Assert.True(behind < 0.5f * before);
    }

    [Theory]
    [InlineData(2, 1f)]  // the processor's default smog steps
    [InlineData(1, 1f)]
    [InlineData(2, 4f)]  // fastest drift setting
    public void Smog_DoesNotCrossAThinWall_WhenAJetOutsidePullsAwayFromIt(int substeps, float speed) {
      // A sealed room with 1-cell walls and a roof, smog inside; a fan on the outside of one wall blows away
      // from it, so the air just outside looks back further than the wall is thick.
      static bool Shell(int x, int y, int z) =>
          x is >= 15 and <= 25 && y is >= 15 and <= 25 && z <= 3 && (x is 15 or 25 || y is 15 or 25 || z == 3);
      static bool Inside(int x, int y, int z) => x is > 15 and < 25 && y is > 15 and < 25 && z < 3;
      var g = new WindGrid(48, 48, 10, 1, 1, 0);
      SolidityRasterizer.Rasterize(g, new FuncVoxels(Shell), CellRegion.All(g));
      var air = new AirFlowSimulation(g, AirFlowParams.Default);
      air.SetReference((_, _, _) => 0f, 0f, parallel: false);
      air.ResetToReference();
      air.SetPins(FanPins.Build(g, new[] { new FanJet {
          Ox = 26f, Oy = 20f, Cz = 1, Dx = 1f, Speed = 2.5f, Width = 2, Depth = 1, Levels = 2 } }));
      for (var i = 0; i < 300; i++) {
        air.Step();
      }
      var smog = new SmogSimulation(air, SmogTuning.StepParams(substeps, speed));
      smog.Sources[g.Index(24, 20, 0)] = 1f;
      smog.Sources[g.Index(24, 20, 1)] = 1f;
      for (var i = 0; i < 200 * substeps; i++) {
        smog.Step();
      }
      var outside = 0f;
      for (var z = 0; z < 10; z++) {
        for (var y = 0; y < 48; y++) {
          for (var x = 0; x < 48; x++) {
            if (!Inside(x, y, z) && !Shell(x, y, z)) {
              outside = Math.Max(outside, smog.Concentration(x, y, z));
            }
          }
        }
      }
      _out.WriteLine($"inside {smog.Concentration(24, 20, 1):F3}, outside peak {outside:F4}");
      Assert.True(smog.Concentration(24, 20, 1) > 0.5f);
      Assert.Equal(0f, outside);
    }

    [Fact]
    public void Smog_DecaysWithoutSource() {
      var air = Air(40, 20, 8, (_, _, z) => z == 0);
      var smog = Run(air, 10, 10, 1, 100);
      float Total() {
        var sum = 0f;
        for (var z = 0; z < 8; z++) {
          for (var y = 0; y < 20; y++) {
            for (var x = 0; x < 40; x++) {
              sum += smog.Concentration(x, y, z);
            }
          }
        }
        return sum;
      }
      var before = Total();
      Array.Clear(smog.Sources, 0, smog.Sources.Length);
      for (var i = 0; i < 300; i++) {
        smog.Step(parallel: false);
      }
      var after = Total();
      _out.WriteLine($"total before {before:F2}, after {after:F4}");
      Assert.True(after < 0.05f * before);
    }

    private static SmogSimulation RunWith(AirFlowSimulation air, SmogParams p, int sx, int sy, int sz, int steps) {
      var smog = new SmogSimulation(air, p);
      smog.Sources[air.Grid.Index(sx, sy, sz)] = 1f;
      for (var i = 0; i < steps; i++) {
        smog.Step(parallel: false);
      }
      return smog;
    }

    private static SmogParams Emitting(float advection) {
      var p = SmogParams.Default;
      p.Advection = advection;
      p.SourceRate = 0.1f;
      return p;
    }

    [Fact]
    public void Smog_EmissionBuildsUpInCalmAir() {
      var air = Air(60, 20, 8, (_, _, z) => z == 0);
      var calm = RunWith(air, Emitting(0.1f), 20, 10, 1, 400).Concentration(21, 10, 1);
      var windy = RunWith(air, Emitting(1f), 20, 10, 1, 400).Concentration(21, 10, 1);
      _out.WriteLine($"next to the source: calm {calm:F3}, windy {windy:F3}");
      Assert.True(calm > 2 * windy);
      Assert.True(calm <= 1f);
    }

    [Fact]
    public void Smog_SettlesInStillAir() {
      // A source high up: with settling, more smog reaches the ground layer downwind.
      var air = Air(60, 20, 12, (_, _, z) => z == 0);
      var p = Emitting(1f);
      p.SourceRate = 1f;
      var none = RunWith(air, p, 10, 10, 6, 300).Concentration(30, 10, 1);
      p.Settling = 0.3f;
      var still = RunWith(air, p, 10, 10, 6, 300).Concentration(30, 10, 1);
      p.SettlingInvCalm2 = 1f / (0.1f * 0.1f);  // free stream (speed 1) is 10x the calm speed
      var windy = RunWith(air, p, 10, 10, 6, 300).Concentration(30, 10, 1);
      _out.WriteLine($"ground downwind: no settling {none:F4}, still air {still:F4}, windy {windy:F4}");
      Assert.True(still > 3 * none + 1e-3f);
      Assert.True(windy < 0.5f * still);
    }

    [Fact]
    public void Smog_SettlingPoolsOnTheGround() {
      // Settling moves smog down without losing any: it collects in the lowest layer.
      var air = Air(40, 20, 8, (_, _, z) => z == 0);
      var p = Emitting(1f);
      var smog = RunWith(air, p, 10, 10, 3, 100);
      Array.Clear(smog.Sources, 0, smog.Sources.Length);
      float Layer(int z) {
        var sum = 0f;
        for (var y = 0; y < 20; y++) for (var x = 0; x < 40; x++) sum += smog.Concentration(x, y, z);
        return sum;
      }
      float Total() {
        var sum = 0f;
        for (var z = 0; z < 8; z++) sum += Layer(z);
        return sum;
      }
      p.Settling = 0.3f;
      p.Decay = 0f;
      p.Diffusion = 0f;
      p.Advection = 0f;  // settling alone
      smog.Params = p;
      var before = Total();
      var groundBefore = Layer(1);
      for (var i = 0; i < 50; i++) {
        smog.Step(parallel: false);
      }
      var after = Total();
      _out.WriteLine($"total {before:F3} -> {after:F3}, ground layer {groundBefore:F3} -> {Layer(1):F3}");
      Assert.True(Math.Abs(after - before) < 0.03f * before);  // only traces below the epsilon are dropped
      Assert.True(Layer(1) > 0.9f * after);
    }

    [Fact]
    public void Smog_StaysOutOfUnderwaterCells() {
      // A pond in a pit (floor z 1, surface at z 3): in still air the smog settles onto the water surface cells and
      // not into the pit below them, which the air grid leaves open.
      bool Pit(int x, int y) => x >= 10 && x < 20 && y >= 5 && y < 15;
      var air = Air(30, 20, 10, (x, y, z) => z == 0 || z <= 2 && !Pit(x, y));
      var p = Emitting(1f);
      p.WindScale = 0f;  // still air
      p.Settling = 0.3f;
      float RunPond(bool underwater, out float surface) {
        var smog = new SmogSimulation(air, p);
        smog.Sources[air.Grid.Index(15, 10, 6)] = 1f;
        for (var y = 5; y < 15; y++) {
          for (var x = 10; x < 20; x++) {
            smog.WaterEvaporation[air.Grid.Index(x, y, 3)] = 1f;  // clean water: takes smog in
            if (underwater) {
              smog.WaterEvaporation[air.Grid.Index(x, y, 1)] = SmogSimulation.Underwater;
              smog.WaterEvaporation[air.Grid.Index(x, y, 2)] = SmogSimulation.Underwater;
            }
          }
        }
        for (var i = 0; i < 300; i++) {
          smog.Step(parallel: false);
        }
        surface = smog.Concentration(15, 10, 3);
        return smog.Concentration(15, 10, 1) + smog.Concentration(15, 10, 2);
      }
      var open = RunPond(false, out var openSurface);
      var blocked = RunPond(true, out var blockedSurface);
      _out.WriteLine($"pit below the water: open {open:F4} (surface {openSurface:F4}), "
                     + $"under water {blocked:F4} (surface {blockedSurface:F4})");
      Assert.True(open > 0.01f);
      Assert.Equal(0f, blocked);
      Assert.True(blockedSurface > openSurface);
    }

    [Fact]
    public void Smog_WeakVerticalMixingKeepsItLow() {
      var air = Air(60, 20, 10, (_, _, z) => z == 0);
      var p = Emitting(1f);
      p.SourceRate = 1f;
      var even = RunWith(air, p, 20, 10, 1, 300);
      p.VerticalMixing = 0.1f;
      var low = RunWith(air, p, 20, 10, 1, 300);
      float Ratio(SmogSimulation s) => s.Concentration(28, 10, 3) / Math.Max(1e-6f, s.Concentration(28, 10, 1));
      _out.WriteLine($"level 4 / level 1 downwind: even {Ratio(even):F3}, weak vertical {Ratio(low):F3}");
      Assert.True(Ratio(low) < Ratio(even));
    }

    [Fact]
    public void StepCost_FullMap() {
      var g = new WindGrid(256, 256, 23, 1, 1, 0);
      SolidityRasterizer.Rasterize(g, new FuncVoxels((x, y, z) => z < 4 + (int) (6 * (1 + Math.Sin(x * 0.05) * Math.Cos(y * 0.07)))),
                                   CellRegion.All(g));
      var air = new AirFlowSimulation(g, AirFlowParams.PipeOnly);
      air.SetReference((_, _, _) => 1f, 0.3f);
      air.ResetToReference();
      var smog = new SmogSimulation(air, Filling);
      for (var i = 0; i < 40; i++) {
        smog.Sources[g.Index(20 + 5 * i, 30 + 4 * i, 16)] = 1f;
      }
      for (var i = 0; i < 100; i++) {
        smog.Step();
      }
      var sw = Stopwatch.StartNew();
      for (var i = 0; i < 20; i++) {
        smog.Step();
      }
      _out.WriteLine($"256x256x23 smog step (40 sources, 100 steps in): {sw.Elapsed.TotalMilliseconds / 20:F1} ms parallel");
    }

  }
}
