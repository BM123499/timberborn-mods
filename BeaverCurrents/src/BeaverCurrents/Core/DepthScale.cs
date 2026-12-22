using System;

namespace BeaverCurrents.Core {
  /// <summary>
  /// Where a water depth sits on the depth overlay's colour ramp: in <see cref="Bands"/> equal steps from 0 to the
  /// "Depth: top colour at" setting, so a colour reads as a range (with 2 m: 0-0.25 m, 0.25-0.5 m, ...) and the edges
  /// between colours draw depth contours. Pure math, shared with the tests.
  /// </summary>
  public static class DepthScale {

    public const int Bands = 8;

    /// <summary>The band of a depth: 0 (shallowest) .. Bands - 1 (at or past <paramref name="fullScale"/>).</summary>
    public static int Band(float depth, float fullScale) {
      if (!(depth > 0f) || !(fullScale > 0f)) {
        return 0;
      }
      return Math.Min(Bands - 1, (int) (depth / fullScale * Bands));
    }

    /// <summary>The band's place on the ramp, 0..1.</summary>
    public static float Position(float depth, float fullScale) => Band(depth, fullScale) / (float) (Bands - 1);
  }
}
