using System;
using System.Collections.Generic;

namespace BeaverBreeze.Core.AirFlow {
  /// <summary>The air of each cell of a WindGrid (cell coordinates), as the wind overlay reads it.</summary>
  public interface IAirCells {
    bool IsOpen(int cx, int cy, int cz);

    /// <summary>Cell-centred velocity (x, y horizontal, z up).</summary>
    void Velocity(int cx, int cy, int cz, out float vx, out float vy, out float vz);

    /// <summary>Pressure of an open cell (0 when unknown).</summary>
    float Pressure(int cx, int cy, int cz);
  }

  /// <summary>One overlay arrow: the mean air of a block of cells, at the centre of its open cells (tiles).</summary>
  public struct ArrowBlock {
    public float X, Y, Z;
    public float Vx, Vy, Vz;

    /// <summary>Horizontal size of the block in tiles.</summary>
    public float Size;

    public float Speed => (float) Math.Sqrt(Vx * Vx + Vy * Vy + Vz * Vz);
  }

  /// <summary>
  /// Adaptive arrow density for the wind overlay: blocks start coarse and split in halves (4 children on a level,
  /// 8 in 3D) down to the finest size where the air inside turns, changes speed or changes pressure; uniform air
  /// keeps one arrow per coarse block. Stats are gathered once per finest block and merged for the larger ones.
  /// </summary>
  public static class ArrowRefinement {

    /// <summary>Blocks slower than this on average (average-wind units, about 0.3 m/s) draw nothing.</summary>
    public const float CalmSpeed = 0.05f;

    /// <summary>Split when |mean velocity| / mean speed is below this (the directions spread about ±25°).</summary>
    public const float MinAlignment = 0.9f;

    /// <summary>Split when (max - min speed) / max(mean speed, SpeedFloor) is above this.</summary>
    public const float SpeedSpread = 0.6f;

    public const float SpeedFloor = 0.2f;

    /// <summary>
    /// Split when (max - min pressure) / max(mean speed² / 2, PressureFloor) is above this: the change compared to
    /// the local dynamic pressure, so it reads the same in any weather.
    /// </summary>
    public const float PressureSpread = 0.5f;

    public const float PressureFloor = 0.02f;

    /// <summary>Finest-block stats, reused between calls (a 3D redraw has ~10^5 blocks).</summary>
    [ThreadStatic] private static Stats[] _buffer;

    private struct Stats {
      public int Count;
      public double Vx, Vy, Vz, Speed, X, Y, Z;
      public float MinSpeed, MaxSpeed, MinPressure, MaxPressure;

      public void Add(in Stats o) {
        if (o.Count == 0) {
          return;
        }
        if (Count == 0) {
          this = o;
          return;
        }
        Count += o.Count;
        Vx += o.Vx;
        Vy += o.Vy;
        Vz += o.Vz;
        Speed += o.Speed;
        X += o.X;
        Y += o.Y;
        Z += o.Z;
        MinSpeed = Math.Min(MinSpeed, o.MinSpeed);
        MaxSpeed = Math.Max(MaxSpeed, o.MaxSpeed);
        MinPressure = Math.Min(MinPressure, o.MinPressure);
        MaxPressure = Math.Max(MaxPressure, o.MaxPressure);
      }
    }

