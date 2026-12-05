using System;

namespace BeaverBreeze.Core {
  /// <summary>
  /// How much plants sway in the local wind: a multiple of the game's own sway (the vegetation shader's
  /// _WindModifier), stepped into a few levels so that plants can share one material per level.
  /// Speeds are in average-wind units (1 = the average weather, 6 m/s).
  /// </summary>
  public static class TreeSway {

    /// <summary>Sway in still air: a faint flutter, so plants never freeze.</summary>
    public const float Calm = 0.1f;

    /// <summary>
    /// Sway at twice the average wind (12 m/s, the strongest weather): the game's own sway in a full storm
    /// (its gust boost, x1.5).
    /// </summary>
    public const float Storm = 1.5f;

    /// <summary>Most sway (fan jets, wind tunnels).</summary>
    public const float Max = 2f;

    /// <summary>The steps a plant's sway is rounded to (multiples of the game's sway).</summary>
    public static readonly float[] Levels = { 0.1f, 0.25f, 0.4f, 0.55f, 0.7f, 0.85f, 1f, 1.25f, 1.5f, 1.75f, 2f };

    /// <summary>Index of Levels holding 1 (the game's sway, at the average wind).</summary>
    public const int AverageLevel = 6;

    /// <summary>
    /// Share of a step the sway must pass beyond the midpoint before the level changes, so plants at a step's
    /// edge don't flip back and forth with every small change of the air.
    /// </summary>
    public const float Hysteresis = 0.25f;

    /// <summary>Sway for a local wind speed: Calm in still air, 1 at the average wind, Storm at twice it, up to Max.</summary>
    public static float Amplitude(float speed) {
      if (float.IsNaN(speed) || speed <= 0f) {
        return Calm;
      }
      if (speed <= 1f) {
        return Calm + (1f - Calm) * speed;
      }
      return Math.Min(Max, 1f + (Storm - 1f) * (speed - 1f));
    }

    /// <summary>
    /// The level for a sway amplitude, keeping the current level (-1 = none) while the amplitude stays within
    /// Hysteresis of a step past the midpoints to its neighbours.
    /// </summary>
    public static int Level(float amplitude, int current) {
      var levels = Levels;
      var last = levels.Length - 1;
      if (current >= 0 && current <= last) {
        var low = current == 0 ? float.NegativeInfinity
            : Midpoint(current - 1) - Hysteresis * (levels[current] - levels[current - 1]);
        var high = current == last ? float.PositiveInfinity
            : Midpoint(current) + Hysteresis * (levels[current + 1] - levels[current]);
        if (amplitude >= low && amplitude <= high) {
          return current;
        }
      }
      for (var i = 0; i < last; i++) {
        if (amplitude < Midpoint(i)) {
          return i;
        }
      }
      return last;
    }

    /// <summary>Midpoint between Levels[i] and Levels[i + 1].</summary>
    private static float Midpoint(int i) => 0.5f * (Levels[i] + Levels[i + 1]);
  }
}
