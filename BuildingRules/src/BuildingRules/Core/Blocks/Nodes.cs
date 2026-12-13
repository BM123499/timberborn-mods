using System;
using System.Collections.Generic;
using System.Globalization;

namespace BuildingRules.Core.Blocks {

  /// <summary>A block of a building's program: a logic container (<see cref="Group"/>) or an atomic condition.</summary>
  public abstract class Node {
    /// <summary>The block and every block inside it, depth first.</summary>
    public static IEnumerable<Node> Walk(Node node) {
      if (node == null) {
        yield break;
      }
      yield return node;
      if (node is Group group) {
        foreach (var child in group.Children) {
          foreach (var n in Walk(child)) {
            yield return n;
          }
        }
      }
    }

  }

  public enum GroupKind {
    /// <summary>True when every child is true (or it has none).</summary>
    All,
    /// <summary>True when at least one child is true (false when it has none).</summary>
    Any,
    /// <summary>True when no child is true (or it has none).</summary>
    None,
    /// <summary>True when <see cref="Group.Count"/> children or more are true.</summary>
    AtLeast,
    /// <summary>True when <see cref="Group.Count"/> children or fewer are true.</summary>
    AtMost,
  }

  /// <summary>ALL OF / ANY OF / NONE OF: holds conditions and other groups, to any depth.</summary>
  public sealed class Group : Node {
    public GroupKind Kind;
    /// <summary>How many, for <see cref="GroupKind.AtLeast"/> and <see cref="GroupKind.AtMost"/>.</summary>
    public int Count = 1;
    public readonly List<Node> Children = new();

    public Group(GroupKind kind, params Node[] children) {
      Kind = kind;
      Children.AddRange(children);
    }
  }

  /// <summary>An atomic block: reads one thing about the building or the world and says true or false.</summary>
  public abstract class Condition : Node {
    /// <summary>Evaluates against <paramref name="readings"/>; <paramref name="reading"/> is the value shown on the
    /// block (null when there is nothing to show or it can't be read here, then the result is false).</summary>
    public abstract bool Evaluate(IReadings readings, out float? reading);
  }

