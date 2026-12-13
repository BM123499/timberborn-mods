using System.Globalization;
using BuildingRules.Core.Blocks;
using BuildingRules.Logic;
using System.Collections.Generic;
using System.Linq;
using Timberborn.GameFactionSystem;
using Timberborn.Goods;
using Timberborn.NeedSpecs;
using Timberborn.Localization;

namespace BuildingRules.UI {

  /// <summary>Blocks in words, for the panel and the editor: "District Planks below 300, again at 200".</summary>
  public class BlockText {
    public const string Prefix = "BuildingRules.";

    private readonly ILoc _loc;
    private readonly IGoodService _goods;
    private readonly DistrictFinder _districts;
    private readonly SignalFinder _signals;
    private readonly FactionNeedService _needs;
    private readonly NeedGroupSpecService _needGroups;

    public BlockText(ILoc loc, IGoodService goods, DistrictFinder districts, FactionNeedService needs,
                     NeedGroupSpecService needGroups, SignalFinder signals) {
      _signals = signals;
      _needs = needs;
      _needGroups = needGroups;
      _loc = loc;
      _goods = goods;
      _districts = districts;
    }

    /// <summary>The beavers' needs that count for wellbeing, in the game's order (the wellbeing window's).</summary>
    public IEnumerable<NeedSpec> Needs => NeedGroups.SelectMany(g => g.Needs);

    /// <summary>
    /// The needs under their group's name ("Basic needs", "Fun"…), groups and needs in the wellbeing window's order;
    /// empty groups left out.
    /// </summary>
    public IEnumerable<(string Title, List<NeedSpec> Needs)> NeedGroups {
      get {
        var needs = _needs.GetBeaverNeeds().Where(n => n.AffectsWellbeing).GroupBy(n => n.Id).Select(g => g.First()).ToList();
        foreach (var group in _needGroups.NeedGroups) {
          var inGroup = needs.Where(n => n.NeedGroupId == group.Id).ToList();
          if (inGroup.Count > 0) {
            yield return (group.DisplayName.Value, inGroup);
          }
        }
      }
    }

    public string NeedName(string need) {
      var spec = string.IsNullOrEmpty(need) ? null : Needs.FirstOrDefault(n => n.Id == need);
      return spec != null ? spec.DisplayName.Value : need ?? "";
    }

    /// <summary>"this district", "all districts", "Ironwood" (after "in").</summary>
    public string DistrictName(DistrictScope scope) =>
        scope.IsAll ? T("Field.AllDistricts") : scope.IsNamed ? T("Field.InDistrict", _districts.NameOf(scope)) : T("Field.ThisDistrict");

    public string T(string key) => _loc.T(Prefix + key);

    public string T(string key, object a) => _loc.T(Prefix + key, a);

    public string T(string key, object a, object b) => _loc.T(Prefix + key, a, b);

    public string T(string key, object a, object b, object c) => _loc.T(Prefix + key, a, b, c);

    public string GroupTitle(GroupKind kind) => T("Group." + kind);

    /// <summary>"Recipe"; for a setting of one good, with the good: "Import Water".</summary>
    public string SettingName(string setting) {
      if (Settings.IsVariable(setting)) {
        return T("Setting." + Settings.Base(setting), Settings.GoodOf(setting) ?? "");
      }
      var good = Settings.GoodOf(setting);
      return good == null ? T("Setting." + setting) : T("Setting." + Settings.Base(setting), GoodName(good));
    }

    /// <summary>A good's name; no good: "its products", or "everything" for what's ready to collect.</summary>
    public string GoodName(string good, Measure measure = Measure.OutputStock) {
      if (string.IsNullOrEmpty(good)) {
        return T(measure == Measure.ReadyToCollect ? "Good.AllReady" : "Good.Products");
      }
      var spec = _goods.GetGoodOrNull(good);
      return spec != null ? spec.PluralDisplayName.Value : good;
    }

