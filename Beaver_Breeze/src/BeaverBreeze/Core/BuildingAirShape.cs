using System;
using System.Collections.Generic;

namespace BeaverBreeze.Core {
  /// <summary>
  /// How much a building's 3D model blocks the air in each of its tiles, from the model's triangles. Pure data,
  /// no Unity deps.
  ///
  /// For every tile the triangles are clipped to the tile's cube and projected onto its faces along each axis;
  /// an 8x8 grid of points per face records what is covered (Coverage). A tile is then (Classify):
  ///   solid  when the model covers SolidFrom or more of its cross-section across the wind (either horizontal
  ///          axis), or when it is closed in (walls around, a roof above: a house's inside);
  ///   porous with that covered fraction as its drag (posts, lattices, open sheds), when it covers at least OpenBelow;
  ///   open   otherwise (floors, roofs and decks that only cover a tile from above let the wind through).
  /// Goods storage (piles, warehouses) is measured as if half full (TypicalGoodsFill): its model is empty, and
  /// following the real stock would recompute the wind every few seconds.
  /// Coordinates are grid tiles: x, y horizontal, z up; tile (x, y, z) spans [x, x+1] x [y, y+1] x [z, z+1].
  /// </summary>
  public static class BuildingAirShape {

    /// <summary>Points per tile side on each face (8 x 8 = one 64-bit mask per face).</summary>
    public const int Samples = 8;

    /// <summary>A tile whose model covers at least this much across the wind is solid.</summary>
    public const float SolidFrom = 0.7f;

    /// <summary>Below this the tile is free air.</summary>
    public const float OpenBelow = 0.1f;

    /// <summary>Classify result for a solid tile; 0 = open; anything between = drag x 255.</summary>
    public const byte Solid = 255;

    /// <summary>Share of a goods storage's height its goods are taken to fill (stacked from the floor).</summary>
    public const float TypicalGoodsFill = 0.5f;

    /// <summary>
    /// Piles and warehouses (template name before the faction suffix ends with Pile or Warehouse). Tanks are not:
    /// their liquid sits inside a shell that already shapes the air.
    /// </summary>
    public static bool IsGoodsStorage(string templateName) {
      if (string.IsNullOrEmpty(templateName)) {
        return false;
      }
      var dot = templateName.IndexOf('.');
      var name = dot >= 0 ? templateName.Substring(0, dot) : templateName;
      return name.EndsWith("Pile", StringComparison.Ordinal) || name.EndsWith("Warehouse", StringComparison.Ordinal);
    }

    /// <summary>
    /// Model parts left out of the air shape: ones that move far during play, so where they sit when the shape is
    /// measured says nothing (the gravity battery's weight and its rope travel the whole tower with the charge).
    /// Not every "#" part: floodgates' gates, domes and pump bodies are "#" parts too and do block the air.
    /// </summary>
    public static bool IsMovingPart(string partName) =>
        partName != null && (partName.StartsWith("#Weight", StringComparison.Ordinal)
                             || partName.StartsWith("#Rope", StringComparison.Ordinal));

    /// <summary>
    /// Adds goods stacked from the lowest level up to `fill` of the tiles' height: a tile whose side the goods
    /// cover by f keeps 1 - (1 - covered) x (1 - f) open across the wind.
    /// </summary>
    public static void AddGoods(IReadOnlyList<(int x, int y, int z)> tiles, TileCoverage[] coverage, float fill) {
      if (fill <= 0f || tiles.Count == 0) {
        return;
      }
      int z0 = int.MaxValue, z1 = int.MinValue;
      foreach (var t in tiles) {
        z0 = Math.Min(z0, t.z);
        z1 = Math.Max(z1, t.z);
      }
      var height = fill * (z1 - z0 + 1);
      for (var i = 0; i < tiles.Count; i++) {
        var f = Math.Max(0f, Math.Min(1f, height - (tiles[i].z - z0)));
        if (f <= 0f) {
          continue;
        }
        ref var c = ref coverage[i];
        c.X = 1f - (1f - c.X) * (1f - f);
        c.Y = 1f - (1f - c.Y) * (1f - f);
        if (f >= 1f) {
          c.Z = 1f;  // a full tile of goods closes the way up and down too
        }
      }
    }

    /// <summary>Covered fraction of a tile's cross-section seen along x, along y and from above (z).</summary>
    public struct TileCoverage {
      public float X, Y, Z;
      public float Across => X > Y ? X : Y;
    }

