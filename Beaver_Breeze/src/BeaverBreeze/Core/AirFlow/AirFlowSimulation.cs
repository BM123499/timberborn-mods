using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace BeaverBreeze.Core.AirFlow {
  /// <summary>
  /// Water-like air flow ("virtual pipes"), on the WindGrid cells.
  ///
  /// State: pressure per cell, flow per cell face (x, y and vertical). Each step:
  ///   0. transport  F = F(upwind backtrace) * wall friction  carries momentum: wakes, recirculation
  ///   1. face flow  F += alpha * (p_from - p_to)            pressure pushes air (like water height)
  ///                 F += gamma * (scale * F_ref - F)        relax toward the sweep's wind (keeps shadows)
  ///                 F *= 1 - drag                           porous cells (trees, windbreaks) slow it
  ///      pinned faces (fans) are then set to their flow     a fan drives air through itself
  ///      solid faces carry nothing; the ground is closed; map edges and sky are an open reservoir (p = 0)
  ///   2. pressure   p -= beta * (outflow - inflow)          like water depth
  /// When settled, the flow is the sweep's wind made mass-conserving: blocked air builds pressure and is
  /// pushed around and over obstacles and through gaps, while low-wind shadows behind obstacles remain.
  /// Units: the reference's units times Params.ReferenceScale. Offline / tests: free stream at sky height = 1.
  /// Live: average-wind units (ReferenceScale = the weather's wind), so the fans' pinned flows and the wind
  /// are one flow: jets bend in a crosswind, a headwind pushes them back, fans pull air in from behind.
  /// The GPU version is AirFlow.compute (same phases, layouts and edge rules).
  ///
  /// Performance (Unity's Mono does little inlining): per-face data (open, along a wall, porous drag,
  /// reference flow) is precomputed; the step loops use flat index arithmetic on local variables only.
  /// </summary>
  public sealed partial class AirFlowSimulation : IAirCells {

    public WindGrid Grid { get; }
    public AirFlowParams Params { get; set; }
    public int Steps { get; private set; }

    /// <summary>Largest pressure change in the last step (settling indicator). Not computed on the GPU.</summary>
    public float LastResidual { get; private set; }

    /// <summary>Thread cap for parallel steps (-1 = no cap). Keeps CPU free for the game.</summary>
    public int MaxParallelism {
      get => _parallel.MaxDegreeOfParallelism;
      set => _parallel = new ParallelOptions { MaxDegreeOfParallelism = value };
    }

    private readonly int _nx, _ny, _nz;
    private readonly bool _buildFaceData;
    private readonly float[] _pressure;
    private float[] _fx, _fy, _fz;                   // face flows
    private readonly float[] _refFx, _refFy;         // reference (sweep) flow per face; vertical is 0
    private readonly byte[] _openX, _openY, _openZ;  // 1 = air can pass the face
    private readonly byte[] _wallX, _wallY, _wallZ;  // 1 = open face running along a solid surface
    private readonly byte[] _dragX, _dragY, _dragZ;  // porous drag: the larger of the two cells' WindGrid.Drag
    private float[] _prevX, _prevY, _prevZ;          // face flows before the transport phase (swapped with them)
    private readonly float[] _refSpeed;
    private readonly bool[] _solid;
    private readonly float[] _residuals;
    private float _dirX = 1f, _dirY;
    private ParallelOptions _parallel = new() { MaxDegreeOfParallelism = -1 };

    /// <param name="buildFaceData">False when the GPU steps the flow (it builds its own face data).</param>
    public AirFlowSimulation(WindGrid grid, AirFlowParams p, bool buildFaceData = true) {
      Grid = grid;
      Params = p;
      _buildFaceData = buildFaceData;
      _nx = grid.Nx;
      _ny = grid.Ny;
      _nz = grid.Nz;
      _pressure = new float[grid.CellCount];
      _refSpeed = new float[grid.CellCount];
      _solid = new bool[grid.CellCount];
      _fx = new float[grid.FaceCountX];
      _fy = new float[grid.FaceCountY];
      _fz = new float[grid.FaceCountZ];
      _prevX = buildFaceData ? new float[_fx.Length] : Array.Empty<float>();
      _prevY = buildFaceData ? new float[_fy.Length] : Array.Empty<float>();
      _prevZ = buildFaceData ? new float[_fz.Length] : Array.Empty<float>();
      _residuals = new float[_nz];
      if (buildFaceData) {
        _refFx = new float[_fx.Length];
        _refFy = new float[_fy.Length];
        _openX = new byte[_fx.Length];
        _openY = new byte[_fy.Length];
        _openZ = new byte[_fz.Length];
        _wallX = new byte[_fx.Length];
        _wallY = new byte[_fy.Length];
        _wallZ = new byte[_fz.Length];
        _dragX = new byte[_fx.Length];
        _dragY = new byte[_fy.Length];
        _dragZ = new byte[_fz.Length];
      }
      RefreshSolidity();
    }

    /// <summary>Re-reads solid cells and porous drag from the grid (call after the grid changed).</summary>
    public void RefreshSolidity() {
      var solidity = Grid.Solidity;
      for (var i = 0; i < _solid.Length; i++) {
        _solid[i] = solidity[i] >= WindGrid.SolidByte;
        if (_solid[i]) {
          _refSpeed[i] = 0f;
        }
      }
      BuildFaces();
      if (_requestedPins.Length > 0) {
        BalancePins();
      }
    }

    // ---- GPU backend hooks: the GPU steps the flow; this instance keeps solidity and the reference
    // speeds on the CPU (inputs for the GPU) and receives the face flows back for sampling. -----------

    internal float[] FlowsX => _fx;
    internal float[] FlowsY => _fy;
    internal float[] FlowsZ => _fz;
    /// <summary>Pressure per cell (the GPU backend reads its pressure back into this for the overlay).</summary>
    internal float[] PressureValues => _pressure;
    internal float[] ReferenceSpeeds => _refSpeed;
    internal float DirectionX => _dirX;
    internal float DirectionY => _dirY;

    /// <summary>Counts steps taken on the GPU.</summary>
    internal void AddSteps(int count) => Steps += count;

    // ---- Fans: pinned face flows (FanPins), held fixed after every flow update. ----------------------------

    private FacePin[] _pins = Array.Empty<FacePin>();

    /// <summary>
    /// Face flows held fixed after every flow update (the fans). Replaces the previous pins. A face pinned more
    /// than once (two fans' outlets meeting) gets one pin with the mean flow: the GPU writes pins in no set order.
    /// </summary>
    public void SetPins(IReadOnlyList<FacePin> pins) {
      var copy = new List<FacePin>(pins.Count);
      var slots = new Dictionary<(uint, uint), int>();
      var counts = new List<int>(pins.Count);
      for (var i = 0; i < pins.Count; i++) {
        var pin = pins[i];
        if (!float.IsFinite(pin.Flow)) {
          continue;  // a bad pin would poison the whole flow
        }
        if (slots.TryGetValue((pin.Axis, pin.Face), out var slot)) {
          var shared = copy[slot];
          shared.Flow += (pin.Flow - shared.Flow) / ++counts[slot];
          copy[slot] = shared;
        } else {
          slots.Add((pin.Axis, pin.Face), copy.Count);
          copy.Add(pin);
          counts.Add(1);
        }
      }
      _requestedPins = copy.ToArray();
      BalancePins();
    }

    private FacePin[] _requestedPins = Array.Empty<FacePin>();
    private readonly PinBalance _pinBalance = new();

    // Again after the solid cells change: a room may have been sealed or opened around a fan.
    // _pins is swapped whole, so a step running on a worker sees the old or the new set.
    private void BalancePins() => _pins = _pinBalance.Apply(Grid, _solid, _requestedPins);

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

    // ---- Face data (GPU: BuildFacesX / Y / Z) --------------------------------------------------------
    //
    // Per face: open (neither cell solid; outside the map counts as open air), along a wall (an open face whose
    // cells touch a solid cell across the flow, or the ground), porous drag (the larger of its two cells', 0
    // outside the map) and the reference flow (the mean reference speed of its cells along the flow direction).

    /// <summary>Recomputes the face data from _solid, _refSpeed and the grid's drag.</summary>
    private void BuildFaces() {
      if (!_buildFaceData) {
        return;
      }
      int nx = _nx, ny = _ny, nz = _nz;
      for (var cz = 0; cz < nz; cz++) {
        for (var cy = 0; cy < ny; cy++) {
          var f = Grid.FaceX(0, cy, cz);
          for (var xf = 0; xf <= nx; xf++, f++) {
            var open = !SolidAt(xf - 1, cy, cz) && !SolidAt(xf, cy, cz);
            _openX[f] = Flag(open);
            _wallX[f] = Flag(open && (WallAcrossX(xf - 1, cy, cz) || WallAcrossX(xf, cy, cz)));
            _dragX[f] = Math.Max(DragAt(xf - 1, cy, cz), DragAt(xf, cy, cz));
            _refFx[f] = open ? MeanReference(xf - 1, cy, cz, xf, cy, cz) * _dirX : 0f;
          }
        }
        for (var yf = 0; yf <= ny; yf++) {
          var f = Grid.FaceY(0, yf, cz);
          for (var cx = 0; cx < nx; cx++, f++) {
            var open = !SolidAt(cx, yf - 1, cz) && !SolidAt(cx, yf, cz);
            _openY[f] = Flag(open);
            _wallY[f] = Flag(open && (WallAcrossY(cx, yf - 1, cz) || WallAcrossY(cx, yf, cz)));
            _dragY[f] = Math.Max(DragAt(cx, yf - 1, cz), DragAt(cx, yf, cz));
            _refFy[f] = open ? MeanReference(cx, yf - 1, cz, cx, yf, cz) * _dirY : 0f;
          }
        }
      }
      // Vertical faces: the ground (zf = 0) is closed; the top (zf = nz) is open to the sky unless the cell
      // below is solid.
      for (var zf = 0; zf <= nz; zf++) {
        for (var cy = 0; cy < ny; cy++) {
          var f = Grid.FaceZ(0, cy, zf);
          for (var cx = 0; cx < nx; cx++, f++) {
            var open = zf > 0 && !SolidAt(cx, cy, zf - 1) && !SolidAt(cx, cy, zf);
            _openZ[f] = Flag(open);
            _wallZ[f] = Flag(open && (WallAcrossZ(cx, cy, zf - 1) || WallAcrossZ(cx, cy, zf)));
            _dragZ[f] = Math.Max(DragAt(cx, cy, zf - 1), DragAt(cx, cy, zf));
          }
        }
      }
    }

    private static byte Flag(bool value) => value ? (byte) 1 : (byte) 0;

    private bool InGrid(int cx, int cy, int cz) =>
        cx >= 0 && cx < _nx && cy >= 0 && cy < _ny && cz >= 0 && cz < _nz;

    private bool SolidAt(int cx, int cy, int cz) => InGrid(cx, cy, cz) && _solid[Grid.Index(cx, cy, cz)];

    private byte DragAt(int cx, int cy, int cz) => InGrid(cx, cy, cz) ? Grid.Drag[Grid.Index(cx, cy, cz)] : (byte) 0;

    // A cell of an x (y, z) face touching a solid surface across that axis; the ground counts for x and y faces.
    private bool WallAcrossX(int cx, int cy, int cz) =>
        InGrid(cx, cy, cz) && (cz == 0 || SolidAt(cx, cy - 1, cz) || SolidAt(cx, cy + 1, cz)
                               || SolidAt(cx, cy, cz - 1) || SolidAt(cx, cy, cz + 1));

    private bool WallAcrossY(int cx, int cy, int cz) =>
        InGrid(cx, cy, cz) && (cz == 0 || SolidAt(cx - 1, cy, cz) || SolidAt(cx + 1, cy, cz)
                               || SolidAt(cx, cy, cz - 1) || SolidAt(cx, cy, cz + 1));

    private bool WallAcrossZ(int cx, int cy, int cz) =>
        InGrid(cx, cy, cz) && (SolidAt(cx - 1, cy, cz) || SolidAt(cx + 1, cy, cz)
                               || SolidAt(cx, cy - 1, cz) || SolidAt(cx, cy + 1, cz));

    /// <summary>Mean reference speed of a face's two cells, of those inside the map.</summary>
    private float MeanReference(int ax, int ay, int az, int bx, int by, int bz) {
      float sum = 0f;
      var n = 0;
      if (InGrid(ax, ay, az)) {
        sum += _refSpeed[Grid.Index(ax, ay, az)];
        n++;
      }
      if (InGrid(bx, by, bz)) {
        sum += _refSpeed[Grid.Index(bx, by, bz)];
        n++;
      }
      return n > 0 ? sum / n : 0f;
    }

    // ---- Reference wind ------------------------------------------------------------------------------

    /// <summary>Sets the reference wind (normalised speeds per cell + horizontal flow direction).</summary>
    public void SetReference(Func<int, int, int, float> speedAt, float flowAngle, bool parallel = true) {
      _dirX = (float) Math.Cos(flowAngle);
      _dirY = (float) Math.Sin(flowAngle);
      void Slice(int cz) {
        for (var cy = 0; cy < _ny; cy++) {
          for (var cx = 0; cx < _nx; cx++) {
            var i = Grid.Index(cx, cy, cz);
            var speed = _solid[i] ? 0f : speedAt(cx, cy, cz);
            _refSpeed[i] = float.IsFinite(speed) ? speed : 0f;
          }
        }
      }
      if (parallel) {
        Parallel.For(0, _nz, _parallel, Slice);
      } else {
        for (var cz = 0; cz < _nz; cz++) {
          Slice(cz);
        }
      }
      BuildFaces();
    }

    /// <summary>Reference wind taken from a precomputed sweep field.</summary>
    public void SetReference(WindField sweep, float flowAngle, bool parallel = true) =>
        SetReference((cx, cy, cz) => sweep.SampleCell(cx, cy, cz, flowAngle), flowAngle, parallel);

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

    // ---- Steps ---------------------------------------------------------------------------------------

    /// <summary>Steps until settled (or MaxSettleSteps). Returns the steps taken.</summary>
    public int Settle(bool parallel = true) {
      var start = Steps;
      for (var s = 0; s < Params.MaxSettleSteps; s++) {
        Step(parallel);
        // The residual starts small (the flow starts at the reference, pressure 0) and grows while pressure
        // builds up: don't stop in the first steps.
        if (LastResidual < Params.SettleTolerance && s > 10) {
          break;
        }
      }
      return Steps - start;
    }

    public void Step(bool parallel = true) {
      var p = Params;
      float alpha = p.PressureToFlow, beta = p.FlowToPressure, keep = 1f - p.Relaxation;
      var toward = p.Relaxation * p.ReferenceScale;  // relaxation weight of the reference face flows
      var porous = p.PorousDrag / 255f;
      var dt = p.AdvectionStep();
      var keepWall = 1f - CoreMath.Clamp01(p.WallFriction);
      var transport = dt > 0f || keepWall < 1f;
      if (transport) {
        // Transport reads the current flows and writes the other set, which becomes current. It may hold stale
        // values: every face is rewritten (closed ones by UpdateFlows) except the ground, which stays 0 in both.
        (_fx, _prevX) = (_prevX, _fx);
        (_fy, _prevY) = (_prevY, _fy);
        (_fz, _prevZ) = (_prevZ, _fz);
      }
      if (parallel) {
        if (transport) {
          Parallel.For(0, _nz, _parallel, cz => Transport(cz, dt, keepWall));
        }
        Parallel.For(0, _nz, _parallel, cz => UpdateFlows(cz, alpha, keep, toward, porous));
        ApplyPins();
        Parallel.For(0, _nz, _parallel, cz => _residuals[cz] = UpdatePressure(cz, beta));
      } else {
        for (var cz = 0; transport && cz < _nz; cz++) {
          Transport(cz, dt, keepWall);
        }
        for (var cz = 0; cz < _nz; cz++) {
          UpdateFlows(cz, alpha, keep, toward, porous);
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
    // The velocity across a face is the mean of the 4 faces of the other axis around it (2 per cell on its
    // two sides); on the map edge the missing side is replaced by the inside cell (c0 / c1, r0 / r1, l0 / l1).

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
            value = CoreMath.Trilinear(px, xf - OneCell(dt * value), cy - OneCell(dt * v), zc - OneCell(dt * w),
                                       nx + 1, ny, nz);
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
            value = CoreMath.Trilinear(py, cx - OneCell(dt * u), yf - OneCell(dt * value), zc - OneCell(dt * w),
                                       nx, ny + 1, nz);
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
            value = CoreMath.Trilinear(pz, cx - OneCell(dt * u), cy - OneCell(dt * v), zf - OneCell(dt * value),
                                       nx, ny, nz + 1);
          }
          fz[f] = wallZ[f] != 0 ? value * keepWall : value;
        }
      }
    }

    /// <summary>Backtrace displacement, clamped to one cell (CFL).</summary>
    private static float OneCell(float d) => d < -1f ? -1f : d > 1f ? 1f : d;

    // ---- Phase 1: face flows (reads pressure, writes flows) --------------------------------------------
    //
    // A face keeps keep * (1 - porous * drag) of its flow, gets toward * its reference flow and is pushed by the
    // pressure difference of its two cells (0 outside the map: the open reservoir). Vertical reference flow is 0.

    private void UpdateFlows(int cz, float alpha, float keep, float toward, float porous) {
      int nx = _nx, ny = _ny, nz = _nz;
      float[] pressure = _pressure, fx = _fx, fy = _fy, fz = _fz, refFx = _refFx, refFy = _refFy;
      byte[] openX = _openX, openY = _openY, openZ = _openZ, dragX = _dragX, dragY = _dragY, dragZ = _dragZ;
      for (var cy = 0; cy < ny; cy++) {
        var cell = nx * (cy + ny * cz);
        var face = (nx + 1) * (cy + ny * cz);
        for (var xf = 0; xf <= nx; xf++) {
          var f = face + xf;
          if (openX[f] == 0) {
            fx[f] = 0f;
            continue;
          }
          var pa = xf > 0 ? pressure[cell + xf - 1] : 0f;
          var pb = xf < nx ? pressure[cell + xf] : 0f;
          fx[f] = keep * (1f - porous * dragX[f]) * fx[f] + toward * refFx[f] + alpha * (pa - pb);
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
          fy[f] = keep * (1f - porous * dragY[f]) * fy[f] + toward * refFy[f] + alpha * (pa - pb);
        }
      }
      // This slice owns its top z face (zf = cz + 1).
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
        fz[f] = keep * (1f - porous * dragZ[f]) * fz[f] + alpha * (pressure[below + i] - pAbove);
      }
    }

    // ---- Phase 2: pressure (reads flows, writes pressure) ---------------------------------------------

    private float UpdatePressure(int cz, float beta) {
      int nx = _nx, ny = _ny;
      float[] pressure = _pressure, fx = _fx, fy = _fy, fz = _fz;
      var solid = _solid;
      var layer = nx * ny;
      var maxChange = 0f;
      for (var cy = 0; cy < ny; cy++) {
        var cell = nx * (cy + ny * cz);
        var xFace = (nx + 1) * (cy + ny * cz);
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

    // ---- Output (safe to call while a step runs on another thread: may mix two steps) -----------------

    /// <summary>Cell-centred wind speed (face flows averaged per axis).</summary>
    public float Speed(int cx, int cy, int cz) {
      if (_solid[Grid.Index(cx, cy, cz)]) {
        return 0f;
      }
      Velocity(cx, cy, cz, out var vx, out var vy, out var vz);
      return (float) Math.Sqrt(vx * vx + vy * vy + vz * vz);
    }

    public void Velocity(int cx, int cy, int cz, out float vx, out float vy, out float vz) {
      var g = Grid;
      vx = 0.5f * (_fx[g.FaceX(cx, cy, cz)] + _fx[g.FaceX(cx + 1, cy, cz)]);
      vy = 0.5f * (_fy[g.FaceY(cx, cy, cz)] + _fy[g.FaceY(cx, cy + 1, cz)]);
      vz = 0.5f * (_fz[g.FaceZ(cx, cy, cz)] + _fz[g.FaceZ(cx, cy, cz + 1)]);
    }

    /// <summary>Speed at a grid-space point in voxel units (tile centre = x + 0.5), trilinear over open cells.</summary>
    public float SampleSpeed(float x, float y, float z) => SampleOpenCells(x, y, z, false);

    /// <summary>
    /// Pressure at a grid-space point (voxel units), trilinear over open cells, relative to the open sky and map
    /// edges (0): high where air is pushed against something, low in the lee.
    /// </summary>
    public float SamplePressure(float x, float y, float z) => SampleOpenCells(x, y, z, true);

    /// <summary>Trilinear over the open cells around a point: solid cells don't drag the value down.</summary>
    private float SampleOpenCells(float x, float y, float z, bool pressure) {
      var g = Grid;
      var u = g.CellCoordX(x) - 0.5f;
      var v = g.CellCoordY(y) - 0.5f;
      var w = g.CellCoordZ(z) - 0.5f;
      int x0 = (int) Math.Floor(u), y0 = (int) Math.Floor(v), z0 = (int) Math.Floor(w);
      float fx = u - x0, fy = v - y0, fz = w - z0;
      float sum = 0f, weightSum = 0f;
      for (var dz = 0; dz <= 1; dz++) {
        var cz = CoreMath.Clamp(z0 + dz, 0, _nz - 1);
        var wz = dz == 0 ? 1f - fz : fz;
        for (var dy = 0; dy <= 1; dy++) {
          var cy = CoreMath.Clamp(y0 + dy, 0, _ny - 1);
          var wyz = wz * (dy == 0 ? 1f - fy : fy);
          for (var dx = 0; dx <= 1; dx++) {
            var cx = CoreMath.Clamp(x0 + dx, 0, _nx - 1);
            var weight = wyz * (dx == 0 ? 1f - fx : fx);
            var i = g.Index(cx, cy, cz);
            if (weight <= 0f || _solid[i]) {
              continue;
            }
            sum += weight * (pressure ? _pressure[i] : Speed(cx, cy, cz));
            weightSum += weight;
          }
        }
      }
      return weightSum > 0f ? sum / weightSum : 0f;
    }

    /// <summary>Velocity of the cell containing a grid-space point (voxel units). False inside solid cells.</summary>
    public bool SampleVelocity(float x, float y, float z, out float vx, out float vy, out float vz) {
      var g = Grid;
      var cx = CoreMath.Clamp((int) Math.Floor(g.CellCoordX(x)), 0, _nx - 1);
      var cy = CoreMath.Clamp((int) Math.Floor(g.CellCoordY(y)), 0, _ny - 1);
      var cz = CoreMath.Clamp((int) Math.Floor(g.CellCoordZ(z)), 0, _nz - 1);
      if (_solid[g.Index(cx, cy, cz)]) {
        vx = vy = vz = 0f;
        return false;
      }
      Velocity(cx, cy, cz, out vx, out vy, out vz);
      return true;
    }

    public bool IsSolid(int cellIndex) => _solid[cellIndex];

    /// <summary>Solid cells (read only; for the smog's inner loop).</summary>
    internal bool[] SolidCells => _solid;

    public bool IsOpen(int cx, int cy, int cz) => !_solid[Grid.Index(cx, cy, cz)];

    public float Pressure(int cx, int cy, int cz) => _pressure[Grid.Index(cx, cy, cz)];

    /// <summary>Reference speed (the sweep's pattern, before ReferenceScale) of a cell index.</summary>
    public float ReferenceSpeedAt(int cellIndex) => _refSpeed[cellIndex];

  }
}
