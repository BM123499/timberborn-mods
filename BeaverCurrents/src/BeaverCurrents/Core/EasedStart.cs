namespace BeaverCurrents.Core {
  /// <summary>
  /// "Ease water at the start": the map's water sources start weaker and grow in a straight line to their full
  /// strength, so a colony can build before the rivers run at full force.
  /// </summary>
  public static class EasedStart {

    /// <summary>
    /// The sources' strength multiplier on game day <paramref name="day"/> (the game's PartialDayNumber: 1 at the
    /// start): <paramref name="start"/> (0..1) on day 1, 1 from <paramref name="fullDay"/> on;
    /// a <paramref name="fullDay"/> of infinity keeps <paramref name="start"/> for good.
    /// </summary>
    public static float Multiplier(float day, float start, float fullDay) {
      start = start < 0f ? 0f : start > 1f ? 1f : start;
      if (!(fullDay > 1f) || day >= fullDay) {
        return 1f;
      }
      if (float.IsPositiveInfinity(fullDay)) {
        return start;
      }
      var t = (day - 1f) / (fullDay - 1f);
      t = t < 0f ? 0f : t;
      return start + (1f - start) * t;
    }
  }
}