    /// <param name="positions">x, y, z per vertex, in grid tiles (z up).</param>
    /// <param name="triangles">Vertex indices, three per triangle.</param>
    /// <param name="tiles">The tiles to measure (the building's blocks).</param>
    public static TileCoverage[] Coverage(float[] positions, int[] triangles, IReadOnlyList<(int x, int y, int z)> tiles) {
      var index = new Dictionary<(int, int, int), int>(tiles.Count);
      for (var i = 0; i < tiles.Count; i++) {
        index[tiles[i]] = i;
      }
      var masks = new ulong[tiles.Count * 3];
      var polygon = new List<double[]>(12);
      var scratch = new List<double[]>(12);
      for (var t = 0; t + 2 < triangles.Length; t += 3) {
        double[] a = Vertex(positions, triangles[t]), b = Vertex(positions, triangles[t + 1]),
                 c = Vertex(positions, triangles[t + 2]);
        int x0 = Lo(a[0], b[0], c[0]), x1 = Hi(a[0], b[0], c[0]);
        int y0 = Lo(a[1], b[1], c[1]), y1 = Hi(a[1], b[1], c[1]);
        int z0 = Lo(a[2], b[2], c[2]), z1 = Hi(a[2], b[2], c[2]);
        for (var z = z0; z <= z1; z++) {
          for (var y = y0; y <= y1; y++) {
            for (var x = x0; x <= x1; x++) {
              if (!index.TryGetValue((x, y, z), out var tile)) {
                continue;
              }
              polygon.Clear();
              polygon.Add(new[] { a[0] - x, a[1] - y, a[2] - z });
              polygon.Add(new[] { b[0] - x, b[1] - y, b[2] - z });
              polygon.Add(new[] { c[0] - x, c[1] - y, c[2] - z });
              if (!ClipToUnitCube(polygon, scratch)) {
                continue;
              }
              masks[tile * 3] |= Project(polygon, 1, 2);      // seen along x: (y, z)
              masks[tile * 3 + 1] |= Project(polygon, 0, 2);  // seen along y: (x, z)
              masks[tile * 3 + 2] |= Project(polygon, 0, 1);  // seen from above: (x, y)
            }
          }
        }
      }
      var result = new TileCoverage[tiles.Count];
      const float cells = Samples * Samples;
      for (var i = 0; i < tiles.Count; i++) {
        result[i] = new TileCoverage {
            X = PopCount(masks[i * 3]) / cells, Y = PopCount(masks[i * 3 + 1]) / cells,
            Z = PopCount(masks[i * 3 + 2]) / cells,
        };
      }
      return result;
    }

    /// <summary>
    /// Per tile: Solid, 0 (open) or the drag x 255. Open and porous tiles that the outside air cannot reach
    /// (sideways from a tile next to the outside, or down through tiles not covered from above) are solid:
    /// the inside of a closed building.
    /// </summary>
    public static byte[] Classify(IReadOnlyList<(int x, int y, int z)> tiles, TileCoverage[] coverage) {
      var n = tiles.Count;
      var values = new byte[n];
      var index = new Dictionary<(int, int, int), int>(n);
      for (var i = 0; i < n; i++) {
        index[tiles[i]] = i;
        var across = coverage[i].Across;
        values[i] = across >= SolidFrom ? Solid
            : across < OpenBelow ? (byte) 0
            : (byte) Math.Max(1, Math.Min(254, (int) Math.Round(across * 255f)));
      }
      // Flood from the outside through non-solid tiles.
      var reached = new bool[n];
      var queue = new Queue<int>();
      for (var i = 0; i < n; i++) {
        if (values[i] == Solid) {
          continue;
        }
        var (x, y, z) = tiles[i];
        var fromSide = !index.ContainsKey((x - 1, y, z)) || !index.ContainsKey((x + 1, y, z))
                       || !index.ContainsKey((x, y - 1, z)) || !index.ContainsKey((x, y + 1, z));
        var fromAbove = !index.ContainsKey((x, y, z + 1)) && coverage[i].Z < SolidFrom;
        if (fromSide || fromAbove) {
          reached[i] = true;
          queue.Enqueue(i);
        }
      }
      while (queue.Count > 0) {
        var i = queue.Dequeue();
        var (x, y, z) = tiles[i];
        Visit(x - 1, y, z, true);
        Visit(x + 1, y, z, true);
        Visit(x, y - 1, z, true);
        Visit(x, y + 1, z, true);
        Visit(x, y, z - 1, false);
        Visit(x, y, z + 1, false);

        void Visit(int vx, int vy, int vz, bool sideways) {
          if (!index.TryGetValue((vx, vy, vz), out var j) || reached[j] || values[j] == Solid) {
            return;
          }
          // Up or down only where neither tile is covered from above (a floor or roof closes the way).
          if (!sideways && (coverage[i].Z >= SolidFrom || coverage[j].Z >= SolidFrom)) {
            return;
          }
          reached[j] = true;
          queue.Enqueue(j);
        }
      }
      for (var i = 0; i < n; i++) {
        if (!reached[i]) {
          values[i] = Solid;
        }
      }
      return values;
    }

