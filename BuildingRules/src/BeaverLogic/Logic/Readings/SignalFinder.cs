using System;
using System.Collections.Generic;
using Timberborn.Automation;
using Timberborn.EntitySystem;

namespace BeaverLogic.Logic {

  /// <summary>The settlement's signal sources (levers, sensors, relays…), for conditions that read one by name.</summary>
  public class SignalFinder {
    private readonly AutomatorRegistry _registry;

    public SignalFinder(AutomatorRegistry registry) {
      _registry = registry;
    }

    public IEnumerable<Automator> Sources {
      get {
        foreach (var automator in _registry.Transmitters) {
          yield return automator;
        }
      }
    }

    /// <summary>
    /// The chosen source: by its id (renamed: still found), else by its name when only one has it (rules from another
    /// game). Null: none chosen, or it's gone.
    /// </summary>
    public Automator Find(string id, string name) {
      var known = Guid.TryParse(id, out var guid);
      Automator byName = null;
      var named = 0;
      foreach (var automator in _registry.Transmitters) {
        if (known && automator.GetComponent<EntityComponent>().EntityId == guid) {
          return automator;
        }
        if (!string.IsNullOrEmpty(name) && automator.AutomatorName == name) {
          byName = automator;
          named++;
        }
      }
      return named == 1 ? byName : null;
    }
  }
}
