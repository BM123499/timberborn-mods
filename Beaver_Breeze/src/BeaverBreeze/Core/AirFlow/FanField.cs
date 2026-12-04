using System;
using System.Collections.Generic;

namespace BeaverBreeze.Core.AirFlow {
  /// <summary>One fan's jet, in cell coordinates.</summary>
  public struct FanJet {
    /// <summary>Centre of the outlet (the fan's front face), horizontal cell coordinates: cell i spans [i, i+1).</summary>
    public float Ox, Oy;

    /// <summary>Top level of the jet (the fan's top level); it covers Levels levels down from here.</summary>
    public int Cz;

    /// <summary>Levels the jet covers, from Cz down (0 = 2).</summary>
    public int Levels;

    /// <summary>Horizontal unit direction the jet blows toward (any angle).</summary>
    public float Dx, Dy;

    /// <summary>Outlet width in cells (0 = 1): the jet's core is this wide.</summary>
    public int Width;

    /// <summary>Jet length in cells.</summary>
    public int Length;

    /// <summary>Speed at the outlet, in units of the average-wind free stream (1 = average wind).</summary>
    public float Speed;

    /// <summary>The axis the fan's front faces (a unit grid step, e.g. (1, 0)); (0, 0) = the main axis of D.</summary>
    public int NormalX, NormalY;

    /// <summary>The fan's depth along its normal, in cells (0 = 1): its back face is this far behind the outlet.</summary>
    public int Depth;

    /// <summary>A 1-wide, 2-level jet along a grid axis whose first cell is (cx, cy, cz).</summary>
    public static FanJet Axis(int cx, int cy, int cz, int dx, int dy, int length, float speed) => new() {
        Ox = cx + 0.5f - dx * 0.5f, Oy = cy + 0.5f - dy * 0.5f, Cz = cz, Dx = dx, Dy = dy, Length = length,
        Speed = speed, NormalX = dx, NormalY = dy, Depth = 1,
    };

    /// <summary>The facing axis: NormalX / NormalY when set, else the main axis of the blow direction.</summary>
    public void Normal(out int nx, out int ny) {
      if (NormalX != 0 || NormalY != 0) {
        nx = NormalX;
        ny = NormalY;
      } else if (Math.Abs(Dx) >= Math.Abs(Dy)) {
        nx = Dx >= 0f ? 1 : -1;
        ny = 0;
      } else {
        nx = 0;
        ny = Dy >= 0f ? 1 : -1;
      }
    }
  }

  /// <summary>
  /// The fans' air, kept apart from the air flow: the air flow is a pattern scaled by the weather's wind,
  /// while a fan blows the same in any weather. Velocities are per cell, in average-wind units, and are
  /// added to (wind scale x air pattern) wherever the air is used (smog, windmills).
  ///
  /// Each jet runs straight from the fan's outlet at any horizontal angle: as wide as the outlet for the
  /// first NarrowCells, then one more cell on each side (at half speed), on its Levels levels; its speed falls
  /// linearly from Speed at the outlet to EndFraction * Speed at the end. It is traced in half-cell steps so
  /// slanted jets leave no gaps. A jet stops where its whole core is solid and after the first windmill
  /// rotor it reaches (the rotor takes its energy), and loses drag x speed in porous cells. Where jets
  /// overlap the stronger one wins (jets never add up).
  /// </summary>
  public sealed class FanField {

    public const int NarrowCells = 3;
    public const float EndFraction = 1f / 3f;
    public const float SideFraction = 0.5f;

    private readonly WindGrid _grid;
    // Front arrays are read (possibly by a worker thread stepping the smog); a rebuild fills the back arrays
    // and swaps, so readers never see a half-built field.
    private float[] _vx, _vy, _vz, _speed2;
    private float[] _bx, _by, _bz, _bs;
    private List<int> _cells = new(), _bcells = new();

    public FanField(WindGrid grid) {
      _grid = grid;
    }

    public WindGrid Grid => _grid;

    /// <summary>True while at least one jet cell has air moving.</summary>
    public bool Active { get; private set; }

    /// <summary>Velocity arrays (null while inactive), cell-indexed like the air flow.</summary>
    public float[] Vx => Active ? _vx : null;
    public float[] Vy => Active ? _vy : null;
    public float[] Vz => Active ? _vz : null;

    /// <summary>Incremented on every rebuild that changed the field (for GPU uploads).</summary>
    public int Version { get; private set; }

    /// <summary>Indices of the cells inside a jet (empty while inactive), e.g. for drawing.</summary>
    public IReadOnlyList<int> Cells => Active ? _cells : Array.Empty<int>();

    public void Velocity(int cellIndex, out float vx, out float vy, out float vz) {
      if (!Active) {
        vx = vy = vz = 0f;
        return;
      }
      vx = _vx[cellIndex];
      vy = _vy[cellIndex];
      vz = _vz[cellIndex];
    }

    /// <summary>Fan speed at a cell (average-wind units), 0 outside jets.</summary>
    public float Speed(int cellIndex) => Active ? (float) Math.Sqrt(_speed2[cellIndex]) : 0f;

