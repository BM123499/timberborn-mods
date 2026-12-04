namespace BeaverBreeze.Core {
  /// <summary>Tests on building footprints (inclusive tile bounds on the map). Pure data, no Unity deps.</summary>
  public static class Footprints {

    /// <summary>
    /// Whether two footprints touch along a side: next to each other in x or y, with their ranges on the
    /// other axis overlapping. Touching only at a corner, overlapping or with a gap does not count.
    /// </summary>
    public static bool ShareSide(int aMinX, int aMinY, int aMaxX, int aMaxY,
                                 int bMinX, int bMinY, int bMaxX, int bMaxY) {
      var overlapX = aMinX <= bMaxX && bMinX <= aMaxX;
      var overlapY = aMinY <= bMaxY && bMinY <= aMaxY;
      var nextInX = aMaxX + 1 == bMinX || bMaxX + 1 == aMinX;
      var nextInY = aMaxY + 1 == bMinY || bMaxY + 1 == aMinY;
      return nextInX && overlapY || nextInY && overlapX;
    }
  }
}
