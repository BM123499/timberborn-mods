using System;

namespace BeaverBreeze.Core {
  /// <summary>Pure math, no Unity/Timberborn deps (shared with the test project).</summary>
  public static class WindProfile {

    /// <summary>Free-stream target wind at height z: T(z) = global * (base + (1-base) * z/zMax).</summary>
    public static float Target(float globalWind, float z, float zMax, float baseFraction = 0.45f) {
      if (zMax <= 0f) {
        return globalWind;
      }
      var t = Math.Max(0f, Math.Min(1f, z / zMax));
      return globalWind * (baseFraction + (1f - baseFraction) * t);
    }

  }
}