    /// <summary>
    /// A measure's name; the water ones by the building's spots: "Water depth" (one spot), "Intake water depth" /
    /// "Outlet water depth", or "Upstream water depth" / "Downstream water depth" (floodgates).
    /// </summary>
    public string MeasureName(Measure measure, WaterNaming water = WaterNaming.Single) {
      if (!WaterMeasures.IsWater(measure)) {
        return T("Measure." + measure);
      }
      var outlet = WaterMeasures.IsOutlet(measure);
      var side = water switch {
        WaterNaming.IntakeOutlet => outlet ? "Outlet." : "Intake.",
        WaterNaming.UpstreamDownstream => outlet ? "Downstream." : "Upstream.",
        _ => outlet ? "Outlet." : "",
      };
      return T("Measure." + side + WaterMeasures.Base(measure));
    }

    public static bool HasGood(Measure measure) =>
        measure is Measure.DistrictStock or Measure.DistrictFillRate or Measure.OutputStock or Measure.InputStock
            or Measure.ReadyToCollect or Measure.DistrictProduced or Measure.DistrictConsumed or Measure.DistrictNet
            or Measure.DistrictCapacity;

    /// <summary>The source's name now (renamed: the new one; gone: the saved one).</summary>
    public string SignalName(SignalCondition signal) {
      var source = _signals.Find(signal.Id, signal.Name);
      return source ? source.AutomatorName : signal.Name.Length > 0 ? signal.Name : T("Field.ChooseSignal");
    }

    /// <summary>A variable's value: up to two decimals, no unit ("12", "0.25", "-3.5").</summary>
    public static string VariableNumber(float value) => value.ToString("0.##", CultureInfo.CurrentCulture);

    /// <summary>"Total of logs wanted", "Lowest of …": how a condition combines a global variable's values.</summary>
    public string CombineName(Combine combine) => T("Combine." + combine);

    /// <summary>A variable a condition or a value reads: its name; a global one with how its values combine.</summary>
    public string VariableRead(MeasureCondition m) => m.Measure == Measure.GlobalVariable
        ? T("Leaf.GlobalVariable", CombineName(m.Combine), m.Good) : m.Good;

    /// <summary>What a value's side reads, in a few words: "District Logs", "logs wanted (total)".</summary>
    public string OperandText(Operand operand, WaterNaming water = WaterNaming.Single) {
      if (operand.IsNumber) {
        return VariableNumber(operand.Number);
      }
      var m = operand.Reading;
      if (VariableMeasures.IsVariable(m.Measure)) {
        return VariableRead(m);
      }
      var what = HasGood(m.Measure) ? T("Leaf.MeasureGood", MeasureName(m.Measure), GoodName(m.Good, m.Measure))
          : m.Measure == Measure.DistrictNeed ? T("Leaf.MeasureGood", MeasureName(m.Measure), NeedName(m.Good))
          : MeasureName(m.Measure, water);
      if (DistrictMeasures.IsDistrict(m.Measure) && !m.District.IsOwn) {
        what = T("Leaf.Where", what, DistrictName(m.District));
      }
      return what;
    }

    /// <summary>A variable action's state: "keep its value", or its formula ("District Logs − 100").</summary>
    public string ValueText(string state, WaterNaming water = WaterNaming.Single) {
      if (ValueExpr.IsKeep(state)) {
        return T("Var.Keep");
      }
      if (!ValueExpr.TryParse(state, out var expr)) {
        return state ?? "";
      }
      var a = OperandText(expr.A, water);
      return expr.Op switch {
        ValueOp.None => a,
        ValueOp.Min or ValueOp.Max => T("Op." + expr.Op + ".Text", a, OperandText(expr.B, water)),
        _ => a + " " + T("Op." + expr.Op) + " " + OperandText(expr.B, water),
      };
    }

