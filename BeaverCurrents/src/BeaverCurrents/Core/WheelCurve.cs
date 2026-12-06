using System;

namespace BeaverCurrents.Core {
  /// <summary>
  /// A water wheel's power curve as the build menu tooltip shows it (Patches/WheelDescriberPatch): one tile with the
  /// water's floor at the wheel's base, by the same rule as the game's wheels (<see cref="WheelBetz.TilePower"/>).
  /// Speeds are the current ahead of the wheel (as the "Full power at current" setting); powers are shares of the
  /// wheel's full power.
  /// </summary>
  public readonly struct WheelCurve {

    private readonly float _fullPowerCurrent, _torqueLimit, _a, _paddles, _radius;
    private readonly bool _heldBack;

    /// <param name="fullPowerCurrent">The current giving full power in 0.5 m of water (m/s).</param>
    /// <param name="torqueLimit">The torque limit (1 = the torque at full power).</param>
    /// <param name="a">The wheel's induction (its loading).</param>
    /// <param name="heldBack">The wheel holds the water back (drag on): the speed at it is U (1 - a).</param>
    /// <param name="paddleHeight">How high the paddles reach above the base (m).</param>
    /// <param name="radius">The wheel's radius (m).</param>
    public WheelCurve(float fullPowerCurrent, float torqueLimit, float a, bool heldBack, float paddleHeight,
                      float radius) {
      _fullPowerCurrent = fullPowerCurrent;
      _torqueLimit = torqueLimit;
      _a = Math.Max(0f, Math.Min(WheelBetz.MaxInduction, a));
      _heldBack = heldBack;
      _paddles = paddleHeight;
      _radius = radius;
    }

    /// <summary>The speed at the wheel (m/s) for a current ahead of it.</summary>
    public float SpeedAtWheel(float current) => Math.Max(0f, current) * (_heldBack ? 1f - _a : 1f);

    /// <summary>The share of full power in a current (m/s) and depth of water (m), under the torque limit.</summary>
    public float Power(float current, float depth) {
      Tile(current, depth, out _, out var capped);
      return capped;
    }

    /// <summary>Whether the torque limit holds the wheel back in that current and depth.</summary>
    public bool TorqueLimited(float current, float depth) {
      Tile(current, depth, out var full, out var capped);
      return capped < full - 1e-5f;
    }

    /// <summary>
    /// The current (m/s) at which the wheel reaches its torque limit in that depth: the uncapped power grows with
    /// the current cubed and the cap in step with it, so they meet at U0 √(cap / full) from any U0. NaN if never.
    /// </summary>
    public float TorqueLimitSpeed(float depth) {
      var u0 = _fullPowerCurrent > 0f ? _fullPowerCurrent : 1f;
      Tile(u0, depth, out var full, out _);
      var wetMiddle = WheelBetz.PaddleWetMiddle(0f, depth, 0f, _paddles);
      var cap = WheelBetz.TorqueCap(SpeedAtWheel(u0), wetMiddle, _radius, _fullPowerCurrent, _torqueLimit);
      return full > 0f && cap > 0f ? u0 * (float) Math.Sqrt(cap / full) : float.NaN;
    }

    /// <summary>The current (m/s) below which the game gives a wheel tile nothing (its minimum flow, m³/s per m).</summary>
    public float MinCurrent(float minOutflow, float depth) {
      var v = Math.Max(0f, minOutflow) / Math.Max(WheelBetz.MinDepth, depth);
      return _heldBack ? v / (1f - _a) : v;
    }

    /// <summary>The rate as the game's "hp/m³/s": hp per (m/s)³ of current in 0.5 m of water, max / rated³.</summary>
    public static float Rate(float maxPower, float fullPowerCurrent) =>
        fullPowerCurrent > 0f ? maxPower / (fullPowerCurrent * fullPowerCurrent * fullPowerCurrent) : 0f;

    private void Tile(float current, float depth, out float full, out float capped) {
      WheelBetz.TilePower(SpeedAtWheel(current), WheelBetz.PaddleWetHeight(0f, depth, 0f, _paddles),
                          WheelBetz.PaddleWetMiddle(0f, depth, 0f, _paddles), _radius, _fullPowerCurrent,
                          _torqueLimit, _heldBack, out full, out capped, _a);
    }
  }
}
