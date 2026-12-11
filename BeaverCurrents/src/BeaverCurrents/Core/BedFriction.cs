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
  ///
  /// Walls and ceilings: Manning's depth is the hydraulic radius, the water's cross-section over the edge it wets.
  /// Per tile (1 m wide) with additional wetted perimeter w, R = h / (1 + w); with its own roughness the channel's
  /// n is Horton-Einstein's [(n_bed^1.5 + w n_wall^1.5) / (1 + w)]^(2/3), so the loss's n² becomes
  /// K = (n_bed^1.5 + w n_wall^1.5)^(4/3). Same n for both: n² (1 + w)^(4/3); a 1-tile channel 1 m deep (w = 2)
  /// keeps (1/3)^(2/3) = 48% of its speed. In an open, wider river only the tiles along the banks slow down.
  /// </summary>
  public static class BedFriction {

    /// <summary>Thinner water counts as this deep (m): a film still moves, and the loss stays finite.</summary>
    public const float MinDepth = 0.05f;

    /// <summary>The flow through a face after friction (same units as <paramref name="flow"/>).</summary>
    /// <param name="flow">The game's new flow through the face, before friction (only positive flows change).</param>
    /// <param name="depth">The depth of the moving water at the face (m).</param>
    /// <param name="roughness">Manning's n (s/m^(1/3)); 0 = no friction.</param>
    /// <param name="flowFactor">The game's flow per metre of level difference in one step.</param>
    /// <param name="walls">Additional wetted perimeter: side walls and any ceiling, per metre of width.</param>
    /// <param name="wallRoughness">Manning's n of the walls and ceiling; 0 = they don't slow the water.</param>
    public static float Apply(float flow, float depth, float roughness, float flowFactor, float walls = 0f,
                              float wallRoughness = 0f) {
      return ApplyWithCoefficient(flow, depth, Coefficient(roughness, walls, wallRoughness), flowFactor);
    }

    /// <summary>
    /// <see cref="Apply"/> with the loss coefficient K already worked out (<see cref="Coefficient"/>,
    /// <see cref="CoefficientFromPowers"/>): the water threads compute the bed's part once a tick.
    /// </summary>
    public static float ApplyWithCoefficient(float flow, float depth, float k, float flowFactor) {
      if (!(flow > 0f) || !(flowFactor > 0f) || !(k > 0f)) {
        return flow;
      }
      var a = flowFactor * k / DepthTerm(depth);
      return 2f * flow / (1f + MathF.Sqrt(1f + 4f * a * flow));
    }

    /// <summary>The head the bed, walls and ceiling take from water flowing at <paramref name="flow"/> over one face (m).</summary>
    public static float HeadLoss(float flow, float depth, float roughness, float walls = 0f, float wallRoughness = 0f) =>
        Coefficient(roughness, walls, wallRoughness) * flow * flow / DepthTerm(depth);

    /// <summary>Manning's steady speed (m/s) on a slope (m per m), bed and walls together.</summary>
    public static float SteadySpeed(float slope, float depth, float roughness, float walls = 0f,
                                    float wallRoughness = 0f) {
      var h = Math.Max(MinDepth, depth);
      return (float) (Math.Pow(h, 2.0 / 3.0) * Math.Sqrt(Math.Max(0f, slope))
                      / Math.Sqrt(Coefficient(roughness, walls, wallRoughness)));
    }

    /// <summary>
    /// K = (n_bed^1.5 + w n_wall^1.5)^(4/3), the loss's n² with additional wetted perimeter
    /// (side walls and ceiling; n_bed² without them; 0 = no friction).
    /// </summary>
    public static float Coefficient(float roughness, float walls, float wallRoughness) =>
        CoefficientFromPowers(Power(roughness), walls, Power(wallRoughness));

    /// <summary>A roughness n to the power 1.5, as <see cref="CoefficientFromPowers"/> takes it (0 when off).</summary>
    public static float Power(float roughness) => roughness > 0f ? roughness * MathF.Sqrt(roughness) : 0f;

    /// <summary><see cref="Coefficient"/> from n_bed^1.5 and n_wall^1.5 (<see cref="Power"/>), worked out once a tick.</summary>
    public static float CoefficientFromPowers(float bedPower, float walls, float wallPower) {
      var s = bedPower + (walls > 0f && wallPower > 0f ? walls * wallPower : 0f);
      return s > 0f ? s * MathF.Cbrt(s) : 0f;
    }

    /// <summary>
    /// The wall beside water from <paramref name="floor"/> up <paramref name="depth"/> m: the part of that span
    /// the neighbour's open space [<paramref name="openFrom"/>, <paramref name="openTo"/>) doesn't cover (m).
    /// No open space (openTo ≤ openFrom): a wall as high as the water.
    /// </summary>
    public static float WallHeight(float depth, int floor, int openFrom, int openTo) =>
        depth > 0f ? Math.Max(0f, depth - OpenOverlap(depth, floor, openFrom, openTo)) : 0f;

    /// <summary>
    /// How much of the water's span [<paramref name="floor"/>, + <paramref name="depth"/>) one open space
    /// [<paramref name="openFrom"/>, <paramref name="openTo"/>) beside it covers (m, ≥ 0). A tile can hold several open
    /// spaces one above another (water, a solid band, water again): the wall is the depth less all their overlaps.
    /// </summary>
    public static float OpenOverlap(float depth, int floor, int openFrom, int openTo) {
      if (!(depth > 0f)) {
        return 0f;
      }
      var overlap = Math.Min(floor + depth, openTo) - Math.Max(floor, openFrom);
      return overlap > 0f ? overlap : 0f;
    }

    /// <summary>One metre of wetted ceiling when a covered column is full; open sky and free surfaces add none.</summary>
    public static float CeilingContact(int floor, int ceiling, float waterDepth, int openSkyCeiling) =>
        openSkyCeiling > 0 && ceiling < openSkyCeiling && waterDepth > 0f
        && floor + waterDepth >= ceiling ? 1f : 0f;

    /// <summary>h^(10/3) = h³ ∛h, with h at least <see cref="MinDepth"/> (once per face flow: no Math.Pow).</summary>
    private static float DepthTerm(float depth) {
      var h = Math.Max(MinDepth, depth);
      return h * h * h * MathF.Cbrt(h);
    }
  }
}
