using System;

namespace BeaverCurrents.Core {
  /// <summary>
  /// How much water an edge passes (the "Realistic spillways" setting): where a face crosses a step in the floor or
  /// enters a floodgate or dam, at most what a real broad crest does, q = 1.7 H^1.5 m³/s per metre of width, H = the
  /// water's head above the edge. The game pushes over an edge by the whole level difference, so a lake behind a dam
  /// stands barely above it whatever the river brings. Prototype and results: tools/weir_1d.js.
  /// </summary>
  public static class Weir {

    /// <summary>(2/3)^1.5 x √g, rounded.</summary>
    public const float Coefficient = 1.7f;

    /// <summary>
    /// Backwater a broad crest ignores, as a share of the head. Above critical depth's 2/3: the water standing on a
    /// sill is the backwater of the face that climbs onto it.
    /// </summary>
    public const float Modular = 0.8f;

    private const float TwiceGravity = 2f * 9.81f;

    /// <summary>
    /// The face's flow after the edge's limit (never more than <paramref name="flow"/>).
    /// <paramref name="head"/>: the origin's water above the edge (m; ≤ 0 leaves the flow to the game);
    /// <paramref name="carried"/>: the face's flow last substep; <paramref name="depth"/>: the origin's water depth;
    /// <paramref name="tail"/>: the far side's water above the edge (m, negative below it);
    /// <paramref name="dt"/>: the substep (s).
    /// </summary>
    public static float Limit(float flow, float head, float carried, float depth, float tail, float dt) {
      if (!(flow > 0f) || !(head > 0f) || !(dt > 0f)) {
        return flow;
      }
      // Velocity head, at most half the depth over the edge: at critical flow it is exactly that.
      var speed = depth > 0f ? carried / depth : 0f;
      var energy = head + Math.Min(speed * speed / TwiceGravity, 0.5f * head);
      var limit = Coefficient * energy * (float) Math.Sqrt(energy);
      // Drowned from below: the limit lets go (gone when both sides are level) and the game's rule takes over. The
      // head counts as at least what the carried flow needs over a free edge: else a lake that once dropped to the
      // water on the sill would count itself as drowned for ever.
      if (tail > 0f) {
        var needed = (float) Math.Pow(carried / Coefficient, 2.0 / 3.0);
        var drowned = (tail / Math.Max(head, needed) - Modular) / (1f - Modular);
        if (drowned >= 1f) {
          return flow;
        }
        if (drowned > 0f) {
          limit /= 1f - drowned * drowned;
        }
      }
      // Approached, not jumped to: a flow that follows the depth a substep late overshoots (lakes swung by metres), so
      // it moves 1 / (1 + dt dq/dh) of the way each substep.
      var approached = carried + (limit - carried) / (1f + dt * 1.5f * limit / head);
      return Math.Min(flow, approached);
    }
  }
}
