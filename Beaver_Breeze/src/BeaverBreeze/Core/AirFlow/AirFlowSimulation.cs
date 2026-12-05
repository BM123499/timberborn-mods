using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace BeaverBreeze.Core.AirFlow {
  /// <summary>
  /// Water-like air flow ("virtual pipes"), on the WindGrid cells.
  ///
  /// State: pressure per cell, flow per cell face (x, y and vertical). Each step:
  ///   1. face flow  F += alpha * (p_from - p_to)            pressure pushes air (like water height)
  ///                 F += gamma * (scale * F_ref - F)        relax toward the sweep's wind (keeps shadows)
  ///      pinned faces (fans) are then set to their flow     a fan drives air through itself
  ///      solid faces carry nothing; the ground is closed; map edges and sky are an open reservoir (p = 0)
  ///   0. transport  F = F(upwind backtrace) * wall friction  carries momentum: wakes, recirculation
  ///   2. pressure   p -= beta * (outflow - inflow)          like water depth
  /// When settled, the flow is the sweep's wind made mass-conserving: blocked air builds pressure and is
  /// pushed around and over obstacles and through gaps, while low-wind shadows behind obstacles remain.
  /// Units: the reference's units times Params.ReferenceScale. Offline / tests: free stream at sky height = 1.
  /// Live: average-wind units (ReferenceScale = the weather's wind), so the fans' pinned flows and the wind
  /// are one flow: jets bend in a crosswind, a headwind pushes them back, fans pull air in from behind.
  ///
  /// Performance (Unity's Mono does little inlining): which faces are open and the reference flow
  /// per face are precomputed; the step loops use flat index arithmetic on local variables only.
  /// </summary>
  public sealed class AirFlowSimulation : IAirCells {

    public WindGrid Grid { get; }
    public AirFlowParams Params { get; set; }
    public int Steps { get; private set; }

    /// <summary>Largest pressure change in the last step (settling indicator).</summary>
    public float LastResidual { get; private set; }

    /// <summary>Thread cap for parallel steps (-1 = no cap). Keeps CPU free for the game.</summary>
    public int MaxParallelism { get; set; } = -1;

    private readonly int _nx, _ny, _nz;
    private readonly float[] _pressure;
    private readonly float[] _fx, _fy, _fz;          // face flows
    private readonly float[] _refFx, _refFy;         // reference (sweep) flow per face
    private readonly byte[] _openX, _openY, _openZ;  // 1 = air can pass the face
    private readonly byte[] _wallX, _wallY, _wallZ;  // 1 = open face running along a solid surface
    private readonly float[] _prevX, _prevY, _prevZ; // face flows before the transport phase
    private readonly float[] _refSpeed;
    private readonly bool[] _solid;
    private readonly float[] _residuals;
    // Porous drag per face (max of the two cells' WindGrid.Drag), null while the grid has no porous cells.
    private byte[] _dragX, _dragY, _dragZ;
    private float _dirX = 1f, _dirY;

    /// <param name="buildFaceData">False when the GPU steps the flow (it builds its own face data).</param>
    public AirFlowSimulation(WindGrid grid, AirFlowParams p, bool buildFaceData = true) {
      Grid = grid;
      Params = p;
      BuildFaceData = buildFaceData;
      _nx = grid.Nx;
      _ny = grid.Ny;
      _nz = grid.Nz;
      _pressure = new float[grid.CellCount];
      _refSpeed = new float[grid.CellCount];
      _solid = new bool[grid.CellCount];
      _fx = new float[(_nx + 1) * _ny * _nz];
      _fy = new float[_nx * (_ny + 1) * _nz];
      _fz = new float[_nx * _ny * (_nz + 1)];
      _refFx = new float[_fx.Length];
      _refFy = new float[_fy.Length];
      _openX = new byte[_fx.Length];
      _openY = new byte[_fy.Length];
      _openZ = new byte[_fz.Length];
      _wallX = new byte[_fx.Length];
      _wallY = new byte[_fy.Length];
      _wallZ = new byte[_fz.Length];
      _prevX = new float[_fx.Length];
      _prevY = new float[_fy.Length];
      _prevZ = new float[_fz.Length];
      _residuals = new float[_nz];
      RefreshSolidity();
    }

    // Face index layouts:
    //   x face xf (between cells xf-1 and xf) of row (cy, cz):  xf + (nx + 1) * (cy + ny * cz)
    //   y face yf (between rows yf-1 and yf) of column cx:      cx + nx * (yf + (ny + 1) * cz)
    //   z face zf (between levels zf-1 and zf):                  cx + nx * (cy + ny * zf)   (= cell index of the upper cell)
    private int Fx(int xf, int cy, int cz) => xf + (_nx + 1) * (cy + _ny * cz);
    private int Fy(int cx, int yf, int cz) => cx + _nx * (yf + (_ny + 1) * cz);
    private int Fz(int cx, int cy, int zf) => cx + _nx * (cy + _ny * zf);

    /// <summary>Re-reads solid cells from the grid (call after the grid changed).</summary>
    public void RefreshSolidity() {
      const byte threshold = 128;
      var solidity = Grid.Solidity;
      for (var i = 0; i < _solid.Length; i++) {
        _solid[i] = solidity[i] >= threshold;
        if (_solid[i]) {
          _refSpeed[i] = 0f;
        }
      }
      BuildFaces();
    }

    // ---- GPU backend hooks: the GPU steps the flow; this instance keeps solidity and the reference
    // speeds on the CPU (inputs for the GPU) and receives the face flows back for sampling. -----------

    /// <summary>False = skip the CPU face data (open / wall flags, reference face flows): the GPU builds its own.</summary>
    internal bool BuildFaceData { get; set; } = true;

    /// <summary>
    /// True if any checked face flow or reference speed is NaN / infinite (every stride-th value; a bad value
    /// spreads through the whole flow within a few steps, so a sparse check finds it).
    /// </summary>
    public bool HasNonFinite(int stride = 61) {
      foreach (var a in new[] { _fx, _fy, _fz, _refSpeed }) {
        for (var i = 0; i < a.Length; i += stride) {
          if (float.IsNaN(a[i]) || float.IsInfinity(a[i])) {
            return true;
          }
        }
      }
      return false;
    }

    /// <summary>Mean |face flow| per axis over every stride-th face (diagnostics).</summary>
    public void MeanAbsFlows(out float x, out float y, out float z, int stride = 61) {
      float Mean(float[] a) {
        double sum = 0;
        var n = 0;
        for (var i = 0; i < a.Length; i += stride) {
          sum += Math.Abs(a[i]);
          n++;
        }
        return n > 0 ? (float) (sum / n) : 0f;
      }
      x = Mean(_fx);
      y = Mean(_fy);
      z = Mean(_fz);
    }

    /// <summary>
    /// Diagnostics: per level, mean |z face flow| over its top faces and mean |x| + |y| face flow; and the
    /// strongest z face (cell coordinates of the cell below it).
    /// </summary>
    public string VerticalReport() {
      var layer = _nx * _ny;
      var sb = new System.Text.StringBuilder();
      float maxZ = 0f;
      int mx = 0, my = 0, mz = 0;
      for (var cz = 0; cz < _nz; cz++) {
        double z = 0, h = 0;
        for (var i = 0; i < layer; i++) {
          var v = Math.Abs(_fz[layer * (cz + 1) + i]);
          z += v;
          if (v > maxZ) {
            maxZ = v;
            mx = i % _nx;
            my = i / _nx;
            mz = cz;
          }
        }
        for (var i = 0; i < (_nx + 1) * _ny; i++) {
          h += Math.Abs(_fx[(_nx + 1) * _ny * cz + i]);
        }
        for (var i = 0; i < _nx * (_ny + 1); i++) {
          h += Math.Abs(_fy[_nx * (_ny + 1) * cz + i]);
        }
        sb.Append($" {cz}:{z / layer:F2}/{h / layer:F2}");
      }
      return $"max |fz| {maxZ:F2} above cell ({mx}, {my}, {mz}); per level |z|/|xy|:" + sb;
    }

    /// <summary>Count of reference speeds that are NaN / infinite (for diagnostics).</summary>
    public int NonFiniteReferenceCount() {
      var n = 0;
      foreach (var v in _refSpeed) {
        if (float.IsNaN(v) || float.IsInfinity(v)) {
          n++;
        }
      }
      return n;
    }

    internal float[] FlowsX => _fx;
    internal float[] FlowsY => _fy;
    internal float[] FlowsZ => _fz;
    /// <summary>Pressure per cell (the GPU backend reads its pressure back into this for the overlay).</summary>
    internal float[] PressureValues => _pressure;
    internal float[] ReferenceSpeeds => _refSpeed;
    internal float DirectionX => _dirX;
    internal float DirectionY => _dirY;

    // ---- Fans: pinned face flows (FanPins), held fixed after every flow update. ----------------------------

    private FacePin[] _pins = Array.Empty<FacePin>();

    /// <summary>Face flows held fixed after every flow update (the fans). Replaces the previous pins.</summary>
    public void SetPins(IReadOnlyList<FacePin> pins) {
      var copy = new List<FacePin>(pins.Count);
      for (var i = 0; i < pins.Count; i++) {
        if (!float.IsNaN(pins[i].Flow) && !float.IsInfinity(pins[i].Flow)) {
          copy.Add(pins[i]);  // a bad pin would poison the whole flow
        }
      }
      _pins = copy.ToArray();  // swapped whole, so a step running on a worker sees the old or the new set
    }

    public int PinCount => _pins.Length;

    internal FacePin[] Pins => _pins;

    private void ApplyPins() {
      var pins = _pins;
      for (var k = 0; k < pins.Length; k++) {
        var pin = pins[k];
        var target = pin.Axis == 0u ? _fx : pin.Axis == 1u ? _fy : _fz;
        if (pin.Face < (uint) target.Length) {
          target[pin.Face] = pin.Flow;
        }
      }
    }

    /// <summary>Counts steps taken elsewhere (the GPU), so AdvectEvery and the step total stay in sync.</summary>
    internal void AddSteps(int count) => Steps += count;

    /// <summary>Recomputes open-face flags and reference face flows from _solid and _refSpeed.</summary>
    private void BuildFaces() {
      if (!BuildFaceData) {
        return;
      }
      int nx = _nx, ny = _ny, nz = _nz;
      var solid = _solid;
      var refSpeed = _refSpeed;
      for (var cz = 0; cz < nz; cz++) {
        for (var cy = 0; cy < ny; cy++) {
          var row = cy + ny * cz;
          var cellBase = nx * row;
          var faceBase = (nx + 1) * row;
          for (var xf = 0; xf <= nx; xf++) {
            var hasA = xf > 0;
            var hasB = xf < nx;
            var open = (!hasA || !solid[cellBase + xf - 1]) && (!hasB || !solid[cellBase + xf]);
            _openX[faceBase + xf] = open ? (byte) 1 : (byte) 0;
            float sum = 0;
            var n = 0;
            if (hasA) {
              sum += refSpeed[cellBase + xf - 1];
              n++;
            }
            if (hasB) {
              sum += refSpeed[cellBase + xf];
              n++;
            }
            _refFx[faceBase + xf] = open && n > 0 ? sum / n * _dirX : 0f;
          }
        }
        for (var yf = 0; yf <= ny; yf++) {
          var faceBase = nx * (yf + (ny + 1) * cz);
          var cellA = nx * (yf - 1 + ny * cz);
          var cellB = nx * (yf + ny * cz);
          for (var cx = 0; cx < nx; cx++) {
            var hasA = yf > 0;
            var hasB = yf < ny;
            var open = (!hasA || !solid[cellA + cx]) && (!hasB || !solid[cellB + cx]);
            _openY[faceBase + cx] = open ? (byte) 1 : (byte) 0;
            float sum = 0;
            var n = 0;
            if (hasA) {
              sum += refSpeed[cellA + cx];
              n++;
            }
            if (hasB) {
              sum += refSpeed[cellB + cx];
              n++;
            }
            _refFy[faceBase + cx] = open && n > 0 ? sum / n * _dirY : 0f;
          }
        }
      }
      // Vertical faces: ground (zf = 0) closed; top (zf = nz) open to the sky unless the cell below is solid.
      var layer = nx * ny;
      for (var zf = 0; zf <= nz; zf++) {
        for (var i = 0; i < layer; i++) {
          bool open;
          if (zf == 0) {
            open = false;
          } else if (zf == nz) {
            open = !solid[layer * (zf - 1) + i];
          } else {
            open = !solid[layer * (zf - 1) + i] && !solid[layer * zf + i];
          }
          _openZ[layer * zf + i] = open ? (byte) 1 : (byte) 0;
        }
      }
      BuildWalls();
      BuildDrag();
    }

    /// <summary>Per-face porous drag: the larger of the two cells' drag (outside the map = 0).</summary>
    private void BuildDrag() {
      var drag = Grid.Drag;
      var any = false;
      for (var i = 0; i < drag.Length; i++) {
        if (drag[i] != 0) {
          any = true;
          break;
        }
      }
      if (!any) {
        _dragX = _dragY = _dragZ = null;
        return;
      }
      int nx = _nx, ny = _ny, nz = _nz;
      _dragX ??= new byte[_fx.Length];
      _dragY ??= new byte[_fy.Length];
      _dragZ ??= new byte[_fz.Length];
      for (var cz = 0; cz < nz; cz++) {
        for (var cy = 0; cy < ny; cy++) {
          var cellBase = nx * (cy + ny * cz);
          var faceBase = (nx + 1) * (cy + ny * cz);
          for (var xf = 0; xf <= nx; xf++) {
            var a = xf > 0 ? drag[cellBase + xf - 1] : (byte) 0;
            var b = xf < nx ? drag[cellBase + xf] : (byte) 0;
            _dragX[faceBase + xf] = a > b ? a : b;
          }
        }
        for (var yf = 0; yf <= ny; yf++) {
          var faceBase = nx * (yf + (ny + 1) * cz);
          for (var cx = 0; cx < nx; cx++) {
            var a = yf > 0 ? drag[cx + nx * (yf - 1 + ny * cz)] : (byte) 0;
            var b = yf < ny ? drag[cx + nx * (yf + ny * cz)] : (byte) 0;
            _dragY[faceBase + cx] = a > b ? a : b;
          }
        }
      }
      var layer = nx * ny;
      for (var zf = 0; zf <= nz; zf++) {
        for (var i = 0; i < layer; i++) {
          var a = zf > 0 ? drag[layer * (zf - 1) + i] : (byte) 0;
          var b = zf < nz ? drag[layer * zf + i] : (byte) 0;
          _dragZ[layer * zf + i] = a > b ? a : b;
        }
      }
    }

    /// <summary>Marks open faces that run along a solid surface (for wall friction).</summary>
    private void BuildWalls() {
      int nx = _nx, ny = _ny, nz = _nz;
      for (var cz = 0; cz < nz; cz++) {
        for (var cy = 0; cy < ny; cy++) {
          for (var xf = 0; xf <= nx; xf++) {
            var f = Fx(xf, cy, cz);
            var wall = false;
            if (_openX[f] != 0) {
              for (var cx = xf - 1; cx <= xf && !wall; cx++) {
                wall = cx >= 0 && cx < nx && (SolidAt(cx, cy - 1, cz) || SolidAt(cx, cy + 1, cz)
                                              || cz == 0 || SolidAt(cx, cy, cz - 1) || SolidAt(cx, cy, cz + 1));
              }
            }
            _wallX[f] = wall ? (byte) 1 : (byte) 0;
          }
        }
        for (var yf = 0; yf <= ny; yf++) {
          for (var cx = 0; cx < nx; cx++) {
            var f = Fy(cx, yf, cz);
            var wall = false;
            if (_openY[f] != 0) {
              for (var cy = yf - 1; cy <= yf && !wall; cy++) {
                wall = cy >= 0 && cy < ny && (SolidAt(cx - 1, cy, cz) || SolidAt(cx + 1, cy, cz)
                                              || cz == 0 || SolidAt(cx, cy, cz - 1) || SolidAt(cx, cy, cz + 1));
              }
            }
            _wallY[f] = wall ? (byte) 1 : (byte) 0;
          }
        }
      }
      for (var zf = 0; zf <= nz; zf++) {
        for (var cy = 0; cy < ny; cy++) {
          for (var cx = 0; cx < nx; cx++) {
            var f = Fz(cx, cy, zf);
            var wall = false;
            if (_openZ[f] != 0) {
              for (var cz = zf - 1; cz <= zf && !wall; cz++) {
                wall = cz >= 0 && cz < nz && (SolidAt(cx - 1, cy, cz) || SolidAt(cx + 1, cy, cz)
                                              || SolidAt(cx, cy - 1, cz) || SolidAt(cx, cy + 1, cz));
              }
            }
            _wallZ[f] = wall ? (byte) 1 : (byte) 0;
          }
        }
      }
    }

    private bool SolidAt(int cx, int cy, int cz) =>
        cx >= 0 && cx < _nx && cy >= 0 && cy < _ny && cz >= 0 && cz < _nz && _solid[cx + _nx * (cy + _ny * cz)];

    /// <summary>Sets the reference wind (normalised speeds per cell + horizontal flow direction).</summary>
    public void SetReference(Func<int, int, int, float> speedAt, float flowAngle, bool parallel = true) {
      _dirX = (float) Math.Cos(flowAngle);
      _dirY = (float) Math.Sin(flowAngle);
      void Slice(int cz) {
        for (var cy = 0; cy < _ny; cy++) {
          for (var cx = 0; cx < _nx; cx++) {
            var i = cx + _nx * (cy + _ny * cz);
            var speed = _solid[i] ? 0f : speedAt(cx, cy, cz);
            _refSpeed[i] = float.IsNaN(speed) || float.IsInfinity(speed) ? 0f : speed;
          }
        }
      }
      if (parallel) {
        Parallel.For(0, _nz, new ParallelOptions { MaxDegreeOfParallelism = MaxParallelism }, Slice);
      } else {
        for (var cz = 0; cz < _nz; cz++) {
          Slice(cz);
        }
      }
      BuildFaces();
    }

    /// <summary>Reference wind taken from a precomputed sweep field.</summary>
    public void SetReference(WindField sweep, float flowAngle, bool parallel = true) {
      var g = Grid;
      SetReference((cx, cy, cz) => sweep.Sample((cx + 0.5f) * g.CellSize, (cy + 0.5f) * g.CellSize,
                                                g.BaseZ + (cz + 0.5f) * g.LayerHeight, flowAngle),
                   flowAngle, parallel);
    }

    /// <summary>Starts from the reference flow (times Params.ReferenceScale) with zero pressure.</summary>
    public void ResetToReference() {
      Array.Clear(_pressure, 0, _pressure.Length);
      Array.Clear(_fz, 0, _fz.Length);
      var scale = Params.ReferenceScale;
      for (var i = 0; i < _fx.Length; i++) {
        _fx[i] = _refFx[i] * scale;
      }
      for (var i = 0; i < _fy.Length; i++) {
        _fy[i] = _refFy[i] * scale;
      }
      Steps = 0;
    }

    /// <summary>Steps until settled (or MaxSettleSteps). Returns the steps taken.</summary>
    public int Settle(bool parallel = true) {
      var start = Steps;
      for (var s = 0; s < Params.MaxSettleSteps; s++) {
        Step(parallel);
        if (LastResidual < Params.SettleTolerance && s > 10) {
          break;
        }
      }
      return Steps - start;
    }

    public void Step(bool parallel = true) {
      var p = Params;
      float alpha = p.PressureToFlow, beta = p.FlowToPressure, gamma = p.Relaxation;
      var toward = gamma * p.ReferenceScale;  // relaxation weight of the reference face flows
      var every = Math.Max(1, p.AdvectEvery);
      var dt = Steps % every == 0 ? p.AdvectionStep() * every : 0f;
      var keepWall = 1f - Clamp01(p.WallFriction);
      var transport = dt > 0f || keepWall < 1f;
      if (transport) {
        Array.Copy(_fx, _prevX, _fx.Length);
        Array.Copy(_fy, _prevY, _fy.Length);
        Array.Copy(_fz, _prevZ, _fz.Length);
      }
      if (parallel) {
        var options = new ParallelOptions { MaxDegreeOfParallelism = MaxParallelism };
        if (transport) {
          Parallel.For(0, _nz, options, cz => Transport(cz, dt, keepWall));
        }
        Parallel.For(0, _nz, options, cz => UpdateFlows(cz, alpha, gamma, toward));
        ApplyPins();
        Parallel.For(0, _nz, options, cz => _residuals[cz] = UpdatePressure(cz, beta));
      } else {
        if (transport) {
          for (var cz = 0; cz < _nz; cz++) {
            Transport(cz, dt, keepWall);
          }
        }
        for (var cz = 0; cz < _nz; cz++) {
          UpdateFlows(cz, alpha, gamma, toward);
        }
        ApplyPins();
        for (var cz = 0; cz < _nz; cz++) {
          _residuals[cz] = UpdatePressure(cz, beta);
        }
      }
      var max = 0f;
      for (var cz = 0; cz < _nz; cz++) {
        if (_residuals[cz] > max) {
          max = _residuals[cz];
        }
      }
      LastResidual = max;
      Steps++;
    }

    // ---- Phase 0: transport (reads _prev*, writes flows) ----------------------------------------------
    //
    // Semi-Lagrangian advection on the staggered grid: each open face takes the flow found one
    // backtrace (dt * local velocity, clamped to one cell) upwind. This is what carries momentum, so
    // wakes and recirculation form behind obstacles (a pure pipe model cannot make vortices).
    // Faces along solid surfaces then lose a fraction (wall friction). Positions are in cell units
    // (cell centre = c + 0.5): x faces sit at (xf, cy + .5, cz + .5), y faces at (cx + .5, yf, cz + .5),
    // z faces at (cx + .5, cy + .5, zf). Each slice owns its x/y faces and its top z face.

    private void Transport(int cz, float dt, float keepWall) {
      int nx = _nx, ny = _ny, nz = _nz;
      var layer = nx * ny;
      float[] px = _prevX, py = _prevY, pz = _prevZ, fx = _fx, fy = _fy, fz = _fz;
      byte[] openX = _openX, openY = _openY, openZ = _openZ, wallX = _wallX, wallY = _wallY, wallZ = _wallZ;
      var advect = dt > 0f;
      var zc = (float) cz;  // face-array coordinate of this slice for x and y faces

      // x faces of this slice
      for (var cy = 0; cy < ny; cy++) {
        var face = (nx + 1) * (cy + ny * cz);
        var yRow = nx * (cy + (ny + 1) * cz);   // y face (cx, cy) of this slice; (cx, cy + 1) is + nx
        var zRow = nx * (cy + ny * cz);         // z face (cx, cy, cz); upper face is + layer
        for (var xf = 0; xf <= nx; xf++) {
          var f = face + xf;
          if (openX[f] == 0) {
            continue;
          }
          var value = px[f];
          if (advect) {
            int c0 = xf > 0 ? xf - 1 : 0, c1 = xf < nx ? xf : nx - 1;
            var v = 0.25f * (py[yRow + c0] + py[yRow + c0 + nx] + py[yRow + c1] + py[yRow + c1 + nx]);
            var w = 0.25f * (pz[zRow + c0] + pz[zRow + c0 + layer] + pz[zRow + c1] + pz[zRow + c1 + layer]);
            value = Trilinear(px, xf - Step1(dt * value), cy - Step1(dt * v), zc - Step1(dt * w), nx + 1, ny, nz);
          }
          fx[f] = wallX[f] != 0 ? value * keepWall : value;
        }
      }

      // y faces of this slice
      for (var yf = 0; yf <= ny; yf++) {
        int r0 = yf > 0 ? yf - 1 : 0, r1 = yf < ny ? yf : ny - 1;
        var face = nx * (yf + (ny + 1) * cz);
        var x0 = (nx + 1) * (r0 + ny * cz);
        var x1 = (nx + 1) * (r1 + ny * cz);
        var z0 = nx * (r0 + ny * cz);
        var z1 = nx * (r1 + ny * cz);
        for (var cx = 0; cx < nx; cx++) {
          var f = face + cx;
          if (openY[f] == 0) {
            continue;
          }
          var value = py[f];
          if (advect) {
            var u = 0.25f * (px[x0 + cx] + px[x0 + cx + 1] + px[x1 + cx] + px[x1 + cx + 1]);
            var w = 0.25f * (pz[z0 + cx] + pz[z0 + cx + layer] + pz[z1 + cx] + pz[z1 + cx + layer]);
            value = Trilinear(py, cx - Step1(dt * u), yf - Step1(dt * value), zc - Step1(dt * w), nx, ny + 1, nz);
          }
          fy[f] = wallY[f] != 0 ? value * keepWall : value;
        }
      }

      // Top z face of this slice (zf = cz + 1); the ground face (zf = 0) is always closed.
      var zf = cz + 1;
      int l0 = cz, l1 = zf < nz ? zf : nz - 1;
      for (var cy = 0; cy < ny; cy++) {
        var face = nx * (cy + ny * zf);
        var x0 = (nx + 1) * (cy + ny * l0);
        var x1 = (nx + 1) * (cy + ny * l1);
        var y0 = nx * (cy + (ny + 1) * l0);
        var y1 = nx * (cy + (ny + 1) * l1);
        for (var cx = 0; cx < nx; cx++) {
          var f = face + cx;
          if (openZ[f] == 0) {
            continue;
          }
          var value = pz[f];
          if (advect) {
            var u = 0.25f * (px[x0 + cx] + px[x0 + cx + 1] + px[x1 + cx] + px[x1 + cx + 1]);
            var v = 0.25f * (py[y0 + cx] + py[y0 + cx + nx] + py[y1 + cx] + py[y1 + cx + nx]);
            value = Trilinear(pz, cx - Step1(dt * u), cy - Step1(dt * v), zf - Step1(dt * value), nx, ny, nz + 1);
          }
          fz[f] = wallZ[f] != 0 ? value * keepWall : value;
        }
      }
    }

    /// <summary>Backtrace displacement, clamped to one cell (CFL).</summary>
    private static float Step1(float d) => d < -1f ? -1f : d > 1f ? 1f : d;

    private static float Clamp01(float v) => v < 0f ? 0f : v > 1f ? 1f : v;

    /// <summary>
    /// Trilinear sample of a face array at fractional index coordinates (a, b, c), with index
    /// a + na * (b + nb * c); coordinates are clamped to the array (edge values extend outward).
    /// </summary>
    private static float Trilinear(float[] values, float a, float b, float c, int na, int nb, int nc) {
      // Clamp to the array, then take the lower corner so that corner + 1 stays inside (all dims >= 2).
      var maxA = na - 1;
      var maxB = nb - 1;
      var maxC = nc - 1;
      a = a < 0f ? 0f : a > maxA ? maxA : a;
      b = b < 0f ? 0f : b > maxB ? maxB : b;
      c = c < 0f ? 0f : c > maxC ? maxC : c;
      var a0 = (int) a;
      var b0 = (int) b;
      var c0 = (int) c;
      if (a0 == maxA) {
        a0--;
      }
      if (b0 == maxB) {
        b0--;
      }
      if (c0 == maxC) {
        c0--;
      }
      float ta = a - a0, tb = b - b0, tc = c - c0;
      var i = a0 + na * (b0 + nb * c0);
      var layer = na * nb;
      var v000 = values[i];
      var v100 = values[i + 1];
      var v010 = values[i + na];
      var v110 = values[i + na + 1];
      var j = i + layer;
      var v001 = values[j];
      var v101 = values[j + 1];
      var v011 = values[j + na];
      var v111 = values[j + na + 1];
      var x00 = v000 + ta * (v100 - v000);
      var x10 = v010 + ta * (v110 - v010);
      var x01 = v001 + ta * (v101 - v001);
      var x11 = v011 + ta * (v111 - v011);
      var y0 = x00 + tb * (x10 - x00);
      var y1 = x01 + tb * (x11 - x01);
      return y0 + tc * (y1 - y0);
    }

    // ---- Phase 1: face flows (reads pressure, writes flows) --------------------------------------

    // toward = gamma * ReferenceScale: the reference face flows' weight.
    private void UpdateFlows(int cz, float alpha, float gamma, float toward) {
      if (_dragX != null) {
        UpdateFlowsPorous(cz, alpha, gamma, toward, Params.PorousDrag / 255f);
        return;
      }
      int nx = _nx, ny = _ny, nz = _nz;
      var keep = 1f - gamma;
      var pressure = _pressure;
      var fx = _fx;
      var fy = _fy;
      var fz = _fz;
      var refFx = _refFx;
      var refFy = _refFy;
      var openX = _openX;
      var openY = _openY;
      var openZ = _openZ;

      // x faces
      for (var cy = 0; cy < ny; cy++) {
        var row = cy + ny * cz;
        var cell = nx * row;            // cell index of (0, cy, cz)
        var face = (nx + 1) * row;      // face index of xf = 0
        // Left edge: outside pressure 0.
        fx[face] = openX[face] != 0 ? keep * fx[face] + toward * refFx[face] - alpha * pressure[cell] : 0f;
        for (var xf = 1; xf < nx; xf++) {
          var f = face + xf;
          fx[f] = openX[f] != 0
              ? keep * fx[f] + toward * refFx[f] + alpha * (pressure[cell + xf - 1] - pressure[cell + xf])
              : 0f;
        }
        var last = face + nx;
        fx[last] = openX[last] != 0 ? keep * fx[last] + toward * refFx[last] + alpha * pressure[cell + nx - 1] : 0f;
      }

      // y faces
      var sliceCells = nx * ny * cz;
      var yFaceSlice = nx * (ny + 1) * cz;
      for (var cx = 0; cx < nx; cx++) {
        var f0 = yFaceSlice + cx;
        fy[f0] = openY[f0] != 0 ? keep * fy[f0] + toward * refFy[f0] - alpha * pressure[sliceCells + cx] : 0f;
      }
      for (var yf = 1; yf < ny; yf++) {
        var faceRow = yFaceSlice + nx * yf;
        var cellA = sliceCells + nx * (yf - 1);
        var cellB = sliceCells + nx * yf;
        for (var cx = 0; cx < nx; cx++) {
          var f = faceRow + cx;
          fy[f] = openY[f] != 0
              ? keep * fy[f] + toward * refFy[f] + alpha * (pressure[cellA + cx] - pressure[cellB + cx])
              : 0f;
        }
      }
      {
        var faceRow = yFaceSlice + nx * ny;
        var cellA = sliceCells + nx * (ny - 1);
        for (var cx = 0; cx < nx; cx++) {
          var f = faceRow + cx;
          fy[f] = openY[f] != 0 ? keep * fy[f] + toward * refFy[f] + alpha * pressure[cellA + cx] : 0f;
        }
      }

      // z faces: this slice owns its top face (zf = cz + 1); vertical reference flow is 0.
      var layer = nx * ny;
      var below = layer * cz;
      var top = layer * (cz + 1);
      if (cz + 1 < nz) {
        for (var i = 0; i < layer; i++) {
          var f = top + i;
          fz[f] = openZ[f] != 0 ? keep * fz[f] + alpha * (pressure[below + i] - pressure[top + i]) : 0f;
        }
      } else {
        for (var i = 0; i < layer; i++) {
          var f = top + i;
          fz[f] = openZ[f] != 0 ? keep * fz[f] + alpha * pressure[below + i] : 0f;
        }
      }
    }

    /// <summary>
    /// UpdateFlows with porous drag: a face's carried flow keeps (1 - gamma) * (1 - rate * drag)
    /// (the reference nudge and the pressure push are unchanged). Kept separate so the common case stays lean.
    /// </summary>
    private void UpdateFlowsPorous(int cz, float alpha, float gamma, float toward, float rate) {
      int nx = _nx, ny = _ny, nz = _nz;
      var keep = 1f - gamma;
      float[] pressure = _pressure, fx = _fx, fy = _fy, fz = _fz, refFx = _refFx, refFy = _refFy;
      byte[] openX = _openX, openY = _openY, openZ = _openZ, dragX = _dragX, dragY = _dragY, dragZ = _dragZ;
      for (var cy = 0; cy < ny; cy++) {
        var row = cy + ny * cz;
        var cell = nx * row;
        var face = (nx + 1) * row;
        for (var xf = 0; xf <= nx; xf++) {
          var f = face + xf;
          if (openX[f] == 0) {
            fx[f] = 0f;
            continue;
          }
          var pa = xf > 0 ? pressure[cell + xf - 1] : 0f;
          var pb = xf < nx ? pressure[cell + xf] : 0f;
          fx[f] = keep * (1f - rate * dragX[f]) * fx[f] + toward * refFx[f] + alpha * (pa - pb);
        }
      }
      var sliceCells = nx * ny * cz;
      var yFaceSlice = nx * (ny + 1) * cz;
      for (var yf = 0; yf <= ny; yf++) {
        for (var cx = 0; cx < nx; cx++) {
          var f = yFaceSlice + nx * yf + cx;
          if (openY[f] == 0) {
            fy[f] = 0f;
            continue;
          }
          var pa = yf > 0 ? pressure[sliceCells + nx * (yf - 1) + cx] : 0f;
          var pb = yf < ny ? pressure[sliceCells + nx * yf + cx] : 0f;
          fy[f] = keep * (1f - rate * dragY[f]) * fy[f] + toward * refFy[f] + alpha * (pa - pb);
        }
      }
      var layer = nx * ny;
      var below = layer * cz;
      var top = layer * (cz + 1);
      for (var i = 0; i < layer; i++) {
        var f = top + i;
        if (openZ[f] == 0) {
          fz[f] = 0f;
          continue;
        }
        var pAbove = cz + 1 < nz ? pressure[top + i] : 0f;
        fz[f] = keep * (1f - rate * dragZ[f]) * fz[f] + alpha * (pressure[below + i] - pAbove);
      }
    }

    // ---- Phase 2: pressure (reads flows, writes pressure) ---------------------------------------------

    private float UpdatePressure(int cz, float beta) {
      int nx = _nx, ny = _ny;
      var pressure = _pressure;
      var solid = _solid;
      var fx = _fx;
      var fy = _fy;
      var fz = _fz;
      var layer = nx * ny;
      var maxChange = 0f;
      for (var cy = 0; cy < ny; cy++) {
        var row = cy + ny * cz;
        var cell = nx * row;
        var xFace = (nx + 1) * row;
        var yFace = nx * (cy + (ny + 1) * cz);
        for (var cx = 0; cx < nx; cx++) {
          var i = cell + cx;
          if (solid[i]) {
            pressure[i] = 0f;
            continue;
          }
          var net = fx[xFace + cx + 1] - fx[xFace + cx]
                    + fy[yFace + cx + nx] - fy[yFace + cx]
                    + fz[i + layer] - fz[i];
          var change = beta * net;
          pressure[i] -= change;
          if (change < 0f) {
            change = -change;
          }
          if (change > maxChange) {
            maxChange = change;
          }
        }
      }
      return maxChange;
    }

    // ---- Output --------------------------------------------------------------------------------------

    /// <summary>Cell-centred wind speed (face flows averaged per axis).</summary>
    public float Speed(int cx, int cy, int cz) {
      if (_solid[Grid.Index(cx, cy, cz)]) {
        return 0f;
      }
      Velocity(cx, cy, cz, out var vx, out var vy, out var vz);
      return (float) Math.Sqrt(vx * vx + vy * vy + vz * vz);
    }

    public void Velocity(int cx, int cy, int cz, out float vx, out float vy, out float vz) {
      vx = 0.5f * (_fx[Fx(cx, cy, cz)] + _fx[Fx(cx + 1, cy, cz)]);
      vy = 0.5f * (_fy[Fy(cx, cy, cz)] + _fy[Fy(cx, cy + 1, cz)]);
      vz = 0.5f * (_fz[Fz(cx, cy, cz)] + _fz[Fz(cx, cy, cz + 1)]);
    }

    /// <summary>
    /// Speed at a grid-space point in voxel units (tile centre = x + 0.5), trilinear over
    /// non-solid cells. Safe to call while a step runs on another thread (may mix two steps).
    /// </summary>
    public float SampleSpeed(float x, float y, float z) {
      var g = Grid;
      var u = g.CellCoordX(x) - 0.5f;
      var v = g.CellCoordY(y) - 0.5f;
      var w = g.CellCoordZ(z) - 0.5f;
      int x0 = (int) Math.Floor(u), y0 = (int) Math.Floor(v), z0 = (int) Math.Floor(w);
      float fx = u - x0, fy = v - y0, fz = w - z0;
      float sum = 0f, weightSum = 0f;
      for (var dz = 0; dz <= 1; dz++) {
        var cz = Clamp(z0 + dz, _nz - 1);
        var wz = dz == 0 ? 1f - fz : fz;
        for (var dy = 0; dy <= 1; dy++) {
          var cy = Clamp(y0 + dy, _ny - 1);
          var wyz = wz * (dy == 0 ? 1f - fy : fy);
          for (var dx = 0; dx <= 1; dx++) {
            var cx = Clamp(x0 + dx, _nx - 1);
            var weight = wyz * (dx == 0 ? 1f - fx : fx);
            if (weight <= 0f || _solid[g.Index(cx, cy, cz)]) {
              continue;
            }
            sum += weight * Speed(cx, cy, cz);
            weightSum += weight;
          }
        }
      }
      return weightSum > 0f ? sum / weightSum : 0f;
    }

    /// <summary>
    /// Velocity of the cell containing a grid-space point (voxel units). False inside solid cells.
    /// Safe to call while a step runs on another thread (may mix two steps).
    /// </summary>
    public bool SampleVelocity(float x, float y, float z, out float vx, out float vy, out float vz) {
      var cx = Clamp((int) Math.Floor(Grid.CellCoordX(x)), _nx - 1);
      var cy = Clamp((int) Math.Floor(Grid.CellCoordY(y)), _ny - 1);
      var cz = Clamp((int) Math.Floor(Grid.CellCoordZ(z)), _nz - 1);
      if (_solid[Grid.Index(cx, cy, cz)]) {
        vx = vy = vz = 0f;
        return false;
      }
      Velocity(cx, cy, cz, out vx, out vy, out vz);
      return true;
    }

    private static int Clamp(int v, int max) => v < 0 ? 0 : v > max ? max : v;

    public bool IsSolid(int cellIndex) => _solid[cellIndex];

    public bool IsOpen(int cx, int cy, int cz) => !_solid[Grid.Index(cx, cy, cz)];

    public float Pressure(int cx, int cy, int cz) => _pressure[Grid.Index(cx, cy, cz)];

    /// <summary>
    /// Pressure at a grid-space point (voxel units), trilinear over non-solid cells, relative to the open
    /// sky and map edges (0): high where air is pushed against something, low in the lee. Same shape as
    /// SampleSpeed; safe to call while a step runs on another thread.
    /// </summary>
    public float SamplePressure(float x, float y, float z) {
      var g = Grid;
      var u = g.CellCoordX(x) - 0.5f;
      var v = g.CellCoordY(y) - 0.5f;
      var w = g.CellCoordZ(z) - 0.5f;
      int x0 = (int) Math.Floor(u), y0 = (int) Math.Floor(v), z0 = (int) Math.Floor(w);
      float fx = u - x0, fy = v - y0, fz = w - z0;
      float sum = 0f, weightSum = 0f;
      for (var dz = 0; dz <= 1; dz++) {
        var cz = Clamp(z0 + dz, _nz - 1);
        var wz = dz == 0 ? 1f - fz : fz;
        for (var dy = 0; dy <= 1; dy++) {
          var cy = Clamp(y0 + dy, _ny - 1);
          var wyz = wz * (dy == 0 ? 1f - fy : fy);
          for (var dx = 0; dx <= 1; dx++) {
            var cx = Clamp(x0 + dx, _nx - 1);
            var weight = wyz * (dx == 0 ? 1f - fx : fx);
            var i = g.Index(cx, cy, cz);
            if (weight <= 0f || _solid[i]) {
              continue;
            }
            sum += weight * _pressure[i];
            weightSum += weight;
          }
        }
      }
      return weightSum > 0f ? sum / weightSum : 0f;
    }

    public float ReferenceSpeed(int cx, int cy, int cz) => _refSpeed[Grid.Index(cx, cy, cz)];

    /// <summary>Reference speed (the sweep's pattern, before ReferenceScale) of a cell index.</summary>
    public float ReferenceSpeedAt(int cellIndex) => _refSpeed[cellIndex];

    /// <summary>Net air leaving a cell (0 when mass-conserving).</summary>
    public float Divergence(int cx, int cy, int cz) =>
        _fx[Fx(cx + 1, cy, cz)] - _fx[Fx(cx, cy, cz)] + _fy[Fy(cx, cy + 1, cz)] - _fy[Fy(cx, cy, cz)]
        + _fz[Fz(cx, cy, cz + 1)] - _fz[Fz(cx, cy, cz)];

    /// <summary>Speeds quantised to bytes over [0, valueScale], in WindGrid cell order.</summary>
    public byte[] SpeedsToBytes(float valueScale) {
      var output = new byte[Grid.CellCount];
      var toByte = 255f / valueScale;
      for (var cz = 0; cz < _nz; cz++) {
        for (var cy = 0; cy < _ny; cy++) {
          for (var cx = 0; cx < _nx; cx++) {
            var q = (int) (Speed(cx, cy, cz) * toByte + 0.5f);
            output[Grid.Index(cx, cy, cz)] = (byte) (q < 0 ? 0 : q > 255 ? 255 : q);
          }
        }
      }
      return output;
    }

  }
}