  /// <summary>Numbers a building or the world can report.</summary>
  public enum Measure {
    /// <summary>Available stock of a good in the building's district.</summary>
    DistrictStock,
    /// <summary>How full the district's storage for a good is, 0..100 %.</summary>
    DistrictFillRate,
    /// <summary>Stock of a good in this building (no good: the current recipe's products together).</summary>
    OutputStock,
    /// <summary>Stock of an ingredient in this building.</summary>
    InputStock,
    /// <summary>Water depth at the building, m.</summary>
    WaterDepth,
    /// <summary>Water flow at the building, m/s (cubes/s in the game).</summary>
    WaterFlow,
    /// <summary>Water contamination at the building, 0..100 %.</summary>
    WaterContamination,
    /// <summary>Days until the next hazardous season starts (0 during one).</summary>
    DaysUntilHazard,
    /// <summary>Days until the next temperate season starts (0 during one).</summary>
    DaysUntilTemperate,
    /// <summary>Power the building's network makes, hp.</summary>
    PowerSupply,
    /// <summary>Power the building's network needs, hp.</summary>
    PowerDemand,
    /// <summary>How full the batteries of the building's network are, 0..100 %.</summary>
    BatteryCharge,
    /// <summary>Beavers in the district, adults and kits.</summary>
    DistrictBeavers,
    /// <summary>Bots in the district.</summary>
    DistrictBots,
    /// <summary>Beds in the district's homes, taken or free.</summary>
    DistrictBeds,
    /// <summary>Beavers in the district without a bed.</summary>
    DistrictHomeless,
    /// <summary>Beavers in the district who could work and have no job.</summary>
    DistrictUnemployed,
    /// <summary>Workers assigned to this building.</summary>
    Workers,
    /// <summary>Science points.</summary>
    SciencePoints,
    /// <summary>
    /// The water at the building's second spot: a pump's or a valve's outlet, a floodgate's downstream side, a
    /// discharge (the three above are its intake, upstream side, or only spot).
    /// </summary>
    OutletDepth,
    OutletFlow,
    OutletContamination,
    /// <summary>
    /// A good made in the district per day (the game's statistics: counted at each dawn), on average over the
    /// condition's <see cref="MeasureCondition.Days"/>.
    /// </summary>
    DistrictProduced,
    /// <summary>A good used in the district per day, on average (like <see cref="DistrictProduced"/>).</summary>
    DistrictConsumed,
    /// <summary>Made minus used per day, on average: below 0 when the district uses more than it makes.</summary>
    DistrictNet,
    /// <summary>Beavers using this attraction now.</summary>
    Visitors,
    /// <summary>Hours until this attraction runs out of the goods it uses (the game's "supply for N hours").</summary>
    SupplyHours,
    /// <summary>The district's average wellbeing, as the game's wellbeing window shows it.</summary>
    DistrictWellbeing,
    /// <summary>
    /// Of the district's beavers, the share with one need met (its id in <see cref="MeasureCondition.Good"/>),
    /// 0..100 %, as the game's wellbeing window counts it.
    /// </summary>
    DistrictNeed,
    /// <summary>How much of the power its network needs it gets, 0..100 % (batteries included), as the game slows
    /// powered buildings by.</summary>
    PowerMet,
    /// <summary>
    /// Units of a good ready on the plants in this building's range that it may collect (a gatherer's flag, a
    /// farmhouse), including plants a beaver is already heading to; no good: all its goods together.
    /// </summary>
    ReadyToCollect,
    /// <summary>
    /// The workshop's productivity over the last day, 0..100 %: of its assigned workers, the share working during
    /// working hours (the game's "Productivity" in the building panel).
    /// </summary>
    Productivity,
    /// <summary>How far the item being made is, 0..100 % (the game's production progress bar).</summary>
    ProductionProgress,
    /// <summary>A variable of this building (its name in <see cref="MeasureCondition.Good"/>); never set: 0.</summary>
    Variable,
    /// <summary>
    /// A global variable (its name in <see cref="MeasureCondition.Good"/>): the values of the buildings that set it,
    /// combined as <see cref="MeasureCondition.Combine"/> says.
    /// </summary>
    GlobalVariable,
    /// <summary>All goods currently in this building's storage.</summary>
    StockpileStock,
    /// <summary>How full this building's storage is, 0..100 %.</summary>
    StockpileFill,
    /// <summary>Completed production cycles since this workshop's recipe last changed.</summary>
    FinishedBatches,
    /// <summary>How far this building's construction is, 0..100 % (100 once built).</summary>
    ConstructionProgress,
    /// <summary>How far a breeding pod's beaver has grown, 0..100 % (back to 0 when it is born).</summary>
    BreedingProgress,
    /// <summary>A stream gauge's greatest water depth since its last reset.</summary>
    GreatestWaterDepth,
    /// <summary>District: beavers and bots.</summary>
    DistrictPopulation,
    /// <summary>District: adults only.</summary>
    DistrictAdults,
    /// <summary>District: children only.</summary>
    DistrictChildren,
    /// <summary>District: beds taken.</summary>
    DistrictOccupiedBeds,
    /// <summary>District: beds nobody has.</summary>
    DistrictFreeBeds,
    /// <summary>District: beaver jobs, taken or not.</summary>
    DistrictJobs,
    /// <summary>District: beavers with a job (bots not counted).</summary>
    DistrictEmployed,
    /// <summary>District: beaver jobs nobody has.</summary>
    DistrictVacancies,
    /// <summary>District: beavers who can have a job, healthy or not.</summary>
    DistrictWorkers,
    /// <summary>District: beavers able to work.</summary>
    DistrictHealthyWorkers,
    /// <summary>District: beavers refusing work (sick, contaminated...).</summary>
    DistrictUnhealthyWorkers,
    /// <summary>District: adults and kits.</summary>
    DistrictContaminated,
    /// <summary>District: adults only.</summary>
    DistrictContaminatedAdults,
    /// <summary>District: children only.</summary>
    DistrictContaminatedChildren,
    /// <summary>Beavers living in it.</summary>
    Residents,
    /// <summary>Beds nobody has.</summary>
    FreeBedsHere,
    /// <summary>Marked tiles in range ready to plant.</summary>
    SpotsToPlant,
    /// <summary>The game's day count.</summary>
    DayNumber,
    /// <summary>The game's cycle count.</summary>
    CycleNumber,
    /// <summary>How many days this cycle's drought or badtide lasts; 0: there is none.</summary>
    HazardDuration,
    /// <summary>A generator's own power output now, hp.</summary>
    OwnPowerOutput,
    /// <summary>The network's supply minus its demand, hp (below 0: short of power).</summary>
    PowerSurplus,
    /// <summary>Energy in the network's batteries, hp·h.</summary>
    BatteryStored,
    /// <summary>What the network's batteries can hold, hp·h.</summary>
    BatteryCapacity,
    /// <summary>How much of a good the district's storage can hold.</summary>
    DistrictCapacity,
  }

