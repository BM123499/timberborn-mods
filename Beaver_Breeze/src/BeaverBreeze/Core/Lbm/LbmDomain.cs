using System;
using System.Threading.Tasks;

namespace BeaverBreeze.Core.Lbm {
  /// <summary>
  /// D3Q19 Lattice Boltzmann solver on a box of Nx x Ny x Nz cubic cells.
  ///
  /// - Storage: structure-of-arrays, two buffers, one ghost layer around the box.
  /// - Step: fused pull-stream + collide (BGK with Smagorinsky LES).
  /// - Walls: halfway bounce-back. Porous cells: momentum damping (partially solid coarse cells).
  /// - Ghost cells: wall (bottom, or next to a wall), fixed equilibrium (inflow + top),
  ///   or zero-gradient outflow (copied from the interior each step).
  /// - Time averaging of speed and velocity after warm-up.
  /// </summary>
  public sealed partial class LbmDomain {

    /// <summary>Use the readable loop kernel instead of the generated unrolled one (tests only).</summary>
    public bool UseReferenceKernel { get; set; }

    public const byte Fluid = 0;
    public const byte Wall = 1;
    public const byte Fixed = 2;
    public const byte Outflow = 3;

    public int Nx { get; }
    public int Ny { get; }
    public int Nz { get; }
    public int Steps { get; private set; }
    public int AveragedSteps { get; private set; }

    private readonly LbmParams _p;
    private readonly int _sx, _sy, _cells;
    private readonly int[] _offset = new int[D3Q19.Q];
    private float[] _f, _g;
    private readonly byte[] _type;
    private readonly float[] _drag;
    private readonly int[] _wallMask;
    private int[] _outflowGhosts = Array.Empty<int>();
    private int[] _outflowSources = Array.Empty<int>();

    private readonly float[] _sumSpeed, _sumUx, _sumUy, _sumUz;

    public LbmDomain(int nx, int ny, int nz, LbmParams p) {
      Nx = nx;
      Ny = ny;
      Nz = nz;
      _p = p;
      _sx = nx + 2;
      _sy = ny + 2;
      _cells = _sx * _sy * (nz + 2);
      _f = new float[D3Q19.Q * _cells];
      _g = new float[D3Q19.Q * _cells];
      _type = new byte[_cells];
      _drag = new float[_cells];
      _wallMask = new int[_cells];
      var interior = nx * ny * nz;
      _sumSpeed = new float[interior];
      _sumUx = new float[interior];
      _sumUy = new float[interior];
      _sumUz = new float[interior];
      for (var i = 0; i < D3Q19.Q; i++) {
        _offset[i] = D3Q19.Cx[i] + _sx * (D3Q19.Cy[i] + _sy * D3Q19.Cz[i]);
      }
    }

    /// <summary>Padded index of interior (or ghost, -1..N) coordinates.</summary>
    public int Index(int x, int y, int z) => (x + 1) + _sx * ((y + 1) + _sy * (z + 1));

    private int InteriorIndex(int x, int y, int z) => x + Nx * (y + Ny * z);

    public void SetWall(int x, int y, int z) => _type[Index(x, y, z)] = Wall;

    public bool IsWall(int x, int y, int z) => _type[Index(x, y, z)] == Wall;

    /// <summary>Fraction of momentum removed per step (0..1) in a partially solid cell.</summary>
    public void SetDrag(int x, int y, int z, float drag) => _drag[Index(x, y, z)] = Math.Max(0f, Math.Min(1f, drag));

    public delegate void VelocityAt(int x, int y, int z, out float ux, out float uy, out float uz);

    /// <summary>
    /// Classifies ghost cells: bottom = wall; ghost next to an interior wall = wall;
    /// top = fixed equilibrium; sides = fixed equilibrium where the boundary velocity enters
    /// the domain, otherwise zero-gradient outflow. Call after walls are set.
    /// </summary>
    public void SetupBoundaries(VelocityAt boundaryVelocity) {
      var ghosts = new System.Collections.Generic.List<int>();
      var sources = new System.Collections.Generic.List<int>();
      for (var z = -1; z <= Nz; z++) {
        for (var y = -1; y <= Ny; y++) {
          for (var x = -1; x <= Nx; x++) {
            var inside = x >= 0 && x < Nx && y >= 0 && y < Ny && z >= 0 && z < Nz;
            if (inside) {
              continue;
            }
            var index = Index(x, y, z);
            int ix = Clamp(x, Nx - 1), iy = Clamp(y, Ny - 1), iz = Clamp(z, Nz - 1);
            if (z < 0 || _type[Index(ix, iy, iz)] == Wall) {
              _type[index] = Wall;
              continue;
            }
            boundaryVelocity(ix, iy, Math.Min(z, Nz - 1), out var ux, out var uy, out var uz);
            // Outward normal of the face(s) this ghost belongs to.
            var nx = x < 0 ? -1 : x >= Nx ? 1 : 0;
            var ny = y < 0 ? -1 : y >= Ny ? 1 : 0;
            var nz = z >= Nz ? 1 : 0;
            var entering = nx * ux + ny * uy + nz * uz < 0f;
            if (nz == 1 || entering) {
              _type[index] = Fixed;
              for (var i = 0; i < D3Q19.Q; i++) {
                var feq = D3Q19.Equilibrium(i, 1f, ux, uy, uz);
                _f[i * _cells + index] = feq;
                _g[i * _cells + index] = feq;
              }
            } else {
              _type[index] = Outflow;
              ghosts.Add(index);
              sources.Add(Index(ix, iy, iz));
            }
          }
        }
      }
      _outflowGhosts = ghosts.ToArray();
      _outflowSources = sources.ToArray();
      BuildWallMask();
    }

