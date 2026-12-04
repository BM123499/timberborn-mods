using System;

namespace BeaverBreeze.Core {
  /// <summary>
  /// Gusts and smooth weather changes on top of the game's wind. The game rolls a new direction and strength
  /// every few hours and jumps to them; here the wind moves to the new weather over a transition, and its
  /// strength rises and falls around the weather's by smooth noise (knots every StrengthKnotHours, cubic in
  /// between), while its direction wobbles slowly. Pure functions of game time, so nothing needs saving.
  /// </summary>
  public static class WindGusts {

    /// <summary>Hours between the strength noise's knots (gusts last about this long).</summary>
    public const float StrengthKnotHours = 0.75f;

    /// <summary>Hours between the direction noise's knots (slower than strength).</summary>
    public const float DirectionKnotHours = 2f;

    /// <summary>
    /// Strength multiplier at a time (hours since the game's start): 1 + amplitude x noise, noise in -1..1.
    /// </summary>
    public static float StrengthFactor(double hours, float amplitude, int seed) =>
        amplitude <= 0f ? 1f : Math.Max(0f, 1f + amplitude * Noise(hours / StrengthKnotHours, seed));

    /// <summary>Direction offset (degrees) at a time: maxDegrees x noise.</summary>
    public static float DirectionOffset(double hours, float maxDegrees, int seed) =>
        maxDegrees <= 0f ? 0f : maxDegrees * Noise(hours / DirectionKnotHours, seed * 7919 + 17);

    /// <summary>Weather strength with gusts, clamped to 0..max.</summary>
    public static float Strength(float weather, double hours, float amplitude, int seed, float max = 1f) =>
        Math.Min(max, Math.Max(0f, weather * StrengthFactor(hours, amplitude, seed)));

    /// <summary>Smoothstep 0..1 of the way through a transition (elapsed / duration hours).</summary>
    public static float Transition(double elapsedHours, float durationHours) {
      if (durationHours <= 0f || elapsedHours >= durationHours) {
        return 1f;
      }
      if (elapsedHours <= 0) {
        return 0f;
      }
      var t = (float) (elapsedHours / durationHours);
      return t * t * (3f - 2f * t);
    }

    /// <summary>Angle (radians) from a to b by the shorter way, at fraction t.</summary>
    public static float LerpAngle(float a, float b, float t) {
      var d = (float) Math.IEEERemainder(b - a, 2 * Math.PI);
      return a + d * t;
    }

    /// <summary>
    /// Smooth value noise in -1..1 (Catmull-Rom through random knots at whole x), continuous with a continuous
    /// slope; knots are spread evenly so the noise keeps its spread.
    /// </summary>
    public static float Noise(double x, int seed) {
      var i = (long) Math.Floor(x);
      var f = (float) (x - i);
      float p0 = Knot(i - 1, seed), p1 = Knot(i, seed), p2 = Knot(i + 1, seed), p3 = Knot(i + 2, seed);
      var v = 0.5f * (2f * p1 + (-p0 + p2) * f + (2f * p0 - 5f * p1 + 4f * p2 - p3) * f * f
                      + (-p0 + 3f * p1 - 3f * p2 + p3) * f * f * f);
      return Math.Max(-1f, Math.Min(1f, v));
    }

    private static float Knot(long i, int seed) {
      unchecked {
        var h = (ulong) i * 0x9E3779B97F4A7C15UL ^ (ulong) (uint) seed * 0xC2B2AE3D27D4EB4FUL;
        h ^= h >> 31;
        h *= 0xBF58476D1CE4E5B9UL;
        h ^= h >> 29;
        h *= 0x94D049BB133111EBUL;
        h ^= h >> 32;
        return (h & 0xFFFFFF) / (float) 0xFFFFFF * 2f - 1f;
      }
    }
  }
}
