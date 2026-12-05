using System.Collections.Generic;
using UnityEngine;

namespace BeaverBreeze.Visuals {
  /// <summary>
  /// Vertex, colour and triangle lists for a coloured mesh made of flat pieces (quads and arrows), reused between
  /// redraws. Plain lists of Unity structs, so it can be filled on a worker thread; ApplyTo runs on the main thread.
  /// </summary>
  internal sealed class MeshBuilder {

    public readonly List<Vector3> Vertices = new();
    public readonly List<Color32> Colors = new();
    public readonly List<int> Triangles = new();

    public void Clear() {
      Vertices.Clear();
      Colors.Clear();
      Triangles.Clear();
    }

    /// <summary>The rectangle center ± a ± b (a and b are half sides).</summary>
    public void AddQuad(Vector3 center, Vector3 a, Vector3 b, Color32 color) {
      var start = Vertices.Count;
      Add(center - a - b, color);
      Add(center + a - b, color);
      Add(center + a + b, color);
      Add(center - a + b, color);
      AddTriangle(start, start + 1, start + 2);
      AddTriangle(start, start + 2, start + 3);
    }

    /// <summary>
    /// A flat arrow from tail to tip: a shaft of half width |half| up to neck, then a head headWidth times wider.
    /// </summary>
    public void AddArrow(Vector3 tail, Vector3 neck, Vector3 tip, Vector3 half, float headWidth, Color32 color) {
      var head = half * headWidth;
      var start = Vertices.Count;
      Add(tail + half, color);
      Add(tail - half, color);
      Add(neck - half, color);
      Add(neck + half, color);
      Add(neck + head, color);
      Add(neck - head, color);
      Add(tip, color);
      AddTriangle(start, start + 1, start + 2);
      AddTriangle(start, start + 2, start + 3);
      AddTriangle(start + 4, start + 5, start + 6);
    }

    public void ApplyTo(Mesh mesh) {
      mesh.Clear();
      mesh.SetVertices(Vertices);
      mesh.SetColors(Colors);
      mesh.SetTriangles(Triangles, 0);
      mesh.RecalculateBounds();
    }

    private void Add(Vector3 vertex, Color32 color) {
      Vertices.Add(vertex);
      Colors.Add(color);
    }

    private void AddTriangle(int a, int b, int c) {
      Triangles.Add(a);
      Triangles.Add(b);
      Triangles.Add(c);
    }
  }
}