    /// <summary>
    /// Arrows for cell levels cz0..cz1 of the grid. Finest blocks are fineXy x fineXy x fineZ cells; coarse blocks
    /// are 2^levels finest blocks per side. Flat: one level (cz0 = cz1), horizontal air only.
    /// </summary>
    public static void Build(IAirCells cells, WindGrid grid, int cz0, int cz1, int fineXy, int fineZ, int levels,
                             bool flat, List<ArrowBlock> output) {
      output.Clear();
      fineXy = Math.Max(1, fineXy);
      fineZ = flat ? 1 : Math.Max(1, fineZ);
      levels = Math.Max(0, levels);
      cz0 = Math.Max(0, cz0);
      cz1 = flat ? cz0 : Math.Min(grid.Nz - 1, cz1);
      if (cz1 < cz0) {
        return;
      }
      var bx = (grid.Nx + fineXy - 1) / fineXy;
      var by = (grid.Ny + fineXy - 1) / fineXy;
      var bz = (cz1 - cz0 + fineZ) / fineZ;
      var blocks = bx * by * bz;
      if (_buffer == null || _buffer.Length < blocks) {
        _buffer = new Stats[blocks];
      }
      var fine = _buffer;
      Array.Clear(fine, 0, blocks);
      for (var cz = cz0; cz <= cz1; cz++) {
        var iz = (cz - cz0) / fineZ;
        for (var cy = 0; cy < grid.Ny; cy++) {
          var iy = cy / fineXy;
          for (var cx = 0; cx < grid.Nx; cx++) {
            if (!cells.IsOpen(cx, cy, cz)) {
              continue;
            }
            cells.Velocity(cx, cy, cz, out var vx, out var vy, out var vz);
            if (flat) {
              vz = 0f;
            }
            var speed = (float) Math.Sqrt(vx * vx + vy * vy + vz * vz);
            var pressure = cells.Pressure(cx, cy, cz);
            if (float.IsNaN(speed) || float.IsInfinity(speed)) {
              continue;
            }
            if (float.IsNaN(pressure) || float.IsInfinity(pressure)) {
              pressure = 0f;
            }
            var cell = new Stats {
                Count = 1, Vx = vx, Vy = vy, Vz = vz, Speed = speed, X = cx, Y = cy, Z = cz,
                MinSpeed = speed, MaxSpeed = speed, MinPressure = pressure, MaxPressure = pressure,
            };
            fine[cx / fineXy + bx * (iy + by * iz)].Add(cell);
          }
        }
      }
      var n = 1 << levels;
      var context = new Context {
          Fine = fine, Bx = bx, By = by, Bz = bz, Grid = grid, FineXy = fineXy, Output = output,
      };
      for (var z = 0; z < bz; z += n) {
        for (var y = 0; y < by; y += n) {
          for (var x = 0; x < bx; x += n) {
            Refine(context, x, y, z, n, flat ? 1 : n);
          }
        }
      }
    }

    private sealed class Context {
      public Stats[] Fine;
      public int Bx, By, Bz, FineXy;
      public WindGrid Grid;
      public List<ArrowBlock> Output;
    }

    /// <summary>The block of n x n x nz finest blocks starting at (x, y, z), clipped to the grid.</summary>
    private static void Refine(Context c, int x, int y, int z, int n, int nz) {
      if (x >= c.Bx || y >= c.By || z >= c.Bz) {
        return;
      }
      var stats = new Stats();
      int x1 = Math.Min(x + n, c.Bx), y1 = Math.Min(y + n, c.By), z1 = Math.Min(z + nz, c.Bz);
      for (var k = z; k < z1; k++) {
        for (var j = y; j < y1; j++) {
          for (var i = x; i < x1; i++) {
            stats.Add(c.Fine[i + c.Bx * (j + c.By * k)]);
          }
        }
      }
      if (stats.Count == 0 || stats.Speed / stats.Count < CalmSpeed) {
        return;
      }
      if ((n > 1 || nz > 1) && ShouldSplit(stats)) {
        int hn = Math.Max(1, n / 2), hz = Math.Max(1, nz / 2);
        for (var k = z; k < z + nz; k += hz) {
          for (var j = y; j < y + n; j += hn) {
            for (var i = x; i < x + n; i += hn) {
              Refine(c, i, j, k, hn, hz);
            }
          }
        }
        return;
      }
      var g = c.Grid;
      var count = stats.Count;
      c.Output.Add(new ArrowBlock {
          X = (float) ((stats.X / count + 0.5) * g.CellSize),
          Y = (float) ((stats.Y / count + 0.5) * g.CellSize),
          Z = (float) (g.BaseZ + (stats.Z / count + 0.5) * g.LayerHeight),
          Vx = (float) (stats.Vx / count), Vy = (float) (stats.Vy / count), Vz = (float) (stats.Vz / count),
          Size = n * c.FineXy * g.CellSize,
      });
    }

    private static bool ShouldSplit(in Stats s) {
      var mean = s.Speed / s.Count;
      var vector = Math.Sqrt(s.Vx * s.Vx + s.Vy * s.Vy + s.Vz * s.Vz);
      if (s.Speed > 0 && vector / s.Speed < MinAlignment) {
        return true;
      }
      if ((s.MaxSpeed - s.MinSpeed) / Math.Max(mean, SpeedFloor) > SpeedSpread) {
        return true;
      }
      return (s.MaxPressure - s.MinPressure) / Math.Max(0.5 * mean * mean, PressureFloor) > PressureSpread;
    }
  }
}