  public static class VariableMeasures {
    public static bool IsVariable(Measure m) => m is Measure.Variable or Measure.GlobalVariable;
  }

  /// <summary>The measures about a district: they read the building's district, or all of them together.</summary>
  /// <summary>
  /// Which district a district measure reads: the building's own (the default), all of them together, or one
  /// chosen district, kept by its id (it follows a rename) and its name (it finds the same name in another game).
  /// </summary>
  public readonly struct DistrictScope : IEquatable<DistrictScope> {
    public static readonly DistrictScope Own = default;
    public static readonly DistrictScope All = new(true, "", "");

    public readonly bool IsAll;
    public readonly string Id;
    public readonly string Name;

    private DistrictScope(bool all, string id, string name) {
      IsAll = all;
      Id = id ?? "";
      Name = name ?? "";
    }

    public static DistrictScope Named(string id, string name) => new(false, id, name);

    public bool IsNamed => !IsAll && (!string.IsNullOrEmpty(Id) || !string.IsNullOrEmpty(Name));

    public bool IsOwn => !IsAll && !IsNamed;

    public bool Equals(DistrictScope other) =>
        IsAll == other.IsAll && (Id ?? "") == (other.Id ?? "") && (Name ?? "") == (other.Name ?? "");

    public override bool Equals(object obj) => obj is DistrictScope other && Equals(other);

    public override int GetHashCode() => (IsAll, Id ?? "", Name ?? "").GetHashCode();
  }

  public static class DistrictMeasures {
    /// <summary>The longest average of a daily measure, days.</summary>
    public const int MaxDays = 30;

    public static bool IsDistrict(Measure m) =>
        m is Measure.DistrictStock or Measure.DistrictFillRate or Measure.DistrictProduced or Measure.DistrictConsumed
            or Measure.DistrictNet or Measure.DistrictBeavers or Measure.DistrictBots or Measure.DistrictBeds
            or Measure.DistrictHomeless or Measure.DistrictUnemployed or Measure.DistrictWellbeing
            or Measure.DistrictNeed or Measure.DistrictCapacity || IsPopulation(m);

    /// <summary>The population counter's counts.</summary>
    public static bool IsPopulation(Measure m) => m is Measure.DistrictPopulation or Measure.DistrictAdults or Measure.DistrictChildren or Measure.DistrictOccupiedBeds
        or Measure.DistrictFreeBeds or Measure.DistrictJobs or Measure.DistrictEmployed or Measure.DistrictVacancies
        or Measure.DistrictWorkers or Measure.DistrictHealthyWorkers or Measure.DistrictUnhealthyWorkers or Measure.DistrictContaminated
        or Measure.DistrictContaminatedAdults or Measure.DistrictContaminatedChildren;

