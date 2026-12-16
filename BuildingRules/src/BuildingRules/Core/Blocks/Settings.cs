using System;

namespace BuildingRules.Core.Blocks {

  /// <summary>The ids of the settings a rule can set, and the states of "works".</summary>
  public static class Settings {
    public const string Works = "works";
    public const string Recipe = "recipe";
    public const string Gate = "gate";
    public const string Floodgate = "floodgate";
    public const string Workers = "workers";
    /// <summary>Who works there: beavers or bots.</summary>
    public const string WorkerType = "workertype";
    public const string Priority = "priority";
    public const string Haulers = "haulers";
    /// <summary>A storage's mode (accept / empty / obtain / supply); "emptying" from when it was only that.</summary>
    public const string Emptying = "emptying";
    public const string Clutch = "clutch";
    public const string FillValve = "fillvalve";
    public const string Valve = "valve";
    /// <summary>A pump's fluid (both / water / badwater), flow rate and pipe depth limit.</summary>
    public const string PumpFluid = "pumpfluid";
    public const string PumpFlow = "pumpflow";
    public const string PumpDepth = "pumpdepth";
    public const string Lever = "lever";
    /// <summary>The colour of a building's light (a lever, an indicator, a lantern…): a hex colour, or "default".</summary>
    public const string Color = "color";
    public const string Planting = "planting";
    public const string Gathering = "gathering";
    /// <summary>A farmhouse: planting first or harvesting first.</summary>
    public const string FarmWork = "farmwork";
    /// <summary>A district centre's default worker type (beavers or bots) for the workplaces built in it.</summary>
    public const string DistrictWorkerType = "districtworkertype";
    /// <summary>A water source regulator: open or closed.</summary>
    public const string Regulator = "regulator";
    /// <summary>A water source's strength (dev mode only, as in the game).</summary>
    public const string WaterStrength = "waterstrength";
    /// <summary>A stream gauge's greatest depth: keep it, or reset it.</summary>
    public const string ResetDepth = "resetdepth";
    /// <summary>A warning on the building: none, an icon, or an icon and an alert.</summary>
    public const string Notice = "notice";
    /// <summary>A powered workshop's power use, 0..100 % (it works at most that fast); ours alone, like the warning.</summary>
    public const string PowerUse = "poweruse";
    /// <summary>A district's import of a good (off / auto / forced): "import/Water", one setting per good.</summary>
    public const string Import = "import";
    /// <summary>A district's export of a good: the fill rate over which it exports, or none; "export/Water".</summary>
    public const string Export = "export";
    /// <summary>
    /// A district centre's migration, per group (the game's migration panel): the minimum population, and whether
    /// the group may leave or arrive.
    /// </summary>
    public const string AdultsMinimum = "adultsminimum";
    public const string AdultsEmigration = "adultsemigration";
    public const string AdultsImmigration = "adultsimmigration";
    public const string ChildrenMinimum = "childrenminimum";
    public const string ChildrenEmigration = "childrenemigration";
    public const string ChildrenImmigration = "childrenimmigration";
    public const string BotsMinimum = "botsminimum";
    public const string BotsEmigration = "botsemigration";
    public const string BotsImmigration = "botsimmigration";
    public const string ContaminatedMinimum = "contaminatedminimum";
    public const string ContaminatedEmigration = "contaminatedemigration";
    public const string ContaminatedImmigration = "contaminatedimmigration";
    /// <summary>The good a single-good storage accepts (a tank, a pile, a warehouse).</summary>
    public const string StoredGood = "storedgood";
    /// <summary>A firework launcher's firework, how it fires (once per signal / continuously) and its aim.</summary>
    public const string Firework = "firework";
    public const string FireworkMode = "fireworkmode";
    public const string FireworkHeading = "fireworkheading";
    public const string FireworkPitch = "fireworkpitch";
    public const string FireworkDistance = "fireworkdistance";
    /// <summary>Dynamite or an unstable core: wait, or detonate.</summary>
    public const string Detonate = "detonate";
    /// <summary>An unstable core's explosion radius.</summary>
    public const string CoreRadius = "coreradius";
    /// <summary>A variable of this building, "var/Name"; its state is a <see cref="ValueExpr"/> (or "keep").</summary>
    public const string Local = "var";
    /// <summary>A global variable, "global/Name": each building that sets it keeps its own value.</summary>
    public const string Global = "global";

    public static bool IsVariable(string setting) => HasBase(setting, Local) || HasBase(setting, Global);

    public static bool IsGlobal(string setting) => HasBase(setting, Global);

    /// <summary>
    /// Base(setting) == @base (which has no separator), without making the substring: it runs every evaluation.
    /// </summary>
    private static bool HasBase(string setting, string @base) =>
        setting != null && setting.Length >= @base.Length
        && (setting.Length == @base.Length || setting[@base.Length] == GoodSeparator)
        && string.CompareOrdinal(setting, 0, @base, 0, @base.Length) == 0;

    public static string VariableOf(string name, bool global) => ForGood(global ? Global : Local, name);

    public const string Work = "work";
    public const string Pause = "pause";

    /// <summary>The order settings are listed in.</summary>
    public static readonly string[] Order = {
        Works, Recipe, PowerUse, Gate, Floodgate, FillValve, Valve, Regulator, WaterStrength, ResetDepth, PumpFluid, PumpFlow, PumpDepth, Clutch, Lever, Color, FarmWork, Planting, Gathering, StoredGood, Firework, FireworkMode,
        FireworkHeading, FireworkPitch, FireworkDistance, Detonate, CoreRadius, Import, Export,
        AdultsMinimum, AdultsEmigration, AdultsImmigration,
        ChildrenMinimum, ChildrenEmigration, ChildrenImmigration,
        BotsMinimum, BotsEmigration, BotsImmigration,
        ContaminatedMinimum, ContaminatedEmigration, ContaminatedImmigration,
       DistrictWorkerType, WorkerType, Workers, Priority,
        Haulers, Emptying, Local, Global, Notice,
    };

    /// <summary>Between a setting and its good: "import/Water".</summary>
    public const char GoodSeparator = '/';

    public static string ForGood(string setting, string good) => setting + GoodSeparator + good;

    /// <summary>The setting without its good: "import" for "import/Water".</summary>
    public static string Base(string setting) {
      var index = setting.IndexOf(GoodSeparator);
      return index < 0 ? setting : setting.Substring(0, index);
    }

    /// <summary>The good of a setting that has one ("Water" for "import/Water"), else null.</summary>
    public static string GoodOf(string setting) {
      var index = setting.IndexOf(GoodSeparator);
      return index < 0 ? null : setting.Substring(index + 1);
    }

    public static int Rank(string setting) {
      var index = Array.IndexOf(Order, Base(setting));
      return index < 0 ? Order.Length : index;
    }

    /// <summary>In <see cref="Order"/>; the settings of one kind by their good.</summary>
    public static int Compare(string a, string b) {
      var rank = Rank(a).CompareTo(Rank(b));
      return rank != 0 ? rank : string.CompareOrdinal(a, b);
    }
  }

}
