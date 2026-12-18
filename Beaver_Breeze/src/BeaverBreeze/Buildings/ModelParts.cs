using UnityEngine;

namespace BeaverBreeze.Buildings {
  /// <summary>Finds the named parts of a building's model.</summary>
  internal static class ModelParts {

    public static Transform Find(Transform root, string name) {
      foreach (var t in root.GetComponentsInChildren<Transform>(true)) {
        if (t.name == name) {
          return t;
        }
      }
      return null;
    }
  }
}
