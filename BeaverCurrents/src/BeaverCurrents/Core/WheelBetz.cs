using System;

namespace BeaverCurrents.Core {
  /// <summary>
  /// Water wheels by actuator-disc (Betz) theory. Pure math, shared with the tests.
  ///
  /// A wheel slows the stream by an induction factor a: the water passes the wheel at U(1 - a) and leaves at
  /// U(1 - 2a), where U is the stream's speed ahead of it. It takes P = 1/2 rho A U^3 Cp with Cp = 4a(1 - a)^2,
  /// at most 16/27 (59%, the Betz limit) at a = 1/3. The "Loading" setting picks a (<see cref="InductionForLoading"/>).
  ///
  /// In the game's water the wheel is a head loss: the thrust on it, Ct x 1/2 rho U^2 per m², is a drop of
  /// Ct U^2 / 2g = 4a / (1 - a) x v^2 / 2g in the water level across it (v = U(1 - a), the speed read on its
  /// tiles; <see cref="HeadLoss"/>). It is taken from the level push of the game's face flows along the wheel's
  /// water direction, split over the <see cref="Faces"/> faces into, through and out of its 3-tile footprint.
  /// The game's steady flow then backs up by exactly that drop (checked with tools/wheel_betz_1d.js).
  /// The wheel's power follows the same P (<see cref="PowerFraction"/>), as a capped cube rule: P grows with the
  /// height of water on its paddles too (A = wet height x width). The paddles reach half the building's height,
  /// rounded down (<see cref="PaddleHeightFor"/>: 1 m on a 3-high wheel, 2 m on a 5-high one): water above them
  /// passes free, so the head loss is scaled by the paddles' share
  /// of the column (<see cref="HeadLoss"/>), and the water loses exactly the energy the wheel gets.
  /// </summary>
  public static class WheelBetz {

    /// <summary>The Betz optimum loading (a = 1/3): the most power, and the wheel's rating.</summary>
    public const float Induction = 1f / 3f;

    /// <summary>The heaviest loading a wheel can run at (a = 1/2: the water leaves it at rest).</summary>
    public const float MaxInduction = 0.5f;

    /// <summary>A wheel's induction for a loading in % of the Betz optimum (100 = a 1/3), at most <see cref="MaxInduction"/>.</summary>
    public static float InductionForLoading(float loadingPercent) =>
        Clamp(Induction * loadingPercent / 100f, 0f, MaxInduction);

    /// <summary>The Betz limit, Cp at a = 1/3.</summary>
    public const float BetzLimit = 16f / 27f;

    /// <summary>Faces along the flow that share a wheel's head loss: into, through (2) and out of 3 tiles.</summary>
    public const int Faces = 4;

    /// <summary>Gravity (m/s²).</summary>
    public const float Gravity = 9.81f;

    /// <summary>The depth (m) at which "full power at current" gives exactly full power.</summary>
    public const float RatedDepth = 0.5f;

    /// <summary>How high the paddles reach above the wheel's base (m) when the building's height isn't known.</summary>
    public const float DefaultPaddleHeight = 1f;

    /// <summary>
    /// How high a wheel's paddles reach above the bottom of the building (m): half its height in blocks, rounded
    /// down, at least 1 (WaterWheel.Folktails and CompactWaterWheel.IronTeeth, 3 high: 1 m;
    /// LargeWaterWheel.IronTeeth, 5 high: 2 m).
    /// </summary>
    public static float PaddleHeightFor(int buildingHeight) => Math.Max(1, buildingHeight / 2);

    /// <summary>Shallowest depth used for speeds (m), so thin water doesn't blow up.</summary>
    public const float MinDepth = 0.05f;

    /// <summary>Shortest lever (m) used for <see cref="TurningRate"/>.</summary>
    public const float MinLever = 0.05f;

    /// <summary>Power coefficient: share of the stream's kinetic power the wheel takes, 4a(1 - a)^2.</summary>
    public static float Cp(float a) {
      a = Clamp(a, 0f, MaxInduction);
      return 4f * a * (1f - a) * (1f - a);
    }