    // ---- Geometry ----------------------------------------------------------------------------------------

    private static double[] Vertex(float[] p, int i) => new double[] { p[i * 3], p[i * 3 + 1], p[i * 3 + 2] };

    // Tiles a range touches, edges included: a wall lying on a tile edge (a building's outer face) counts for the
    // tiles on both sides of it.
    private static int Lo(double a, double b, double c) => (int) Math.Floor(Math.Min(a, Math.Min(b, c)) - Eps);

    private static int Hi(double a, double b, double c) => (int) Math.Floor(Math.Max(a, Math.Max(b, c)) + Eps);

    /// <summary>Sutherland-Hodgman against the six planes of [0, 1]^3; false if nothing is left.</summary>
    private static bool ClipToUnitCube(List<double[]> polygon, List<double[]> scratch) {
      for (var axis = 0; axis < 3; axis++) {
        if (!ClipPlane(polygon, scratch, axis, 0.0, true) || !ClipPlane(polygon, scratch, axis, 1.0, false)) {
          return false;
        }
      }
      return polygon.Count >= 3;
    }

    private const double Eps = 1e-6;

    private static bool ClipPlane(List<double[]> polygon, List<double[]> scratch, int axis, double bound, bool keepAbove) {
      scratch.Clear();
      for (var i = 0; i < polygon.Count; i++) {
        var p = polygon[i];
        var q = polygon[(i + 1) % polygon.Count];
        var pIn = keepAbove ? p[axis] >= bound - Eps : p[axis] <= bound + Eps;
        var qIn = keepAbove ? q[axis] >= bound - Eps : q[axis] <= bound + Eps;
        if (pIn) {
          scratch.Add(p);
        }
        if (pIn != qIn) {
          var t = (bound - p[axis]) / (q[axis] - p[axis]);
          scratch.Add(new[] { p[0] + (q[0] - p[0]) * t, p[1] + (q[1] - p[1]) * t, p[2] + (q[2] - p[2]) * t });
        }
      }
      polygon.Clear();
      polygon.AddRange(scratch);
      return polygon.Count >= 3;
    }

    /// <summary>Sample points (u, v) of the unit face inside the convex polygon projected onto axes u, v.</summary>
    private static ulong Project(List<double[]> polygon, int u, int v) {
      // Signed area: a polygon seen edge-on covers nothing.
      var area = 0.0;
      for (var i = 0; i < polygon.Count; i++) {
        var p = polygon[i];
        var q = polygon[(i + 1) % polygon.Count];
        area += p[u] * q[v] - q[u] * p[v];
      }
      if (Math.Abs(area) < 1e-9) {
        return 0;
      }
      var sign = area > 0 ? 1.0 : -1.0;
      double minU = 1, maxU = 0, minV = 1, maxV = 0;
      foreach (var p in polygon) {
        minU = Math.Min(minU, p[u]);
        maxU = Math.Max(maxU, p[u]);
        minV = Math.Min(minV, p[v]);
        maxV = Math.Max(maxV, p[v]);
      }
      ulong mask = 0;
      for (var j = 0; j < Samples; j++) {
        var sv = (j + 0.5) / Samples;
        if (sv < minV || sv > maxV) {
          continue;
        }
        for (var i = 0; i < Samples; i++) {
          var su = (i + 0.5) / Samples;
          if (su < minU || su > maxU) {
            continue;
          }
          var inside = true;
          for (var k = 0; k < polygon.Count && inside; k++) {
            var p = polygon[k];
            var q = polygon[(k + 1) % polygon.Count];
            var cross = (q[u] - p[u]) * (sv - p[v]) - (q[v] - p[v]) * (su - p[u]);
            inside = cross * sign >= -1e-12;
          }
          if (inside) {
            mask |= 1UL << (j * Samples + i);
          }
        }
      }
      return mask;
    }

    private static int PopCount(ulong x) {
      var count = 0;
      while (x != 0) {
        x &= x - 1;
        count++;
      }
      return count;
    }
  }
}
