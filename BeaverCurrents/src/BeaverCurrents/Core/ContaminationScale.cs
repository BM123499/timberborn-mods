using System;

namespace BeaverCurrents.Core {
  /// <summary>
  /// Where a water contamination sits on the contamination overlay: clean below 1%, then <see cref="Bands"/> bands of
  /// 10% (1-10%, 10-20%, ... 90-100%), so a colour reads as a range and the edges between colours draw the plume's
  /// contours. Pure math, shared with the tests.
  /// </summary>
  public static class ContaminationScale {

    public const int Bands = 10;

    /// <summary>Below this the water counts as clean (0..1).</summary>
    public const float CleanBelow = 0.01f;

    /// <summary>The band of a contamination (0..1): -1 when clean, else 0 (under 10%) .. Bands - 1 (90% or more).</summary>
    public static int Band(float contamination) {
      if (!(contamination >= CleanBelow)) {
        return -1;
      }
      return Math.Min(Bands - 1, (int) (contamination * Bands));
    }

    /// <summary>The band's place on the ramp, 0..1 (0 for clean water too).</summary>
    public static float Position(float contamination) => Math.Max(0, Band(contamination)) / (float) (Bands - 1);
  }
}
