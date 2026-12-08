using System.Collections.Generic;
using BeaverCurrents.Core;
using BeaverCurrents.Settings;
using Timberborn.MechanicalSystem;
using Timberborn.TickSystem;

namespace BeaverCurrents.Water {
  /// <summary>
  /// The share of their available power each power network's water wheels give (<see cref="WheelDemand"/>), worked
  /// out for a network the first time one of its wheels asks in a tick.
  /// </summary>
  internal class WheelDemandService : ITickableSingleton {

    private readonly Dictionary<MechanicalGraph, float> _shares = new();
    private readonly CurrentsSettings _settings;

    public WheelDemandService(CurrentsSettings settings) {
      _settings = settings;
    }

    public void Tick() => _shares.Clear();

    /// <summary>The share for a wheel's network; the minimum without one (nothing to give power to).</summary>
    public float ShareFor(MechanicalGraph graph) {
      if (graph == null) {
        return _settings.WheelMinOutput;
      }
      if (!_shares.TryGetValue(graph, out var share)) {
        share = Compute(graph, _settings.WheelMinOutput);
        _shares[graph] = share;
      }
      return share;
    }

    private static float Compute(MechanicalGraph graph, float minimum) {
      // The charger's own test: a battery takes power while its charge is below its capacity (both 0 if inactive).
      var charging = false;
      foreach (var battery in graph.Batteries) {
        if (battery.Actuals.BatteryCharge < battery.Actuals.BatteryCapacity) {
          charging = true;
          break;
        }
      }
      var available = 0f;
      var given = 0;
      foreach (var node in graph.Generators) {
        var wheel = node.GetComponent<WheelDragComponent>();
        if (wheel != null) {
          available += wheel.AvailableOutput;
          given += node.Actuals.PowerOutput;
        }
      }
      return WheelDemand.Share(graph.PowerDemand, graph.PowerSupply - given, available, charging, minimum);
    }
  }
}
