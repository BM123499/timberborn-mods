namespace BeaverCurrents.Core {
  /// <summary>
  /// How strongly the game's flow answers a level difference at a face. Water under pressure (Overflow, in a full
  /// covered column) stands OverflowPressureFactor (8) m of level per m³ stored, so the game divides the pressurised
  /// part of a level difference by it (OutflowsUpdateTask.GetOutflow). A head loss we take out of a face's flow (bed
  /// friction, wheel drag) must be scaled the same way, or the level has to drop 8x the loss to keep the flow.
  /// </summary>
  public static class PressureShare {

    /// <summary>
    /// The game's push over the full level difference: 1 in open water, 1 / <paramref name="pressureFactor"/> when
    /// all of the difference is pressure, in between when the lower side still has room.
    /// </summary>
    public static float Of(int originFloor, int originCeiling, float originDepth, float originOverflow,
                           int targetFloor, int targetCeiling, float targetDepth, float targetOverflow,
                           float pressureFactor) {
      if (!(pressureFactor > 0f)) {
        return 1f;
      }
      var originSurface = originFloor + originDepth;
      var targetSurface = targetFloor + targetDepth;
      var originPressure = originOverflow * pressureFactor;
      var targetPressure = targetOverflow * pressureFactor;
      var difference = originSurface + originPressure - (targetSurface + targetPressure);
      float high, room, pressurised;
      if (difference > 0f) {
        high = originPressure;
        room = targetCeiling - targetSurface;
      } else if (difference < 0f) {
        difference = -difference;
        high = targetPressure;
        room = originCeiling - originSurface;
      } else {
        // Level: what a small difference would meet.
        return originOverflow > 0f && targetOverflow > 0f ? 1f / pressureFactor : 1f;
      }
      // The pressurised part: the higher side's own pressure, or what the lower side has no room for (a low roofed
      // tile, even with no pressure yet).
      pressurised = difference < high ? difference : high;
      if (difference - room > pressurised) {
        pressurised = difference - room;
      }
      if (!(pressurised > 0f)) {
        return 1f;
      }
      return 1f - pressurised / difference * (1f - 1f / pressureFactor);
    }
  }
}
