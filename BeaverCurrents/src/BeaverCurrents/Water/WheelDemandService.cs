using System.Collections.Generic;
using BeaverCurrents.Core;
using Timberborn.MechanicalSystem;
using Timberborn.TickSystem;

namespace BeaverCurrents.Water {
  /// <summary>
  /// Each power network's common share for its water wheels (<see cref="WheelDemand"/>), worked out for a network
  /// the first time one of its wheels asks in a tick. A wheel gives the higher of it and its own minimum.
  /// </summary>
  internal class WheelDemandService : ITickableSingleton {

    private readonly Dictionary<MechanicalGraph, float> _shares = new();
    private readonly List<float> _available = new();
    private readonly List<float> _minimum = new();

    public void Tick() => _shares.Clear();

    /// <summary>The common share for a wheel's network; 0 without one (nothing to give power to).</summary>
    public float ShareFor(MechanicalGraph graph) {
      if (graph == null) {
        return 0f;
      }
      if (!_shares.TryGetValue(graph, out var share)) {
        share = Compute(graph);
        _shares[graph] = share;
      }
      return share;
    }

    private float Compute(MechanicalGraph graph) {
      // The charger's own test: a battery takes power while its charge is below its capacity (both 0 if inactive).
      var charging = false;
      foreach (var battery in graph.Batteries) {
        if (battery.Actuals.BatteryCharge < battery.Actuals.BatteryCapacity) {
          charging = true;
          break;
        }
      }
      _available.Clear();
      _minimum.Clear();
      var given = 0;
      foreach (var node in graph.Generators) {
        var wheel = node.GetComponent<WheelDragComponent>();
        if (wheel != null && node.Active) {
          _available.Add(wheel.AvailableOutput);
          _minimum.Add(wheel.MinimumShare);
          given += node.Actuals.PowerOutput;
        }
      }
      return WheelDemand.Share(graph.PowerDemand, graph.PowerSupply - given, _available, _minimum, charging);
    }
  }
}
