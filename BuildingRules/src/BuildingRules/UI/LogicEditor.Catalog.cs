using System;
using System.Collections.Generic;
using System.Linq;
using BuildingRules.Core.Blocks;
using BuildingRules.Logic;
using Timberborn.Automation;
using UnityEngine.UIElements;

namespace BuildingRules.UI {

  // What the "+" slots offer for this building.
  public partial class LogicEditor {
    /// <summary>The conditions this building can use, under captions (a null factory is a caption).</summary>
    private IEnumerable<(string, Func<Node>)> ConditionFactories() {
      var readings = _building.Readings;
      var good = DefaultGood();
      // Goods held outside a workshop (a breeding pod, an engine, a gatherer's flag); storages have their own.
      var holds = !readings.HasRecipes && !readings.HasStockpile;
      var inputs = holds ? readings.HeldGoods(true) : new List<string>();
      var outputs = holds ? readings.HeldGoods(false) : new List<string>();
      if (readings.HasRecipes || readings.HasWorkers || readings.UsesPower || readings.HasVisitors || readings.HasSupply
          || readings.Yields != null || readings.HasProductivity || readings.HasStockpile
          || readings.HasConstruction || readings.HasBreeding || readings.Wonder || readings.IsHome
          || readings.Planting != null || inputs.Count > 0 || outputs.Count > 0) {
        yield return (_text.T("Picker.ThisBuilding"), null);
      }
      if (readings.HasConstruction) {
        yield return (_text.MeasureName(Measure.ConstructionProgress),
            () => new MeasureCondition(Measure.ConstructionProgress, "", Direction.AtLeast, 100));
      }
      if (readings.HasBreeding) {
        yield return (_text.MeasureName(Measure.BreedingProgress),
            () => new MeasureCondition(Measure.BreedingProgress, "", Direction.Above, 90));
      }
      if (inputs.Count > 0) {
        // One entry; the good is picked on the condition. A wonder starts at the full amount it asks for.
        var first = inputs[0];
        var needed = WonderNeeds(first);
        yield return (_text.MeasureName(Measure.InputStock), () => needed is { } amount
            ? new MeasureCondition(Measure.InputStock, first, Direction.AtLeast, amount)
            : new MeasureCondition(Measure.InputStock, first, Direction.Below, 1));
      }
      if (outputs.Count > 0) {
        yield return (_text.MeasureName(Measure.OutputStock),
            () => new MeasureCondition(Measure.OutputStock, "", Direction.Above, 0));
      }
      if (readings.IsHome) {
        yield return (_text.MeasureName(Measure.Residents),
            () => new MeasureCondition(Measure.Residents, "", Direction.Below, 1));
        yield return (_text.MeasureName(Measure.FreeBedsHere),
            () => new MeasureCondition(Measure.FreeBedsHere, "", Direction.Above, 0));
      }
      if (readings.Planting != null) {
        yield return (_text.MeasureName(Measure.SpotsToPlant),
            () => new MeasureCondition(Measure.SpotsToPlant, "", Direction.Above, 0));
      }
      if (readings.HasRecipes) {
        yield return (_text.T("Leaf.Inputs"), () => new InputsCondition());
        yield return (_text.T("State.MissingInputs"), () => new BuildingStateCondition(BuildingState.MissingInputs));
        yield return (_text.T("State.OutputFull"), () => new BuildingStateCondition(BuildingState.OutputFull));
        yield return (_text.MeasureName(Measure.OutputStock), () => new MeasureCondition(Measure.OutputStock, "", Direction.Below, 20));
        yield return (_text.MeasureName(Measure.InputStock), () => new MeasureCondition(Measure.InputStock, good, Direction.Above, 0));
        yield return (_text.MeasureName(Measure.ProductionProgress),
            () => new MeasureCondition(Measure.ProductionProgress, "", Direction.Above, 90));
        yield return (_text.MeasureName(Measure.FinishedBatches),
            () => new MeasureCondition(Measure.FinishedBatches, "", Direction.Above, 10));
      }
      if (readings.HasStockpile) {
        yield return (_text.MeasureName(Measure.StockpileFill),
            () => new MeasureCondition(Measure.StockpileFill, "", Direction.Above, 30, 70));
        yield return (_text.MeasureName(Measure.StockpileStock),
            () => new MeasureCondition(Measure.StockpileStock, "", Direction.Above, 100));
      }
      if (readings.HasProductivity) {
        yield return (_text.MeasureName(Measure.Productivity),
            () => new MeasureCondition(Measure.Productivity, "", Direction.Below, 50));
      }
      if (readings.Yields is { } yields) {
        var first = yields.Goods.FirstOrDefault(g => _goods.HasGood(g)) ?? "";
        yield return (_text.MeasureName(Measure.ReadyToCollect),
            () => new MeasureCondition(Measure.ReadyToCollect, first, Direction.Below, 20));
      }
      if (readings.UsesPower) {
        yield return (_text.T("State.NoPower"), () => new BuildingStateCondition(BuildingState.NoPower));
      }
      if (readings.HasWorkers) {
        yield return (_text.MeasureName(Measure.Workers), () => new MeasureCondition(Measure.Workers, "", Direction.Below, 1));
      }
      if (readings.HasVisitors) {
        yield return (_text.MeasureName(Measure.Visitors), () => new MeasureCondition(Measure.Visitors, "", Direction.Above, 0));
        yield return (_text.T("State.Full"), () => new BuildingStateCondition(BuildingState.Full));
      }
      if (readings.HasSupply) {
        yield return (_text.MeasureName(Measure.SupplyHours), () => new MeasureCondition(Measure.SupplyHours, "", Direction.Below, 12));
      }
      // "This building's recipe is …": every setting it has but the warning (ours alone).
      // Not the district's import / export (a setting per good: too many to list).
      var settings = _building.Offered.Where(s => s != Settings.Notice && s != Settings.ResetDepth && Settings.GoodOf(s) == null).ToList();
      if (settings.Count > 0) {
        yield return (_text.T("Picker.Settings"), null);
        foreach (var setting in settings) {
          var st = setting;
          if (_building.Target(st) is INumberTarget number) {
            // A range around its value now (its minimum when it has none, as "no limit").
            yield return (_text.T("Field.SettingBetween", SettingName(st)), () => {
              var now = number.ValueOf(_building.Current(st)) ?? number.Min;
              return SettingCondition.Range(st, now, now);
            });
          } else {
            yield return (_text.T("Field.SettingIs", SettingName(st)), () => new SettingCondition(st, _building.Current(st)));
          }
        }
      }
      // Always offered: a building without a doorway has no district, so these read all districts there.
      yield return (_text.T("Picker.District"), null);
      yield return (_text.MeasureName(Measure.DistrictStock), () => new MeasureCondition(Measure.DistrictStock, good, Direction.Below, 200, 150));
      yield return (_text.MeasureName(Measure.DistrictFillRate), () => new MeasureCondition(Measure.DistrictFillRate, good, Direction.Below, 90, 70));
      yield return (_text.MeasureName(Measure.DistrictCapacity), () => new MeasureCondition(Measure.DistrictCapacity, good, Direction.Below, 500));
      yield return (_text.MeasureName(Measure.DistrictProduced), () => new MeasureCondition(Measure.DistrictProduced, good, Direction.Below, 20) { Days = 3 });
      yield return (_text.MeasureName(Measure.DistrictConsumed), () => new MeasureCondition(Measure.DistrictConsumed, good, Direction.Above, 20) { Days = 3 });
      yield return (_text.MeasureName(Measure.DistrictNet), () => new MeasureCondition(Measure.DistrictNet, good, Direction.Below, 0) { Days = 3 });
      yield return (_text.MeasureName(Measure.DistrictWellbeing), () => new MeasureCondition(Measure.DistrictWellbeing, "", Direction.Below, 10));
      var need = _text.Needs.FirstOrDefault()?.Id ?? "";
      yield return (_text.MeasureName(Measure.DistrictNeed), () => new MeasureCondition(Measure.DistrictNeed, need, Direction.Below, 50));
      yield return (_text.T("Picker.Population"), null);
      yield return (_text.MeasureName(Measure.DistrictPopulation), () => new MeasureCondition(Measure.DistrictPopulation, "", Direction.Below, 50));
      yield return (_text.MeasureName(Measure.DistrictBeavers), () => new MeasureCondition(Measure.DistrictBeavers, "", Direction.Below, 50));
      yield return (_text.MeasureName(Measure.DistrictAdults), () => new MeasureCondition(Measure.DistrictAdults, "", Direction.Below, 50));
      yield return (_text.MeasureName(Measure.DistrictChildren), () => new MeasureCondition(Measure.DistrictChildren, "", Direction.Below, 50));
      yield return (_text.MeasureName(Measure.DistrictBots), () => new MeasureCondition(Measure.DistrictBots, "", Direction.Below, 10));
      yield return (_text.MeasureName(Measure.DistrictContaminated), () => new MeasureCondition(Measure.DistrictContaminated, "", Direction.Above, 0));
      yield return (_text.MeasureName(Measure.DistrictContaminatedAdults), () => new MeasureCondition(Measure.DistrictContaminatedAdults, "", Direction.Above, 0));
      yield return (_text.MeasureName(Measure.DistrictContaminatedChildren), () => new MeasureCondition(Measure.DistrictContaminatedChildren, "", Direction.Above, 0));
      yield return (_text.T("Picker.Work"), null);
      yield return (_text.MeasureName(Measure.DistrictJobs), () => new MeasureCondition(Measure.DistrictJobs, "", Direction.Below, 50));
      yield return (_text.MeasureName(Measure.DistrictEmployed), () => new MeasureCondition(Measure.DistrictEmployed, "", Direction.Below, 50));
      yield return (_text.MeasureName(Measure.DistrictUnemployed), () => new MeasureCondition(Measure.DistrictUnemployed, "", Direction.Above, 0));
      yield return (_text.MeasureName(Measure.DistrictVacancies), () => new MeasureCondition(Measure.DistrictVacancies, "", Direction.Above, 0));
      yield return (_text.MeasureName(Measure.DistrictHealthyWorkers), () => new MeasureCondition(Measure.DistrictHealthyWorkers, "", Direction.Below, 50));
      yield return (_text.MeasureName(Measure.DistrictUnhealthyWorkers), () => new MeasureCondition(Measure.DistrictUnhealthyWorkers, "", Direction.Above, 0));
      yield return (_text.T("Picker.Housing"), null);
      yield return (_text.MeasureName(Measure.DistrictBeds), () => new MeasureCondition(Measure.DistrictBeds, "", Direction.Below, 50));
      yield return (_text.MeasureName(Measure.DistrictOccupiedBeds), () => new MeasureCondition(Measure.DistrictOccupiedBeds, "", Direction.Below, 50));
      yield return (_text.MeasureName(Measure.DistrictFreeBeds), () => new MeasureCondition(Measure.DistrictFreeBeds, "", Direction.Below, 5));
      yield return (_text.MeasureName(Measure.DistrictHomeless), () => new MeasureCondition(Measure.DistrictHomeless, "", Direction.Above, 0));
      if (readings.HasPower) {
        yield return (_text.T("Picker.Power"), null);
        yield return (_text.MeasureName(Measure.BatteryCharge), () => new MeasureCondition(Measure.BatteryCharge, "", Direction.Below, 60, 20));
        yield return (_text.MeasureName(Measure.PowerSupply), () => new MeasureCondition(Measure.PowerSupply, "", Direction.Below, 100));
        yield return (_text.MeasureName(Measure.PowerDemand), () => new MeasureCondition(Measure.PowerDemand, "", Direction.Above, 100));
        yield return (_text.MeasureName(Measure.PowerMet), () => new MeasureCondition(Measure.PowerMet, "", Direction.Below, 100));
        yield return (_text.MeasureName(Measure.PowerSurplus), () => new MeasureCondition(Measure.PowerSurplus, "", Direction.Below, 0));
        yield return (_text.MeasureName(Measure.BatteryStored), () => new MeasureCondition(Measure.BatteryStored, "", Direction.Below, 500));
        yield return (_text.MeasureName(Measure.BatteryCapacity), () => new MeasureCondition(Measure.BatteryCapacity, "", Direction.Below, 1000));
        if (readings.IsGenerator) {
          yield return (_text.MeasureName(Measure.OwnPowerOutput), () => new MeasureCondition(Measure.OwnPowerOutput, "", Direction.Below, 100));
        }
      }
      yield return (_text.T("Picker.Time"), null);
      yield return (_text.T("Palette.Season"), () => new SeasonCondition(Season.Temperate));
      yield return (_text.MeasureName(Measure.DaysUntilHazard), () => new MeasureCondition(Measure.DaysUntilHazard, "", Direction.Below, 2));
      yield return (_text.MeasureName(Measure.DaysUntilTemperate), () => new MeasureCondition(Measure.DaysUntilTemperate, "", Direction.Below, 1));
      yield return (_text.MeasureName(Measure.HazardDuration), () => new MeasureCondition(Measure.HazardDuration, "", Direction.Above, 5));
      yield return (_text.T("Palette.Hours"), () => new HoursCondition(6, 18));
      yield return (_text.T("Leaf.WorkingHours"), () => new WorkingHoursCondition(true));
      yield return (_text.MeasureName(Measure.DayNumber), () => new MeasureCondition(Measure.DayNumber, "", Direction.AtLeast, 10));
      yield return (_text.MeasureName(Measure.CycleNumber), () => new MeasureCondition(Measure.CycleNumber, "", Direction.AtLeast, 2));
      if (readings.HasIntakeWater || readings.HasOutletWater) {
        yield return (_text.T("Picker.Water"), null);
        // The intake's (upstream, only spot) first, then the outlet's (downstream).
        var water = new[] { (Measure.WaterDepth, Direction.Above, 1f), (Measure.WaterFlow, Direction.Above, 0.5f),
                            (Measure.WaterContamination, Direction.Below, 10f) };
        foreach (var outlet in new[] { false, true }) {
          if (outlet ? !readings.HasOutletWater : !readings.HasIntakeWater) {
            continue;
          }
          foreach (var (kind, direction, threshold) in water) {
            var measure = outlet ? WaterMeasures.Outlet(kind) : kind;
            var d = direction;
            var t = threshold;
            yield return (_text.MeasureName(measure, readings.WaterNaming), () => new MeasureCondition(measure, "", d, t));
          }
        }
        if (readings.HasStreamGauge) {
          yield return (_text.MeasureName(Measure.GreatestWaterDepth),
              () => new MeasureCondition(Measure.GreatestWaterDepth, "", Direction.Above, 1));
        }
      }
      yield return (_text.T("Picker.Other"), null);
      yield return (_text.MeasureName(Measure.SciencePoints), () => new MeasureCondition(Measure.SciencePoints, "", Direction.Above, 1000));
      if (SignalSources().Any()) {
        yield return (_text.T("Leaf.Signal"), () => new SignalCondition());
      }
      yield return (_text.T("Leaf.True"), () => new ConstantCondition(true));
      yield return (_text.T("Leaf.False"), () => new ConstantCondition(false));
      var locals = KnownVariables(false);
      var globals = KnownVariables(true);
      if (locals.Count + globals.Count > 0) {
        yield return (_text.T("Picker.VariablesRead"), null);
        foreach (var name in locals) {
          var n = name;
          yield return (n, () => new MeasureCondition(Measure.Variable, n, Direction.Above, 0));
        }
        foreach (var name in globals) {
          var n = name;
          yield return (_text.T("Picker.GlobalNamed", n), () => new MeasureCondition(Measure.GlobalVariable, n, Direction.Above, 0));
        }
      }
    }