    /// <summary>Bit i set = the neighbour this cell pulls direction i from is a wall (bounce-back).</summary>
    private void BuildWallMask() {
      for (var z = 0; z < Nz; z++) {
        for (var y = 0; y < Ny; y++) {
          for (var x = 0; x < Nx; x++) {
            var index = Index(x, y, z);
            var mask = 0;
            for (var i = 1; i < D3Q19.Q; i++) {
              if (_type[index - _offset[i]] == Wall) {
                mask |= 1 << i;
              }
            }
            _wallMask[index] = mask;
          }
        }
      }
    }

    /// <summary>Fills all fluid cells with equilibrium at the given velocity (rho = 1).</summary>
    public void Initialize(VelocityAt velocity) {
      for (var z = 0; z < Nz; z++) {
        for (var y = 0; y < Ny; y++) {
          for (var x = 0; x < Nx; x++) {
            var index = Index(x, y, z);
            float ux = 0, uy = 0, uz = 0;
            if (_type[index] != Wall) {
              velocity(x, y, z, out ux, out uy, out uz);
            }
            for (var i = 0; i < D3Q19.Q; i++) {
              _f[i * _cells + index] = D3Q19.Equilibrium(i, 1f, ux, uy, uz);
            }
          }
        }
      }
    }

    /// <summary>Runs warm-up then averaging; pass length = cells along the longest side / free stream.</summary>
    public void Run(float warmupPasses, float averagePasses, bool parallel) {
      var pass = Math.Max(Nx, Ny) / Math.Max(1e-3f, _p.FreeStreamSpeed);
      var warmup = (int) Math.Ceiling(warmupPasses * pass);
      var average = Math.Max(1, (int) Math.Ceiling(averagePasses * pass));
      for (var s = 0; s < warmup; s++) {
        Step(false, parallel);
      }
      for (var s = 0; s < average; s++) {
        Step(true, parallel);
      }
    }

    public void Step(bool accumulate, bool parallel) {
      // Zero-gradient outflow: ghosts copy the post-collision populations of their interior neighbour.
      for (var k = 0; k < _outflowGhosts.Length; k++) {
        int ghost = _outflowGhosts[k], source = _outflowSources[k];
        for (var i = 0; i < D3Q19.Q; i++) {
          _f[i * _cells + ghost] = _f[i * _cells + source];
        }
      }
      if (parallel) {
        Parallel.For(0, Nz, z => StepSliceDispatch(z, accumulate));
      } else {
        for (var z = 0; z < Nz; z++) {
          StepSliceDispatch(z, accumulate);
        }
      }
      (_f, _g) = (_g, _f);
      Steps++;
      if (accumulate) {
        AveragedSteps++;
      }
    }

    private void StepSliceDispatch(int z, bool accumulate) {
      if (UseReferenceKernel) {
        StepSlice(z, accumulate);
      } else {
        StepSliceUnrolled(z, accumulate);
      }
    }

