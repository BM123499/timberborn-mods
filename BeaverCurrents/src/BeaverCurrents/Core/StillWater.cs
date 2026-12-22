using System;

namespace BeaverCurrents.Core {
  /// <summary>
  /// How contamination leaves a tile, by the game's rule (SimulateContaminationTask): across each edge it is carried
  /// by the net flow, and it also spreads (mixes) across an edge whose net flow is not exactly 0, under
  /// <see cref="MixingFlowLimit"/> either way, between surfaces within <see cref="MixingLevelLimit"/> (the game's
  /// WaterSimulatorSpec DiffusionOutflowLimit and DiffusionDepthLimit). The game also needs no gate or dam limit on
  /// the edge; this leaves that out. Pure math, shared with the tests.
  /// </summary>
  public static class StillWater {

    public const float MixingFlowLimit = 0.125f;
    public const float MixingLevelLimit = 0.1f;

    /// <summary>The net flow the game's contamination step reads after opposing outflows are balanced.</summary>
    public static float BalancedNetFlow(float outward, float inward, float balancing) =>
        Math.Max(0f, outward - balancing * inward) - Math.Max(0f, inward - balancing * outward);

    public enum Kind {
      /// <summary>
      /// A current: some edge carries a net flow of <see cref="MixingFlowLimit"/> or more, or only carries (a slow
      /// flow between surfaces too far apart to mix).
      /// </summary>
      Current,
      /// <summary>Still: no current, and the game spreads contamination across at least one edge.</summary>
      Mixing,
      /// <summary>Still and stuck: no edge carries or spreads anything (every wet edge's net flow is exactly 0).</summary>
      Stuck,
    }

    /// <summary>
    /// One tile from its four edges: <paramref name="netFlows"/> (m³/s, either sign) and <paramref name="levelGaps"/>
    /// (m, the neighbour's surface minus the tile's), NaN where the neighbour has no water (its flow still carries, but
    /// nothing mixes); a NaN flow is an edge left out.
    /// </summary>
    public static Kind Classify(ReadOnlySpan<float> netFlows, ReadOnlySpan<float> levelGaps) {
      var mixing = false;
      var moving = false;
      for (var i = 0; i < netFlows.Length; i++) {
        var flow = netFlows[i];
        var gap = levelGaps[i];
        if (float.IsNaN(flow)) {
          continue;
        }
        var size = Math.Abs(flow);
        if (size >= MixingFlowLimit) {
          return Kind.Current;
        }
        if (size > 0f) {
          moving = true;
          if (!float.IsNaN(gap) && Math.Abs(gap) <= MixingLevelLimit) {
            mixing = true;
          }
        }
      }
      // A slow flow down a step (surfaces too far apart to mix) is only carried: a current.
      return mixing ? Kind.Mixing : moving ? Kind.Current : Kind.Stuck;
    }
  }
}
