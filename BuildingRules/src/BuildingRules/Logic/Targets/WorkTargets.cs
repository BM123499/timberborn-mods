using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using BuildingRules.Core.Blocks;
using Timberborn.Emptying;
using Timberborn.EntitySystem;
using Timberborn.Fields;
using Timberborn.Gathering;
using Timberborn.Goods;
using Timberborn.Hauling;
using Timberborn.InventorySystem;
using Timberborn.Localization;
using Timberborn.Planting;
using Timberborn.PrioritySystem;
using Timberborn.StockpilePrioritySystem;
using Timberborn.Stockpiles;
using Timberborn.TemplateSystem;
using Timberborn.WorkSystem;
using Timberborn.Workshops;
using UnityEngine;

namespace BuildingRules.Logic {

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
    public string TitleLocKey => "BuildingRules.Root.Recipe";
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
          .Select(n => new StateOption(n.ToString(CultureInfo.InvariantCulture), loc.T("BuildingRules.State.Workers", n)))
          .ToArray();
    }

    public string Setting => Settings.Workers;
    public string TitleLocKey => "BuildingRules.Root.Workers";
    public IReadOnlyList<StateOption> Options => _options;
    private LastId<int> _last;
    public string Current => _workplace.DesiredWorkers is var v && _last.Has(v, out var id) ? id : _last.Keep(v, v.ToString(CultureInfo.InvariantCulture));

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
          new StateOption(Beaver, loc.T("BuildingRules.State.Beavers")),
          new StateOption(Bot, loc.T("BuildingRules.State.Bots")),
      };
    }

    public string Setting => Settings.WorkerType;
    public string TitleLocKey => "BuildingRules.Root.WorkerType";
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
      _options = Priorities.Select(p => new StateOption(p.ToString(), loc.T("BuildingRules.Priority." + p))).ToArray();
    }

    public string Setting => Settings.Priority;
    public string TitleLocKey => "BuildingRules.Root.Priority";
    public IReadOnlyList<StateOption> Options => _options;
    private LastId<int> _last;
    public string Current => (int) _priority.Priority is var v && _last.Has(v, out var id) ? id : _last.Keep(v, ((Priority) v).ToString());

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
          new StateOption(On, loc.T("BuildingRules.State.HaulersOn")),
          new StateOption(Off, loc.T("BuildingRules.State.HaulersOff")),
      };
    }

    public string Setting => Settings.Haulers;
    public string TitleLocKey => "BuildingRules.Root.Haulers";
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
              new StateOption(Keep, loc.T("BuildingRules.State.Accept")),
              new StateOption(Empty, loc.T("BuildingRules.State.Empty")),
              new StateOption(Obtain, loc.T("BuildingRules.State.Obtain")),
              new StateOption(Supply, loc.T("BuildingRules.State.Supply")),
          }
          : new[] {
              new StateOption(Empty, loc.T("BuildingRules.State.Empty")),
              new StateOption(Keep, loc.T("BuildingRules.State.Keep")),
          };
    }

    /// <summary>A storage with the four modes (accept / empty / obtain / supply), not only "marked for emptying".</summary>
    public bool HasModes => _modes;

    public string Setting => Settings.Emptying;
    public string TitleLocKey => "BuildingRules.Root.Emptying";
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

  /// <summary>
  /// The good a single-good storage accepts (a pile, a tank, a warehouse), or nothing. Haulers empty out the old good,
  /// like a change in the storage's own panel.
  /// </summary>
  internal sealed class StoredGoodTarget : IStateTarget {
    public const string Nothing = "none";
    private readonly SingleGoodAllower _allower;
    private readonly Stockpile _stockpile;
    private readonly ILoc _loc;
    private readonly IGoodService _goods;
    private StateOption[] _options;

    public StoredGoodTarget(SingleGoodAllower allower, Stockpile stockpile, ILoc loc, IGoodService goods) {
      _allower = allower;
      _stockpile = stockpile;
      _loc = loc;
      _goods = goods;
    }

    public string Setting => Settings.StoredGood;
    public string TitleLocKey => "BuildingRules.Setting.storedgood";

    /// <summary>Built on first use: the storage's inventory is made after it awakes.</summary>
    public IReadOnlyList<StateOption> Options {
      get {
        if (_options == null && _stockpile.Inventory != null) {
          _options = new[] { new StateOption(Nothing, _loc.T("BuildingRules.State.NothingStored")) }
              .Concat(Goods().Select(g => new StateOption(g, _goods.GetGoodOrNull(g)?.PluralDisplayName.Value ?? g)))
              .ToArray();
        }
        return _options ?? Array.Empty<StateOption>();
      }
    }

    private IEnumerable<string> Goods() => _stockpile.Inventory.AllowedGoods.Select(g => g.StorableGood.GoodId);

    public string Current => _allower.AllowedGood ?? Nothing;

    public void Set(string id) {
      if (id == Nothing) {
        _allower.Disallow();
      } else if (_stockpile.Inventory != null && Goods().Contains(id)) {
        _allower.Allow(id);
      }
    }
  }

  /// <summary>A farmhouse's work: planting first or harvesting first (the game's toggle in its panel).</summary>
  internal sealed class FarmWorkTarget : IStateTarget {
    public const string Planting = "planting";
    public const string Harvesting = "harvesting";
    private readonly FarmHouse _farmHouse;
    private readonly StateOption[] _options;

    public FarmWorkTarget(FarmHouse farmHouse, ILoc loc) {
      _farmHouse = farmHouse;
      _options = new[] {
          new StateOption(Planting, loc.T("BuildingRules.State.PlantingFirst")),
          new StateOption(Harvesting, loc.T("BuildingRules.State.HarvestingFirst")),
      };
    }

    public string Setting => Settings.FarmWork;
    public string TitleLocKey => "BuildingRules.Setting." + Settings.FarmWork;
    public IReadOnlyList<StateOption> Options => _options;
    public string Current => _farmHouse.PlantingPrioritized ? Planting : Harvesting;

    public void Set(string id) {
      if (id == Planting) {
        _farmHouse.PrioritizePlanting();
      } else if (id == Harvesting) {
        _farmHouse.UnprioritizePlanting();
      }
    }
  }

  /// <summary>
  /// A district centre's default worker type: who works in the workplaces built in the district from now on
  /// (beavers or bots; the game's toggle in the district centre's panel, shown once a bot was made).
  /// </summary>
  internal sealed class DistrictWorkerTypeTarget : IStateTarget {
    private readonly DistrictDefaultWorkerType _workerType;
    private readonly StateOption[] _options;

    public DistrictWorkerTypeTarget(DistrictDefaultWorkerType workerType, ILoc loc) {
      _workerType = workerType;
      _options = new[] {
          new StateOption(WorkerTypeTarget.Beaver, loc.T("BuildingRules.State.Beavers")),
          new StateOption(WorkerTypeTarget.Bot, loc.T("BuildingRules.State.Bots")),
      };
    }

    public string Setting => Settings.DistrictWorkerType;
    public string TitleLocKey => "BuildingRules.Setting." + Settings.DistrictWorkerType;
    public IReadOnlyList<StateOption> Options => _options;
    public string Current => _workerType.WorkerType;

    public void Set(string id) {
      if (id == WorkerTypeTarget.Beaver || id == WorkerTypeTarget.Bot) {
        _workerType.SetWorkerType(id);
      }
    }
  }

  /// <summary>What a farmhouse or forester plants first: nothing in particular, or one plant.</summary>
  internal sealed class PlantingTarget : IStateTarget {
    public const string Nothing = "none";
    private readonly PlantablePrioritizer _prioritizer;
    private readonly PlanterBuilding _planter;
    private readonly ILoc _loc;
    private StateOption[] _options;

    public PlantingTarget(PlantablePrioritizer prioritizer, PlanterBuilding planter, ILoc loc) {
      _prioritizer = prioritizer;
      _planter = planter;
      _loc = loc;
    }

    public string Setting => Settings.Planting;
    public string TitleLocKey => "BuildingRules.Setting.planting";

    public IReadOnlyList<StateOption> Options => _options ??= new[] { new StateOption(Nothing, _loc.T("BuildingRules.State.NoPriority")) }
        .Concat(_planter.AllowedPlantables.Select(p => new StateOption(p.TemplateName,
            _loc.T(p.GetSpec<LabeledEntitySpec>().DisplayNameLocKey))))
        .ToArray();

    /// <summary>The plant's good (its icon), or null.</summary>
    public string GoodOf(string id) =>
        _planter.AllowedPlantables.FirstOrDefault(p => p.TemplateName == id)?.GetSpec<IPlantableGoodIdProvider>()?.GetGoodId();

    /// <summary>The plant's own picture (the planting tool's), for a plant without a good.</summary>
    public UnityEngine.Sprite IconOf(string id) =>
        _planter.AllowedPlantables.FirstOrDefault(p => p.TemplateName == id)?.GetSpec<LabeledEntitySpec>()?.Icon?.Asset;

    public string Current => _prioritizer.PrioritizedPlantableSpec?.TemplateName ?? Nothing;

    public void Set(string id) {
      var plantable = _planter.AllowedPlantables.FirstOrDefault(p => p.TemplateName == id);
      if (plantable != null || id == Nothing) {
        _prioritizer.PrioritizePlantable(plantable);
      }
    }
  }

  /// <summary>What a gatherer flag gathers first: nothing in particular, or one plant.</summary>
  internal sealed class GatheringTarget : IStateTarget {
    public const string Nothing = "none";
    private readonly GatherablePrioritizer _prioritizer;
    private readonly GathererFlag _flag;
    private readonly ILoc _loc;
    private readonly IGoodService _goods;
    private StateOption[] _options;

    public GatheringTarget(GatherablePrioritizer prioritizer, GathererFlag flag, ILoc loc, IGoodService goods) {
      _prioritizer = prioritizer;
      _flag = flag;
      _loc = loc;
      _goods = goods;
    }

    public string Setting => Settings.Gathering;
    public string TitleLocKey => "BuildingRules.Setting.gathering";

    /// <summary>Built on first use: the flag knows its plants only once the entity is initialized.</summary>
    public IReadOnlyList<StateOption> Options {
      get {
        if (_options == null && !_flag.AllowedGatherables.IsDefault) {
          _options = new[] { new StateOption(Nothing, _loc.T("BuildingRules.State.NoPriority")) }
              .Concat(_flag.AllowedGatherables.Select(g => new StateOption(Name(g), GoodName(g))))
              .ToArray();
        }
        return _options ?? Array.Empty<StateOption>();
      }
    }

    public string GoodOf(string id) => Find(id)?.Yielder.Yield.Id;

    public string Current => _prioritizer.PrioritizedGatherable is { } g ? Name(g) : Nothing;

    public void Set(string id) {
      var gatherable = Find(id);
      if (gatherable != null || id == Nothing) {
        _prioritizer.PrioritizeGatherable(gatherable);
      }
    }

    private GatherableSpec Find(string id) =>
        _flag.AllowedGatherables.IsDefault ? null : _flag.AllowedGatherables.FirstOrDefault(g => Name(g) == id);

    private static string Name(GatherableSpec gatherable) => gatherable.GetSpec<TemplateSpec>().TemplateName;

    private string GoodName(GatherableSpec gatherable) {
      var good = _goods.GetGoodOrNull(gatherable.Yielder.Yield.Id);
      return good != null ? good.PluralDisplayName.Value : Name(gatherable);
    }
  }

}
