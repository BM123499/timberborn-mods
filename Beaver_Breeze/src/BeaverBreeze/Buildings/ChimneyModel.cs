using System.Collections.Generic;
using Timberborn.BaseComponentSystem;
using Timberborn.BlockSystem;
using Timberborn.Buildings;
using UnityEngine;

namespace BeaverBreeze.Buildings {
  /// <summary>
  /// The Tall Chimney's look: the Bakery's chimney (hood, round pipe and cap), stripped out of the Bakery
  /// model and stretched to the chimney's height by the blueprint. The Bakery is one mesh, so it is cut into
  /// its connected pieces (ModelCutter) and only the chimney piece is kept: the one piece above the roof
  /// (bottom above 1.2, top above 3.0) wider than 0.7, which leaves out the thin straps around the pipe.
  /// </summary>
  internal class ChimneyModel : BaseComponent, IAwakableComponent, IInitializablePreview, IFinishedStateListener {

    public const string StackName = "Stack";
    private const string BakeryName = "Bakery.Folktails";

    // Mouth of each cut mesh in its own space (shared by every chimney).
    private static readonly Dictionary<Mesh, Vector3> Mouths = new();

    private bool _cut;
    private Transform _chimney;
    private Vector3 _localMouth;

    /// <summary>World point at the middle of the chimney's mouth (null until the model is cut).</summary>
    public Vector3? TopPoint {
      get {
        Cut();
        if (!_chimney) {
          return null;
        }
        return _chimney.TransformPoint(_localMouth);
      }
    }

    public void Awake() {
      Cut();
    }

    public void InitializePreview() {
      Cut();
    }

    public void OnEnterFinishedState() {
      Cut();
    }

    public void OnExitFinishedState() {
    }

    private void Cut() {
      if (_cut) {
        return;
      }
      _cut = true;
      var stack = ModelCutter.FindFinishedChild(GameObject, StackName);
      if (stack == null) {
        Debug.LogWarning("[BeaverBreeze] Chimney model: Stack copy not found");
        return;
      }
      var kept = ModelCutter.CutChild(stack, BakeryName, "chimney",
                                      b => b[1] > 1.2f && b[4] > 3.0f && b[3] - b[0] > 0.7f);
      if (kept == null) {
        return;
      }
      var mesh = kept.GetComponent<MeshFilter>().sharedMesh;
      if (!Mouths.TryGetValue(mesh, out _localMouth)) {
        Mouths[mesh] = _localMouth = MouthOf(mesh);
      }
      _chimney = kept;
      foreach (var renderer in stack.GetComponentsInChildren<Renderer>(true)) {
        if (!kept.IsChildOf(renderer.transform)) {  // keep the chimney and anything holding it
          renderer.gameObject.SetActive(false);
        }
      }
    }

    /// <summary>
    /// Middle of the top of the triangles the cut mesh still draws. Not the mesh bounds: the cut keeps all
    /// of the Bakery's vertices, so the bounds still cover the whole building.
    /// </summary>
    private static Vector3 MouthOf(Mesh mesh) {
      var vertices = mesh.vertices;
      var min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
      var max = new Vector3(float.MinValue, float.MinValue, float.MinValue);
      for (var s = 0; s < mesh.subMeshCount; s++) {
        foreach (var i in mesh.GetTriangles(s)) {
          min = Vector3.Min(min, vertices[i]);
          max = Vector3.Max(max, vertices[i]);
        }
      }
      return min.x > max.x ? Vector3.zero : new Vector3((min.x + max.x) / 2f, max.y, (min.z + max.z) / 2f);
    }
  }
}
