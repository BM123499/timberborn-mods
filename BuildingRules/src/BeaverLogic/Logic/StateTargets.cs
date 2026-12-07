using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Timberborn.AutomationBuildings;
using Timberborn.Localization;
using Timberborn.WaterBuildings;
using Timberborn.Workshops;
using UnityEngine;

namespace BeaverLogic.Logic {

  /// <summary>One state a several-state building can take: its id in the program and its label.</summary>
  public readonly struct StateOption {
    public readonly string Id;
    public readonly string Label;

    public StateOption(string id, string label) {
      Id = id;
      Label = label;
    }
  }

  /// <summary>A building with several states the program can set: a gate, a floodgate, a workshop's recipe.</summary>
  public interface IStateTarget {
    /// <summary>The root block's title: "Floodgate height is…".</summary>
    string TitleLocKey { get; }
    IReadOnlyList<StateOption> Options { get; }
    /// <summary>The state the building is in now (as an option id), or null when it's in none of them.</summary>
    string Current { get; }
    void Set(string id);
  }

  internal sealed class GateTarget : IStateTarget {
    public const string Open = "open";
    public const string Closed = "closed";
    private readonly Gate _gate;
    private readonly StateOption[] _options;

    public GateTarget(Gate gate, ILoc loc) {
      _gate = gate;
      _options = new[] {
          new StateOption(Open, loc.T("BeaverLogic.State.Open")),
          new StateOption(Closed, loc.T("BeaverLogic.State.Closed")),
      };
    }

    public string TitleLocKey => "BeaverLogic.Root.Gate";
    public IReadOnlyList<StateOption> Options => _options;
    public string Current => _gate.OpenMode ? Open : _gate.ClosedMode ? Closed : null;

    public void Set(string id) {
      if (id == Open) {
        _gate.Open();
      } else if (id == Closed) {
        _gate.Close();
      }
    }
  }

  internal sealed class FloodgateTarget : IStateTarget {
    public const float Step = 0.5f;
    private readonly Floodgate _floodgate;
    private readonly StateOption[] _options;

    public FloodgateTarget(Floodgate floodgate, ILoc loc) {
      _floodgate = floodgate;
      var steps = Mathf.RoundToInt(floodgate.MaxHeight / Step);
      _options = Enumerable.Range(0, steps + 1)
          .Select(i => i * Step)
          .Select(h => new StateOption(Id(h), loc.T("BeaverLogic.State.Height", h.ToString("0.0", CultureInfo.CurrentCulture))))
          .ToArray();
    }

    public string TitleLocKey => "BeaverLogic.Root.Floodgate";
    public IReadOnlyList<StateOption> Options => _options;
    public string Current => Id(Mathf.Round(_floodgate.Height / Step) * Step);

    public void Set(string id) {
      if (float.TryParse(id, NumberStyles.Float, CultureInfo.InvariantCulture, out var height)) {
        // Not SetHeightAndSynchronize: synchronized neighbours have programs of their own.
        _floodgate.SetHeight(height);
      }
    }

    private static string Id(float height) => height.ToString("0.0", CultureInfo.InvariantCulture);
  }

  internal sealed class RecipeTarget : IStateTarget {
    private readonly Manufactory _manufactory;
    private readonly StateOption[] _options;

    public RecipeTarget(Manufactory manufactory, ILoc loc) {
      _manufactory = manufactory;
      _options = manufactory.ProductionRecipes
          .Select(r => new StateOption(r.Id, loc.T(r.DisplayLocKey)))
          .ToArray();
    }

    public string TitleLocKey => "BeaverLogic.Root.Recipe";
    public IReadOnlyList<StateOption> Options => _options;
    public string Current => _manufactory.CurrentRecipe?.Id;

    public void Set(string id) {
      var recipe = _manufactory.ProductionRecipes.FirstOrDefault(r => r.Id == id);
      if (recipe != null) {
        _manufactory.SetRecipe(recipe);
      }
    }
  }
}
