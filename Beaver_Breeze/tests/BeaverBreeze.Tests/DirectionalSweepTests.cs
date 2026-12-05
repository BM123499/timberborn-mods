using System.Diagnostics;
using BeaverBreeze.Core;
using Xunit;
using Xunit.Abstractions;

namespace BeaverBreeze.Tests {
  public class DirectionalSweepTests {

    private readonly ITestOutputHelper _out;

    public DirectionalSweepTests(ITestOutputHelper output) => _out = output;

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

    private static float At(WindGrid g, byte[] f, int x, int y, int z) => f[g.Index(x, y, z)] / 255f;

    private static byte[] Sweep(WindGrid g, float fx, float fy, int skyZ) {
      var output = new byte[g.CellCount];
      DirectionalSweep.Run(g, fx, fy, skyZ, SweepParams.Default, output);
      return output;
    }

    [Fact]
    public void Compute_ReusingAnOldField_GivesTheSameWindWithoutNewArrays() {
      var before = Build(30, 20, 10, (x, _, z) => z == 0 || (x == 12 && z < 5));
      var after = Build(30, 20, 10, (x, y, z) => z == 0 || (x == 18 && y < 12 && z < 6));
      var old = WindField.Compute(before, 8, SweepParams.Default, parallel: false);
      var oldArrays = (byte[][]) old.Fields.Clone();
      var snapshot = old.Grid;
      snapshot.CopyFrom(after);
      var reused = WindField.Compute(snapshot, 8, SweepParams.Default, parallel: false, recycle: old);
      var fresh = WindField.Compute(after, 8, SweepParams.Default, parallel: false);
      for (var k = 0; k < WindField.DirectionCount; k++) {
        Assert.Same(oldArrays[k], reused.Fields[k]);
        Assert.Equal(fresh.Fields[k], reused.Fields[k]);
      }
      Assert.Equal(after.Solidity, snapshot.Solidity);
      Assert.False(before.SameShape(new WindGrid(30, 20, 11, 1, 1, 0)));
    }

    [Fact]
    public void FlatGround_WindIncreasesWithHeight_AndIsUniformAcrossWind() {
      var g = Build(40, 20, 12, (_, _, z) => z == 0);
      var f = Sweep(g, 1, 0, 8);
      Assert.Equal(0f, At(g, f, 20, 10, 0)); // ground is solid
      for (var z = 1; z < 11; z++) {
        Assert.True(At(g, f, 30, 10, z + 1) >= At(g, f, 30, 10, z) - 0.01f, $"z={z}");
      }
      Assert.Equal(At(g, f, 30, 3, 5), At(g, f, 30, 16, 5), 2);
      // Rotor-ish height over open ground keeps most of the free-stream wind.
      var profile = DirectionalSweep.Profile(g, 8, SweepParams.Default.BaseFraction);
      Assert.True(At(g, f, 30, 10, 4) > 0.75f * profile[4], $"{At(g, f, 30, 10, 4)} vs T={profile[4]}");
    }

    [Fact]
    public void Wall_CastsShelterThatRecoversDownwind() {
      // Ground at z=0, wall at x=10 up to z=5, full width.
      var g = Build(60, 8, 14, (x, _, z) => z == 0 || (x == 10 && z <= 5));
      var f = Sweep(g, 1, 0, 9);
      var open = Build(60, 8, 14, (_, _, z) => z == 0);
      var fo = Sweep(open, 1, 0, 9);

      Assert.Equal(0f, At(g, f, 10, 4, 3));
      var lee = At(g, f, 11, 4, 2);
      Assert.True(lee < 0.5f * At(open, fo, 11, 4, 2), $"lee {lee}");
      // Recovers monotonically downwind and gets close to open-field values far away.
      var last = lee;
      for (var x = 12; x < 59; x += 4) {
        var v = At(g, f, x, 4, 2);
        Assert.True(v >= last - 0.01f, $"x={x}: {v} < {last}");
        last = v;
      }
      Assert.True(last > 0.9f * At(open, fo, 58, 4, 2), $"far {last}");
      // Upwind side unaffected.
      Assert.Equal(At(open, fo, 5, 4, 2), At(g, f, 5, 4, 2), 2);
    }

