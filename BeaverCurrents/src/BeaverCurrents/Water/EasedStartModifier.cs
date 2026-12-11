using BeaverCurrents.Core;
using BeaverCurrents.Settings;
using Timberborn.BaseComponentSystem;
using Timberborn.EntitySystem;
using Timberborn.GameWaterSourceSystem;
using Timberborn.TimeSystem;
using Timberborn.WaterSourceSystem;

namespace BeaverCurrents.Water {
  /// <summary>
  /// "Ease water at the start" on one of the map's water sources (clean or badwater): one more of the game's strength
  /// modifiers, which the source multiplies into its strength every tick (as drought does), so the map's own strength
  /// is never changed and nothing needs saving. Drilled underground sources are left alone: a colony that drills can
  /// already build.
  /// </summary>
  internal class EasedStartModifier : BaseComponent, IAwakableComponent, IInitializableEntity, IDeletableEntity,
                                      IWaterStrengthModifier {

    private readonly CurrentsSettings _settings;
    private readonly IDayNightCycle _dayNightCycle;
    private WaterSource _waterSource;
    private bool _added;

    public EasedStartModifier(CurrentsSettings settings, IDayNightCycle dayNightCycle) {
      _settings = settings;
      _dayNightCycle = dayNightCycle;
    }

    public void Awake() {
      _waterSource = GetComponent<WaterSource>();
    }

    public void InitializeEntity() {
      if (_waterSource && !GetComponent<UndergroundWaterSource>()) {
        _waterSource.AddWaterStrengthModifier(this);
        _added = true;
      }
    }

    public void DeleteEntity() {
      if (_added) {
        _waterSource.RemoveWaterStrengthModifier(this);
        _added = false;
      }
    }

    public float GetStrengthModifier() =>
        _settings.EasedStartOn
            ? EasedStart.Multiplier(_dayNightCycle.PartialDayNumber, _settings.EasedStartShare, _settings.EasedStartFullDay)
            : 1f;
  }
}