    /// <summary>Readable reference kernel; LbmDomain.Kernel.g.cs is the fast generated equivalent.</summary>
    private void StepSlice(int z, bool accumulate) {
      var fi = new float[D3Q19.Q];
      var cells = _cells;
      var f = _f;
      var g = _g;
      var cx = D3Q19.Cx;
      var cy = D3Q19.Cy;
      var cz = D3Q19.Cz;
      var w = D3Q19.W;
      var opposite = D3Q19.Opposite;
      var tau0 = _p.Tau;
      var smag = 18f * _p.Smagorinsky * _p.Smagorinsky;

      for (var y = 0; y < Ny; y++) {
        var index = Index(0, y, z);
        for (var x = 0; x < Nx; x++, index++) {
          if (_type[index] == Wall) {
            continue;
          }
          // Pull streaming with halfway bounce-back from walls.
          float rho = 0, mx = 0, my = 0, mz = 0;
          for (var i = 0; i < D3Q19.Q; i++) {
            var source = index - _offset[i];
            var value = _type[source] == Wall ? f[opposite[i] * cells + index] : f[i * cells + source];
            fi[i] = value;
            rho += value;
            mx += cx[i] * value;
            my += cy[i] * value;
            mz += cz[i] * value;
          }
          if (rho < 1e-4f) {
            rho = 1e-4f;
          }
          var ux = mx / rho;
          var uy = my / rho;
          var uz = mz / rho;
          var uu = ux * ux + uy * uy + uz * uz;

          // Non-equilibrium momentum flux for the Smagorinsky model.
          float pxx = 0, pyy = 0, pzz = 0, pxy = 0, pxz = 0, pyz = 0;
          for (var i = 0; i < D3Q19.Q; i++) {
            var cu = cx[i] * ux + cy[i] * uy + cz[i] * uz;
            var neq = fi[i] - w[i] * rho * (1f + 3f * cu + 4.5f * cu * cu - 1.5f * uu);
            pxx += cx[i] * cx[i] * neq;
            pyy += cy[i] * cy[i] * neq;
            pzz += cz[i] * cz[i] * neq;
            pxy += cx[i] * cy[i] * neq;
            pxz += cx[i] * cz[i] * neq;
            pyz += cy[i] * cz[i] * neq;
          }
          var tau = tau0;
          if (smag > 0f) {
            var q = (float) Math.Sqrt(pxx * pxx + pyy * pyy + pzz * pzz
                                      + 2f * (pxy * pxy + pxz * pxz + pyz * pyz));
            tau = 0.5f * (tau0 + (float) Math.Sqrt(tau0 * tau0 + smag * q / rho));
          }
          var omega = 1f / tau;

          // Porous cells: remove a fraction of the momentum (mass conserving).
          var drag = _drag[index];
          float dux = ux, duy = uy, duz = uz, duu = uu;
          if (drag > 0f) {
            var keep = 1f - drag;
            dux = ux * keep;
            duy = uy * keep;
            duz = uz * keep;
            duu = dux * dux + duy * duy + duz * duz;
          }

          for (var i = 0; i < D3Q19.Q; i++) {
            var cu = cx[i] * ux + cy[i] * uy + cz[i] * uz;
            var feq = w[i] * rho * (1f + 3f * cu + 4.5f * cu * cu - 1.5f * uu);
            var post = fi[i] - omega * (fi[i] - feq);
            if (drag > 0f) {
              var dcu = cx[i] * dux + cy[i] * duy + cz[i] * duz;
              post += w[i] * rho * (1f + 3f * dcu + 4.5f * dcu * dcu - 1.5f * duu) - feq;
            }
            g[i * cells + index] = post;
          }

          if (accumulate) {
            var interior = InteriorIndex(x, y, z);
            _sumSpeed[interior] += (float) Math.Sqrt(uu);
            _sumUx[interior] += ux;
            _sumUy[interior] += uy;
            _sumUz[interior] += uz;
          }
        }
      }
    }

    /// <summary>Time-averaged speed (lattice units); 0 in walls or before averaging.</summary>
    public float AverageSpeed(int x, int y, int z) =>
        AveragedSteps == 0 ? 0f : _sumSpeed[InteriorIndex(x, y, z)] / AveragedSteps;

    /// <summary>Time-averaged velocity (lattice units).</summary>
    public void AverageVelocity(int x, int y, int z, out float ux, out float uy, out float uz) {
      if (AveragedSteps == 0) {
        ux = uy = uz = 0f;
        return;
      }
      var i = InteriorIndex(x, y, z);
      ux = _sumUx[i] / AveragedSteps;
      uy = _sumUy[i] / AveragedSteps;
      uz = _sumUz[i] / AveragedSteps;
    }

    /// <summary>Instantaneous density and velocity (for tests / diagnostics).</summary>
    public void Macroscopic(int x, int y, int z, out float rho, out float ux, out float uy, out float uz) {
      var index = Index(x, y, z);
      rho = ux = uy = uz = 0f;
      for (var i = 0; i < D3Q19.Q; i++) {
        var v = _f[i * _cells + index];
        rho += v;
        ux += D3Q19.Cx[i] * v;
        uy += D3Q19.Cy[i] * v;
        uz += D3Q19.Cz[i] * v;
      }
      if (rho > 0f) {
        ux /= rho;
        uy /= rho;
        uz /= rho;
      }
    }

    /// <summary>Total mass in interior fluid cells.</summary>
    public double TotalMass() {
      double mass = 0;
      for (var z = 0; z < Nz; z++) {
        for (var y = 0; y < Ny; y++) {
          for (var x = 0; x < Nx; x++) {
            if (!IsWall(x, y, z)) {
              Macroscopic(x, y, z, out var rho, out _, out _, out _);
              mass += rho;
            }
          }
        }
      }
      return mass;
    }

    public bool HasNaN() {
      foreach (var v in _f) {
        if (float.IsNaN(v) || float.IsInfinity(v)) {
          return true;
        }
      }
      return false;
    }

    private static int Clamp(int v, int max) => v < 0 ? 0 : v > max ? max : v;

  }
}
