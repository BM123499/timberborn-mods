using System.Diagnostics;
using BeaverBreeze.Core.Lbm;
using Xunit;
using Xunit.Abstractions;

namespace BeaverBreeze.Tests {
  public class LbmDomainTests {

    private readonly ITestOutputHelper _out;

    public LbmDomainTests(ITestOutputHelper output) => _out = output;

    private static LbmDomain.VelocityAt Uniform(float u) =>
        (int _, int _, int _, out float ux, out float uy, out float uz) => {
          ux = u;
          uy = 0f;
          uz = 0f;
        };

    private static LbmDomain Box(int nx, int ny, int nz, Func<int, int, int, bool> wall, float u = 0.08f) {
      var p = LbmParams.Default;
      p.FreeStreamSpeed = u;
      var d = new LbmDomain(nx, ny, nz, p);
      for (var z = 0; z < nz; z++) {
        for (var y = 0; y < ny; y++) {
          for (var x = 0; x < nx; x++) {
            if (wall(x, y, z)) {
              d.SetWall(x, y, z);
            }
          }
        }
      }
      d.SetupBoundaries(Uniform(u));
      d.Initialize(Uniform(u));
      return d;
    }

    [Fact]
    public void Lattice_IsConsistent() {
      float sw = 0;
      for (var i = 0; i < D3Q19.Q; i++) {
        sw += D3Q19.W[i];
        Assert.Equal(-D3Q19.Cx[i], D3Q19.Cx[D3Q19.Opposite[i]]);
        Assert.Equal(-D3Q19.Cz[i], D3Q19.Cz[D3Q19.Opposite[i]]);
      }
      Assert.Equal(1f, sw, 5);
      // Equilibrium reproduces density and momentum.
      float rho = 0, mx = 0;
      for (var i = 0; i < D3Q19.Q; i++) {
        var feq = D3Q19.Equilibrium(i, 1.1f, 0.05f, 0.02f, -0.01f);
        rho += feq;
        mx += D3Q19.Cx[i] * feq;
      }
      Assert.Equal(1.1f, rho, 4);
      Assert.Equal(1.1f * 0.05f, mx, 4);
    }

    [Fact]
    public void UniformFlow_StaysUniformAndStable() {
      var d = Box(24, 12, 10, (_, _, _) => false);
      d.Run(1f, 0.5f, parallel: false);
      Assert.False(d.HasNaN());
      // Away from the ground (bottom wall) the flow stays close to the free stream.
      Assert.Equal(0.08f, d.AverageSpeed(12, 6, 8), 2);
      d.Macroscopic(12, 6, 8, out var rho, out _, out _, out _);
      Assert.Equal(1f, rho, 1);
    }

    [Fact]
    public void Obstacle_CastsWake_AndFlowGoesAroundAndOver() {
      // Ground + a wall block across part of the width.
      const int nx = 64, ny = 24, nz = 16;
      var d = Box(nx, ny, nz, (x, y, z) => z == 0 || (x is >= 16 and <= 17 && y is >= 6 and <= 17 && z <= 6));
      d.Run(1.5f, 1f, parallel: true);
      Assert.False(d.HasNaN());
      var upstream = d.AverageSpeed(6, 12, 4);
      var wake = d.AverageSpeed(22, 12, 4);
      var side = d.AverageSpeed(17, 2, 4);
      var over = d.AverageSpeed(17, 12, 9);
      _out.WriteLine($"upstream {upstream:F4}, wake {wake:F4}, beside {side:F4}, over {over:F4}");
      Assert.True(wake < 0.6f * upstream, "wake should be sheltered");
      Assert.True(side > 0.9f * upstream, "flow goes around the side");
      Assert.True(over > upstream, "flow accelerates over the top");
    }

    [Fact]
    public void Gap_AcceleratesFlow() {
      // Two wall blocks leave a 4-cell gap in the middle.
      const int nx = 48, ny = 32, nz = 12;
      bool Wall(int x, int y, int z) => z == 0 || (x is >= 14 and <= 16 && (y < 14 || y > 17) && z <= 9);
      var d = Box(nx, ny, nz, Wall);
      d.Run(1.5f, 1f, parallel: true);
      Assert.False(d.HasNaN());
      var upstream = d.AverageSpeed(4, 15, 5);
      var gap = d.AverageSpeed(15, 15, 5);
      _out.WriteLine($"upstream {upstream:F4}, gap {gap:F4}");
      Assert.True(gap > 1.1f * upstream, "wind should speed up through the gap");
    }

    [Fact]
    public void PorousCell_SlowsFlowLessThanWall() {
      const int nx = 48, ny = 16, nz = 12;
      var p = LbmParams.Default;
      var porous = new LbmDomain(nx, ny, nz, p);
      var solid = Box(nx, ny, nz, (x, _, z) => z == 0 || (x == 12 && z <= 5));
      for (var y = 0; y < ny; y++) {
        for (var x = 0; x < nx; x++) {
          porous.SetWall(x, y, 0);
        }
        for (var z = 1; z <= 5; z++) {
          porous.SetDrag(12, y, z, 0.3f);
        }
      }
      porous.SetupBoundaries(Uniform(0.08f));
      porous.Initialize(Uniform(0.08f));
      porous.Run(1.5f, 1f, parallel: true);
      solid.Run(1.5f, 1f, parallel: true);
      var free = porous.AverageSpeed(4, 8, 3);
      var behindPorous = porous.AverageSpeed(16, 8, 3);
      var behindWall = solid.AverageSpeed(16, 8, 3);
      _out.WriteLine($"free {free:F4}, behind porous {behindPorous:F4}, behind wall {behindWall:F4}");
      Assert.True(behindPorous < free);
      Assert.True(behindPorous > behindWall);
    }

    [Fact]
    public void UnrolledKernel_MatchesReference() {
      bool Wall(int x, int y, int z) => z == 0 || (x is >= 8 and <= 9 && y is >= 4 and <= 10 && z <= 4);
      var fast = Box(24, 16, 10, Wall);
      var reference = Box(24, 16, 10, Wall);
      reference.UseReferenceKernel = true;
      foreach (var d in new[] { fast, reference }) {
        d.SetDrag(14, 8, 2, 0.3f);
        for (var s = 0; s < 60; s++) {
          d.Step(s >= 30, parallel: false);
        }
      }
      for (var z = 1; z < 10; z++) {
        for (var y = 0; y < 16; y++) {
          for (var x = 0; x < 24; x++) {
            var expected = reference.AverageSpeed(x, y, z);
            Assert.True(Math.Abs(expected - fast.AverageSpeed(x, y, z)) <= 1e-4f * Math.Max(expected, 1e-3f),
                        $"({x},{y},{z}): {expected} vs {fast.AverageSpeed(x, y, z)}");
          }
        }
      }
    }

    [Fact]
    public void Throughput() {
      var d = Box(64, 64, 24, (_, _, z) => z == 0);
      var sw = Stopwatch.StartNew();
      for (var s = 0; s < 50; s++) {
        d.Step(false, parallel: false);
      }
      var single = 64.0 * 64 * 24 * 50 / sw.Elapsed.TotalSeconds / 1e6;
      sw.Restart();
      for (var s = 0; s < 50; s++) {
        d.Step(false, parallel: true);
      }
      var multi = 64.0 * 64 * 24 * 50 / sw.Elapsed.TotalSeconds / 1e6;
      _out.WriteLine($"MLUPS single-thread {single:F1}, parallel {multi:F1}, cores {Environment.ProcessorCount}");
      Assert.False(d.HasNaN());
    }

  }
}
