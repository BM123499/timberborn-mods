using System;

namespace BeaverCurrents.Core {
  /// <summary>
  /// Friction of the river bed on the water, by Manning's rule for open channels: water flowing at speed v in
  /// depth h loses n² v² / h^(4/3) metres of head per metre it travels (n = the bed's roughness, s/m^(1/3)), so on
  /// a slope S it settles at v = h^(2/3) √S / n: deep water runs fast, shallow water is held back.
  ///
  /// The game's water moves through the faces between tiles (1 m apart): each water step it sets a face's flow q
  /// (m³/s per metre of face, so v = q / h) to q* = 0.999 x its last flow + F x the level difference (F = the
  /// game's flow per metre of level difference in one step). Friction takes its head loss from that level
  /// difference, solved implicitly so it can never reverse or overshoot the flow:
  ///   q = q* − F n² q² / h^(10/3)   →   q = 2 q* / (1 + √(1 + 4 a q*)),   a = F n² / h^(10/3).
  /// Steady, the level falls by exactly n² q² / h^(10/3) per face: Manning's loss.
  /// </summary>
  public static class BedFriction {

    /// <summary>Thinner water counts as this deep (m): a film still moves, and the loss stays finite.</summary>
    public const float MinDepth = 0.05f;

    /// <summary>The flow through a face after friction (same units as <paramref name="flow"/>).</summary>
    /// <param name="flow">The game's new flow through the face, before friction (only positive flows change).</param>
    /// <param name="depth">The depth of the moving water at the face (m).</param>
    /// <param name="roughness">Manning's n (s/m^(1/3)); 0 = no friction.</param>
    /// <param name="flowFactor">The game's flow per metre of level difference in one step.</param>
    public static float Apply(float flow, float depth, float roughness, float flowFactor) {
      if (!(flow > 0f) || !(roughness > 0f) || !(flowFactor > 0f)) {
        return flow;
      }
      var a = flowFactor * roughness * roughness / DepthTerm(depth);
      return 2f * flow / (1f + MathF.Sqrt(1f + 4f * a * flow));
    }

    /// <summary>The head the bed takes from water flowing at <paramref name="flow"/> over one face (m).</summary>
    public static float HeadLoss(float flow, float depth, float roughness) =>
        roughness * roughness * flow * flow / DepthTerm(depth);

    /// <summary>Manning's steady speed (m/s) on a slope (m per m).</summary>
    public static float SteadySpeed(float slope, float depth, float roughness) {
      var h = Math.Max(MinDepth, depth);
      return (float) (Math.Pow(h, 2.0 / 3.0) * Math.Sqrt(Math.Max(0f, slope)) / roughness);
    }

    /// <summary>h^(10/3) = h³ ∛h, with h at least <see cref="MinDepth"/> (once per face flow: no Math.Pow).</summary>
    private static float DepthTerm(float depth) {
      var h = Math.Max(MinDepth, depth);
      return h * h * h * MathF.Cbrt(h);
    }
  }
}
