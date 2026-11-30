namespace BeaverBreeze.Core.Lbm {
  /// <summary>D3Q19 lattice: rest, 6 axis and 12 edge-diagonal velocities.</summary>
  public static class D3Q19 {

    public const int Q = 19;

    public static readonly int[] Cx = { 0, 1, -1, 0, 0, 0, 0, 1, -1, 1, -1, 1, -1, 1, -1, 0, 0, 0, 0 };
    public static readonly int[] Cy = { 0, 0, 0, 1, -1, 0, 0, 1, -1, -1, 1, 0, 0, 0, 0, 1, -1, 1, -1 };
    public static readonly int[] Cz = { 0, 0, 0, 0, 0, 1, -1, 0, 0, 0, 0, 1, -1, -1, 1, 1, -1, -1, 1 };

    public static readonly float[] W = {
        1f / 3f,
        1f / 18f, 1f / 18f, 1f / 18f, 1f / 18f, 1f / 18f, 1f / 18f,
        1f / 36f, 1f / 36f, 1f / 36f, 1f / 36f, 1f / 36f, 1f / 36f,
        1f / 36f, 1f / 36f, 1f / 36f, 1f / 36f, 1f / 36f, 1f / 36f,
    };

    /// <summary>Index of the opposite velocity (for bounce-back).</summary>
    public static readonly int[] Opposite = BuildOpposite();

    private static int[] BuildOpposite() {
      var opposite = new int[Q];
      for (var i = 0; i < Q; i++) {
        for (var j = 0; j < Q; j++) {
          if (Cx[i] == -Cx[j] && Cy[i] == -Cy[j] && Cz[i] == -Cz[j]) {
            opposite[i] = j;
          }
        }
      }
      return opposite;
    }

    /// <summary>Equilibrium distribution for direction i.</summary>
    public static float Equilibrium(int i, float rho, float ux, float uy, float uz) {
      var cu = Cx[i] * ux + Cy[i] * uy + Cz[i] * uz;
      var uu = ux * ux + uy * uy + uz * uz;
      return W[i] * rho * (1f + 3f * cu + 4.5f * cu * cu - 1.5f * uu);
    }

  }
}