    /// <summary>
    /// Recomputes the field. isSolid / isRotor / drag take a cell index; drag is 0..1.
    /// </summary>
    public void Rebuild(IReadOnlyList<FanJet> jets, Func<int, bool> isSolid, Func<int, bool> isRotor,
                        Func<int, float> drag) {
      var wasActive = Active;
      if (jets.Count == 0) {
        if (wasActive) {
          Active = false;
          Version++;
        }
        return;
      }
      var n = _grid.CellCount;
      if (_bx == null) {
        _bx = new float[n];
        _by = new float[n];
        _bz = new float[n];
        _bs = new float[n];
      } else {
        Array.Clear(_bx, 0, n);
        Array.Clear(_by, 0, n);
        Array.Clear(_bz, 0, n);
        Array.Clear(_bs, 0, n);
      }
      _bcells.Clear();
      var any = false;
      for (var j = 0; j < jets.Count; j++) {
        any |= Trace(jets[j], isSolid, isRotor, drag);
      }
      (_vx, _bx) = (_bx, _vx);
      (_vy, _by) = (_by, _vy);
      (_vz, _bz) = (_bz, _vz);
      (_speed2, _bs) = (_bs, _speed2);
      (_cells, _bcells) = (_bcells, _cells);
      Active = any;
      if (any || wasActive) {
        Version++;
      }
    }

    private const float StepCells = 0.5f;

    private bool Trace(FanJet jet, Func<int, bool> isSolid, Func<int, bool> isRotor, Func<int, float> drag) {
      var g = _grid;
      var norm = (float) Math.Sqrt(jet.Dx * jet.Dx + jet.Dy * jet.Dy);
      if (jet.Length <= 0 || jet.Speed <= 0f || norm < 1e-4f || jet.Cz < 0 || jet.Cz >= g.Nz) {
        return false;
      }
      float dx = jet.Dx / norm, dy = jet.Dy / norm;
      float sx = -dy, sy = dx;  // side direction (horizontal, perpendicular)
      var width = Math.Max(1, jet.Width);
      var levels = jet.Levels > 0 ? jet.Levels : 2;
      var half = (width - 1) * 0.5f;  // core cells sit at side offsets -half .. +half
      var steps = (int) Math.Ceiling(jet.Length / StepCells);
      var carried = 1f;  // fraction left after porous cells
      var lastCentre = -1;
      var any = false;
      for (var step = 0; step < steps; step++) {
        var along = (step + 0.5f) * StepCells;
        float px = jet.Ox + dx * along, py = jet.Oy + dy * along;
        if (px < 0f || px >= g.Nx || py < 0f || py >= g.Ny) {
          break;
        }
        // Core: stop where all of it is solid; porous drag from its open cells (once per cell entered).
        var open = 0;
        var dragSum = 0f;
        for (var k = 0; k < width; k++) {
          var i = CellAt(px + sx * (k - half), py + sy * (k - half), jet.Cz);
          if (i >= 0 && !isSolid(i)) {
            open++;
            dragSum += Clamp01(drag(i));
          }
        }
        if (open == 0) {
          break;
        }
        var centre = CellAt(px, py, jet.Cz);
        if (centre != lastCentre) {
          lastCentre = centre;
          carried *= 1f - dragSum / open;
        }
        // Fall-off by whole cells from the outlet (the last cell gets EndFraction).
        var t = jet.Length > 1 ? Math.Min(1f, (float) Math.Floor(along) / (jet.Length - 1)) : 0f;
        var speed = jet.Speed * (1f - (1f - EndFraction) * t) * carried;
        if (speed <= 1e-4f) {
          break;
        }
        var rotor = false;
        var wide = along >= NarrowCells;
        for (var level = 0; level < levels; level++) {
          var cz = jet.Cz - level;
          if (cz < 0) {
            break;
          }
          for (var k = 0; k < width; k++) {
            rotor |= Put(CellAt(px + sx * (k - half), py + sy * (k - half), cz), dx, dy, speed, isSolid, isRotor);
          }
          if (wide) {
            var side = half + 1f;
            rotor |= Put(CellAt(px + sx * side, py + sy * side, cz), dx, dy, speed * SideFraction, isSolid, isRotor);
            rotor |= Put(CellAt(px - sx * side, py - sy * side, cz), dx, dy, speed * SideFraction, isSolid, isRotor);
          }
        }
        any = true;
        if (rotor) {
          break;  // the windmill takes the jet's energy
        }
      }
      return any;
    }

    /// <summary>Cell index at a horizontal point (cell coordinates) and level, or -1 outside the grid.</summary>
    private int CellAt(float x, float y, int cz) {
      var g = _grid;
      int cx = (int) Math.Floor(x), cy = (int) Math.Floor(y);
      return cx < 0 || cx >= g.Nx || cy < 0 || cy >= g.Ny || cz < 0 || cz >= g.Nz ? -1 : g.Index(cx, cy, cz);
    }

    /// <summary>Writes the jet into one cell (stronger jet wins). Returns true if the cell is a rotor.</summary>
    private bool Put(int i, float dx, float dy, float speed, Func<int, bool> isSolid, Func<int, bool> isRotor) {
      if (i < 0 || isSolid(i)) {
        return false;
      }
      var s2 = speed * speed;
      if (_bs[i] == 0f) {
        _bcells.Add(i);
      }
      if (s2 > _bs[i]) {
        _bs[i] = s2;
        _bx[i] = dx * speed;
        _by[i] = dy * speed;
        _bz[i] = 0f;
      }
      return isRotor(i);
    }

    private static float Clamp01(float v) => v < 0f ? 0f : v > 1f ? 1f : v;

  }
}
