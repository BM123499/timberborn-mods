using System;

namespace BeaverCurrents.Core {
  /// <summary>
  /// How much of what its water can give a power network's water wheels give: only what the network uses.
  /// The game's demand (MechanicalGraph.PowerDemand) is the consumers' only. Batteries aren't in it: they take
  /// the whole surplus while one of them isn't full (BatteryCharger, no rate limit), so then the wheels give all.
  /// Other generators can't hold back in the game, so the wheels give only what they leave.
  /// </summary>
  public static class WheelDemand {

    /// <summary>
    /// The share (0..1) of their available power the network's wheels give.
    /// </summary>
    /// <param name="demand">The network's consumers (hp).</param>
    /// <param name="others">What the network's other generators give (hp).</param>
    /// <param name="available">What the network's wheels could give (hp).</param>
    /// <param name="charging">A battery on the network isn't full: it takes all the power there is.</param>
    /// <param name="minimum">The least share a wheel gives, used or not (0..1): its axle's and paddles' own losses.</param>
    public static float Share(int demand, int others, float available, bool charging, float minimum = 0f) {
      if (charging || !(available > 0f)) {
        return 1f;
      }
      var low = Math.Max(0f, Math.Min(1f, minimum));
      return Math.Max(low, Math.Min(1f, (demand - others) / available));
    }
  }
}
