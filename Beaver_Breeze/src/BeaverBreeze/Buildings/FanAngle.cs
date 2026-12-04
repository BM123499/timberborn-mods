using Timberborn.BaseComponentSystem;
using Timberborn.BlockSystem;
using Timberborn.Coordinates;
using Timberborn.Persistence;
using Timberborn.WorldPersistence;
using UnityEngine;

namespace BeaverBreeze.Buildings {
  /// <summary>
  /// The angle a fan blows at, turned from its front: -MaxAngle..+MaxAngle degrees, positive = to the
  /// fan's left (counter-clockwise seen from above). With the 4 building rotations this covers every
  /// direction. Saved with the building; set from its panel.
  /// </summary>
  public class FanAngle : BaseComponent, IAwakableComponent, IPersistentEntity {

    public const int MaxAngle = 45;
    public const int Step = 5;

    private static readonly ComponentKey FanAngleKey = new("BeaverBreeze.FanAngle");
    private static readonly PropertyKey<int> AngleKey = new("Angle");

    private BlockObject _blockObject;

    /// <summary>Degrees from the front, positive = counter-clockwise (toward the fan's left).</summary>
    public int Angle { get; private set; }

    public void Awake() {
      _blockObject = GetComponent<BlockObject>();
    }

    public void SetAngle(float degrees) {
      Angle = Mathf.Clamp(Mathf.RoundToInt(degrees / Step) * Step, -MaxAngle, MaxAngle);
    }

    /// <summary>Horizontal unit direction the fan blows toward, in grid space (x, y).</summary>
    public Vector2 Direction => DirectionOf(_blockObject, Angle);

    /// <summary>The building's front (grid space), turned by degrees counter-clockwise.</summary>
    public static Vector2 DirectionOf(BlockObject blockObject, float degrees) {
      var front = blockObject.TransformDirection(Direction2D.Down).ToOffset();
      var r = degrees * Mathf.Deg2Rad;
      float c = Mathf.Cos(r), s = Mathf.Sin(r);
      return new Vector2(front.x * c - front.y * s, front.x * s + front.y * c);
    }

    public void Save(IEntitySaver entitySaver) {
      entitySaver.GetComponent(FanAngleKey).Set(AngleKey, Angle);
    }

    public void Load(IEntityLoader entityLoader) {
      if (entityLoader.TryGetComponent(FanAngleKey, out var loader) && loader.Has(AngleKey)) {
        SetAngle(loader.Get(AngleKey));
      }
    }

  }
}
