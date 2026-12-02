using System;
using System.Threading.Tasks;

namespace BeaverBreeze.Core.AirFlow {
  /// <summary>Tunables of the smog transport.</summary>
  public struct SmogParams {

    /// <summary>Backtrace length per step per unit wind speed, in cells (semi-Lagrangian advection).</summary>
    public float Advection;

    /// <summary>Fraction per step that each cell mixes with the mean of its open neighbours.</summary>
    public float Diffusion;

    /// <summary>Fraction lost per step (settling, dilution into the sky).</summary>
    public float Decay;

    public static SmogParams Default => new() {
        Advection = 1f,
        Diffusion = 0.08f,
        Decay = 0.015f,
    };

  }

  /// <summary>
  /// Smog concentration on the air-flow cells, carried by the air flow's velocity:
  ///   c = backtrace(c) + diffusion * (mean of open neighbours - c), then * (1 - decay),
  ///   then sources hold their cell at least at their strength (c = max(c, source)).
  /// Solid cells hold no smog. A source of 1 (fully contaminated badwater) keeps its cell at 1,
  /// so concentrations are directly comparable with water contamination.
  /// Reads the air flow while it may be stepping on another thread (velocities may mix two steps).
  /// </summary>
  public sealed class SmogSimulation {

    private const float Epsilon = 1e-3f;

    public WindGrid Grid { get; }
    public AirFlowSimulation Air { get; }
    public SmogParams Params { get; set; }
    public int MaxParallelism { get; set; } = -1;

    /// <summary>Source strength per cell (0 = none). Set by the caller between steps.</summary>
    public float[] Sources { get; set; }

    private readonly int _nx, _ny, _nz;
    private float[] _c, _prev;

    public SmogSimulation(AirFlowSimulation air, SmogParams p) {
      Air = air;
      Grid = air.Grid;
      Params = p;
      _nx = Grid.Nx;
      _ny = Grid.Ny;
      _nz = Grid.Nz;
      _c = new float[Grid.CellCount];
      _prev = new float[Grid.CellCount];
      Sources = new float[Grid.CellCount];
    }

    public float Concentration(int cx, int cy, int cz) => _c[Grid.Index(cx, cy, cz)];

    /// <summary>GPU backend hook: the concentration array (the GPU's readback is copied into it).</summary>
    internal float[] Concentrations => _c;

    public void Clear() => Array.Clear(_c, 0, _c.Length);

    public void Step(bool parallel = true) {
      // Swap: the new state is written into the old array while readers may still see the previous one.
      (_prev, _c) = (_c, _prev);
      var p = Params;
      var sources = Sources ?? new float[_prev.Length];
      if (parallel) {
        Parallel.For(0, _nz, new ParallelOptions { MaxDegreeOfParallelism = MaxParallelism },
                     cz => StepSlice(cz, p, sources));
      } else {
        for (var cz = 0; cz < _nz; cz++) {
          StepSlice(cz, p, sources);
        }
      }
    }

    private void StepSlice(int cz, SmogParams p, float[] sources) {
      int nx = _nx, ny = _ny, nz = _nz, layer = nx * ny;
      var prev = _prev;
      var next = _c;
      var air = Air;
      var keep = 1f - p.Decay;
      for (var cy = 0; cy < ny; cy++) {
        for (var cx = 0; cx < nx; cx++) {
          var i = cx + nx * (cy + ny * cz);
          var source = sources[i];
          if (air.IsSolid(i)) {
            next[i] = 0f;
            continue;
          }
          var c = prev[i];
          // Open neighbours (solid cells and the map border reflect: they count as this cell).
          var xm = cx > 0 && !air.IsSolid(i - 1) ? prev[i - 1] : c;
          var xp = cx < nx - 1 && !air.IsSolid(i + 1) ? prev[i + 1] : c;
          var ym = cy > 0 && !air.IsSolid(i - nx) ? prev[i - nx] : c;
          var yp = cy < ny - 1 && !air.IsSolid(i + nx) ? prev[i + nx] : c;
          var zm = cz > 0 && !air.IsSolid(i - layer) ? prev[i - layer] : c;
          var zp = cz < nz - 1 && !air.IsSolid(i + layer) ? prev[i + layer] : 0f;  // clean sky above
          if (c < Epsilon && xm < Epsilon && xp < Epsilon && ym < Epsilon && yp < Epsilon && zm < Epsilon
              && zp < Epsilon) {
            next[i] = source;  // nothing nearby: skip the (costly) backtrace
            continue;
          }
          air.Velocity(cx, cy, cz, out var vx, out var vy, out var vz);
          var dt = p.Advection;
          var advected = SampleCells(prev, cx + 0.5f - Limit(dt * vx), cy + 0.5f - Limit(dt * vy),
                                     cz + 0.5f - Limit(dt * vz));
          var mixed = advected + p.Diffusion * ((xm + xp + ym + yp + zm + zp) / 6f - c);
          var value = mixed * keep;
          next[i] = value > source ? (value > 0f ? value : 0f) : source;
        }
      }
    }

