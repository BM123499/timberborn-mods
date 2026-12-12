using System.Collections.Generic;
using Timberborn.TickSystem;

namespace BeaverLogic.Logic {

  /// <summary>
  /// Runs active programs in balanced groups, one group per simulation tick.
  /// </summary>
  public class LogicService : ITickableSingleton {

    /// <summary>Each program runs once every this many game ticks.</summary>
    public const int TicksPerRound = 10;

    private readonly List<LogicBuilding>[] _slots = CreateSlots();
    private readonly Dictionary<LogicBuilding, int> _assigned = new();
    private readonly List<LogicBuilding> _due = new();
    private readonly HashSet<LogicBuilding> _finished = new();
    private int _tick;

    /// <summary>Every placed building with logic, built or under construction.</summary>
    public IEnumerable<LogicBuilding> Finished => _finished;

    public void RegisterFinished(LogicBuilding building) => _finished.Add(building);

    public void UnregisterFinished(LogicBuilding building) => _finished.Remove(building);

    private static List<LogicBuilding>[] CreateSlots() {
      var slots = new List<LogicBuilding>[TicksPerRound];
      for (var i = 0; i < slots.Length; i++) {
        slots[i] = new List<LogicBuilding>();
      }
      return slots;
    }

    public void Register(LogicBuilding building) {
      if (_assigned.ContainsKey(building)) {
        return;
      }
      var slot = _tick;
      for (var i = 0; i < _slots.Length; i++) {
        if (_slots[i].Count < _slots[slot].Count) {
          slot = i;
        }
      }
      _slots[slot].Add(building);
      _assigned.Add(building, slot);
    }

    public void Unregister(LogicBuilding building) {
      if (_assigned.TryGetValue(building, out var slot)) {
        _slots[slot].Remove(building);
        _assigned.Remove(building);
      }
    }

    public void Tick() {
      var slot = _tick;
      _tick = (_tick + 1) % TicksPerRound;
      if (_slots[slot].Count == 0) {
        return;
      }
      // Evaluation can change registration, so keep a reusable snapshot of this tick's group.
      _due.AddRange(_slots[slot]);
      try {
        foreach (var building in _due) {
          if (_assigned.TryGetValue(building, out var assigned) && assigned == slot) {
            building.Evaluate();
          }
        }
      } finally {
        _due.Clear();
      }
    }
  }
}
