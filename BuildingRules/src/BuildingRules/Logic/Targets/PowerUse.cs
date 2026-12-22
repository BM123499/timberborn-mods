using Timberborn.BaseComponentSystem;
using Timberborn.MechanicalSystem;
using Timberborn.TickSystem;
using Timberborn.Workshops;
using UnityEngine;

namespace BuildingRules.Logic {

  /// <summary>
  /// A powered workshop's power use, set by its logic: the workshop draws only <see cref="Percent"/> of its power and
  /// works at most that much as fast (on top of its network's own shortage), so throttling a workshop is fair.
  /// The game's <c>WorkplacePowerConsumptionSwitch</c> sets the draw to all or nothing every tick (nothing while no
  /// worker works); this ticks after it (<see cref="ILateTickable"/>: after the entity's other tickables) and lowers
  /// a draw that isn't nothing. Not saved: the logic sets it again on its first run after a load.
  /// </summary>
  public class PowerUse : TickableComponent, IAwakableComponent, ILateTickable, IManufactoryLimiter {
    public const int Full = 100;
    private MechanicalNode _node;

    /// <summary>A workshop that uses power (the action is offered only there).</summary>
    public bool Applies => GetComponent<MechanicalNodeSpec>() is { PowerInput: > 0 } && GetComponent<MechanicalBuilding>();

    /// <summary>0..100: share of the power drawn and of the speed.</summary>
    public int Percent { get; private set; } = Full;

    public void Awake() {
      _node = GetComponent<MechanicalNode>();
    }

    public void Set(int percent) {
      percent = Mathf.Clamp(percent, 0, Full);
      if (percent == Percent) {
        return;
      }
      Percent = percent;
      if (percent == Full && _node && _node.IsConsuming) {
        _node.SetInputMultiplier(1f);  // back to full now, not at the switch's next tick
      }
      Tick();
    }

    public override void Tick() {
      // The switch has just set the draw to all (a worker works) or nothing; lower "all".
      if (Percent < Full && _node && _node.IsConsumer && _node.IsConsuming) {
        _node.SetInputMultiplier(Percent / (float) Full);
      }
    }

    // The network's efficiency applies to what is drawn: drawing half, the workshop gets at most half.
    public float ProductionEfficiency() =>
        Percent >= Full ? 1f : Percent / (float) Full * (_node ? _node.PowerEfficiency : 1f);

    public float MaxProductionProgressChange(float expectedProductionProgressChange) => 1f;
  }
}