    /// <summary>Thrust coefficient, 4a(1 - a): how hard the water pushes on the wheel.</summary>
    public static float Ct(float a) {
      a = Clamp(a, 0f, MaxInduction);
      return 4f * a * (1f - a);
    }

    /// <summary>The stream's speed ahead of the wheel from the speed read on its tile: U = v / (1 - a).</summary>
    public static float FreeStream(float speedAtWheel, float a) => Math.Max(0f, speedAtWheel) / (1f - Clamp(a, 0f, MaxInduction));

    /// <summary>
    /// The drop in the water level across the wheel (m): Ct U^2 / 2g = 4a / (1 - a) x v^2 / 2g, with v the speed
    /// at the wheel (m/s), times the share of the column on the paddles (<paramref name="wetShare"/>, wet height /
    /// depth, 0..1): the water above the paddles passes free.
    /// </summary>
    public static float HeadLoss(float a, float speedAtWheel, float wetShare = 1f) {
      a = Clamp(a, 0f, MaxInduction);
      return 4f * a / (1f - a) * speedAtWheel * speedAtWheel / (2f * Gravity) * Clamp(wetShare, 0f, 1f);
    }

    /// <summary>
    /// Height of water on the paddles (m): the overlap of the water column [floor, floor + depth] with the paddles'
    /// band [baseZ, baseZ + <paramref name="paddleHeight"/>]. On ground at the wheel's base: min(depth, paddles).
    /// </summary>
    public static float PaddleWetHeight(float floor, float depth, float baseZ,
                                        float paddleHeight = DefaultPaddleHeight) {
      if (!(depth > 0f)) {
        return 0f;
      }
      var top = Math.Min(floor + depth, baseZ + paddleHeight);
      var bottom = Math.Max(floor, baseZ);
      return Math.Max(0f, top - bottom);
    }

    /// <summary>The paddles' share of the column (wet height / depth, 0..1).</summary>
    public static float WetShare(float wetHeight, float depth) =>
        depth > 0f ? Clamp(wetHeight / depth, 0f, 1f) : 0f;

    /// <summary>
    /// Moves a value one tick toward its target (the wheel reads its speed one tick late; a half step keeps the
    /// level and the loss from chasing each other).
    /// </summary>
    public static float Smooth(float current, float target, float share = 0.5f) => current + share * (target - current);

    /// <summary>Speed at the wheel (m/s) from a face flow (m³/s per metre of face) and the water depth (m).</summary>
    public static float Speed(float flow, float depth) => Math.Abs(flow) / Math.Max(MinDepth, depth);

    /// <summary>
    /// A wheel tile's share of the wheel's full power: (wet height / <see cref="RatedDepth"/>) x (U / rated)^3 x
    /// Cp(a) / Betz limit, at most <paramref name="cap"/>; the wet height is the water on the paddles
    /// (<see cref="PaddleWetHeight"/>, at most the paddles' height). A fully loaded wheel (a = 1/3) in 0.5 m of water moving at
    /// <paramref name="rated"/> m/s gives exactly its full power.
    /// </summary>
    public static float PowerFraction(float freeStream, float wetHeight, float a, float rated, float cap) {
      if (freeStream <= 0f || rated <= 0f || !(wetHeight > 0f)) {
        return 0f;
      }
      var r = freeStream / rated;
      var h = wetHeight / RatedDepth;
      return Math.Min(cap, h * r * r * r * Cp(a) / BetzLimit);
    }

    /// <summary>A wheel's radius (m): half the building's height in blocks.</summary>
    public static float RadiusFor(int buildingHeight) => Math.Max(1, buildingHeight) / 2f;

    /// <summary>The speed at the wheel (m/s) at its rating: the full-power current slowed by a fully loaded wheel.</summary>
    public static float RatedSpeedAtWheel(float fullPowerCurrent) => fullPowerCurrent * (1f - Induction);

