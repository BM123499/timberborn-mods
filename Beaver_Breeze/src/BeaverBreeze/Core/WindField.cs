using System;
using System.Diagnostics;
using System.Threading.Tasks;

namespace BeaverBreeze.Core {
  /// <summary>
  /// Precomputed normalised wind for DirectionCount flow directions over one grid snapshot.
  /// Immutable after Compute(); safe to read from any thread.
  /// </summary>
  public sealed class WindField {

    public const int DirectionCount = 16;
    private const float TwoPi = (float) (Math.PI * 2);
    private const float BinAngle = TwoPi / DirectionCount;

    public WindGrid Grid { get; }
    public int SkyZ { get; }
    public SweepParams Params { get; }
    public double ComputeMs { get; private set; }

    /// <summary>Stored bytes map linearly to [0, ValueScale]: 1 for the sweep, more when wind can exceed free stream.</summary>
    public float ValueScale { get; private set; } = 1f;

    /// <summary>Fields[k] = wind (0..255 -> 0..ValueScale) for flow angle k * 360/16 degrees (0 = +x, 90 = +y).</summary>
    public byte[][] Fields { get; }

    private WindField(WindGrid grid, int skyZ, SweepParams p) {
      Grid = grid;
      SkyZ = skyZ;
      Params = p;
      Fields = new byte[DirectionCount][];
    }

    /// <summary>Wraps fields computed elsewhere (e.g. the air-flow model).</summary>
    public static WindField FromFields(WindGrid grid, int skyZ, SweepParams p, byte[][] fields,
                                       float valueScale, double computeMs) {
      var field = new WindField(grid, skyZ, p) { ValueScale = valueScale, ComputeMs = computeMs };
      for (var k = 0; k < DirectionCount; k++) {
        field.Fields[k] = fields[k];
      }
      return field;
    }

    /// <summary>Flow angle (radians) of direction bin k.</summary>
    public static float BinAngleOf(int k) => k * BinAngle;

    /// <param name="grid">A snapshot that must not change afterwards (see WindGrid.Clone).</param>
    public static WindField Compute(WindGrid grid, int skyZ, SweepParams p, bool parallel = true) {
      var sw = Stopwatch.StartNew();
      var field = new WindField(grid, skyZ, p);
      void One(int k) {
        var angle = k * BinAngle;
        var output = new byte[grid.CellCount];
        DirectionalSweep.Run(grid, (float) Math.Cos(angle), (float) Math.Sin(angle), skyZ, p, output);
        field.Fields[k] = output;
      }
      if (parallel) {
        Parallel.For(0, DirectionCount, One);
      } else {
        for (var k = 0; k < DirectionCount; k++) {
          One(k);
        }
      }
      field.ComputeMs = sw.Elapsed.TotalMilliseconds;
      return field;
    }

    /// <summary>Flow angle (radians, grid space) of a flow vector.</summary>
    public static float AngleOf(float flowX, float flowY) => (float) Math.Atan2(flowY, flowX);

    /// <summary>
    /// Normalised wind (0..1) at grid-space point (x, y, z) in voxel units
    /// (tile centre = x + 0.5), blending the two nearest direction bins.
    /// </summary>
    public float Sample(float x, float y, float z, float flowAngle) {
      if (z >= Grid.MapZ) {
        return 1f;
      }
      var a = flowAngle % TwoPi;
      if (a < 0) {
        a += TwoPi;
      }
      var f = a / BinAngle;
      var k0 = (int) Math.Floor(f) % DirectionCount;
      var k1 = (k0 + 1) % DirectionCount;
      var t = f - (float) Math.Floor(f);
      var v0 = Trilinear(Fields[k0], x, y, z);
      return t < 1e-4f ? v0 : v0 + (Trilinear(Fields[k1], x, y, z) - v0) * t;
    }

    /// <summary>Trilinear interpolation over non-solid cells only (solid cells don't drag the value down).</summary>
    public float Trilinear(byte[] field, float x, float y, float z) {
      var g = Grid;
      var u = g.CellCoordX(x) - 0.5f;
      var v = g.CellCoordY(y) - 0.5f;
      var w = g.CellCoordZ(z) - 0.5f;
      int x0 = (int) Math.Floor(u), y0 = (int) Math.Floor(v), z0 = (int) Math.Floor(w);
      float fx = u - x0, fy = v - y0, fz = w - z0;
      float sum = 0f, weightSum = 0f;
      for (var dz = 0; dz <= 1; dz++) {
        var cz = Clamp(z0 + dz, g.Nz - 1);
        var wz = dz == 0 ? 1f - fz : fz;
        for (var dy = 0; dy <= 1; dy++) {
          var cy = Clamp(y0 + dy, g.Ny - 1);
          var wyz = wz * (dy == 0 ? 1f - fy : fy);
          for (var dx = 0; dx <= 1; dx++) {
            var cx = Clamp(x0 + dx, g.Nx - 1);
            var weight = wyz * (dx == 0 ? 1f - fx : fx);
            if (weight <= 0f) {
              continue;
            }
            var index = g.Index(cx, cy, cz);
            if (g.Solidity[index] >= Params.SolidThreshold) {
              continue;
            }
            sum += weight * field[index];
            weightSum += weight;
          }
        }
      }
      return weightSum > 0f ? sum / weightSum / 255f * ValueScale : 0f;
    }

    private static int Clamp(int v, int max) => v < 0 ? 0 : v > max ? max : v;

  }
}