    /// <summary>
    /// The variables the rules being edited name (set or read), and for global ones also those any building sets now.
    /// </summary>
    private List<string> KnownVariables(bool global) {
      var names = new HashSet<string>();
      var kind = global ? Settings.Global : Settings.Local;
      foreach (var action in _edit.Walk().SelectMany(e => e.Rule.Actions).Concat(_edit.Otherwise)) {
        if (Settings.Base(action.Setting) == kind && Settings.GoodOf(action.Setting) is { Length: > 0 } name) {
          names.Add(name);
        }
        if (Settings.IsVariable(action.Setting) && ValueOf(action) is { } expr) {
          foreach (var read in expr.Readings()) {
            if (read.Measure == (global ? Measure.GlobalVariable : Measure.Variable) && read.Good.Length > 0) {
              names.Add(read.Good);
            }
          }
        }
      }
      foreach (var m in _edit.AllNodes().OfType<MeasureCondition>()) {
        if (m.Measure == (global ? Measure.GlobalVariable : Measure.Variable) && m.Good.Length > 0) {
          names.Add(m.Good);
        }
      }
      if (global) {
        names.UnionWith(_globals.Names);
      }
      return names.OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>How much of a good this building's wonder asks for; null when it isn't one or doesn't ask.</summary>
    private int? WonderNeeds(string good) {
      var wonder = _building.Readings.Wonder;
      if (wonder) {
        foreach (var required in wonder.RequiredGoods) {
          if (required.Id == good) {
            return required.Amount;
          }
        }
      }
      return null;
    }

    private string DefaultGood() {
      var recipe = _building.GetComponent<Timberborn.Workshops.Manufactory>() is { } m && m ? m.CurrentRecipe : null;
      if (recipe != null && recipe.ProducesProducts) {
        return recipe.Products[0].Id;
      }
      return _goods.HasGood("Log") ? "Log" : _goods.Goods.FirstOrDefault() ?? "";
    }

    /// <summary>The settlement's signal sources but this building's own.</summary>
    private IEnumerable<Automator> SignalSources() {
      var own = _building.GetComponent<Automator>();
      return _signals.Sources.Where(source => source != own);
    }

    /// <summary>"+ condition" (opens the conditions picker) and "+ logic" (adds "All of these" at once).</summary>
    private VisualElement NodeSlots(Action<Node> put) {
      var row = Layout.Row(6);
      Layout.Add(row, Slot(_text.T("Slot.Condition"), () => OpenPicker(_text.T("Picker.Condition"), ConditionChoices(put))));
      Layout.Add(row, Slot(_text.T("Slot.Logic"), () => {
        put(new Group(GroupKind.All));
        Render();
      }));
      return row;
    }

    /// <summary>The conditions this building has.</summary>
    private IEnumerable<(string, VisualElement, Action)> ConditionChoices(Action<Node> put) {
      foreach (var (name, factory) in ConditionFactories()) {
        var f = factory;
        var icon = f?.Invoke() is Condition shown ? ConditionIcon(shown, 24, listed: true) : null;
        yield return (name, icon, f == null ? null : () => put(f()));
      }
    }

    /// <summary>Every action this building has, a caption per setting, for a click on an empty "+ action".</summary>
    private IEnumerable<(string, VisualElement, Action)> ActionChoices(Action<RuleAction> put) {
      string group = null;
      foreach (var setting in _building.Offered) {
        // A setting per good (the district's import / export): one caption, then a button per good.
        if (Settings.GoodOf(setting) is { } good) {
          var kind = Settings.Base(setting);
          if (kind != group) {
            group = kind;
            yield return (_text.T("Setting." + kind + ".Group"), null, null);
          }
          var perGood = new RuleAction(setting, _building.Current(setting));
          yield return (_text.GoodName(good), GoodIcon(good, 24), () => put(perGood));
          continue;
        }
        yield return (SettingName(setting), null, null);
        foreach (var option in _building.Options(setting)) {
          // The caption names the setting: the button shows only the state.
          var action = new RuleAction(setting, option.Id);
          yield return (option.Label, ActionIcon(action, 24), () => put(action));
        }
        if (setting == Settings.Color) {
          var custom = new RuleAction(setting, "ffffff");
          yield return (_text.T("Color.Custom"), ColorSwatch(custom.State, 24),
              () => Later(() => EditCustomColor(custom, () => put(custom))));
        }
      }
      foreach (var global in new[] { false, true }) {
        var g = global;
        yield return (_text.T(g ? "Picker.GlobalVariables" : "Picker.Variables"), null, null);
        foreach (var name in KnownVariables(g)) {
          var setting = Settings.VariableOf(name, g);
          yield return (name, null, () => put(new RuleAction(setting, "0")));
        }
        yield return (_text.T(g ? "Picker.NewGlobal" : "Picker.NewVariable"), null,
            () => Later(() => AskVariableName(g, put)));
      }
    }

    /// <summary>The game's text box for a new variable's name; its action starts at 0.</summary>
    private void AskVariableName(bool global, Action<RuleAction> put) {
      _inputBox.Create()
          .SetLocalizedMessage(BlockText.Prefix + (global ? "Picker.GlobalNameMessage" : "Picker.VariableNameMessage"))
          .SetDefaultValue("")
          .SetConfirmButton(text => {
            var name = VariableNames.Clean(text);
            if (name.Length == 0) {
              return;
            }
            put(new RuleAction(Settings.VariableOf(name, global), "0"));
            Render();
          })
          .Show();
    }
  }

}