    /// <summary>
    /// Height of the middle of the water on the paddles above the wheel's base (m): the middle of the overlap of the
    /// column [floor, floor + depth] with the paddles [baseZ, baseZ + paddleHeight] (<see cref="PaddleWetHeight"/>).
    /// wet / 2 when the floor is at or below the base; higher when the floor is above it.
    /// </summary>
    public static float PaddleWetMiddle(float floor, float depth, float baseZ,
                                        float paddleHeight = DefaultPaddleHeight) {
      if (!(depth > 0f)) {
        return 0f;
      }
      var top = Math.Min(floor + depth, baseZ + paddleHeight);
      var bottom = Math.Max(floor, baseZ);
      return top > bottom ? (top + bottom) / 2f - baseZ : 0f;
    }

    /// <summary>
    /// How fast the wheel turns (rad/s): the middle of the wet part of its paddles moves with the water at the wheel.
    /// The axle is at the base + R and that middle at <paramref name="wetMiddle"/> above the base
    /// (<see cref="PaddleWetMiddle"/>), so ω = v / (R - wetMiddle). rpm = 60 ω / 2π.
    /// </summary>
    public static float TurningRate(float speedAtWheel, float wetMiddle, float radius) =>
        Math.Max(0f, speedAtWheel) / Math.Max(MinLever, radius - Math.Max(0f, wetMiddle));

    /// <summary>
    /// The most a wheel tile gives under a torque limit, as a share of the wheel's full power: torque limit x ω, with
    /// the torque in units of the rated torque (its torque at full power with <see cref="RatedDepth"/> on the paddles
    /// from the base and <see cref="RatedSpeedAtWheel"/>). Power = torque x ω, so the cap grows in step with how fast
    /// it turns.
    /// </summary>
    public static float TorqueCap(float speedAtWheel, float wetMiddle, float radius, float fullPowerCurrent,
                                  float torqueLimit) {
      var ratedRate = TurningRate(RatedSpeedAtWheel(fullPowerCurrent), RatedDepth / 2f, radius);
      return ratedRate > 0f ? torqueLimit * TurningRate(speedAtWheel, wetMiddle, radius) / ratedRate : 0f;
    }

    /// <summary>
    /// A wheel tile's power at its loading <paramref name="a"/> (<paramref name="full"/>) and under the torque limit
    /// (<paramref name="capped"/>), as shares of the wheel's full power, from the water on its paddles
    /// (<paramref name="wetHeight"/>, <see cref="PaddleWetHeight"/>) and that water's middle above the base
    /// (<paramref name="wetMiddle"/>, <see cref="PaddleWetMiddle"/>). <paramref name="heldBack"/>: the wheel slows the
    /// water (drag on), so the stream ahead is U = v / (1 - a); else U = v. Full power stays rated at the Betz optimum:
    /// a lighter or heavier loading gives Cp(a) / Betz limit of it from the same stream.
    /// </summary>
    public static void TilePower(float speedAtWheel, float wetHeight, float wetMiddle, float radius,
                                 float fullPowerCurrent, float torqueLimit, bool heldBack,
                                 out float full, out float capped, float a = Induction) {
      var freeStream = heldBack ? FreeStream(speedAtWheel, a) : Math.Max(0f, speedAtWheel);
      full = PowerFraction(freeStream, wetHeight, a, fullPowerCurrent, float.PositiveInfinity);
      capped = Math.Min(full, TorqueCap(speedAtWheel, wetMiddle, radius, fullPowerCurrent, torqueLimit));
    }

    /// <summary>
    /// The wheel's loading for a share of its power at loading <paramref name="a"/> at the same speed at the wheel.
    /// Measured at the wheel (v fixed), power and head loss both go with k = 4a / (1 - a): k' = share x k, so
    /// a' = k' / (4 + k') (share / (2 + share) from a = 1/3), and the head loss is the one at a x share: the water
    /// loses exactly what the wheel gives.
    /// </summary>
    public static float InductionForShare(float share, float a = Induction) {
      a = Clamp(a, 0f, MaxInduction);
      var k = Clamp(share, 0f, 1f) * 4f * a / (1f - a);
      return k / (4f + k);
    }

    private static float Clamp(float v, float lo, float hi) => v < lo ? lo : v > hi ? hi : v;
  }
}
