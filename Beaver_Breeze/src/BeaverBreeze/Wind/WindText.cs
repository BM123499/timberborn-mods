using BeaverBreeze.Core;
using Timberborn.Localization;
using UnityEngine;

namespace BeaverBreeze.Wind {
  /// <summary>
  /// Wind texts for panels and tooltips: speed in m/s and where the wind comes from (WindUnits), e.g.
  /// "7.2 m/s SW" (a south-west wind), or "Calm".
  /// </summary>
  internal static class WindText {

    private const string LocKey = "BeaverBreeze.Wind.";
    private static readonly string[] DefaultCompass = { "N", "NE", "E", "SE", "S", "SW", "W", "NW" };
    private static string[] _compass;
    private static ILoc _compassLoc;

    /// <summary>"7.2 m/s" for a strength on the game's scale (1 = strongest weather).</summary>
    public static string Speed(ILoc loc, float strength) => MetersPerSecond(loc, WindUnits.ToMetersPerSecond(strength));

    /// <summary>"7.2 m/s"; format "0.#" for tooltips ("12 m/s", "13.7 m/s").</summary>
    public static string MetersPerSecond(ILoc loc, float metersPerSecond, string format = "0.0") =>
        loc.T(LocKey + "Speed", metersPerSecond.ToString(format));

    /// <summary>
    /// "7.2 m/s SW" (where it comes from) for a strength and the game's WindDirection (where it blows to); "Calm" in still air;
    /// just the speed when the direction is unknown.
    /// </summary>
    public static string SpeedFrom(ILoc loc, float strength, Vector2? windDirection) {
      if (WindUnits.ToMetersPerSecond(strength) < WindUnits.CalmBelow) {
        return loc.T(LocKey + "Calm");
      }
      var speed = Speed(loc, strength);
      var from = Compass(loc, windDirection);
      return from == null ? speed : loc.T(LocKey + "SpeedFrom", speed, from);
    }

    /// <summary>Compass point the wind comes from, for the game's WindDirection (null if unknown or zero).</summary>
    private static string Compass(ILoc loc, Vector2? windDirection) {
      if (!windDirection.HasValue || windDirection.Value.sqrMagnitude < 1e-8f) {
        return null;
      }
      // WindDirection to the map grid, as the air flow and the overlay (WindUnits turns it into a compass point).
      var flow = WindFieldService.DirectionToFlow;
      var d = windDirection.Value;
      return CompassNames(loc)[WindUnits.CompassFrom(d.x * flow.x, d.y * flow.y)];
    }

    private static string[] CompassNames(ILoc loc) {
      if (_compass == null || !ReferenceEquals(_compassLoc, loc)) {
        var names = loc.T(LocKey + "Compass").Split(',');
        _compass = names.Length == 8 ? names : DefaultCompass;
        _compassLoc = loc;
      }
      return _compass;
    }
  }
}
