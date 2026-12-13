using System.Collections.Generic;
using Timberborn.TickSystem;

namespace BuildingRules.Logic {

  /// <summary>
  /// Runs active programs in groups, one group per simulation tick: with 3 "ticks between checks" there are 3 groups,
  /// so each building is checked every third tick and each tick does a third of the work.
  /// </summary>
  public class LogicService : ITickableSingleton {

    private readonly LogicSettings _settings;
    /// <summary>One group of buildings per tick of a round (the "ticks between checks" setting).</summary>
    private List<LogicBuilding>[] _slots = CreateSlots(LogicSettings.DefaultCheckInterval);
    private readonly Dictionary<LogicBuilding, int> _assigned = new();
    private readonly List<LogicBuilding> _due = new();
    private readonly HashSet<LogicBuilding> _finished = new();
    private int _tick;

    public LogicService(LogicSettings settings) => _settings = settings;

    /// <summary>Every placed building with logic, built or under construction.</summary>
    public IEnumerable<LogicBuilding> Finished => _finished;

    public void RegisterFinished(LogicBuilding building) => _finished.Add(building);

    public void UnregisterFinished(LogicBuilding building) => _finished.Remove(building);

    private static List<LogicBuilding>[] CreateSlots(int rounds) {
      var slots = new List<LogicBuilding>[rounds];
      for (var i = 0; i < slots.Length; i++) {
        slots[i] = new List<LogicBuilding>();
      }
      return slots;
    }

    /// <summary>Into the smallest group (on a tie, the next one to run).</summary>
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

    /// <summary>Spreads the buildings over the new number of groups.</summary>
    private void Regroup(int rounds) {
      var buildings = new List<LogicBuilding>(_assigned.Keys);
      _slots = CreateSlots(rounds);
      _assigned.Clear();
      _tick = 0;
      foreach (var building in buildings) {
        Register(building);
      }
    }

    public void Tick() {
      var rounds = System.Math.Max(1, _settings.CheckInterval.Value);
      if (rounds != _slots.Length) {
        Regroup(rounds);
      }
      var slot = _tick;
      _tick = (_tick + 1) % _slots.Length;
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
