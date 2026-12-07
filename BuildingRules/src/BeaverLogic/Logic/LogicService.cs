using System.Collections.Generic;
using Timberborn.TickSystem;

namespace BeaverLogic.Logic {

  /// <summary>
  /// Runs every finished building's program, spread over the ticks so each one runs every
  /// <see cref="TicksPerRound"/> ticks.
  /// </summary>
  public class LogicService : ITickableSingleton {

    /// <summary>Each program runs once every this many game ticks.</summary>
    public const int TicksPerRound = 10;

    private readonly List<LogicBuilding> _buildings = new();
    private int _next;

    public void Register(LogicBuilding building) {
      if (!_buildings.Contains(building)) {
        _buildings.Add(building);
      }
    }

    public void Unregister(LogicBuilding building) {
      var index = _buildings.IndexOf(building);
      if (index < 0) {
        return;
      }
      _buildings.RemoveAt(index);
      if (index < _next) {
        _next--;
      }
    }

    public void Tick() {
      if (_buildings.Count == 0) {
        return;
      }
      var count = (_buildings.Count + TicksPerRound - 1) / TicksPerRound;
      for (var i = 0; i < count; i++) {
        if (_next >= _buildings.Count) {
          _next = 0;
        }
        _buildings[_next++].Evaluate();
      }
    }
  }
}
