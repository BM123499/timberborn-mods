using System;
using System.Collections.Generic;

namespace BeaverCurrents.Core {
  /// <summary>
  /// How much of what its water can give a power network's water wheels give: only what the network uses.
  /// The game's demand (MechanicalGraph.PowerDemand) is the consumers' only. Batteries aren't in it: they take
  /// the whole surplus while one of them isn't full (BatteryCharger, no rate limit), so then the wheels give all.
  /// Other generators can't hold back in the game, so the wheels give only what they leave.
  /// Each wheel gives at least its own minimum share (the "Minimum output" setting, or its own "Minimum output" in its panel,
  /// whichever is higher); the network's wheels give one common share s on top of that: wheel i gives
  /// max(s, minimum_i) x available_i, with s the least that covers the demand.
  /// </summary>
  public static class WheelDemand {

    /// <summary>
    /// The network's common share s (0..1); a wheel gives <see cref="WheelShare"/>(s, its minimum).
    /// </summary>
    /// <param name="demand">The network's consumers (hp).</param>
    /// <param name="others">What the network's other generators give (hp).</param>
    /// <param name="available">What each of the network's wheels could give (hp).</param>
    /// <param name="minimum">Each wheel's least share (0..1), in the same order.</param>
    /// <param name="charging">A battery on the network isn't full: it takes all the power there is.</param>
    public static float Share(int demand, int others, IReadOnlyList<float> available, IReadOnlyList<float> minimum,
                              bool charging) {
      if (charging) {
        return 1f;
      }
      float need = demand - others;
      if (Given(0f, available, minimum) >= need) {
        return 0f;
      }
      if (Given(1f, available, minimum) <= need) {
        return 1f;
      }
      // Given(s) grows with s, piecewise linear: halve the interval down to well below one hp.
      float lo = 0f, hi = 1f;
      for (var i = 0; i < 30; i++) {
        var mid = (lo + hi) / 2f;
        if (Given(mid, available, minimum) < need) {
          lo = mid;
        } else {
          hi = mid;
        }
      }
      return hi;
    }

    /// <summary>A wheel's share from its network's common share and its own minimum.</summary>
    public static float WheelShare(float common, float minimum) => Math.Max(Clamp01(common), Clamp01(minimum));

    /// <summary>What the wheels give at the common share <paramref name="s"/> (hp).</summary>
    public static float Given(float s, IReadOnlyList<float> available, IReadOnlyList<float> minimum) {
      var sum = 0f;
      for (var i = 0; i < available.Count; i++) {
        sum += WheelShare(s, i < minimum.Count ? minimum[i] : 0f) * Math.Max(0f, available[i]);
      }
      return sum;
    }

    private static float Clamp01(float v) => v < 0f ? 0f : v > 1f ? 1f : v;
  }
}
