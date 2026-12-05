namespace BeaverBreeze.Core {
  /// <summary>
  /// Smog as players read it: a concentration in µg/m³, like the fine-dust (PM2.5) readings of real air-quality
  /// reports. The simulation keeps 0..1 (1 = the thickest smog, right at a source), shown as 0..500 µg/m³, the top of
  /// the real scale ("hazardous"). The default harmful level, 0.15, reads 75 µg/m³ ("unhealthy").
  /// </summary>
  public static class SmogUnits {

    /// <summary>µg/m³ of the thickest smog (simulation level 1).</summary>
    public const float MicrogramsAtFull = 500f;

    public static float ToMicrograms(float level) => level * MicrogramsAtFull;

    public static float ToLevel(float micrograms) => micrograms / MicrogramsAtFull;
  }
}
