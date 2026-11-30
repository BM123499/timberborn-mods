using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace BeaverBreeze.Core.Lbm {
  /// <summary>
  /// Multi-resolution Lattice Boltzmann wind (Phase 2), producing the same tile-resolution
  /// WindField as the sweep so sampling, overlay and calibration work unchanged.
  ///
  ///   1. Coarse: whole map in CoarseCellSize^3 cubes. Partially solid cubes are porous
  ///      (momentum drag), mostly solid ones are walls. 16 directions in parallel.
  ///   2. Refinement: the map is split into PatchSize^2 blocks (full height); blocks with many
  ///      partially solid coarse cells ("complex": cliffs, buildings, walls) are refined.
  ///   3. Fine: each refined block (+ margin) runs at tile resolution with boundary/initial
  ///      velocities interpolated from the coarse result (one-way nesting).
  ///   4. Merge: fine inside refined blocks, coarse elsewhere, blended at refined/unrefined borders.
  /// Speeds are time-averaged and normalised so 1 = free stream at sky height.
  /// </summary>
  public static class LbmWindSolver {

    public sealed class Report {
      public double CoarseMs, FineMs, MergeMs, TotalMs;
      public long CoarseCellUpdates, FineCellUpdates;
      public int CoarseNx, CoarseNy, CoarseNz, CoarseSteps;
      public int BlocksX, BlocksY, CandidateBlocks, FineSteps;
      public List<(int Bx, int By, int Score)> Patches = new();
      public int[,] BlockScores;

      public double CoarseMlups => CoarseCellUpdates / Math.Max(1e-9, CoarseMs * 1000);
      public double FineMlups => FineCellUpdates / Math.Max(1e-9, FineMs * 1000);

      public override string ToString() =>
          $"coarse {CoarseNx}x{CoarseNy}x{CoarseNz} x16: {CoarseMs / 1000:F1} s ({CoarseMlups:F0} MLUPS, {CoarseSteps} steps); "
          + $"patches {Patches.Count}/{CandidateBlocks} candidates of {BlocksX * BlocksY} blocks: {FineMs / 1000:F1} s "
          + $"({FineMlups:F0} MLUPS, {FineSteps} steps/patch); merge {MergeMs / 1000:F1} s; total {TotalMs / 1000:F1} s";
    }

    /// <param name="tiles">Tile-resolution grid snapshot (CellSize 1, LayerHeight 1).</param>
    public static WindField Compute(WindGrid tiles, int skyZ, SweepParams sweep, LbmParams p, out Report report,
                                    int maxParallelism = -1, CancellationToken cancel = default) {
      if (tiles.CellSize != 1 || tiles.LayerHeight != 1) {
        throw new ArgumentException("LBM needs a tile-resolution grid (cell size 1, layer height 1)");
      }
      var total = Stopwatch.StartNew();
      report = new Report();
      var options = new ParallelOptions { MaxDegreeOfParallelism = maxParallelism, CancellationToken = cancel };

      // ---- 1. Coarse ------------------------------------------------------------------------
      var sw = Stopwatch.StartNew();
      var coarse = new CoarseLevel(tiles, skyZ, sweep, p);
      report.CoarseNx = coarse.Nx;
      report.CoarseNy = coarse.Ny;
      report.CoarseNz = coarse.Nz;
      var coarseUpdates = 0L;
      var coarseSteps = 0;
      Parallel.For(0, WindField.DirectionCount, options, k => {
        var steps = coarse.Run(k);
        Interlocked.Add(ref coarseUpdates, (long) steps * coarse.Nx * coarse.Ny * coarse.Nz);
        coarseSteps = steps;
      });
      report.CoarseCellUpdates = coarseUpdates;
      report.CoarseSteps = coarseSteps;
      report.CoarseMs = sw.Elapsed.TotalMilliseconds;

      // ---- 2. Refinement blocks -----------------------------------------------------------------
      var b = p.PatchSize;
      var nbx = (tiles.MapX + b - 1) / b;
      var nby = (tiles.MapY + b - 1) / b;
      report.BlocksX = nbx;
      report.BlocksY = nby;
      report.BlockScores = new int[nbx, nby];
      var candidates = new List<(int Bx, int By, int Score)>();
      for (var by = 0; by < nby; by++) {
        for (var bx = 0; bx < nbx; bx++) {
          var score = coarse.Complexity(bx * b, by * b, Math.Min(tiles.MapX, (bx + 1) * b),
                                        Math.Min(tiles.MapY, (by + 1) * b));
          report.BlockScores[bx, by] = score;
          if (score >= p.RefineThreshold) {
            candidates.Add((bx, by, score));
          }
        }
      }
      report.CandidateBlocks = candidates.Count;
      var patches = candidates.OrderByDescending(c => c.Score).Take(Math.Max(0, p.MaxPatches)).ToList();
      report.Patches = patches;
      var refined = new bool[nbx, nby];
      foreach (var patch in patches) {
        refined[patch.Bx, patch.By] = true;
      }

      // ---- 3. Fine patches ------------------------------------------------------------------------
      sw.Restart();
      var fine = new FinePatch[patches.Count, WindField.DirectionCount];
      var jobs = new List<(int Patch, int K)>();
      for (var i = 0; i < patches.Count; i++) {
        for (var k = 0; k < WindField.DirectionCount; k++) {
          jobs.Add((i, k));
        }
      }
      var fineUpdates = 0L;
      var fineSteps = 0;
      Parallel.ForEach(jobs, options, job => {
        var (bx, by, _) = patches[job.Patch];
        var result = FinePatch.Run(tiles, sweep, p, coarse, job.K, bx * b, by * b,
                                   Math.Min(tiles.MapX, (bx + 1) * b), Math.Min(tiles.MapY, (by + 1) * b),
                                   out var updates, out var steps);
        fine[job.Patch, job.K] = result;
        Interlocked.Add(ref fineUpdates, updates);
        fineSteps = steps;
      });
      report.FineCellUpdates = fineUpdates;
      report.FineSteps = fineSteps;
      report.FineMs = sw.Elapsed.TotalMilliseconds;

      // ---- 4. Merge -----------------------------------------------------------------------------------
      sw.Restart();
      var patchIndex = new int[nbx, nby];
      for (var by = 0; by < nby; by++) {
        for (var bx = 0; bx < nbx; bx++) {
          patchIndex[bx, by] = -1;
        }
      }
      for (var i = 0; i < patches.Count; i++) {
        patchIndex[patches[i].Bx, patches[i].By] = i;
      }
      var fields = new byte[WindField.DirectionCount][];
      Parallel.For(0, WindField.DirectionCount, options, k => {
        fields[k] = Merge(tiles, sweep, p, coarse, k, refined, patchIndex, fine);
      });
      report.MergeMs = sw.Elapsed.TotalMilliseconds;
      report.TotalMs = total.Elapsed.TotalMilliseconds;
      return WindField.FromFields(tiles, skyZ, sweep, fields, p.ValueScale, report.TotalMs);
    }

    private static byte[] Merge(WindGrid tiles, SweepParams sweep, LbmParams p, CoarseLevel coarse, int k,
                                bool[,] refined, int[,] patchIndex, FinePatch[,] fine) {
      var output = new byte[tiles.CellCount];
      var b = p.PatchSize;
      var nbx = refined.GetLength(0);
      var nby = refined.GetLength(1);
      var nz = tiles.MapZ - tiles.BaseZ;
      var toByte = 255f / p.ValueScale;
      for (var z = 0; z < nz; z++) {
        for (var y = 0; y < tiles.MapY; y++) {
          var by = y / b;
          for (var x = 0; x < tiles.MapX; x++) {
            var index = tiles.Index(x, y, z);
            if (tiles.Solidity[index] >= sweep.SolidThreshold) {
              continue;
            }
            var coarseValue = coarse.SampleSpeed(k, x + 0.5f, y + 0.5f, z + 0.5f);
            var value = coarseValue;
            var bx = x / b;
            var patch = patchIndex[bx, by];
            if (patch >= 0) {
              var fineValue = fine[patch, k].Speed(x, y, z);
              var weight = BlendWeight(x - bx * b, y - by * b, Math.Min(b, tiles.MapX - bx * b),
                                       Math.Min(b, tiles.MapY - by * b), bx, by, refined, nbx, nby, p.BlendWidth);
              value = coarseValue + (fineValue - coarseValue) * weight;
            }
            var q = (int) (value * toByte + 0.5f);
            output[index] = (byte) (q < 0 ? 0 : q > 255 ? 255 : q);
          }
        }
      }
      return output;
    }

    /// <summary>1 inside, ramping to 0 towards block edges whose neighbour block is not refined.</summary>
    private static float BlendWeight(int lx, int ly, int sizeX, int sizeY, int bx, int by, bool[,] refined,
                                     int nbx, int nby, int width) {
      if (width <= 0) {
        return 1f;
      }
      var weight = 1f;
      void Edge(int distance, int nx, int ny) {
        if (nx < 0 || ny < 0 || nx >= nbx || ny >= nby || refined[nx, ny]) {
          return;
        }
        weight = Math.Min(weight, Math.Min(1f, (distance + 0.5f) / width));
      }
      Edge(lx, bx - 1, by);
      Edge(sizeX - 1 - lx, bx + 1, by);
      Edge(ly, bx, by - 1);
      Edge(sizeY - 1 - ly, bx, by + 1);
      return weight;
    }

    /// <summary>Free-stream wind velocity (lattice units) at a height in levels above BaseZ.</summary>
    private static void FreeStream(SweepParams sweep, LbmParams p, int skyZ, int baseZ, int k, float levelsAboveBase,
                                   out float ux, out float uy) {
      var angle = WindField.BinAngleOf(k);
      var speed = p.FreeStreamSpeed * WindProfile.Target(1f, levelsAboveBase, skyZ - baseZ, sweep.BaseFraction);
      ux = speed * (float) Math.Cos(angle);
      uy = speed * (float) Math.Sin(angle);
    }

    // ===================================================================================================

    /// <summary>Whole-map coarse level: geometry, per-direction time-averaged speed and velocity.</summary>
    private sealed class CoarseLevel {

      public readonly int Nx, Ny, Nz, C;
      private readonly WindGrid _tiles;
      private readonly SweepParams _sweep;
      private readonly LbmParams _p;
      private readonly int _skyZ;
      private readonly float[] _solid;
      private readonly bool[] _wall;
      private readonly float[][] _speed = new float[WindField.DirectionCount][];
      private readonly float[][] _ux = new float[WindField.DirectionCount][];
      private readonly float[][] _uy = new float[WindField.DirectionCount][];
      private readonly float[][] _uz = new float[WindField.DirectionCount][];

      public CoarseLevel(WindGrid tiles, int skyZ, SweepParams sweep, LbmParams p) {
        _tiles = tiles;
        _sweep = sweep;
        _p = p;
        _skyZ = skyZ;
        C = Math.Max(1, p.CoarseCellSize);
        Nx = (tiles.MapX + C - 1) / C;
        Ny = (tiles.MapY + C - 1) / C;
        Nz = (tiles.MapZ - tiles.BaseZ + C - 1) / C;
        _solid = new float[Nx * Ny * Nz];
        _wall = new bool[Nx * Ny * Nz];
        var volume = (float) (C * C * C);
        for (var cz = 0; cz < Nz; cz++) {
          for (var cy = 0; cy < Ny; cy++) {
            for (var cx = 0; cx < Nx; cx++) {
              var solid = 0;
              for (var z = cz * C; z < Math.Min((cz + 1) * C, tiles.MapZ - tiles.BaseZ); z++) {
                for (var y = cy * C; y < Math.Min((cy + 1) * C, tiles.MapY); y++) {
                  for (var x = cx * C; x < Math.Min((cx + 1) * C, tiles.MapX); x++) {
                    if (tiles.Solidity[tiles.Index(x, y, z)] >= sweep.SolidThreshold) {
                      solid++;
                    }
                  }
                }
              }
              var i = Index(cx, cy, cz);
              _solid[i] = solid / volume;
              _wall[i] = _solid[i] >= p.WallThreshold;
            }
          }
        }
      }

      private int Index(int cx, int cy, int cz) => cx + Nx * (cy + Ny * cz);

      /// <summary>Runs direction k; returns the number of steps.</summary>
      public int Run(int k) {
        var domain = new LbmDomain(Nx, Ny, Nz, _p);
        for (var cz = 0; cz < Nz; cz++) {
          for (var cy = 0; cy < Ny; cy++) {
            for (var cx = 0; cx < Nx; cx++) {
              var i = Index(cx, cy, cz);
              if (_wall[i]) {
                domain.SetWall(cx, cy, cz);
              } else if (_solid[i] > 0.01f) {
                domain.SetDrag(cx, cy, cz, _solid[i] * _p.PorosityDrag);
              }
            }
          }
        }
        void Free(int x, int y, int z, out float ux, out float uy, out float uz) {
          FreeStream(_sweep, _p, _skyZ, _tiles.BaseZ, k, (z + 0.5f) * C, out ux, out uy);
          uz = 0f;
        }
        domain.SetupBoundaries(Free);
        domain.Initialize(Free);
        domain.Run(_p.CoarseWarmupPasses, _p.CoarseAveragePasses, parallel: false);
        var n = Nx * Ny * Nz;
        var speed = new float[n];
        var vx = new float[n];
        var vy = new float[n];
        var vz = new float[n];
        var norm = 1f / _p.FreeStreamSpeed;
        for (var cz = 0; cz < Nz; cz++) {
          for (var cy = 0; cy < Ny; cy++) {
            for (var cx = 0; cx < Nx; cx++) {
              var i = Index(cx, cy, cz);
              if (_wall[i]) {
                continue;
              }
              speed[i] = domain.AverageSpeed(cx, cy, cz) * norm;
              domain.AverageVelocity(cx, cy, cz, out vx[i], out vy[i], out vz[i]);
            }
          }
        }
        _speed[k] = speed;
        _ux[k] = vx;
        _uy[k] = vy;
        _uz[k] = vz;
        return domain.Steps;
      }

      /// <summary>Partially solid coarse cells in a tile rectangle [x0,x1) x [y0,y1).</summary>
      public int Complexity(int x0, int y0, int x1, int y1) {
        var score = 0;
        for (var cz = 0; cz < Nz; cz++) {
          for (var cy = y0 / C; cy <= (y1 - 1) / C; cy++) {
            for (var cx = x0 / C; cx <= (x1 - 1) / C; cx++) {
              var s = _solid[Index(cx, cy, cz)];
              if (s > 0.05f && s < _p.WallThreshold) {
                score++;
              }
            }
          }
        }
        return score;
      }

      /// <summary>Normalised speed at a tile-space point (fluid-only trilinear).</summary>
      public float SampleSpeed(int k, float x, float y, float z) {
        Interpolate(x, y, z, out var w);
        var sum = 0f;
        var weightSum = 0f;
        for (var j = 0; j < 8; j++) {
          if (w.Weight[j] > 0f) {
            sum += w.Weight[j] * _speed[k][w.Index[j]];
            weightSum += w.Weight[j];
          }
        }
        return weightSum > 0f ? sum / weightSum : 0f;
      }

      /// <summary>Time-averaged velocity (lattice units) at a tile-space point; false if only walls around.</summary>
      public bool SampleVelocity(int k, float x, float y, float z, out float ux, out float uy, out float uz) {
        Interpolate(x, y, z, out var w);
        float sx = 0, sy = 0, sz = 0, weightSum = 0;
        for (var j = 0; j < 8; j++) {
          if (w.Weight[j] > 0f) {
            var i = w.Index[j];
            sx += w.Weight[j] * _ux[k][i];
            sy += w.Weight[j] * _uy[k][i];
            sz += w.Weight[j] * _uz[k][i];
            weightSum += w.Weight[j];
          }
        }
        if (weightSum <= 0f) {
          ux = uy = uz = 0f;
          return false;
        }
        ux = sx / weightSum;
        uy = sy / weightSum;
        uz = sz / weightSum;
        return true;
      }

      private struct Weights {
        public int[] Index;
        public float[] Weight;
      }

      [ThreadStatic] private static int[] _indexBuffer;
      [ThreadStatic] private static float[] _weightBuffer;

      /// <summary>Trilinear weights over the 8 surrounding coarse cell centres, walls get weight 0.</summary>
      private void Interpolate(float x, float y, float z, out Weights weights) {
        var indexBuffer = _indexBuffer ??= new int[8];
        var weightBuffer = _weightBuffer ??= new float[8];
        var u = x / C - 0.5f;
        var v = y / C - 0.5f;
        var w = z / C - 0.5f;
        int x0 = (int) Math.Floor(u), y0 = (int) Math.Floor(v), z0 = (int) Math.Floor(w);
        float fx = u - x0, fy = v - y0, fz = w - z0;
        var j = 0;
        for (var dz = 0; dz <= 1; dz++) {
          var cz = Clamp(z0 + dz, Nz - 1);
          var wz = dz == 0 ? 1f - fz : fz;
          for (var dy = 0; dy <= 1; dy++) {
            var cy = Clamp(y0 + dy, Ny - 1);
            var wy = dy == 0 ? 1f - fy : fy;
            for (var dx = 0; dx <= 1; dx++, j++) {
              var cx = Clamp(x0 + dx, Nx - 1);
              var i = Index(cx, cy, cz);
              indexBuffer[j] = i;
              weightBuffer[j] = _wall[i] ? 0f : wz * wy * (dx == 0 ? 1f - fx : fx);
            }
          }
        }
        weights = new Weights { Index = indexBuffer, Weight = weightBuffer };
      }

      private static int Clamp(int v, int max) => v < 0 ? 0 : v > max ? max : v;

    }

    // ===================================================================================================

    /// <summary>Result of one fine patch for one direction: normalised speeds over the core block.</summary>
    private sealed class FinePatch {

      private readonly int _x0, _y0, _sizeX, _sizeY;
      private readonly float[] _speed;

      private FinePatch(int x0, int y0, int sizeX, int sizeY, int nz) {
        _x0 = x0;
        _y0 = y0;
        _sizeX = sizeX;
        _sizeY = sizeY;
        _speed = new float[sizeX * sizeY * nz];
      }

      public float Speed(int x, int y, int z) => _speed[(x - _x0) + _sizeX * ((y - _y0) + _sizeY * z)];

      public static FinePatch Run(WindGrid tiles, SweepParams sweep, LbmParams p, CoarseLevel coarse, int k,
                                  int coreX0, int coreY0, int coreX1, int coreY1, out long updates, out int steps) {
        var m = p.PatchMargin;
        var x0 = Math.Max(0, coreX0 - m);
        var y0 = Math.Max(0, coreY0 - m);
        var x1 = Math.Min(tiles.MapX, coreX1 + m);
        var y1 = Math.Min(tiles.MapY, coreY1 + m);
        var nz = tiles.MapZ - tiles.BaseZ;
        var domain = new LbmDomain(x1 - x0, y1 - y0, nz, p);
        for (var z = 0; z < nz; z++) {
          for (var y = y0; y < y1; y++) {
            for (var x = x0; x < x1; x++) {
              if (tiles.Solidity[tiles.Index(x, y, z)] >= sweep.SolidThreshold) {
                domain.SetWall(x - x0, y - y0, z);
              }
            }
          }
        }
        void FromCoarse(int lx, int ly, int lz, out float ux, out float uy, out float uz) {
          if (!coarse.SampleVelocity(k, lx + x0 + 0.5f, ly + y0 + 0.5f, lz + 0.5f, out ux, out uy, out uz)) {
            FreeStream(sweep, p, 0, 0, k, 0f, out ux, out uy);
            ux *= 0.1f;
            uy *= 0.1f;
            uz = 0f;
          }
        }
        domain.SetupBoundaries(FromCoarse);
        domain.Initialize(FromCoarse);
        domain.Run(p.FineWarmupPasses, p.FineAveragePasses, parallel: false);
        steps = domain.Steps;
        updates = (long) steps * domain.Nx * domain.Ny * domain.Nz;

        var result = new FinePatch(coreX0, coreY0, coreX1 - coreX0, coreY1 - coreY0, nz);
        var norm = 1f / p.FreeStreamSpeed;
        for (var z = 0; z < nz; z++) {
          for (var y = coreY0; y < coreY1; y++) {
            for (var x = coreX0; x < coreX1; x++) {
              result._speed[(x - coreX0) + result._sizeX * ((y - coreY0) + result._sizeY * z)] =
                  domain.AverageSpeed(x - x0, y - y0, z) * norm;
            }
          }
        }
        return result;
      }

    }

  }
}
