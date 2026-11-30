using System;

namespace BeaverBreeze.Core {
  /// <summary>
  /// Finds the gain S (local wind = global x field x S) at which a windmill on the median
  /// buildable surface spot produces TargetMedian x its vanilla output, averaged over vanilla's
  /// random wind (strength uniform 0..1, direction uniform). Makes balance independent of map shape.
  /// </summary>
  public static class GainCalibrator {

    /// <summary>Reference building: rotor in its top block, HeightBlocks above the ground.</summary>
    public const int ReferenceHeightBlocks = 4;

    /// <summary>Vanilla Windmill cutoff (MinRequiredWindStrength).</summary>
    public const float ReferenceCutoff = 0.3f;

    /// <summary>Upper bound on sampled columns (strided), keeps calibration fast on big maps.</summary>
    private const int MaxColumns = 16384;

    public static float Solve(WindField field, float targetMedian,
                              int heightBlocks = ReferenceHeightBlocks, float cutoff = ReferenceCutoff) {
      var samples = SampleSurface(field, heightBlocks);
      if (samples.Length == 0) {
        return 1f;
      }
      var vanilla = Expected(1f, cutoff);
      var perSpot = new float[samples.Length / WindField.DirectionCount];
      float lo = 0.25f, hi = 6f;
      for (var iteration = 0; iteration < 24; iteration++) {
        var gain = (lo + hi) * 0.5f;
        for (var s = 0; s < perSpot.Length; s++) {
          var sum = 0f;
          for (var k = 0; k < WindField.DirectionCount; k++) {
            sum += Expected(samples[s * WindField.DirectionCount + k] * gain, cutoff);
          }
          perSpot[s] = sum / WindField.DirectionCount / vanilla;
        }
        if (Median(perSpot) < targetMedian) {
          lo = gain;
        } else {
          hi = gain;
        }
      }
      return (lo + hi) * 0.5f;
    }

    /// <summary>E[f * s * 1(f * s > c)] for s ~ U(0, 1): mean output multiplier at local factor f.</summary>
    public static float Expected(float f, float cutoff) {
      if (f <= cutoff) {
        return 0f;
      }
      var r = cutoff / f;
      return f * (1f - r * r) * 0.5f;
    }

    /// <summary>
    /// Normalised wind per direction at a reference rotor on top of every (strided) open column.
    /// Layout: [spot * DirectionCount + direction].
    /// </summary>
    public static float[] SampleSurface(WindField field, int heightBlocks) {
      var g = field.Grid;
      var stride = 1;
      while (g.Nx / stride * (g.Ny / stride) > MaxColumns) {
        stride++;
      }
      var threshold = field.Params.SolidThreshold / 255f;
      var buffer = new float[(g.Nx / stride + 1) * (g.Ny / stride + 1) * WindField.DirectionCount];
      var count = 0;
      for (var cy = 0; cy < g.Ny; cy += stride) {
        for (var cx = 0; cx < g.Nx; cx += stride) {
          var top = -1;
          for (var cz = g.Nz - 1; cz >= 0; cz--) {
            if (g.IsSolid(cx, cy, cz, threshold)) {
              top = cz;
              break;
            }
          }
          var groundZ = g.BaseZ + (top + 1) * g.LayerHeight;
          var rotorZ = groundZ + heightBlocks - 1 + 0.5f;
          if (rotorZ >= g.MapZ) {
            continue;
          }
          var x = (cx + 0.5f) * g.CellSize;
          var y = (cy + 0.5f) * g.CellSize;
          for (var k = 0; k < WindField.DirectionCount; k++) {
            buffer[count * WindField.DirectionCount + k] = field.Trilinear(field.Fields[k], x, y, rotorZ);
          }
          count++;
        }
      }
      var result = new float[count * WindField.DirectionCount];
      Array.Copy(buffer, result, result.Length);
      return result;
    }

    private static float Median(float[] values) {
      var copy = (float[]) values.Clone();
      Array.Sort(copy);
      return copy[copy.Length / 2];
    }

  }
}