    /// <summary>Per-day measures, averaged over some days.</summary>
    public static bool IsDaily(Measure m) =>
        m is Measure.DistrictProduced or Measure.DistrictConsumed or Measure.DistrictNet;
  }

  /// <summary>How a building names its water spots.</summary>
  public enum WaterNaming {
    /// <summary>One spot: "Water depth" (a water wheel); a discharge's lone outlet is still "Outlet".</summary>
    Single,
    /// <summary>"Intake …" / "Outlet …": pumps, showers, valves.</summary>
    IntakeOutlet,
    /// <summary>"Upstream …" / "Downstream …": floodgates.</summary>
    UpstreamDownstream,
  }

  public static class WaterMeasures {
    public static bool IsWater(Measure m) => m is Measure.WaterDepth or Measure.WaterFlow or Measure.WaterContamination
        or Measure.OutletDepth or Measure.OutletFlow or Measure.OutletContamination;

    public static bool IsOutlet(Measure m) => m is Measure.OutletDepth or Measure.OutletFlow or Measure.OutletContamination;

    /// <summary>The intake measure of the same kind (an outlet's depth: <see cref="Measure.WaterDepth"/>); others unchanged.</summary>
    public static Measure Base(Measure m) => m switch {
      Measure.OutletDepth => Measure.WaterDepth,
      Measure.OutletFlow => Measure.WaterFlow,
      Measure.OutletContamination => Measure.WaterContamination,
      _ => m,
    };

    /// <summary>The outlet measure of the same kind.</summary>
    public static Measure Outlet(Measure m) => m switch {
      Measure.WaterDepth => Measure.OutletDepth,
      Measure.WaterFlow => Measure.OutletFlow,
      Measure.WaterContamination => Measure.OutletContamination,
      _ => m,
    };
  }

  public enum Direction {
    Below,
    Above,
    AtMost,
    AtLeast,
    Exactly,
    /// <summary>From <see cref="MeasureCondition.Threshold"/> to <see cref="MeasureCondition.Upper"/>, both included.</summary>
    Between,
    Different,
    /// <summary>Under or over the range of <see cref="Between"/>.</summary>
    Outside,
  }

  /// <summary>
  /// "District Planks below 300, again under 200": compares a measure with a threshold. With a
  /// <see cref="Restart"/> value it latches: once it turned false it turns true again only past the restart
  /// value (below: at or under it; above: at or over it), so buildings don't flip on and off around one value.
  /// </summary>
  public sealed class MeasureCondition : Condition {
    public Measure Measure;
    /// <summary>Good id for the stock measures; empty for the others (and for "all products" output).</summary>
    public string Good = "";
    public Direction Direction;
    public float Threshold;
    /// <summary>Null: no latch. Below: under <see cref="Threshold"/>; above: over it.</summary>
    public float? Restart;
    /// <summary>The second number of <see cref="Direction.Between"/>.</summary>
    public float Upper;
    /// <summary>The latch: the result last time (only used with <see cref="Restart"/>). Saved with the program.</summary>
    public bool Latched = true;
    /// <summary>District measures: which district (the building's own, all together, or one by name).</summary>
    public DistrictScope District;
    /// <summary>Daily measures: the days averaged, 1 (the last day) to <see cref="DistrictMeasures.MaxDays"/>.</summary>
    public int Days = 1;
    /// <summary>A global variable: how the buildings' values are combined.</summary>
    public Combine Combine;

    public MeasureCondition(Measure measure, string good, Direction direction, float threshold, float? restart = null) {
      Measure = measure;
      Good = good ?? "";
      Direction = direction;
      Threshold = threshold;
      Restart = restart;
    }

