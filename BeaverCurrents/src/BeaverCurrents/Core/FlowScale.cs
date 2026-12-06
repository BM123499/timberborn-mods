using System;

namespace BeaverCurrents.Core {
  /// <summary>
  /// Where a flow strength sits on the overlay's colour ramp. Flows are the game's water currents in m³/s per tile
  /// face (what the stream gauge shows). Pure math, shared with the tests.
  /// </summary>
  public static class FlowScale {

    /// <summary>Below this the water counts as still: drawn faint, no arrow.</summary>
    public const float StillBelow = 0.05f;

    /// <summary>
    /// 0..1 on the ramp: square root of strength / <paramref name="fullScale"/>, so slow currents (where most
    /// of the differences are) get most of the colours.
    /// </summary>
    public static float Position(float strength, float fullScale) {
      if (!(strength > 0f) || !(fullScale > 0f)) {
        return 0f;
      }
      return (float) Math.Sqrt(Math.Min(1f, strength / fullScale));
    }

    /// <summary>The length of an arrow (tiles) for a flow, between 0.35 and 0.9 of a tile.</summary>
    public static float ArrowLength(float strength, float fullScale) => 0.35f + 0.55f * Position(strength, fullScale);
  }
}
