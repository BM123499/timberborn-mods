using System;

namespace BeaverCurrents.Core {
  /// <summary>
  /// How much spray and mist a fall throws up, from the flow over its edge (m³/s per metre of edge) and its drop (m).
  /// Visual only: nothing here touches the water.
  /// </summary>
  public static class WaterfallSpray {

    /// <summary>Lower drops (m) and weaker flows over the edge (m³/s per metre) make no spray.</summary>
    public const float MinDrop = 0.3f, MinFlow = 0.05f;

    /// <summary>Mist rises only from falls at least this high (m); lower steps only splash.</summary>
    public const float MistMinDrop = 0.6f;

    /// <summary>The most a fall's strength grows to: about 2 m³/s over 4.5 m.</summary>
    public const float MaxStrength = 3f;

    private const float SprayPerSecond = 16f, MistPerSecond = 3.5f;

    /// <summary>
    /// How far the water falls from one column into the next (m), 0 when nothing falls. A ledge: the pool's surface
    /// is below the higher floor (at or above it the ledge is drowned). On one floor only a gate, dam or other
    /// height limit (<paramref name="gated"/>) makes a fall: a front spreading over dry ground, or water climbing
    /// onto a bank, has a lower surface beside it but falls off nothing.
    /// </summary>
    public static float Drop(int fromFloor, float fromSurface, int toFloor, float toSurface, bool gated) {
      var falls = gated || (toFloor < fromFloor && toSurface < fromFloor);
      return falls && fromSurface > toSurface ? fromSurface - toSurface : 0f;
    }

    public static bool IsFall(float flow, float drop) => flow >= MinFlow && drop >= MinDrop;

    /// <summary>√(flow x drop), the falling water's power to a half, at most <see cref="MaxStrength"/>.</summary>
    public static float Strength(float flow, float drop) =>
        IsFall(flow, drop) ? Math.Min(MaxStrength, (float) Math.Sqrt(flow * drop)) : 0f;

    /// <summary>Droplets a second along one tile's edge at 100% amount.</summary>
    public static float SprayRate(float strength) => SprayPerSecond * strength;

    /// <summary>Mist puffs a second along one tile's edge at 100% amount: none from low steps, more the higher.</summary>
    public static float MistRate(float strength, float drop) =>
        drop < MistMinDrop ? 0f : MistPerSecond * strength * Math.Min(1f, drop / 3f + 0.25f);

    /// <summary>
    /// The share of every fall's rate to emit so that the particles alive (rate x lifetime, summed) stay within
    /// <paramref name="budget"/>: 1 while they do.
    /// </summary>
    public static float BudgetShare(float expectedAlive, int budget) =>
        expectedAlive <= budget ? 1f : budget / expectedAlive;
  }
}
