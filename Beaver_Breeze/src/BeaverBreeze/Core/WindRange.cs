using System;

namespace BeaverBreeze.Core {
  /// <summary>
  /// A map's wind range (settings "Prevailing wind from", "Direction spread", "Weakest wind", "Strongest wind"): the
  /// game still rolls each weather at random, and its roll is mapped into the range, so the weather stays as random
  /// as vanilla's (uniform in the range) and nothing extra has to be saved. At the defaults (spread 180, 0-12 m/s)
  /// both maps leave the game's roll unchanged.
  /// </summary>
  public static class WindRange {

    /// <summary>Spread (± degrees) that allows every direction: the direction is left as the game rolled it.</summary>
    public const int AnyDirection = 180;

    /// <summary>
    /// Where the wind comes from (compass degrees, 0 = north, clockwise) for a game roll `rawFrom`, kept within
    /// `prevailing` ± `spread`. The roll's offset from the prevailing direction is scaled by spread / 180, so a uniform
    /// roll stays uniform in the range and spread 180 returns the roll itself.
    /// </summary>
    public static float MapFromDegrees(float rawFrom, float prevailing, float spread) {
      var share = Math.Max(0f, Math.Min(AnyDirection, spread)) / AnyDirection;
      return Wrap360(prevailing + Wrap180(rawFrom - prevailing) * share);
    }

    /// <summary>
    /// Wind strength (the game's scale) for a game roll `raw` in [specMin, specMax], moved to the same place in
    /// [weakest, strongest] (either order). A degenerate game range maps to the middle.
    /// </summary>
    public static float MapStrength(float raw, float specMin, float specMax, float weakest, float strongest) {
      var lo = Math.Min(weakest, strongest);
      var hi = Math.Max(weakest, strongest);
      var span = specMax - specMin;
      var t = span > 1e-6f ? Math.Max(0f, Math.Min(1f, (raw - specMin) / span)) : 0.5f;
      return lo + t * (hi - lo);
    }

    /// <summary>Degrees in [0, 360).</summary>
    public static float Wrap360(float degrees) {
      var d = degrees % 360f;
      if (d < 0f) {
        d += 360f;
      }
      return d >= 360f ? 0f : d;
    }

    /// <summary>Degrees in [-180, 180).</summary>
    public static float Wrap180(float degrees) => Wrap360(degrees + 180f) - 180f;
  }
}
