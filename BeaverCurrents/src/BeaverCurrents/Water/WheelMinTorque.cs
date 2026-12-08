using System;
using Timberborn.BaseComponentSystem;
using Timberborn.DuplicationSystem;
using Timberborn.Persistence;
using Timberborn.WorldPersistence;

namespace BeaverCurrents.Water {
  /// <summary>
  /// Added to every water wheel: its own "Minimum torque", set in its panel (<see cref="WheelMinTorqueFragment"/>),
  /// saved with it and copied with its settings. With "Follow demand" on, the wheel takes at least this share of
  /// what its water gives, used or not (at the same water, torque goes with power). The "Minimum output" setting
  /// still applies when it is higher.
  /// </summary>
  internal class WheelMinTorque : BaseComponent, IPersistentEntity, IDuplicable<WheelMinTorque> {

    public const int MaxPercent = 100;
    public const int StepPercent = 5;

    private static readonly ComponentKey Key = new("BeaverCurrents.WheelMinTorque");
    private static readonly PropertyKey<int> PercentKey = new("Percent");

    /// <summary>The least share of its torque the wheel takes, in % (0..100).</summary>
    public int Percent { get; private set; }

    public float Share => Percent / 100f;

    public void SetPercent(int value) => Percent = Clamp(value);

    public void Save(IEntitySaver entitySaver) {
      entitySaver.GetComponent(Key).Set(PercentKey, Percent);
    }

    public void Load(IEntityLoader entityLoader) {
      if (entityLoader.TryGetComponent(Key, out var loader) && loader.Has(PercentKey)) {
        Percent = Clamp(loader.Get(PercentKey));
      }
    }

    public void DuplicateFrom(WheelMinTorque source) => Percent = source.Percent;

    private static int Clamp(int value) {
      var stepped = (int) Math.Round(value / (double) StepPercent) * StepPercent;
      return Math.Max(0, Math.Min(MaxPercent, stepped));
    }
  }
}
