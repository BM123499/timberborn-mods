using Timberborn.BaseComponentSystem;
using Timberborn.BlockSystem;
using Timberborn.Coordinates;
using Timberborn.Persistence;
using Timberborn.WorldPersistence;
using UnityEngine;

namespace BeaverBreeze.Buildings {
  /// <summary>
  /// The angle a fan blows at, turned from its front: -MaxAngle..+MaxAngle degrees (a full turn), positive = to
  /// the fan's left (counter-clockwise seen from above); 180 blows out of its back. Saved with the building; set
  /// from its panel.
  /// </summary>
  public class FanAngle : BaseComponent, IAwakableComponent, IPersistentEntity {

    public const int MaxAngle = 180;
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

    /// <summary>
    /// The side the jet leaves by: the building's front while the direction is within 45 degrees of it, else
    /// the side nearest to the direction (the air flow's jets lean at most 45 degrees off their side's normal).
    /// </summary>
    public static Vector3Int OutletSide(Vector3Int front, Vector2 direction) {
      var f = new Vector2(front.x, front.y);
      if (Vector2.Dot(direction.normalized, f) >= 0.7071f - 1e-3f) {
        return front;
      }
      return Mathf.Abs(direction.x) >= Mathf.Abs(direction.y)
          ? new Vector3Int(direction.x > 0f ? 1 : -1, 0, 0)
          : new Vector3Int(0, direction.y > 0f ? 1 : -1, 0);
    }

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
