using BeaverBreeze.Core;
using Timberborn.Localization;

namespace BeaverBreeze.Wind {
  /// <summary>Smog texts for panels and tooltips, in µg/m³ (SmogUnits), e.g. "75 µg/m³".</summary>
  internal static class SmogText {

    private const string LocKey = "BeaverBreeze.Smog.Level";

    /// <summary>"75 µg/m³" for a simulation level (0..1).</summary>
    public static string Level(ILoc loc, float level) =>
        loc.T(LocKey, SmogUnits.ToMicrograms(level).ToString("0"));
  }
}
