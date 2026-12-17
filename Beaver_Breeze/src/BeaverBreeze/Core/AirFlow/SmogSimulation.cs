using System;
using System.Threading.Tasks;

namespace BeaverBreeze.Core.AirFlow {
  /// <summary>Tunables of the smog transport.</summary>
  public struct SmogParams {

    /// <summary>Backtrace length per step per unit wind speed, in cells (semi-Lagrangian advection).</summary>
    public float Advection;

    /// <summary>Ratio of horizontal to vertical cell height for the vertical backtrace.</summary>
    public float VerticalAdvectionScale;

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
    /// them and calm air lets smog build up.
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

    /// <summary>
    /// The per-tick base (SmogService scales it per step): mixing and decay, even mixing in every direction; no
    /// emission, settling or water and plant exchange until set.
    /// </summary>
    public static SmogParams Default => new() {
        Advection = 1f,
        VerticalAdvectionScale = 1f,
        WindScale = 1f,
        Diffusion = 0.08f,
        Decay = 0.015f,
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
  ///   then sources: c = min(1, c + source * rate); plant cells (source &lt; 0, cover = -source) instead take in a
  ///   share of their smog: c *= 1 - cover * plantUptake.
  /// fall = settling * still (at most 1): smog sinks in still or sheltered air into the open cell below;
  /// on the ground or a roof it stays (pools in the lowest layer until the wind or decay removes it).
  /// Solid and underwater cells hold no smog (WaterEvaporation < 0: smog neither mixes nor settles into them).
  /// Concentrations are comparable with water contamination (0..1).
  /// Reads the air flow while it may be stepping on another thread (velocities may mix two steps).
  /// The GPU version is SmogStep in AirFlow.compute.
  /// </summary>
  public sealed class SmogSimulation {

    private const float Epsilon = 1e-3f;

    /// <summary>WaterEvaporation value of a cell below a water surface.</summary>
    public const float Underwater = -1f;

    public WindGrid Grid { get; }
    public AirFlowSimulation Air { get; }
    public SmogParams Params { get; set; }
    public int MaxParallelism {
      get => _parallel.MaxDegreeOfParallelism;
      set => _parallel = new ParallelOptions { MaxDegreeOfParallelism = value };
    }

    /// <summary>
    /// Source strength per cell (0 = none); negative = a plant cell, -value = its plant cover (0..1), which takes
    /// in smog (SmogParams.PlantUptake). Set by the caller between steps.
    /// </summary>
    public float[] Sources { get; }

    /// <summary>Water cells: the smog level the water balances with (see SmogParams.WaterEmit).</summary>
    public float[] WaterTargets { get; }

    /// <summary>
    /// Water cells: evaporation factor (> 0; 0 = not a water cell). Negative = under water (Underwater): the smog
    /// treats the cell as solid (the air grid lets the air through below the water surface).
    /// </summary>
    public float[] WaterEvaporation { get; }

    private readonly int _nx, _ny, _nz;
    private float[] _c, _prev;
    private readonly int[] _activeMinX, _activeMaxX;
    private readonly int[] _rowMinX, _rowMaxX;
    private ParallelOptions _parallel = new() { MaxDegreeOfParallelism = -1 };

    public SmogSimulation(AirFlowSimulation air, SmogParams p, bool gpuOnly = false) {
      Air = air;
      Grid = air.Grid;
      Params = p;
      _nx = Grid.Nx;
      _ny = Grid.Ny;
      _nz = Grid.Nz;
      _c = new float[Grid.CellCount];
      _prev = gpuOnly ? Array.Empty<float>() : new float[Grid.CellCount];
      _activeMinX = gpuOnly ? Array.Empty<int>() : new int[_ny * _nz];
      _activeMaxX = gpuOnly ? Array.Empty<int>() : new int[_ny * _nz];
      _rowMinX = gpuOnly ? Array.Empty<int>() : new int[_ny * _nz];
      _rowMaxX = gpuOnly ? Array.Empty<int>() : new int[_ny * _nz];
      Sources = new float[Grid.CellCount];
      WaterTargets = new float[Grid.CellCount];
      WaterEvaporation = new float[Grid.CellCount];
    }

    public float Concentration(int cx, int cy, int cz) => _c[Grid.Index(cx, cy, cz)];

    /// <summary>GPU backend hook: the concentration array (the GPU's readback is copied into it).</summary>
    internal float[] Concentrations => _c;

    public void Step(bool parallel = true) {
      // Swap: the new state is written into the old array while readers may still see the previous one.
      (_prev, _c) = (_c, _prev);
      BuildActiveBounds();
      var p = Params;
      if (parallel) {
        Parallel.For(0, _nz, _parallel, cz => StepSlice(cz, p));
      } else {
        for (var cz = 0; cz < _nz; cz++) {
          StepSlice(cz, p);
        }
      }
    }

    // A backtrace reaches at most two cells along each axis. Expand the occupied x range of each
    // y/z row by two in all directions so clean rows can skip velocity and interpolation safely.
    private void BuildActiveBounds() {
      Array.Fill(_rowMinX, _nx);
      Array.Fill(_rowMaxX, -1);
      for (var row = 0; row < _rowMinX.Length; row++) {
        var start = row * _nx;
        for (var x = 0; x < _nx; x++) {
          if (_prev[start + x] >= Epsilon) {
            _rowMinX[row] = Math.Min(_rowMinX[row], x);
            _rowMaxX[row] = x;
          }
        }
      }
      for (var z = 0; z < _nz; z++) {
        for (var y = 0; y < _ny; y++) {
          var min = _nx;
          var max = -1;
          for (var dz = Math.Max(0, z - 2); dz <= Math.Min(_nz - 1, z + 2); dz++) {
            for (var dy = Math.Max(0, y - 2); dy <= Math.Min(_ny - 1, y + 2); dy++) {
              var row = dy + _ny * dz;
              min = Math.Min(min, _rowMinX[row]);
              max = Math.Max(max, _rowMaxX[row]);
            }
          }
          var destination = y + _ny * z;
          _activeMinX[destination] = max < 0 ? _nx : Math.Max(0, min - 2);
          _activeMaxX[destination] = max < 0 ? -1 : Math.Min(_nx - 1, max + 2);
        }
      }
    }

    private void StepSlice(int cz, SmogParams p) {
      int nx = _nx, ny = _ny, nz = _nz, layer = nx * ny;
      float[] prev = _prev, next = _c, sources = Sources, targets = WaterTargets, evaporation = WaterEvaporation;
      var solid = Air.SolidCells;
      var air = Air;
      var keep = 1f - p.Decay;
      var scale = p.WindScale;
      // Cells that hold no smog: solid in the air grid, or under water (GPU: SmogBlocked).
      bool Blocked(int j) => evaporation[j] < 0f || solid[j];
      for (var cy = 0; cy < ny; cy++) {
        for (var cx = 0; cx < nx; cx++) {
          var i = cx + nx * (cy + ny * cz);
          var source = sources[i];
          if (Blocked(i)) {
            next[i] = 0f;
            continue;
          }
          var row = cy + ny * cz;
          if (cx < _activeMinX[row] || cx > _activeMaxX[row]) {
            next[i] = Emit(Exchange(0f, targets[i], evaporation[i], 1f, p), source, p);
            continue;
          }
          var c = prev[i];
          // Open neighbours (solid or underwater cells and the map border reflect: they count as this cell).
          var belowOpen = cz > 0 && !Blocked(i - layer);
          var xm = cx > 0 && !Blocked(i - 1) ? prev[i - 1] : c;
          var xp = cx < nx - 1 && !Blocked(i + 1) ? prev[i + 1] : c;
          var ym = cy > 0 && !Blocked(i - nx) ? prev[i - nx] : c;
          var yp = cy < ny - 1 && !Blocked(i + nx) ? prev[i + nx] : c;
          var zm = belowOpen ? prev[i - layer] : c;
          // Clean sky above the top layer; nothing falls from a solid cell above.
          var aboveOpen = cz < nz - 1 && !Blocked(i + layer);
          var zp = aboveOpen ? prev[i + layer] : cz == nz - 1 ? 0f : c;
          air.Velocity(cx, cy, cz, out var vx, out var vy, out var vz);
          vx *= scale;
          vy *= scale;
          vz *= scale;
          var dt = p.Advection;
          float dx = TwoCells(dt * vx), dy = TwoCells(dt * vy), dz = TwoCells(dt * p.VerticalAdvectionScale * vz);
          // A backtrace over one cell could reach past a wall one cell thick: if the cell half way is blocked,
          // shorten it to one cell. (Within one cell the samples are the cell's own neighbours.)
          var longest = MathF.Max(MathF.Abs(dx), MathF.Max(MathF.Abs(dy), MathF.Abs(dz)));
          if (longest > 1f) {
            var mx = cx + (int) MathF.Floor(0.5f - 0.5f * dx);
            var my = cy + (int) MathF.Floor(0.5f - 0.5f * dy);
            var mz = cz + (int) MathF.Floor(0.5f - 0.5f * dz);
            if (mx >= 0 && mx < nx && my >= 0 && my < ny && mz >= 0 && mz < nz && Blocked(mx + nx * (my + ny * mz))) {
              var shorten = 1f / longest;
              dx *= shorten;
              dy *= shorten;
              dz *= shorten;
            }
          }
          var advected = CoreMath.Trilinear(prev, cx - dx, cy - dy, cz - dz, nx, ny, nz);
          if (c < Epsilon && xm < Epsilon && xp < Epsilon && ym < Epsilon && yp < Epsilon && zm < Epsilon
              && zp < Epsilon && advected < Epsilon) {
            next[i] = Emit(Exchange(0f, targets[i], evaporation[i], 1f, p), source, p);
            continue;
          }
          // Mixing toward the weighted mean of the 6 neighbours: 4 sideways at weight 1, 2 vertical at weight vm,
          // over 6; (4 + 2 vm) / 6 is the sum of those weights, so with vm = 1 it is the plain mean minus c.
          var vm = p.VerticalMixing;
          var mixed = advected
                      + p.Diffusion * ((xm + xp + ym + yp + vm * (zm + zp)) / 6f - (4f + 2f * vm) / 6f * c);
          var still = Still(vx, vy, vz, p);
          if (p.Settling > 0f) {
            if (belowOpen) {
              mixed -= Fall(still, p) * c;  // sinks into the open cell below (on the ground or water it stays)
            }
            if (aboveOpen && zp > 0f) {
              air.Velocity(cx, cy, cz + 1, out var ax, out var ay, out var az);
              mixed += Fall(Still(ax * scale, ay * scale, az * scale, p), p) * zp;
            }
          }
          next[i] = Emit(Exchange(mixed * keep, targets[i], evaporation[i], still, p), source, p);
        }
      }
    }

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

    /// <summary>Sources: add source * rate (capped at 1). Plant cells (source &lt; 0) take in a share of the smog.</summary>
    private static float Emit(float value, float source, SmogParams p) {
      if (source < 0f) {
        var keep = 1f + source * p.PlantUptake;
        return value > 0f && keep > 0f ? value * keep : 0f;
      }
      var v = (value > 0f ? value : 0f) + source * p.SourceRate;
      return v < 1f ? v : 1f;
    }

    /// <summary>1 in still air, less in wind: 1 / (1 + speed^2 / calm^2).</summary>
    private static float Still(float vx, float vy, float vz, SmogParams p) =>
        1f / (1f + (vx * vx + vy * vy + vz * vz) * p.SettlingInvCalm2);

    /// <summary>Fraction of a cell's smog that sinks into the cell below in one step.</summary>
    private static float Fall(float still, SmogParams p) {
      var fall = p.Settling * still;
      return fall < 1f ? fall : 1f;
    }

    /// <summary>Backtrace limit (2 cells): semi-Lagrangian is stable, this only bounds the error.</summary>
    private static float TwoCells(float d) => d < -2f ? -2f : d > 2f ? 2f : d;

    /// <summary>
    /// Smog at a grid-space point (voxel units, tile centre = x + 0.5), trilinear over cells.
    /// Safe to call while a step runs on another thread.
    /// </summary>
    public float Sample(float x, float y, float z) {
      var g = Grid;
      var value = CoreMath.Trilinear(_c, g.CellCoordX(x) - 0.5f, g.CellCoordY(y) - 0.5f, g.CellCoordZ(z) - 0.5f,
                                     _nx, _ny, _nz);
      return value > 0f ? value : 0f;
    }

    /// <summary>Cell index containing a grid-space point (clamped).</summary>
    public int CellIndexAt(float x, float y, float z) {
      var g = Grid;
      var cx = CoreMath.Clamp((int) Math.Floor(g.CellCoordX(x)), 0, _nx - 1);
      var cy = CoreMath.Clamp((int) Math.Floor(g.CellCoordY(y)), 0, _ny - 1);
      var cz = CoreMath.Clamp((int) Math.Floor(g.CellCoordZ(z)), 0, _nz - 1);
      return g.Index(cx, cy, cz);
    }

  }
}
