using System;

namespace BeaverCurrents.Core {
  /// <summary>
  /// The power the moving water carries through a tile, for the power overlay: its kinetic energy flowing past a
  /// 1 m wide face, P = ½ ρ v³ h (v = speed, h = depth). Water power, not a wheel's: a wheel takes at most 16/27 of it
  /// (Betz) and holds the water back as it does. Pure math, shared with the tests.
  /// </summary>
  public static class WaterPower {

    /// <summary>Water density (kg/m³).</summary>
    public const float Density = 1000f;

    /// <summary>
    /// kW through a tile from the game's flow (m³/s per metre of face, as the flow overlay reads it) and depth (m).
    /// The speed is flow / depth (<see cref="WheelBetz.Speed"/>), so P = ½ ρ q³ / h².
    /// </summary>
    public static float Kilowatts(float flow, float depth) {
      if (!(depth > 0f)) {
        return 0f;
      }
      var speed = WheelBetz.Speed(flow, depth);
      return 0.5f * Density * speed * speed * speed * depth / 1000f;
    }

    /// <summary>
    /// 0..1 on the power ramp: square root of power / <paramref name="fullScale"/> (kW), as the flow overlay does,
    /// so weak currents (most of the map) still get colours apart.
    /// </summary>
    public static float Position(float kilowatts, float fullScale) {
      if (!(kilowatts > 0f) || !(fullScale > 0f)) {
        return 0f;
      }
      return (float) Math.Sqrt(Math.Min(1f, kilowatts / fullScale));
    }
  }
}
