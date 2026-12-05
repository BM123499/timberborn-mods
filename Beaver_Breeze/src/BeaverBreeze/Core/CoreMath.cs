namespace BeaverBreeze.Core {
  /// <summary>Small math helpers for the simulation code (Unity's Mathf isn't available in Core).</summary>
  internal static class CoreMath {

    public static float Clamp(float v, float min, float max) => v < min ? min : v > max ? max : v;

    public static int Clamp(int v, int min, int max) => v < min ? min : v > max ? max : v;

    public static float Clamp01(float v) => v < 0f ? 0f : v > 1f ? 1f : v;

    /// <summary>
    /// Trilinear sample of a 3D array at fractional index coordinates (a, b, c), element (i, j, k) at
    /// i + na * (j + nb * k). Coordinates are clamped to the array, so edge values extend outward.
    /// </summary>
    public static float Trilinear(float[] values, float a, float b, float c, int na, int nb, int nc) {
      a = Clamp(a, 0f, na - 1);
      b = Clamp(b, 0f, nb - 1);
      c = Clamp(c, 0f, nc - 1);
      int a0 = (int) a, b0 = (int) b, c0 = (int) c;
      // The upper corner, or the same one on the last index (also covers a dimension of 1).
      var da = a0 < na - 1 ? 1 : 0;
      var db = b0 < nb - 1 ? na : 0;
      var dc = c0 < nc - 1 ? na * nb : 0;
      float ta = a - a0, tb = b - b0, tc = c - c0;
      var i = a0 + na * (b0 + nb * c0);
      var j = i + dc;
      var x00 = values[i] + ta * (values[i + da] - values[i]);
      var x10 = values[i + db] + ta * (values[i + db + da] - values[i + db]);
      var x01 = values[j] + ta * (values[j + da] - values[j]);
      var x11 = values[j + db] + ta * (values[j + db + da] - values[j + db]);
      var y0 = x00 + tb * (x10 - x00);
      var y1 = x01 + tb * (x11 - x01);
      return y0 + tc * (y1 - y0);
    }
  }
}
