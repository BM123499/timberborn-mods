using System;
using System.Collections.Generic;
using BeaverBreeze.Core;
using UnityEngine;

namespace BeaverBreeze.Buildings {
  /// <summary>
  /// Cuts vanilla model meshes into the parts our buildings reuse. A mesh is split into its connected pieces
  /// (MeshPieces) and rebuilt with only the pieces that pass a test on their bounds. Bounds are taken in the
  /// space of a copy root (the model node the blueprint placed), so they are the vanilla model's own
  /// coordinates whatever the copy's scale. Cut meshes are shared by every building.
  /// </summary>
  internal static class ModelCutter {

    private static readonly Dictionary<(Mesh, string), Mesh> CutMeshes = new();

    public static Transform FindChild(Transform root, string name) {
      foreach (var t in root.GetComponentsInChildren<Transform>(true)) {
        if (t.name == name) {
          return t;
        }
      }
      return null;
    }

    /// <summary>The child of #Finished with this name (the blueprint's model node).</summary>
    public static Transform FindFinishedChild(GameObject building, string name) {
      foreach (var t in building.GetComponentsInChildren<Transform>(true)) {
        if (t.name == name && t.parent != null && t.parent.name == "#Finished") {
          return t;
        }
      }
      return null;
    }

    /// <summary>
    /// Replaces the mesh of the child named childName under copy with the pieces where keepPiece(bounds) is
    /// true. Bounds: min x, y, z, max x, y, z in the copy's space.
    /// </summary>
    public static Transform CutChild(Transform copy, string childName, string cutName,
                                     Func<float[], bool> keepPiece) {
      var node = FindChild(copy, childName);
      var filter = node != null ? node.GetComponent<MeshFilter>() : null;
      if (filter == null || filter.sharedMesh == null) {
        Debug.LogWarning($"[BeaverBreeze] Model cut: no mesh '{childName}' under {copy.name}");
        return null;
      }
      var source = filter.sharedMesh;
      if (!CutMeshes.TryGetValue((source, cutName), out var cut)) {
        cut = BuildCut(source, node, copy, cutName, keepPiece);
        CutMeshes[(source, cutName)] = cut;
      }
      if (cut != null) {
        filter.sharedMesh = cut;
      }
      return node;
    }

    private static Mesh BuildCut(Mesh source, Transform node, Transform copy, string cutName,
                                 Func<float[], bool> keepPiece) {
      if (!source.isReadable) {
        Debug.LogWarning($"[BeaverBreeze] Model cut: mesh '{source.name}' is not readable");
        return null;
      }
      var vertices = source.vertices;
      var positions = new float[vertices.Length * 3];
      for (var i = 0; i < vertices.Length; i++) {
        var p = copy.InverseTransformPoint(node.TransformPoint(vertices[i]));
        positions[3 * i] = p.x;
        positions[3 * i + 1] = p.y;
        positions[3 * i + 2] = p.z;
      }
      var all = new List<int>();
      var submeshTriangles = new int[source.subMeshCount][];
      for (var s = 0; s < source.subMeshCount; s++) {
        submeshTriangles[s] = source.GetTriangles(s);
        all.AddRange(submeshTriangles[s]);
      }
      var keep = new MeshPieces(positions, all.ToArray()).TrianglesWhere(keepPiece);
      var mesh = UnityEngine.Object.Instantiate(source);
      mesh.name = $"{source.name} ({cutName})";
      var triangle = 0;
      for (var s = 0; s < source.subMeshCount; s++) {
        var kept = new List<int>();
        var tris = submeshTriangles[s];
        for (var i = 0; i + 2 < tris.Length; i += 3, triangle++) {
          if (keep[triangle]) {
            kept.Add(tris[i]);
            kept.Add(tris[i + 1]);
            kept.Add(tris[i + 2]);
          }
        }
        mesh.SetTriangles(kept, s);
      }
      mesh.RecalculateBounds();
      return mesh;
    }
  }
}