    /// <summary>Backtrace limit (2 cells): semi-Lagrangian is stable, this only bounds the error.</summary>
    private static float Limit(float d) => d < -2f ? -2f : d > 2f ? 2f : d;

    /// <summary>Trilinear sample of a cell array at cell-space coordinates (centres at i + 0.5), clamped.</summary>
    private float SampleCells(float[] values, float x, float y, float z) {
      int nx = _nx, ny = _ny, nz = _nz;
      float u = x - 0.5f, v = y - 0.5f, w = z - 0.5f;
      u = u < 0f ? 0f : u > nx - 1 ? nx - 1 : u;
      v = v < 0f ? 0f : v > ny - 1 ? ny - 1 : v;
      w = w < 0f ? 0f : w > nz - 1 ? nz - 1 : w;
      int x0 = (int) u, y0 = (int) v, z0 = (int) w;
      int x1 = x0 < nx - 1 ? x0 + 1 : x0, y1 = y0 < ny - 1 ? y0 + 1 : y0, z1 = z0 < nz - 1 ? z0 + 1 : z0;
      float tx = u - x0, ty = v - y0, tz = w - z0;
      int r00 = nx * (y0 + ny * z0), r10 = nx * (y1 + ny * z0), r01 = nx * (y0 + ny * z1), r11 = nx * (y1 + ny * z1);
      var a = values[r00 + x0] + tx * (values[r00 + x1] - values[r00 + x0]);
      var b = values[r10 + x0] + tx * (values[r10 + x1] - values[r10 + x0]);
      var c = values[r01 + x0] + tx * (values[r01 + x1] - values[r01 + x0]);
      var d = values[r11 + x0] + tx * (values[r11 + x1] - values[r11 + x0]);
      var e = a + ty * (b - a);
      var f = c + ty * (d - c);
      return e + tz * (f - e);
    }

    /// <summary>
    /// Smog at a grid-space point (voxel units, tile centre = x + 0.5), trilinear over cells.
    /// Safe to call while a step runs on another thread.
    /// </summary>
    public float Sample(float x, float y, float z) {
      var g = Grid;
      var value = SampleCells(_c, g.CellCoordX(x), g.CellCoordY(y), g.CellCoordZ(z));
      return value > 0f ? value : 0f;
    }

    /// <summary>Cell index containing a grid-space point (clamped).</summary>
    public int CellIndexAt(float x, float y, float z) {
      var g = Grid;
      int cx = (int) Math.Floor(g.CellCoordX(x)), cy = (int) Math.Floor(g.CellCoordY(y)),
          cz = (int) Math.Floor(g.CellCoordZ(z));
      cx = cx < 0 ? 0 : cx >= _nx ? _nx - 1 : cx;
      cy = cy < 0 ? 0 : cy >= _ny ? _ny - 1 : cy;
      cz = cz < 0 ? 0 : cz >= _nz ? _nz - 1 : cz;
      return g.Index(cx, cy, cz);
    }

  }
}