    /// <summary>A setting's state in words: a variable's formula, else the building's label for it.</summary>
    public string StateLabel(LogicBuilding building, string setting, string state) =>
        Settings.IsVariable(setting) ? ValueText(state, building.Readings.WaterNaming) : building.StateLabel(setting, state);

    /// <summary>Counts: whole numbers with no unit.</summary>
    public static bool IsCount(Measure measure) =>
        measure is Measure.DistrictStock or Measure.OutputStock or Measure.InputStock or Measure.StockpileStock or Measure.FinishedBatches or Measure.DistrictBeavers
            or Measure.DistrictBots or Measure.DistrictBeds or Measure.DistrictHomeless or Measure.DistrictUnemployed
            or Measure.Workers or Measure.SciencePoints or Measure.Visitors or Measure.DistrictWellbeing
            or Measure.ReadyToCollect or Measure.Residents or Measure.FreeBedsHere or Measure.SpotsToPlant
            or Measure.DayNumber or Measure.CycleNumber or Measure.DistrictCapacity || DistrictMeasures.IsPopulation(measure);

    /// <summary>The unit after a value of the measure, with its space ("", " %", " m").</summary>
    public string Unit(Measure measure) =>
        IsCount(measure) || VariableMeasures.IsVariable(measure) ? "" : " " + T("Unit." + WaterMeasures.Base(measure));

    public static string Number(Measure measure, float value) => WaterMeasures.Base(measure) switch {
      _ when IsCount(measure) => value.ToString("0", CultureInfo.CurrentCulture),
      Measure.Variable or Measure.GlobalVariable => VariableNumber(value),
      Measure.DistrictFillRate or Measure.StockpileFill or Measure.DistrictNeed or Measure.WaterContamination or Measure.BatteryCharge or Measure.PowerMet or Measure.PowerSupply
          or Measure.PowerDemand or Measure.Productivity or Measure.ProductionProgress
          or Measure.ConstructionProgress or Measure.BreedingProgress
          or Measure.HazardDuration or Measure.OwnPowerOutput or Measure.PowerSurplus or Measure.BatteryStored
          or Measure.BatteryCapacity => value.ToString("0", CultureInfo.CurrentCulture),
      // Averages per day: 12.3.
      Measure.DistrictProduced or Measure.DistrictConsumed or Measure.DistrictNet => value.ToString("0.#", CultureInfo.CurrentCulture),
      // Up to two decimals: 0.3 m, 0.25 m, 1.5 m³/s.
      _ => value.ToString("0.0#", CultureInfo.CurrentCulture),
    };

    public string Value(Measure measure, float value) => Number(measure, value) + Unit(measure);

    public string Seasons(Season seasons) {
      var parts = new System.Collections.Generic.List<string>();
      foreach (var s in new[] { Season.Temperate, Season.Drought, Season.Badtide }) {
        if ((seasons & s) != 0) {
          parts.Add(T("Season." + s));
        }
      }
      return parts.Count == 0 ? T("Season.None") : string.Join(" " + T("Or") + " ", parts);
    }

    public static string Hours(float h) {
      var hours = (int) h;
      var minutes = (int) ((h - hours) * 60f + 0.5f);
      return $"{hours:00}:{minutes:00}";
    }

