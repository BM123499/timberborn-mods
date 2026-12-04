using System;
using System.Collections.Generic;

namespace BeaverBreeze.Core {
  /// <summary>
  /// The connected pieces of a triangle mesh: triangles that share a vertex position (rounded to Weld) belong
  /// to the same piece. Used to cut vanilla models apart where one mesh holds several parts (the windmill's
  /// box, tower legs and platform are one mesh). Pure data, no Unity deps.
  /// </summary>
  public sealed class MeshPieces {

    public const float Weld = 1e-4f;

    /// <summary>Piece of each triangle (triangle i = indices 3i..3i+2).</summary>
    public int[] PieceOfTriangle { get; }

    /// <summary>Per piece: min x, y, z, max x, y, z of its vertices.</summary>
    public float[][] Bounds { get; }

    public int Count => Bounds.Length;

    /// <param name="positions">x, y, z per vertex.</param>
    /// <param name="triangles">Vertex indices, three per triangle.</param>
    public MeshPieces(float[] positions, int[] triangles) {
      var triangleCount = triangles.Length / 3;
      var parent = new int[triangleCount];
      for (var i = 0; i < triangleCount; i++) {
        parent[i] = i;
      }
      var firstAt = new Dictionary<(long, long, long), int>();
      for (var t = 0; t < triangleCount; t++) {
        for (var k = 0; k < 3; k++) {
          var v = triangles[3 * t + k];
          var key = (Key(positions[3 * v]), Key(positions[3 * v + 1]), Key(positions[3 * v + 2]));
          if (firstAt.TryGetValue(key, out var other)) {
            Union(parent, t, other);
          } else {
            firstAt[key] = t;
          }
        }
      }
      var pieceOfRoot = new Dictionary<int, int>();
      var bounds = new List<float[]>();
      PieceOfTriangle = new int[triangleCount];
      for (var t = 0; t < triangleCount; t++) {
        var root = Find(parent, t);
        if (!pieceOfRoot.TryGetValue(root, out var piece)) {
          piece = bounds.Count;
          pieceOfRoot[root] = piece;
          bounds.Add(new[] { float.MaxValue, float.MaxValue, float.MaxValue,
                             float.MinValue, float.MinValue, float.MinValue });
        }
        PieceOfTriangle[t] = piece;
        var b = bounds[piece];
        for (var k = 0; k < 3; k++) {
          var v = triangles[3 * t + k];
          for (var a = 0; a < 3; a++) {
            b[a] = Math.Min(b[a], positions[3 * v + a]);
            b[a + 3] = Math.Max(b[a + 3], positions[3 * v + a]);
          }
        }
      }
      Bounds = bounds.ToArray();
    }

    /// <summary>Whether each triangle's piece passes the test on the piece's bounds.</summary>
    public bool[] TrianglesWhere(Func<float[], bool> pieceTest) {
      var keepPiece = new bool[Count];
      for (var p = 0; p < Count; p++) {
        keepPiece[p] = pieceTest(Bounds[p]);
      }
      var keep = new bool[PieceOfTriangle.Length];
      for (var t = 0; t < keep.Length; t++) {
        keep[t] = keepPiece[PieceOfTriangle[t]];
      }
      return keep;
    }

    private static long Key(float value) => (long)Math.Round(value / Weld);

    private static int Find(int[] parent, int a) {
      while (parent[a] != a) {
        parent[a] = parent[parent[a]];
        a = parent[a];
      }
      return a;
    }

    private static void Union(int[] parent, int a, int b) {
      var ra = Find(parent, a);
      var rb = Find(parent, b);
      if (ra != rb) {
        parent[ra] = rb;
      }
    }
  }
}
