using UnityEngine;

namespace BeaverBreeze.Overlay {
  /// <summary>The overlay's colour ramps (wind, pressure, smog) and arrow scale. Pure math: safe on workers.</summary>
  internal static class OverlayColors {

    /// <summary>Speed (average-wind units) drawn as the top colour and full arrow length: about a 100% wind.</summary>
    public const float MaxRelative = 3.4f;

    private const float WindAlpha = 0.6f;
    private static readonly Color Calm = new(0.05f, 0.10f, 0.45f);
    private static readonly Color Medium = new(0.00f, 0.65f, 0.65f);
    private static readonly Color Strong = new(1.00f, 0.90f, 0.10f);
    private static readonly Color Extreme = new(0.85f, 0.15f, 0.55f);

    // Pressure (relative to the open sky and map edges, average-wind units). At the average wind on BreezeLab
    // |p| is ~0.01-0.04 typically, 0.1-0.5 near terrain (p90), 1-2 at windward walls (p99), max ~3
    // (PressureScaleReport). Square-root scale so the common range shows.
    private const float PressureFullScale = 2f;
    private static readonly Color PressureNeutral = new(0.85f, 0.85f, 0.85f);
    private static readonly Color PressureHigh = new(0.90f, 0.25f, 0.15f);
    private static readonly Color PressureLow = new(0.20f, 0.45f, 0.95f);

    // Smog on a log scale (it spans orders of magnitude: a thin factory plume is ~0.01-0.05, over badwater it is
    // ~0.5-1): pale yellow = thin, orange = medium, deep purple = dense.
    private const float SmogVisibleMin = 0.005f;
    private static readonly Color SmogThin = new(1.00f, 0.92f, 0.45f);
    private static readonly Color SmogMedium = new(0.95f, 0.45f, 0.10f);
    private static readonly Color SmogDense = new(0.50f, 0.05f, 0.40f);
    private static readonly float SmogLogRange = Mathf.Log(1f / SmogVisibleMin);

    private static readonly Color32 Clear = new(0, 0, 0, 0);

    /// <summary>
    /// Wind as a multiple of the average wind: 0 = calm (dark blue), 1 = average (teal), 1.6 = strong (yellow),
    /// >= 3.4 = about a 100% wind (magenta).
    /// </summary>
    public static Color32 Wind(float relative) {
      var c = relative < 1f ? Color.Lerp(Calm, Medium, Mathf.Clamp01(relative))
          : relative < 1.6f ? Color.Lerp(Medium, Strong, (relative - 1f) / 0.6f)
          : Color.Lerp(Strong, Extreme, Mathf.Clamp01((relative - 1.6f) / (MaxRelative - 1.6f)));
      c.a = WindAlpha;
      return c;
    }

    /// <summary>Arrow length / width factor: square root, so average-wind arrows stay about half length.</summary>
    public static float ArrowScale(float relative) =>
        Mathf.Clamp(Mathf.Sqrt(Mathf.Max(0f, relative) / MaxRelative), 0.25f, 1f);

    /// <summary>Red = pushed together, blue = suction; clear near the open sky's pressure.</summary>
    public static Color32 Pressure(float pressure, float maxAlpha) {
      var t = Mathf.Sqrt(Mathf.Clamp01(Mathf.Abs(pressure) / PressureFullScale));
      if (!(t >= 0.1f)) {  // |p| < 0.02, or NaN
        return Clear;
      }
      var c = Color.Lerp(PressureNeutral, pressure > 0f ? PressureHigh : PressureLow, Mathf.Clamp01(t * 1.5f));
      c.a = Mathf.Lerp(0.3f, 1f, t) * maxAlpha;
      return c;
    }

    public static Color32 Smog(float concentration, float maxAlpha) {
      if (concentration < SmogVisibleMin) {
        return Clear;
      }
      var t = Mathf.Clamp01(Mathf.Log(concentration / SmogVisibleMin) / SmogLogRange);  // 0.005 -> 0, 0.07 -> 0.5, 1 -> 1
      var c = t < 0.5f ? Color.Lerp(SmogThin, SmogMedium, t * 2f) : Color.Lerp(SmogMedium, SmogDense, (t - 0.5f) * 2f);
      c.a = Mathf.Lerp(0.35f, 1f, t) * maxAlpha;
      return c;
    }
  }
}
