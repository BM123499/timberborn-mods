using System;
using System.Threading.Tasks;

namespace BeaverBreeze.Core.AirFlow {
  /// <summary>Tunables of the smog transport.</summary>
  public struct SmogParams {

    /// <summary>Backtrace length per step per unit wind speed, in cells (semi-Lagrangian advection).</summary>
    public float Advection;

    /// <summary>
    /// Multiplier of the air flow's velocity: wind speed = WindScale * air. Live the air flow is already in
    /// average-wind units with the fans in it (WindScale = 1). Advection and SettlingInvCalm2 apply to that speed.
    /// </summary>
    public float WindScale;

    /// <summary>Fraction per step that each cell mixes with the mean of its open neighbours.</summary>
    public float Diffusion;

    /// <summary>Fraction lost per step (dilution, chemistry).</summary>
    public float Decay;

    /// <summary>
    /// Emission per step: sources add strength * SourceRate to their cell (capped at 1), so wind dilutes
    /// them and calm air lets smog build up. 0 = fixed level: sources hold their cell at least at strength.
    /// </summary>
    public float SourceRate;

    /// <summary>Downward drift in still air, in cells per step (0 = off).</summary>
    public float Settling;

    /// <summary>
    /// 1 / calm speed squared, in the air flow's velocity units: settling = Settling / (1 + speed^2 * this),
    /// so smog sinks in still or sheltered air and stays up in wind. 0 = same settling everywhere.
    /// </summary>
    public float SettlingInvCalm2;

    /// <summary>Weight of the cells above and below in the mixing (1 = same as sideways).</summary>
    public float VerticalMixing;

    /// <summary>
    /// Water cells (WaterEvaporation > 0): fraction per step of the gap to the cell's balance level
    /// (WaterTargets) closed by the water giving off smog, at evaporation factor 1 (scaled by the factor, at most 1).
    /// </summary>
    public float WaterEmit;

    /// <summary>
    /// Water cells: fraction per step of the smog above the balance level that the water takes in, in still air;
    /// like settling it is divided by 1 + speed^2 * SettlingInvCalm2 (smog settles into still water).
    /// </summary>
    public float WaterAbsorb;

    /// <summary>
    /// Plant cells (Sources &lt; 0: -source = plant cover, 0..1): fraction per step of their smog that the plants
    /// take in at full cover.
    /// </summary>
    public float PlantUptake;

    /// <summary>Fixed-level sources, no settling, even mixing (the original model).</summary>
    public static SmogParams Default => new() {
        Advection = 1f,
        WindScale = 1f,
        Diffusion = 0.08f,
        Decay = 0.015f,
        SourceRate = 0f,
        Settling = 0f,
        SettlingInvCalm2 = 0f,
        VerticalMixing = 1f,
    };

  }

  /// <summary>
  /// Smog concentration on the air-flow cells, carried by the wind = WindScale x air flow velocity:
  ///   c = backtrace(c) + diffusion * (weighted mean of open neighbours - c)
  ///       - fall(here) * c + fall(above) * c_above       (settling, from the previous state)
  ///   then * (1 - decay), then the water exchange (water cells: below their balance level T the water gives
  ///   off smog, c += min(1, evaporation * emit) * (T - c); above it the water takes it in, faster in still air,
  ///   c -= absorb * still * (c - T), still = 1 / (1 + speed^2 / calm^2)),
  ///   then sources: c = min(1, c + source * rate), or c = max(c, source) (fixed level); plant cells (source &lt; 0,
  ///   cover = -source) instead take in a share of their smog: c *= 1 - cover * plantUptake.
  /// fall = settling / (1 + speed^2 / calm^2): smog sinks in still or sheltered air into the open cell below;
  /// on the ground or a roof it stays (pools in the lowest layer until the wind or decay removes it).
  /// Solid and underwater cells hold no smog (WaterEvaporation < 0: smog neither mixes nor settles into them).
  /// Concentrations are comparable with water contamination (0..1).
  /// Reads the air flow while it may be stepping on another thread (velocities may mix two steps).
  /// </summary>
  public sealed class SmogSimulation {

    private const float Epsilon = 1e-3f;

    /// <summary>WaterEvaporation value of a cell below a water surface.</summary>
    public const float Underwater = -1f;

    public WindGrid Grid { get; }
    public AirFlowSimulation Air { get; }
    public SmogParams Params { get; set; }
    public int MaxParallelism { get; set; } = -1;

    /// <summary>
    /// Source strength per cell (0 = none); negative = a plant cell, -value = its plant cover (0..1), which takes
    /// in smog (SmogParams.PlantUptake). Set by the caller between steps.
    /// </summary>
    public float[] Sources { get; set; }

    /// <summary>Water cells: the smog level the water balances with (see SmogParams.WaterEmit).</summary>
    public float[] WaterTargets { get; set; }

    /// <summary>
    /// Water cells: evaporation factor (> 0; 0 = not a water cell). Negative = under water (Underwater): the smog
    /// treats the cell as solid (the air grid lets the air through below the water surface).
    /// </summary>
    public float[] WaterEvaporation { get; set; }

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
      WaterTargets = new float[Grid.CellCount];
      WaterEvaporation = new float[Grid.CellCount];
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
      var targets = WaterTargets ?? new float[_prev.Length];
      var evaporation = WaterEvaporation ?? new float[_prev.Length];
      if (parallel) {
        Parallel.For(0, _nz, new ParallelOptions { MaxDegreeOfParallelism = MaxParallelism },
                     cz => StepSlice(cz, p, sources, targets, evaporation));
      } else {
        for (var cz = 0; cz < _nz; cz++) {
          StepSlice(cz, p, sources, targets, evaporation);
        }
      }
    }