    /// <summary>The measure's value now (null: it can't be read here).</summary>
    public float? ReadValue(IReadings readings) => Measure switch {
      Measure.Variable => readings.Variable(Good, false, Combine.Total),
      Measure.GlobalVariable => readings.Variable(Good, true, Combine),
      _ => readings.Read(Measure, Good, DistrictMeasures.IsDistrict(Measure) ? District : DistrictScope.Own,
          DistrictMeasures.IsDaily(Measure) ? Days : 1),
    };

    /// <summary>True for the comparisons that have a side (so a restart value makes sense).</summary>
    public static bool Ordered(Direction d) =>
        d is Direction.Below or Direction.Above or Direction.AtMost or Direction.AtLeast;

    /// <summary>True for the comparisons with two numbers.</summary>
    public static bool Ranged(Direction d) => d is Direction.Between or Direction.Outside;

    private bool InRange(float v) => v >= Math.Min(Threshold, Upper) - 0.001f && v <= Math.Max(Threshold, Upper) + 0.001f;

    /// <summary>True for Below and At most: the value has to stay under.</summary>
    public static bool Downward(Direction d) => d is Direction.Below or Direction.AtMost;

    private bool Passes(float v) => Direction switch {
      Direction.Below => v < Threshold,
      Direction.Above => v > Threshold,
      Direction.AtMost => v <= Threshold,
      Direction.AtLeast => v >= Threshold,
      // Readings are floats: "exactly" is to the two decimals shown.
      Direction.Exactly => Math.Abs(v - Threshold) <= 0.005f,
      Direction.Different => Math.Abs(v - Threshold) > 0.005f,
      Direction.Between => InRange(v),
      _ => !InRange(v),
    };

    /// <summary>
    /// Whether the restart value does anything: it has to be under the threshold for "below" and over it for
    /// "above". On the other side the block would flip on every check, so it counts as none.
    /// </summary>
    public bool Latches => Restart is { } r && Ordered(Direction) && (Downward(Direction) ? r < Threshold : r > Threshold);

    public override bool Evaluate(IReadings readings, out float? reading) {
      reading = ReadValue(readings);
      if (reading == null) {
        return false;
      }
      var v = reading.Value;
      if (!Latches) {
        return Passes(v);
      }
      var restart = Restart.Value;
      Latched = Latched ? Passes(v) : Downward(Direction) ? v <= restart : v >= restart;
      return Latched;
    }
  }

  /// <summary>True when one production cycle's ingredients are here or in the district's available stock.</summary>
  public sealed class InputsCondition : Condition {
    public override bool Evaluate(IReadings readings, out float? reading) {
      reading = null;
      return readings.InputsAvailable == true;
    }
  }

  [Flags]
  public enum Season {
    None = 0,
    Temperate = 1,
    Drought = 2,
    Badtide = 4,
  }

  /// <summary>True during any of the chosen seasons.</summary>
  public sealed class SeasonCondition : Condition {
    public Season Seasons;

    public SeasonCondition(Season seasons) {
      Seasons = seasons;
    }

    public override bool Evaluate(IReadings readings, out float? reading) {
      reading = null;
      return (readings.Season & Seasons) != 0;
    }
  }

  /// <summary>True from <see cref="From"/> to <see cref="To"/> hours (wrapping past midnight when To &lt; From).</summary>
  public sealed class HoursCondition : Condition {
    public float From;
    public float To;

    public HoursCondition(float from, float to) {
      From = from;
      To = to;
    }

    public override bool Evaluate(IReadings readings, out float? reading) {
      var h = readings.HoursToday;
      reading = h;
      return From <= To ? h >= From && h < To : h >= From || h < To;
    }
  }

  /// <summary>True during the beavers' working hours (or outside them).</summary>
  public sealed class WorkingHoursCondition : Condition {
    public bool Working;

    public WorkingHoursCondition(bool working) {
      Working = working;
    }

