using System;
using System.Collections.Generic;

namespace BeaverBreeze.Core {
  /// <summary>
  /// Windmill power from the wind on its rotor, tile by tile (game wind strength; 1 = the strongest weather).
  ///
  /// Linear (vanilla): power = max power x wind strength (here the rotor's average).
  /// Cube (real turbines, P = 1/2 rho A v^3 Cp): every rotor tile gives max power / tiles x (s / rated)^3, at most
  /// its share of max power (above the rated strength the blades feather). The rated strength is a setting
  /// (default 1.0, vanilla's strongest wind). RatedFor gives the one that would keep vanilla's average over the
  /// game's weather (about 0.7), but with it every windmill on open ground runs at full power in strong weather.
  /// Past the rated strength a tile may keep growing up to a cap (setting, default 1.5): high, exposed rotors
  /// then earn more than vanilla's max power in strong wind, so height pays off.
  /// In both, nothing below the windmill's minimum (its rotor's average strength, as vanilla's check).
  /// </summary>
  public static class WindmillPower {

    /// <summary>
    /// Fraction of max power from the rotor tiles' wind strengths: 0..1 linear; with the cube rule each tile
    /// keeps growing past the rated strength up to `cap` (e.g. 1.5 = 150% of max power in very strong wind).
    /// </summary>
    public static float Fraction(IReadOnlyList<float> tiles, int count, float cutIn, float rated, bool cube,
                                 float cap = 1f) {
      if (count <= 0) {
        return 0f;
      }
      var sum = 0f;
      for (var i = 0; i < count; i++) {
        sum += tiles[i];
      }
      var mean = sum / count;
      if (mean <= cutIn) {
        return 0f;
      }
      if (!cube) {
        return Math.Min(1f, mean);
      }
      var power = 0f;
      for (var i = 0; i < count; i++) {
        var r = Math.Max(0f, tiles[i]) / rated;
        power += Math.Min(cap, r * r * r);
      }
      return power / count;
    }

    /// <summary>Fraction of max power for a rotor in uniform wind of strength s.</summary>
    public static float Uniform(float s, float cutIn, float rated, bool cube, float cap = 1f) {
      if (s <= cutIn) {
        return 0f;
      }
      if (!cube) {
        return Math.Min(1f, s);
      }
      var r = s / rated;
      return Math.Min(cap, r * r * r);
    }

    /// <summary>Uniform strength at which the cube rule reaches its cap (rated x cube root of the cap).</summary>
    public static float CapStrength(float rated, float cap) => rated * (float) Math.Pow(Math.Max(1f, cap), 1.0 / 3.0);

    /// <summary>Average fraction over the game's weather (strength uniform in 0..1).</summary>
    public static float WeatherAverage(float cutIn, float rated, bool cube, int samples = 4000, float cap = 1f) {
      var sum = 0.0;
      for (var i = 0; i < samples; i++) {
        sum += Uniform((i + 0.5f) / samples, cutIn, rated, cube, cap);
      }
      return (float) (sum / samples);
    }

    /// <summary>
    /// Rated strength for the cube rule that keeps vanilla's average power over the weather, for a windmill
    /// with this minimum strength (about 0.69 for the large windmill, 0.72 for the small one).
    /// </summary>
    public static float RatedFor(float cutIn) {
      var target = WeatherAverage(cutIn, 1f, false);
      float lo = Math.Max(cutIn, 0.05f), hi = 1f;
      for (var i = 0; i < 40; i++) {
        var mid = (lo + hi) * 0.5f;
        if (WeatherAverage(cutIn, mid, true) > target) {
          lo = mid;  // too much power: full power comes too early
        } else {
          hi = mid;
        }
      }
      return (lo + hi) * 0.5f;
    }
  }
}