    private void StepSlice(int cz, SmogParams p, float[] sources, float[] targets, float[] evaporation) {
      int nx = _nx, ny = _ny, nz = _nz, layer = nx * ny;
      var prev = _prev;
      var next = _c;
      var air = Air;
      var keep = 1f - p.Decay;
      var scale = p.WindScale;
      for (var cy = 0; cy < ny; cy++) {
        for (var cx = 0; cx < nx; cx++) {
          var i = cx + nx * (cy + ny * cz);
          var source = sources[i];
          if (Blocked(air, evaporation, i)) {
            next[i] = 0f;
            continue;
          }
          var c = prev[i];
          // Open neighbours (solid or underwater cells and the map border reflect: they count as this cell).
          var xm = cx > 0 && !Blocked(air, evaporation, i - 1) ? prev[i - 1] : c;
          var xp = cx < nx - 1 && !Blocked(air, evaporation, i + 1) ? prev[i + 1] : c;
          var ym = cy > 0 && !Blocked(air, evaporation, i - nx) ? prev[i - nx] : c;
          var yp = cy < ny - 1 && !Blocked(air, evaporation, i + nx) ? prev[i + nx] : c;
          var zm = cz > 0 && !Blocked(air, evaporation, i - layer) ? prev[i - layer] : c;
          // Clean sky above the top layer; nothing falls from a solid cell above.
          var zp = cz < nz - 1 && !Blocked(air, evaporation, i + layer) ? prev[i + layer] : 0f;
          if (c < Epsilon && xm < Epsilon && xp < Epsilon && ym < Epsilon && yp < Epsilon && zm < Epsilon
              && zp < Epsilon) {
            // Nothing nearby: skip the (costly) backtrace.
            next[i] = Emit(Exchange(0f, targets[i], evaporation[i], 1f, p), source, p);
            continue;
          }
          air.Velocity(cx, cy, cz, out var vx, out var vy, out var vz);
          vx *= scale;
          vy *= scale;
          vz *= scale;
          var dt = p.Advection;
          var advected = SampleCells(prev, cx + 0.5f - Limit(dt * vx), cy + 0.5f - Limit(dt * vy),
                                     cz + 0.5f - Limit(dt * vz));
          var vm = p.VerticalMixing;
          var mixed = advected
                      + p.Diffusion * ((xm + xp + ym + yp + vm * (zm + zp)) / 6f - (4f + 2f * vm) / 6f * c);
          if (p.Settling > 0f) {
            if (cz > 0 && !Blocked(air, evaporation, i - layer)) {
              mixed -= Fall(vx, vy, vz, p) * c;  // sinks into the open cell below (on the ground or water it stays)
            }
            if (zp > 0f) {
              air.Velocity(cx, cy, cz + 1, out var ax, out var ay, out var az);
              ax *= scale;
              ay *= scale;
              az *= scale;
              mixed += Fall(ax, ay, az, p) * zp;
            }
          }
          var still = 1f / (1f + (vx * vx + vy * vy + vz * vz) * p.SettlingInvCalm2);
          next[i] = Emit(Exchange(mixed * keep, targets[i], evaporation[i], still, p), source, p);
        }
      }
    }

    /// <summary>Cells that hold no smog: solid in the air grid, or under water.</summary>
    private static bool Blocked(AirFlowSimulation air, float[] evaporation, int i) =>
        evaporation[i] < 0f || air.IsSolid(i);

    /// <summary>
    /// Water cells: the water gives off smog up to its balance level (faster where it evaporates faster) and
    /// takes in smog above it (`still`: 1 in still air, less in wind).
    /// </summary>
    private static float Exchange(float value, float target, float evaporation, float still, SmogParams p) {
      if (evaporation <= 0f) {
        return value;
      }
      if (value < target) {
        var rate = evaporation * p.WaterEmit;
        return value + (rate < 1f ? rate : 1f) * (target - value);
      }
      return value - p.WaterAbsorb * still * (value - target);
    }

    /// <summary>
    /// Sources: add source * rate (capped at 1), or hold at least source when rate is 0. Plant cells (source &lt; 0)
    /// take in a share of the smog instead.
    /// </summary>
    private static float Emit(float value, float source, SmogParams p) {
      if (source < 0f) {
        var keep = 1f + source * p.PlantUptake;
        return value > 0f && keep > 0f ? value * keep : 0f;
      }
      var rate = p.SourceRate;
      if (rate > 0f) {
        var v = (value > 0f ? value : 0f) + source * rate;
        return v < 1f ? v : 1f;
      }
      return value > source ? (value > 0f ? value : 0f) : source;
    }

    /// <summary>Fraction of a cell's smog that sinks into the cell below in one step.</summary>
    private static float Fall(float vx, float vy, float vz, SmogParams p) {
      var fall = p.Settling / (1f + (vx * vx + vy * vy + vz * vz) * p.SettlingInvCalm2);
      return fall < 1f ? fall : 1f;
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