    public override bool Evaluate(IReadings readings, out float? reading) {
      reading = readings.HoursToday;
      var working = readings.HoursToday < readings.WorkEndHours;
      return working == Working;
    }
  }

  /// <summary>Always true, or always false: a rule that always applies, or one switched off by its condition.</summary>
  public sealed class ConstantCondition : Condition {
    public bool Value;

    public ConstantCondition(bool value) {
      Value = value;
    }

    public override bool Evaluate(IReadings readings, out float? reading) {
      reading = null;
      return Value;
    }
  }

  /// <summary>Something about this building that is true or not.</summary>
  public enum BuildingState {
    /// <summary>It lacks ingredients for a production cycle (here, not counting the district).</summary>
    MissingInputs,
    /// <summary>There is no room here for the current recipe's products.</summary>
    OutputFull,
    /// <summary>It needs power and doesn't have it.</summary>
    NoPower,
    /// <summary>An attraction with every place taken.</summary>
    Full,
  }

  /// <summary>"This building: output full". False when it doesn't apply to the building.</summary>
  public sealed class BuildingStateCondition : Condition {
    public BuildingState State;

    public BuildingStateCondition(BuildingState state) {
      State = state;
    }

    public override bool Evaluate(IReadings readings, out float? reading) {
      reading = null;
      return readings.Is(State) == true;
    }
  }

  /// <summary>
  /// "This building's recipe is Grilled potatoes": one of its settings (<see cref="Settings"/>) is in a state now,
  /// whoever set it (a rule, the player, the game's automation). False when the building hasn't that setting.
  /// A number setting (floodgate height, a valve, an angle, a radius) is a range instead: "between From and To"
  /// (both included); its states are numbers in invariant culture, and one that isn't ("no limit") is outside.
  /// </summary>
  public sealed class SettingCondition : Condition {
    public string Setting;
    public string State;
    public float? From;
    public float? To;

    public SettingCondition(string setting, string state) {
      Setting = setting ?? "";
      State = state ?? "";
    }

    public static SettingCondition Range(string setting, float from, float to) =>
        new(setting, "") { From = Math.Min(from, to), To = Math.Max(from, to) };

    public bool IsRange => From.HasValue && To.HasValue;

    public override bool Evaluate(IReadings readings, out float? reading) {
      reading = null;
      var now = readings.StateOf(Setting);
      if (now == null) {
        return false;
      }
      if (!IsRange) {
        return now == State;
      }
      if (!float.TryParse(now, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)) {
        return false;
      }
      reading = value;
      // A hair of slack: ids are rounded to two decimals.
      return value >= From.Value - 0.001f && value <= To.Value + 0.001f;
    }
  }

  public enum WireState {
    Disconnected,
    Off,
    On,
  }

  /// <summary>Reads the game's automation input of this building: a sensor or relay wired to it.</summary>
  public sealed class WireCondition : Condition {
    public bool On;
    /// <summary>True: matches when nothing is wired to the building (then <see cref="On"/> is ignored).</summary>
    public bool NotWired;

    public WireCondition(bool on, bool notWired = false) {
      On = on;
      NotWired = notWired;
    }

    public override bool Evaluate(IReadings readings, out float? reading) {
      reading = null;
      var state = readings.Wire;
      if (NotWired) {
        return state == WireState.Disconnected;
      }
      return On ? state == WireState.On : state == WireState.Off;
    }
  }

  /// <summary>Another building's on / off signal (a lever, a sensor), read without a wire.</summary>
  public sealed class SignalCondition : Condition {
    /// <summary>The source's entity id and name; both empty: none chosen yet.</summary>
    public string Id = "";
    public string Name = "";
    public bool On = true;

    public override bool Evaluate(IReadings readings, out float? reading) {
      reading = null;
      // Gone or not chosen: neither on nor off.
      return readings.Signal(Id, Name) == On;
    }
  }
}
