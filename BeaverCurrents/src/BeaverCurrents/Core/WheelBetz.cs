using System;

namespace BeaverCurrents.Core {
  /// <summary>
  /// Water wheels by actuator-disc (Betz) theory. Pure math, shared with the tests.
  ///
  /// A wheel slows the stream by an induction factor a: the water passes the wheel at U(1 - a) and leaves at
  /// U(1 - 2a), where U is the stream's speed ahead of it. It takes P = 1/2 rho A U^3 Cp with Cp = 4a(1 - a)^2,
  /// at most 16/27 (59%, the Betz limit) at a = 1/3. For now every wheel runs fully loaded: a = 1/3.
  ///
  /// In the game's water the wheel is a head loss: the thrust on it, Ct x 1/2 rho U^2 per m², is a drop of
  /// Ct U^2 / 2g = 4a / (1 - a) x v^2 / 2g in the water level across it (v = U(1 - a), the speed read on its
  /// tiles; <see cref="HeadLoss"/>). It is taken from the level push of the game's face flows along the wheel's
  /// water direction, split over the <see cref="Faces"/> faces into, through and out of its 3-tile footprint.
  /// The game's steady flow then backs up by exactly that drop (checked with tools/wheel_betz_1d.js).
  /// The wheel's power follows the same P (<see cref="PowerFraction"/>), as a capped cube rule: P grows with the
  /// water's depth h too (A = h x width: the whole column passes the wheel, and the head loss takes energy from
  /// all of it), so a wheel in deep, slow backwater still gets the energy the water loses there.
  /// </summary>
  public static class WheelBetz {

    /// <summary>The induction of every wheel for now: the Betz optimum (fully loaded).</summary>
    public const float Induction = 1f / 3f;

    /// <summary>The Betz limit, Cp at a = 1/3.</summary>
    public const float BetzLimit = 16f / 27f;

    /// <summary>Faces along the flow that share a wheel's head loss: into, through (2) and out of 3 tiles.</summary>
    public const int Faces = 4;

    /// <summary>Gravity (m/s²).</summary>
    public const float Gravity = 9.81f;

    /// <summary>The depth (m) at which "full power at current" gives exactly full power.</summary>
    public const float RatedDepth = 0.5f;

    /// <summary>Deepest water that counts for power (m): deeper, the game floods the wheel.</summary>
    public const float MaxPowerDepth = 2f;

    /// <summary>Shallowest depth used for speeds (m), so thin water doesn't blow up.</summary>
    public const float MinDepth = 0.05f;

    /// <summary>Power coefficient: share of the stream's kinetic power the wheel takes, 4a(1 - a)^2.</summary>
    public static float Cp(float a) {
      a = Clamp(a, 0f, 0.5f);
      return 4f * a * (1f - a) * (1f - a);
    }

    /// <summary>Thrust coefficient, 4a(1 - a): how hard the water pushes on the wheel.</summary>
    public static float Ct(float a) {
      a = Clamp(a, 0f, 0.5f);
      return 4f * a * (1f - a);
    }

    /// <summary>The stream's speed ahead of the wheel from the speed read on its tile: U = v / (1 - a).</summary>
    public static float FreeStream(float speedAtWheel, float a) => Math.Max(0f, speedAtWheel) / (1f - Clamp(a, 0f, 0.5f));

    /// <summary>
    /// The drop in the water level across the wheel (m): Ct U^2 / 2g = 4a / (1 - a) x v^2 / 2g, with v the speed
    /// at the wheel (m/s).
    /// </summary>
    public static float HeadLoss(float a, float speedAtWheel) {
      a = Clamp(a, 0f, 0.5f);
      return 4f * a / (1f - a) * speedAtWheel * speedAtWheel / (2f * Gravity);
    }

    /// <summary>
    /// Moves a value one tick toward its target (the wheel reads its speed one tick late; a half step keeps the
    /// level and the loss from chasing each other).
    /// </summary>
    public static float Smooth(float current, float target, float share = 0.5f) => current + share * (target - current);

    /// <summary>Speed at the wheel (m/s) from a face flow (m³/s per metre of face) and the water depth (m).</summary>
    public static float Speed(float flow, float depth) => Math.Abs(flow) / Math.Max(MinDepth, depth);

    /// <summary>
    /// A wheel tile's share of the wheel's full power: (h / <see cref="RatedDepth"/>) x (U / rated)^3 x Cp(a) /
    /// Betz limit, at most <paramref name="cap"/>; h counts up to <see cref="MaxPowerDepth"/>. A fully loaded wheel
    /// (a = 1/3) in 0.5 m of water moving at <paramref name="rated"/> m/s gives exactly its full power.
    /// </summary>
    public static float PowerFraction(float freeStream, float depth, float a, float rated, float cap) {
      if (freeStream <= 0f || rated <= 0f || !(depth > 0f)) {
        return 0f;
      }
      var r = freeStream / rated;
      var h = Math.Min(depth, MaxPowerDepth) / RatedDepth;
      return Math.Min(cap, h * r * r * r * Cp(a) / BetzLimit);
    }

    private static float Clamp(float v, float lo, float hi) => v < lo ? lo : v > hi ? hi : v;
  }
}