    [Fact]
    public void ShelterIsOnDownwindSide_ForReversedWind() {
      var g = Build(40, 6, 10, (x, _, z) => z == 0 || (x == 20 && z <= 4));
      var east = Sweep(g, 1, 0, 7);
      var west = Sweep(g, -1, 0, 7);
      Assert.True(At(g, east, 22, 3, 2) < At(g, east, 18, 3, 2));
      Assert.True(At(g, west, 18, 3, 2) < At(g, west, 22, 3, 2));
    }

    [Fact]
    public void Rotation90_MatchesTransposedGrid() {
      bool Solid(int a, int b, int z) => z == 0 || (a is >= 8 and <= 10 && b is >= 5 and <= 12 && z <= 3);
      var g = Build(24, 24, 8, (x, y, z) => Solid(x, y, z));
      var t = Build(24, 24, 8, (x, y, z) => Solid(y, x, z));
      var fx = Sweep(g, 1, 0, 6);
      var fy = Sweep(t, 0, 1, 6);
      for (var x = 0; x < 24; x++) {
        for (var y = 0; y < 24; y++) {
          for (var z = 0; z < 8; z++) {
            Assert.Equal(fx[g.Index(x, y, z)], fy[t.Index(y, x, z)]);
          }
        }
      }
    }

    [Fact]
    public void Sample_IsContinuousAcrossDirectionBins() {
      var g = Build(32, 32, 10, (x, y, z) => z == 0 || (x is >= 14 and <= 16 && y is >= 14 and <= 16 && z <= 5));
      var field = WindField.Compute(g, 7, SweepParams.Default, parallel: false);
      var bin = MathF.PI * 2 / WindField.DirectionCount;
      for (var k = 0; k < WindField.DirectionCount; k++) {
        var a = k * bin;
        var below = field.Sample(20.5f, 17.5f, 3.5f, a - 1e-3f);
        var exact = field.Sample(20.5f, 17.5f, 3.5f, a);
        var above = field.Sample(20.5f, 17.5f, 3.5f, a + 1e-3f);
        Assert.Equal(exact, below, 2);
        Assert.Equal(exact, above, 2);
      }
    }

    [Fact]
    public void Sample_IgnoresSolidNeighbours() {
      var g = Build(16, 16, 8, (_, _, z) => z <= 2);
      var field = WindField.Compute(g, 6, SweepParams.Default, parallel: false);
      // Sampling exactly between ground (solid) and first air layer must not be halved by the ground.
      var onSurface = field.Sample(8.5f, 8.5f, 3.0f, 0f);
      var airCell = field.Sample(8.5f, 8.5f, 3.5f, 0f);
      Assert.Equal(airCell, onSurface, 2);
    }

    [Fact]
    public void Performance_FullMap16Directions() {
      // Roughly the test map: 256 x 256 x 23, hilly terrain.
      var g = Build(256, 256, 23, (x, y, z) => z < 4 + (int) (6 * (1 + Math.Sin(x * 0.05) * Math.Cos(y * 0.07))));
      var field = WindField.Compute(g, 19, SweepParams.Default);
      var sw = Stopwatch.StartNew();
      var acc = 0f;
      for (var i = 0; i < 100_000; i++) {
        acc += field.Sample(i % 256 + 0.5f, i / 256 % 256 + 0.5f, 14.5f, i * 0.001f);
      }
      _out.WriteLine($"16 directions: {field.ComputeMs:F0} ms; 100k samples: {sw.Elapsed.TotalMilliseconds:F1} ms ({acc:F0})");
      Assert.True(field.ComputeMs < 10_000);
    }

  }
}
