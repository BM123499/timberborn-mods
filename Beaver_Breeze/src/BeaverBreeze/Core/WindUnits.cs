using System;

namespace BeaverBreeze.Core {
  /// <summary>
  /// Wind as players read it: speed in m/s (the game's strongest weather, strength 1, = 12 m/s, so the average weather
  /// is 6 m/s and windmills start at 2.4 / 3.6 m/s) and direction the meteorological way, where the wind comes from
  /// (0 = from north, clockwise), shown as "3.1 m/s E". On the map grid north is -y and east is -x (checked in game: a
  /// wind blowing toward +x comes from the east); the game's WindDirection and the air flow point where the wind
  /// blows to.
  /// </summary>
  public static class WindUnits {

    /// <summary>m/s of the game's strongest weather (wind strength 1).</summary>
    public const float MetersPerSecondAtFullStrength = 12f;

    /// <summary>
    /// Game wind strength of the average weather (the game rolls it uniformly in 0..1). The air flow's speeds are in
    /// these average-wind units: game strength = speed x AverageStrength.
    /// </summary>
    public const float AverageStrength = 0.5f;

    /// <summary>Wind below this (m/s) reads as calm.</summary>
    public const float CalmBelow = 0.5f;

    public static float ToMetersPerSecond(float strength) => strength * MetersPerSecondAtFullStrength;

    public static float ToStrength(float metersPerSecond) => metersPerSecond / MetersPerSecondAtFullStrength;

    /// <summary>Where a wind blowing toward (dx, dy) comes from, in degrees: 0 = from north, 90 = from east.</summary>
    public static float FromDegrees(float dx, float dy) {
      // It comes from -(dx, dy) on the grid: east component dx, north component dy (east = -x, north = -y).
      var degrees = Math.Atan2(dx, dy) * (180.0 / Math.PI);
      return (float) ((degrees % 360.0 + 360.0) % 360.0);
    }

    /// <summary>Compass point (0 = N, 1 = NE, ... 7 = NW) a wind blowing toward (dx, dy) comes from.</summary>
    public static int CompassFrom(float dx, float dy) =>
        (int) Math.Round(FromDegrees(dx, dy) / 45f) % 8;

    /// <summary>Unit vector the wind blows toward, on the map grid, for a wind from `fromDegrees`.</summary>
    public static (float X, float Y) TowardVector(float fromDegrees) {
      var radians = fromDegrees * Math.PI / 180.0;
      return ((float) Math.Sin(radians), (float) Math.Cos(radians));
    }
  }
}
