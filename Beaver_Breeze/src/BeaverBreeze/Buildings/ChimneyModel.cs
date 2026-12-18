using Timberborn.BaseComponentSystem;
using UnityEngine;

namespace BeaverBreeze.Buildings {
  /// <summary>Where the Tall Chimney's mouth is, on its model (tools/make_building_models.py).</summary>
  internal class ChimneyModel : BaseComponent, IAwakableComponent {

    // Middle of the mouth, in the model's own space.
    private static readonly Vector3 Mouth = new(0.5f, 6.02f, 0.5f);

    private Transform _model;

    /// <summary>World point at the middle of the chimney's mouth (null if the model wasn't found).</summary>
    public Vector3? TopPoint {
      get {
        if (!_model) {
          _model = ModelParts.Find(GameObject.transform, "#Finished");
        }
        if (!_model) {
          return null;
        }
        return _model.TransformPoint(Mouth);
      }
    }

    public void Awake() {
    }
  }
}
