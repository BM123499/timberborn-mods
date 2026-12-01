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
    private readonly float[] _fx, _fy, _fz;
    private readonly float[] _refSpeed;
    private readonly bool[] _solid;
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
      RefreshSolidity();
    }

    private int Fx(int xf, int cy, int cz) => xf + (_nx + 1) * (cy + _ny * cz);
    private int Fy(int cx, int yf, int cz) => cx + _nx * (yf + (_ny + 1) * cz);
    private int Fz(int cx, int cy, int zf) => cx + _nx * (cy + _ny * zf);

    /// <summary>Re-reads solid cells from the grid (call after the grid changed).</summary>
    public void RefreshSolidity() {
      var threshold = (byte) 128;
      for (var i = 0; i < _solid.Length; i++) {
        _solid[i] = Grid.Solidity[i] >= threshold;
      }
    }

    /// <summary>Sets the reference wind (normalised speeds per cell + horizontal flow direction).</summary>
    public void SetReference(Func<int, int, int, float> speedAt, float flowAngle, bool parallel = true) {
      _dirX = (float) Math.Cos(flowAngle);
      _dirY = (float) Math.Sin(flowAngle);
      void Slice(int cz) {
        for (var cy = 0; cy < _ny; cy++) {
          for (var cx = 0; cx < _nx; cx++) {
            var i = Grid.Index(cx, cy, cz);
            _refSpeed[i] = _solid[i] ? 0f : speedAt(cx, cy, cz);
          }
        }
      }
      if (parallel) {
        Parallel.For(0, _nz, Slice);
      } else {
        for (var cz = 0; cz < _nz; cz++) {
          Slice(cz);
        }
      }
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
      for (var cz = 0; cz < _nz; cz++) {
        for (var cy = 0; cy < _ny; cy++) {
          for (var xf = 0; xf <= _nx; xf++) {
            _fx[Fx(xf, cy, cz)] = IsBlockedX(xf, cy, cz) ? 0f : RefX(xf, cy, cz);
          }
        }
        for (var yf = 0; yf <= _ny; yf++) {
          for (var cx = 0; cx < _nx; cx++) {
            _fy[Fy(cx, yf, cz)] = IsBlockedY(cx, yf, cz) ? 0f : RefY(cx, yf, cz);
          }
        }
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
      var options = new ParallelOptions { MaxDegreeOfParallelism = MaxParallelism };
      if (parallel) {
        Parallel.For(0, _nz, options, UpdateFlows);
      } else {
        for (var cz = 0; cz < _nz; cz++) {
          UpdateFlows(cz);
        }
      }
      var residuals = new float[_nz];
      if (parallel) {
        Parallel.For(0, _nz, options, cz => residuals[cz] = UpdatePressure(cz));
      } else {
        for (var cz = 0; cz < _nz; cz++) {
          residuals[cz] = UpdatePressure(cz);
        }
      }
      var max = 0f;
      foreach (var r in residuals) {
        max = Math.Max(max, r);
      }
      LastResidual = max;
      Steps++;
    }

    // ---- Phase 1: face flows -------------------------------------------------------------------

    private void UpdateFlows(int cz) {
      var alpha = Params.PressureToFlow;
      var gamma = Params.Relaxation;
      var keep = 1f - gamma;
      for (var cy = 0; cy < _ny; cy++) {
        for (var xf = 0; xf <= _nx; xf++) {
          var f = Fx(xf, cy, cz);
          if (IsBlockedX(xf, cy, cz)) {
            _fx[f] = 0f;
            continue;
          }
          var pa = xf > 0 ? _pressure[Grid.Index(xf - 1, cy, cz)] : 0f;
          var pb = xf < _nx ? _pressure[Grid.Index(xf, cy, cz)] : 0f;
          _fx[f] = keep * _fx[f] + gamma * RefX(xf, cy, cz) + alpha * (pa - pb);
        }
      }
      for (var yf = 0; yf <= _ny; yf++) {
        for (var cx = 0; cx < _nx; cx++) {
          var f = Fy(cx, yf, cz);
          if (IsBlockedY(cx, yf, cz)) {
            _fy[f] = 0f;
            continue;
          }
          var pa = yf > 0 ? _pressure[Grid.Index(cx, yf - 1, cz)] : 0f;
          var pb = yf < _ny ? _pressure[Grid.Index(cx, yf, cz)] : 0f;
          _fy[f] = keep * _fy[f] + gamma * RefY(cx, yf, cz) + alpha * (pa - pb);
        }
      }
      // Vertical faces: this slice owns its top face (zf = cz + 1). The ground face (zf = 0) stays closed.
      var zf = cz + 1;
      for (var cy = 0; cy < _ny; cy++) {
        for (var cx = 0; cx < _nx; cx++) {
          var f = Fz(cx, cy, zf);
          var below = Grid.Index(cx, cy, cz);
          var aboveInside = zf < _nz;
          if (_solid[below] || (aboveInside && _solid[Grid.Index(cx, cy, zf)])) {
            _fz[f] = 0f;
            continue;
          }
          var pa = _pressure[below];
          var pb = aboveInside ? _pressure[Grid.Index(cx, cy, zf)] : 0f;
          _fz[f] = keep * _fz[f] + alpha * (pa - pb);
        }
      }
    }

    private bool IsBlockedX(int xf, int cy, int cz) =>
        (xf > 0 && _solid[Grid.Index(xf - 1, cy, cz)]) || (xf < _nx && _solid[Grid.Index(xf, cy, cz)])
        || (xf == 0 && _nx == 0);

    private bool IsBlockedY(int cx, int yf, int cz) =>
        (yf > 0 && _solid[Grid.Index(cx, yf - 1, cz)]) || (yf < _ny && _solid[Grid.Index(cx, yf, cz)]);

    /// <summary>Reference flow through an x face: mean reference speed of the open sides x direction.</summary>
    private float RefX(int xf, int cy, int cz) {
      float sum = 0;
      var n = 0;
      if (xf > 0) {
        sum += _refSpeed[Grid.Index(xf - 1, cy, cz)];
        n++;
      }
      if (xf < _nx) {
        sum += _refSpeed[Grid.Index(xf, cy, cz)];
        n++;
      }
      return n == 0 ? 0f : sum / n * _dirX;
    }

    private float RefY(int cx, int yf, int cz) {
      float sum = 0;
      var n = 0;
      if (yf > 0) {
        sum += _refSpeed[Grid.Index(cx, yf - 1, cz)];
        n++;
      }
      if (yf < _ny) {
        sum += _refSpeed[Grid.Index(cx, yf, cz)];
        n++;
      }
      return n == 0 ? 0f : sum / n * _dirY;
    }

    // ---- Phase 2: pressure ------------------------------------------------------------------------

    private float UpdatePressure(int cz) {
      var beta = Params.FlowToPressure;
      var maxChange = 0f;
      for (var cy = 0; cy < _ny; cy++) {
        for (var cx = 0; cx < _nx; cx++) {
          var i = Grid.Index(cx, cy, cz);
          if (_solid[i]) {
            _pressure[i] = 0f;
            continue;
          }
          var net = _fx[Fx(cx + 1, cy, cz)] - _fx[Fx(cx, cy, cz)]
                    + _fy[Fy(cx, cy + 1, cz)] - _fy[Fy(cx, cy, cz)]
                    + _fz[Fz(cx, cy, cz + 1)] - _fz[Fz(cx, cy, cz)];
          var change = beta * net;
          _pressure[i] -= change;
          var abs = Math.Abs(change);
          if (abs > maxChange) {
            maxChange = abs;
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
