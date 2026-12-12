using System.Collections.Generic;
using BeaverLogic.Core.Blocks;
using Timberborn.Emptying;
using Timberborn.Hauling;
using Timberborn.PrioritySystem;
using Timberborn.StockpilePrioritySystem;
using Timberborn.WorkSystem;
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
    /// <summary>The setting it drives (<see cref="BeaverLogic.Core.Blocks.Settings"/>).</summary>
    string Setting { get; }
    /// <summary>The root block's title: "Floodgate height is…".</summary>
    string TitleLocKey { get; }
    IReadOnlyList<StateOption> Options { get; }
    /// <summary>The state the building is in now (as an option id), or null when it's in none of them.</summary>
    string Current { get; }
    void Set(string id);
  }

  /// <summary>
  /// A setting that is a number (floodgate height, fill depth, outflow limit): an action takes any value in
  /// [0, <see cref="Max"/>], typed or stepped, not only one of <see cref="IStateTarget.Options"/> (presets for the
  /// pickers). Ids are the value in invariant culture; <see cref="Other"/> is a state that isn't a number ("no limit").
  /// </summary>
  public interface INumberTarget {
    /// <summary>The lowest value (0 for most; a firework's heading goes down to -180).</summary>
    float Min { get; }
    float Max { get; }
    /// <summary>One − / + step.</summary>
    float Step { get; }
    /// <summary>"m": after the number in the editor.</summary>
    string Unit { get; }
    /// <summary>The state that isn't a number, or null.</summary>
    string Other { get; }
    /// <summary>The value of a state; null for <see cref="Other"/> or an id that isn't a number.</summary>
    float? ValueOf(string id);
    string IdOf(float value);
    string Label(string id);
  }

  /// <summary>Ids and labels of number states.</summary>
  internal static class NumberIds {
    /// <summary>Values are kept to two decimals (the game's own steps are 0.05 and 0.01).</summary>
    public static float Round(float value) => Mathf.Round(value * 100f) / 100f;

    public static float? Parse(string id) =>
        float.TryParse(id, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;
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

    public string Setting => Settings.Gate;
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

  internal sealed class FloodgateTarget : IStateTarget, INumberTarget {
    /// <summary>Presets for the pickers (any height can be typed).</summary>
    public const float PresetStep = 0.5f;
    private readonly Floodgate _floodgate;
    private readonly ILoc _loc;
    private readonly StateOption[] _options;

    public FloodgateTarget(Floodgate floodgate, ILoc loc) {
      _floodgate = floodgate;
      _loc = loc;
      var steps = Mathf.RoundToInt(floodgate.MaxHeight / PresetStep);
      _options = Enumerable.Range(0, steps + 1)
          .Select(i => IdOf(i * PresetStep))
          .Select(id => new StateOption(id, Label(id)))
          .ToArray();
    }

    public string Setting => Settings.Floodgate;
    public string TitleLocKey => "BeaverLogic.Root.Floodgate";
    public IReadOnlyList<StateOption> Options => _options;
    public string Current => IdOf(_floodgate.Height);

    public void Set(string id) {
      if (ValueOf(id) is { } height) {
        // Not SetHeightAndSynchronize, which would overwrite neighbours with rules: see FloodgateRow.
        _floodgate.SetHeight(Mathf.Clamp(height, 0f, Max));
      }
    }

    public float Min => 0f;
    public float Max => _floodgate.MaxHeight;
    /// <summary>The game's own step in the floodgate panel.</summary>
    public float Step => 0.05f;
    public string Unit => "m";
    public string Other => null;
    public float? ValueOf(string id) => NumberIds.Parse(id);

    /// <summary>"1.5", "1.55": the old ids ("0.0") stay the same.</summary>
    public string IdOf(float value) => NumberIds.Round(value).ToString("0.0#", CultureInfo.InvariantCulture);

    public string Label(string id) =>
        ValueOf(id) is { } h ? _loc.T("BeaverLogic.State.Height", h.ToString("0.0#", CultureInfo.CurrentCulture)) : id;
  }

  internal sealed class RecipeTarget : IStateTarget {
    // The game dropdown's first item. Not empty: an empty state sets nothing.
    private const string NoRecipe = "@none";

    private readonly Manufactory _manufactory;
    private readonly StateOption[] _options;

    public RecipeTarget(Manufactory manufactory, ILoc loc) {
      _manufactory = manufactory;
      _options = manufactory.ProductionRecipes
          .Select(r => new StateOption(r.Id, loc.T(r.DisplayLocKey)))
          .ToArray();
      // Buildings with a recipe toggle instead of a dropdown always have one (the game puts it back).
      if (!manufactory.GetComponent<ManufactoryTogglableRecipes>()) {
        _options = _options.Prepend(new StateOption(NoRecipe, loc.T("Manufactory.NoRecipeOption"))).ToArray();
      }
    }

    public string Setting => Settings.Recipe;
    public string TitleLocKey => "BeaverLogic.Root.Recipe";
    public IReadOnlyList<StateOption> Options => _options;
    public string Current => _manufactory.CurrentRecipe?.Id ?? NoRecipe;

    public void Set(string id) {
      if (id == NoRecipe) {
        _manufactory.SetRecipe(null);
        return;
      }
      var recipe = _manufactory.ProductionRecipes.FirstOrDefault(r => r.Id == id);
      if (recipe != null) {
        _manufactory.SetRecipe(recipe);
      }
    }
  }

  /// <summary>How many beavers work there (1 to the building's maximum).</summary>
  internal sealed class WorkersTarget : IStateTarget {
    private readonly Workplace _workplace;
    private readonly StateOption[] _options;

    public WorkersTarget(Workplace workplace, ILoc loc) {
      _workplace = workplace;
      _options = Enumerable.Range(1, workplace.MaxWorkers)
          .Select(n => new StateOption(n.ToString(CultureInfo.InvariantCulture), loc.T("BeaverLogic.State.Workers", n)))
          .ToArray();
    }

    public string Setting => Settings.Workers;
    public string TitleLocKey => "BeaverLogic.Root.Workers";
    public IReadOnlyList<StateOption> Options => _options;
    public string Current => _workplace.DesiredWorkers.ToString(CultureInfo.InvariantCulture);

    public void Set(string id) {
      if (!int.TryParse(id, NumberStyles.Integer, CultureInfo.InvariantCulture, out var wanted)) {
        return;
      }
      wanted = Mathf.Clamp(wanted, 1, _workplace.MaxWorkers);
      while (_workplace.DesiredWorkers < wanted) {
        _workplace.IncreaseDesiredWorkers();
      }
      while (_workplace.DesiredWorkers > wanted) {
        _workplace.DecreaseDesiredWorkers();
      }
    }
  }

  /// <summary>
  /// Who works there: beavers or bots. The game sends every worker away when it changes, and refuses a type that
  /// isn't unlocked for the building yet (the setting then stays, and the rule tries again).
  /// </summary>
  internal sealed class WorkerTypeTarget : IStateTarget {
    public const string Beaver = "Beaver";
    public const string Bot = "Bot";
    private readonly WorkplaceWorkerType _workerType;
    private readonly StateOption[] _options;

    public WorkerTypeTarget(WorkplaceWorkerType workerType, ILoc loc) {
      _workerType = workerType;
      _options = new[] {
          new StateOption(Beaver, loc.T("BeaverLogic.State.Beavers")),
          new StateOption(Bot, loc.T("BeaverLogic.State.Bots")),
      };
    }

    public string Setting => Settings.WorkerType;
    public string TitleLocKey => "BeaverLogic.Root.WorkerType";
    public IReadOnlyList<StateOption> Options => _options;
    public string Current => _workerType.WorkerType;

    public void Set(string id) {
      if (id == Beaver || id == Bot) {
        _workerType.SetWorkerType(id);
      }
    }
  }

  /// <summary>The workplace priority (very low to very high).</summary>
  internal sealed class PriorityTarget : IStateTarget {
    private static readonly Priority[] Priorities =
        { Priority.VeryLow, Priority.Low, Priority.Normal, Priority.High, Priority.VeryHigh };

    /// <summary>The state ids, lowest first.</summary>
    public static readonly string[] Ids = Priorities.Select(p => p.ToString()).ToArray();
    private readonly WorkplacePriority _priority;
    private readonly StateOption[] _options;

    public PriorityTarget(WorkplacePriority priority, ILoc loc) {
      _priority = priority;
      _options = Priorities.Select(p => new StateOption(p.ToString(), loc.T("BeaverLogic.Priority." + p))).ToArray();
    }

    public string Setting => Settings.Priority;
    public string TitleLocKey => "BeaverLogic.Root.Priority";
    public IReadOnlyList<StateOption> Options => _options;
    public string Current => _priority.Priority.ToString();

    public void Set(string id) {
      if (System.Enum.TryParse<Priority>(id, out var priority)) {
        _priority.SetPriority(priority);
      }
    }
  }

  /// <summary>"Prioritized by haulers".</summary>
  internal sealed class HaulersTarget : IStateTarget {
    public const string On = "on";
    public const string Off = "off";
    private readonly HaulPrioritizable _haul;
    private readonly StateOption[] _options;

    public HaulersTarget(HaulPrioritizable haul, ILoc loc) {
      _haul = haul;
      _options = new[] {
          new StateOption(On, loc.T("BeaverLogic.State.HaulersOn")),
          new StateOption(Off, loc.T("BeaverLogic.State.HaulersOff")),
      };
    }

    public string Setting => Settings.Haulers;
    public string TitleLocKey => "BeaverLogic.Root.Haulers";
    public IReadOnlyList<StateOption> Options => _options;
    public string Current => _haul.Prioritized ? On : Off;
    public void Set(string id) => _haul.Prioritized = id == On;
  }

  /// <summary>
  /// A storage's mode: the game's accept / empty / obtain / supply where it has them (<see cref="StockpilePriority"/>),
  /// else marked for emptying or not. "keep" is accept, so rules saved when it was only emptying still read.
  /// </summary>
  internal sealed class EmptyingTarget : IStateTarget {
    public const string Empty = "empty";
    public const string Keep = "keep";
    public const string Obtain = "obtain";
    public const string Supply = "supply";
    private readonly Emptiable _emptiable;
    private readonly StockpilePriority _modes;
    private readonly StateOption[] _options;

    public EmptyingTarget(Emptiable emptiable, StockpilePriority modes, ILoc loc) {
      _emptiable = emptiable;
      _modes = modes;
      _options = modes
          ? new[] {
              new StateOption(Keep, loc.T("BeaverLogic.State.Accept")),
              new StateOption(Empty, loc.T("BeaverLogic.State.Empty")),
              new StateOption(Obtain, loc.T("BeaverLogic.State.Obtain")),
              new StateOption(Supply, loc.T("BeaverLogic.State.Supply")),
          }
          : new[] {
              new StateOption(Empty, loc.T("BeaverLogic.State.Empty")),
              new StateOption(Keep, loc.T("BeaverLogic.State.Keep")),
          };
    }

    /// <summary>A storage with the four modes (accept / empty / obtain / supply), not only "marked for emptying".</summary>
    public bool HasModes => _modes;

    public string Setting => Settings.Emptying;
    public string TitleLocKey => "BeaverLogic.Root.Emptying";
    public IReadOnlyList<StateOption> Options => _options;

    public string Current {
      get {
        if (!_modes) {
          return _emptiable.IsMarkedForEmptying ? Empty : Keep;
        }
        return _modes.IsEmptyActive ? Empty : _modes.IsObtainActive ? Obtain : _modes.IsSupplyActive ? Supply : Keep;
      }
    }

    public void Set(string id) {
      if (_modes) {
        switch (id) {
          case Empty: _modes.Empty(); break;
          case Obtain: _modes.Obtain(); break;
          case Supply: _modes.Supply(); break;
          case Keep: _modes.Accept(); break;
        }
      } else if (id == Empty) {
        _emptiable.MarkForEmptyingWithStatus();
      } else if (id == Keep) {
        _emptiable.UnmarkForEmptying();
      }
    }
  }
}
