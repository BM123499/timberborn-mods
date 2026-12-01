using System;
using System.Threading.Tasks;

namespace BeaverBreeze.Core.AirFlow {
  /// <summary>
  /// Water-like air flow ("virtual pipes"), on the WindGrid cells.
  ///
  /// State: pressure per cell, flow per cell face (x, y and vertical). Each step:
  ///   1. face flow  F += alpha * (p_from - p_to)            pressure pushes air (like water height)
  ///                 F += gamma * (F_ref - F)                relax toward the sweep's wind (keeps shadows)
  ///      solid faces carry nothing; the ground is closed; map edges and sky are an open reservoir (p = 0)
  ///   2. pressure   p -= beta * (outflow - inflow)          like water depth
  /// When settled, the flow is the sweep's wind made mass-conserving: blocked air builds pressure and is
  /// pushed around and over obstacles and through gaps, while low-wind shadows behind obstacles remain.
  /// Units: free stream at sky height = 1.
  ///
  /// Performance (Unity's Mono does little inlining): which faces are open and the reference flow
  /// per face are precomputed; the step loops use flat index arithmetic on local variables only.
  /// </summary>
  public sealed class AirFlowSimulation {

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
    private readonly float[] _refSpeed;
    private readonly bool[] _solid;
    private readonly float[] _residuals;
    private float _dirX = 1f, _dirY;

    public AirFlowSimulation(WindGrid grid, AirFlowParams p) {
      Grid = grid;
      Params = p;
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

    /// <summary>Recomputes open-face flags and reference face flows from _solid and _refSpeed.</summary>
    private void BuildFaces() {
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
    }

    /// <summary>Sets the reference wind (normalised speeds per cell + horizontal flow direction).</summary>
    public void SetReference(Func<int, int, int, float> speedAt, float flowAngle, bool parallel = true) {
      _dirX = (float) Math.Cos(flowAngle);
      _dirY = (float) Math.Sin(flowAngle);
      void Slice(int cz) {
        for (var cy = 0; cy < _ny; cy++) {
          for (var cx = 0; cx < _nx; cx++) {
            var i = cx + _nx * (cy + _ny * cz);
            _refSpeed[i] = _solid[i] ? 0f : speedAt(cx, cy, cz);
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

    /// <summary>Starts from the reference flow with zero pressure.</summary>
    public void ResetToReference() {
      Array.Clear(_pressure, 0, _pressure.Length);
      Array.Clear(_fz, 0, _fz.Length);
      Array.Copy(_refFx, _fx, _fx.Length);
      Array.Copy(_refFy, _fy, _fy.Length);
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
      if (parallel) {
        var options = new ParallelOptions { MaxDegreeOfParallelism = MaxParallelism };
        Parallel.For(0, _nz, options, cz => UpdateFlows(cz, alpha, gamma));
        Parallel.For(0, _nz, options, cz => _residuals[cz] = UpdatePressure(cz, beta));
      } else {
        for (var cz = 0; cz < _nz; cz++) {
          UpdateFlows(cz, alpha, gamma);
        }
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

    // ---- Phase 1: face flows (reads pressure, writes flows) --------------------------------------

    private void UpdateFlows(int cz, float alpha, float gamma) {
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
        fx[face] = openX[face] != 0 ? keep * fx[face] + gamma * refFx[face] - alpha * pressure[cell] : 0f;
        for (var xf = 1; xf < nx; xf++) {
          var f = face + xf;
          fx[f] = openX[f] != 0
              ? keep * fx[f] + gamma * refFx[f] + alpha * (pressure[cell + xf - 1] - pressure[cell + xf])
              : 0f;
        }
        var last = face + nx;
        fx[last] = openX[last] != 0 ? keep * fx[last] + gamma * refFx[last] + alpha * pressure[cell + nx - 1] : 0f;
      }

      // y faces
      var sliceCells = nx * ny * cz;
      var yFaceSlice = nx * (ny + 1) * cz;
      for (var cx = 0; cx < nx; cx++) {
        var f0 = yFaceSlice + cx;
        fy[f0] = openY[f0] != 0 ? keep * fy[f0] + gamma * refFy[f0] - alpha * pressure[sliceCells + cx] : 0f;
      }
      for (var yf = 1; yf < ny; yf++) {
        var faceRow = yFaceSlice + nx * yf;
        var cellA = sliceCells + nx * (yf - 1);
        var cellB = sliceCells + nx * yf;
        for (var cx = 0; cx < nx; cx++) {
          var f = faceRow + cx;
          fy[f] = openY[f] != 0
              ? keep * fy[f] + gamma * refFy[f] + alpha * (pressure[cellA + cx] - pressure[cellB + cx])
              : 0f;
        }
      }
      {
        var faceRow = yFaceSlice + nx * ny;
        var cellA = sliceCells + nx * (ny - 1);
        for (var cx = 0; cx < nx; cx++) {
          var f = faceRow + cx;
          fy[f] = openY[f] != 0 ? keep * fy[f] + gamma * refFy[f] + alpha * pressure[cellA + cx] : 0f;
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

    public float Pressure(int cx, int cy, int cz) => _pressure[Grid.Index(cx, cy, cz)];

    public float ReferenceSpeed(int cx, int cy, int cz) => _refSpeed[Grid.Index(cx, cy, cz)];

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