    /// <summary>One line for a block (groups: their title). <paramref name="stateLabel"/> names a setting's state.</summary>
    public string Describe(Node node, System.Func<string, string, string> stateLabel = null,
                           WaterNaming water = WaterNaming.Single) {
      switch (node) {
        case Group g:
          return g.Kind is GroupKind.AtLeast or GroupKind.AtMost
              ? T("Group." + g.Kind + "N", g.Count) : GroupTitle(g.Kind);
        case MeasureCondition m: {
          var what = VariableMeasures.IsVariable(m.Measure) ? T("Leaf.MeasureGood", MeasureName(m.Measure), VariableRead(m))
              : HasGood(m.Measure) ? T("Leaf.MeasureGood", MeasureName(m.Measure), GoodName(m.Good, m.Measure))
              : m.Measure == Measure.DistrictNeed ? T("Leaf.MeasureGood", MeasureName(m.Measure), NeedName(m.Good))
              : MeasureName(m.Measure, water);
          if (DistrictMeasures.IsDistrict(m.Measure)) {
            what = T("Leaf.Where", what, DistrictName(m.District));
          }
          if (DistrictMeasures.IsDaily(m.Measure)) {
            what = T("Leaf.Averaged", what, T(m.Days == 1 ? "Field.Day" : "Field.Days", m.Days));
          }
          var cmp = T("Leaf." + m.Direction, what, Value(m.Measure, m.Threshold), Value(m.Measure, m.Upper));
          return m.Restart.HasValue ? T("Leaf.Again", cmp, Value(m.Measure, m.Restart.Value)) : cmp;
        }
        case InputsCondition:
          return T("Leaf.Inputs");
        case SeasonCondition s:
          return T("Leaf.Season", Seasons(s.Seasons));
        case HoursCondition h:
          return T("Leaf.Hours", Hours(h.From), Hours(h.To));
        case WorkingHoursCondition w:
          return T(w.Working ? "Leaf.WorkingHours" : "Leaf.NonWorkingHours");
        case ConstantCondition c:
          return T(c.Value ? "Leaf.True" : "Leaf.False");
        case WireCondition x:
          return T(x.NotWired ? "Leaf.WireNone" : x.On ? "Leaf.WireOn" : "Leaf.WireOff");
        case SignalCondition g:
          return T(g.On ? "Leaf.SignalOn" : "Leaf.SignalOff", SignalName(g));
        case BuildingStateCondition b:
          return T("Leaf.BuildingState", T("State." + b.State));
        case SettingCondition { IsRange: true } t:
          return T("Leaf.SettingRange", SettingName(t.Setting), NumberLabel(t.Setting, t.From.Value, stateLabel),
              NumberLabel(t.Setting, t.To.Value, stateLabel));
        case SettingCondition t:
          return T("Leaf.Setting", SettingName(t.Setting), stateLabel?.Invoke(t.Setting, t.State) ?? t.State);
        default:
          return "?";
      }
    }

    /// <summary>A number setting's value as its state label ("4 m"); its id is the number in invariant culture.</summary>
    private static string NumberLabel(string setting, float value, System.Func<string, string, string> stateLabel) {
      var id = value.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
      return stateLabel?.Invoke(setting, id) ?? id;
    }

    /// <summary>The live reading of a block, or null.</summary>
    public string Reading(Condition condition, float? reading, IReadings readings,
                          System.Func<string, string, string> stateLabel = null) {
      switch (condition) {
        case MeasureCondition m:
          return reading.HasValue ? T("Reading.Now", Value(m.Measure, reading.Value)) : T("Reading.None");
        case HoursCondition:
        case WorkingHoursCondition:
          return reading.HasValue ? T("Reading.Now", Hours(reading.Value)) : null;
        case SeasonCondition:
          return T("Reading.Now", Seasons(readings.Season));
        case WireCondition:
          return T("Reading.Now", T("Wire." + readings.Wire));
        case SignalCondition g:
          return readings.Signal(g.Id, g.Name) is { } on ? T("Reading.Now", T(on ? "Wire.On" : "Wire.Off")) : T("Reading.None");
        case BuildingStateCondition b:
          return readings.Is(b.State) switch {
            true => T("Reading.Yes"),
            false => T("Reading.No"),
            _ => T("Reading.None"),
          };
        case SettingCondition t: {
          var now = readings.StateOf(t.Setting);
          return now == null ? T("Reading.None") : T("Reading.Now", stateLabel?.Invoke(t.Setting, now) ?? now);
        }
        case InputsCondition:
          return readings.InputsAvailable switch {
            true => T("Reading.InputsYes"),
            false => T("Reading.InputsNo"),
            _ => T("Reading.None"),
          };
        default:
          return null;
      }
    }
  }
}
