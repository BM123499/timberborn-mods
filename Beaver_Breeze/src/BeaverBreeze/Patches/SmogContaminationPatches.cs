using System.Reflection;
using System.Runtime.CompilerServices;
using BeaverBreeze.Wind;
using HarmonyLib;
using Timberborn.BaseComponentSystem;
using Timberborn.BeaverContaminationSystem;
using Timberborn.BlockSystem;
using Timberborn.Effects;
using Timberborn.EnterableSystem;
using Timberborn.NeedSystem;
using Timberborn.Navigation;
using Timberborn.WaterSystem;
using UnityEngine;
using Random = UnityEngine.Random;

namespace BeaverBreeze.Patches {
  /// <summary>
  /// Captures, each tick before the game's soil task runs (main thread), last tick's contamination
  /// candidates and the game's spreading rate, so smog can ramp up like badwater does.
  /// </summary>
  [HarmonyPatch]
  internal static class SmogSoilRampCapture {

    private const string StarterTypeName = "Timberborn.SoilContaminationSystem.SoilContaminationSimulationTaskStarter";

    /// <summary>Last tick's candidates (read by worker threads during the soil task); null until captured.</summary>
    internal static volatile float[] LastTickCandidates;

    /// <summary>The game's per-tick rise limit of a candidate toward a source (vanilla 0.066).</summary>
    internal static float SpreadingRate = 0.066f;

    private static readonly MethodBase Target =
        PatchTarget.Find(StarterTypeName, "StartTask", "smog on soil will not ramp up gradually");
    private static readonly FieldInfo SpreadingRateField =
        AccessTools.Field(AccessTools.TypeByName(StarterTypeName), "_contaminationSpreadingRate");

    private static bool Prepare() => Target != null;

    private static MethodBase TargetMethod() => Target;

    private static void Prefix(object __instance, float[] lastTickContaminationCandidates) {
      LastTickCandidates = lastTickContaminationCandidates;
      if (SpreadingRateField?.GetValue(__instance) is float rate && rate > 0f) {
        SpreadingRate = rate;
      }
    }

  }

  /// <summary>
  /// Soil under smog: the game's soil contamination candidate per terrain column (computed on worker
  /// threads) becomes at least the published smog level, rising at most by the game's spreading rate
  /// per tick (as toward badwater). From there the game's own rules apply (equalisation toward the
  /// candidate, spreading to neighbours, decay, effects on plants). SmogService.SoilSmog already applies
  /// the smog threshold and the soil setting, and is 0 under contamination barriers.
  /// </summary>
  [HarmonyPatch]
  internal static class SmogSoilPatch {

    private static readonly MethodBase Target =
        PatchTarget.Find("Timberborn.SoilContaminationSystem.ContaminationCandidatesCountingTask",
                         "GetContaminationCandidate", "smog will not contaminate soil");

    private static bool Prepare() => Target != null;

    private static MethodBase TargetMethod() => Target;

    private static void Postfix(int index3D, ref float __result) {
      Apply(index3D, ref __result);
    }

    private static void Apply(int index3D, ref float __result) {
      var soil = SmogService.SoilSmog;
      if (soil == null || (uint) index3D >= (uint) soil.Length) {
        return;
      }
      var smog = soil[index3D];
      // Ramp: at most last tick's candidate + the spreading rate (like badwater).
      var last = SmogSoilRampCapture.LastTickCandidates;
      if (last != null && (uint) index3D < (uint) last.Length) {
        smog = Mathf.Min(smog, last[index3D] + SmogSoilRampCapture.SpreadingRate);
      }
      if (smog > __result) {
        __result = smog;
      }
    }

  }

  /// <summary>
  /// Water under smog: smog thicker than the water's balance level settles into it (SmogService.WaterDeposit,
  /// contamination per water substep per water column). Added to the contamination change the game computes per
  /// water column in each substep (diffusion between columns, worker threads), so the game caps it at its maximum
  /// and then mixes and flushes it with its own rules (flow, diffusion, springs).
  /// </summary>
  [HarmonyPatch]
  internal static class SmogWaterPatch {

    private static readonly MethodBase Target =
        PatchTarget.Find("Timberborn.WaterSystem.UpdateContaminationTask", "GetContaminationDiffusionChange",
                         "smog will not contaminate water");

    private static bool Prepare() => Target != null;

    private static MethodBase TargetMethod() => Target;

    private static void Postfix(int index3D, ref float __result) {
      Apply(index3D, ref __result);
    }

    private static void Apply(int index3D, ref float __result) {
      var deposit = SmogService.WaterDeposit;
      if (deposit != null && (uint) index3D < (uint) deposit.Length) {
        __result += deposit[index3D];
      }
    }

  }

  /// <summary>
  /// Beavers in smog, on the per-beaver contamination tick (ContaminationApplier.Tick, which every beaver has).
  /// What a beaver breathes: outdoors the smog in its cell, inside a building part of the smog at its door
  /// (ExposureOf). Above the harmful level:
  ///   - it may start the game's contamination incubation (3 days, then the BadwaterContamination need), like
  ///     wading in badwater but at a lower rate (setting), only while its Fresh air need is not fine (below 0);
  ///     water-resistant ones (bots) are always safe;
  ///   - it uses up the "Fresh air" need (Data/Needs/Need.Beaver.FreshAir): a bar from 1 (full) to -1, fine above
  ///     0 and not fine below, like the game's Sleep need. Not fine: -3 wellbeing and the blueprint's penalties
  ///     (movement speed -20%, working speed -10%, life expectancy -0.2, applied by the game's
  ///     NeedPenaltyManager). It refills by itself (DailyDelta).
  /// </summary>
  [HarmonyPatch]
  internal static class SmogBeaverPatch {

    private const string ApplierTypeName = "Timberborn.BeaverContaminationSystem.ContaminationApplier";
    internal const string NeedId = "FreshAir";

    /// <summary>Vanilla: chance per tick = water contamination * 0.01 (ContaminationApplier).</summary>
    private const float VanillaProbability = 0.01f;

    private static readonly MethodBase Target =
        PatchTarget.Find(ApplierTypeName, "Tick", "smog will not contaminate or bother beavers");

    private static AccessTools.FieldRef<object, IWaterResistor> _waterResistor;
    private static AccessTools.FieldRef<object, ContaminationIncubator> _incubator;
    private static AccessTools.FieldRef<object, Contaminable> _contaminable;

    // The needs panel's Freeze (dev mode) stops a need's own updates (Need._updateEnabled) but not effects:
    // read the flag so smog leaves a frozen Fresh air bar alone too. Null when not found: always applies.
    private static readonly AccessTools.FieldRef<Need, bool> UpdateEnabled =
        AccessTools.Field(typeof(Need), "_updateEnabled") != null
            ? AccessTools.FieldRefAccess<Need, bool>("_updateEnabled") : null;
    private static readonly MethodInfo GetNeedMethod =
        AccessTools.Method(typeof(NeedManager), "GetNeed", new[] { typeof(string) });
    private static readonly System.Func<NeedManager, string, Need> GetNeed =
        GetNeedMethod != null ? AccessTools.MethodDelegate<System.Func<NeedManager, string, Need>>(GetNeedMethod) : null;

    // Per beaver its NeedManager, per Enterable its building (looked up once, asked every tick).
    private static readonly ConditionalWeakTable<BaseComponent, NeedManager> Needs = new();
    private static readonly ConditionalWeakTable<Enterable, BlockObject> Buildings = new();

    private static bool Prepare() {
      if (Target == null) {
        return false;
      }
      var type = Target.DeclaringType;
      _waterResistor = AccessTools.FieldRefAccess<IWaterResistor>(type, "_waterResistor");
      _incubator = AccessTools.FieldRefAccess<ContaminationIncubator>(type, "_contaminationIncubator");
      _contaminable = AccessTools.FieldRefAccess<Contaminable>(type, "_contaminable");
      return true;
    }

    private static MethodBase TargetMethod() => Target;

    private static void Postfix(object __instance) {
      var service = SmogService.Instance;
      if (service == null) {
        return;
      }
      var infection = service.BeaverRate;
      var discomfort = service.DiscomfortPerTick;
      if (infection <= 0f && discomfort <= 0f) {
        return;
      }
      var beaver = (BaseComponent) __instance;
      var smog = ExposureOf(service, beaver);
      if (smog < service.HarmfulLevel) {
        return;
      }
      var needs = discomfort > 0f ? Needs.GetValue(beaver, b => b.GetComponent<NeedManager>()) : null;
      // Illness only comes to a beaver that has run out of fresh air (the need is not fine). Without the need
      // draining (setting at 0, or the need missing) there is no bar to run out of, so smog infects as before.
      if (infection > 0f && (needs == null || !HasFreshAir(needs))) {
        MayContaminate(__instance, smog * VanillaProbability * infection);
      }
      if (needs != null && !IsFrozen(needs)) {
        needs.ApplyEffect(new InstantEffect(NeedId, -smog * discomfort, 1));
      }
    }

    /// <summary>The Fresh air need is fine (above 0). True when it can't be read, so nothing is blocked wrongly.</summary>
    private static bool HasFreshAir(NeedManager needs) =>
        GetNeed?.Invoke(needs, NeedId) is not { } need || need.IsFavorable;

    private static void MayContaminate(object applier, float probability) {
      var resistor = _waterResistor(applier);
      var incubator = _incubator(applier);
      var contaminable = _contaminable(applier);
      if ((resistor != null && resistor.IsWaterResistant) || incubator == null || contaminable == null
          || incubator.IsIncubating || contaminable.IsContaminated) {
        return;
      }
      if (Random.value < probability) {
        incubator.StartIncubation();
      }
    }

    private static bool IsFrozen(NeedManager needs) =>
        UpdateEnabled != null && GetNeed?.Invoke(needs, NeedId) is { } need && !UpdateEnabled(need);

    /// <summary>
    /// Smog a beaver breathes: outdoors the smog in its cell; inside a building, part of the smog at its door
    /// (SmogService.IndoorSmog).
    /// </summary>
    internal static float ExposureOf(SmogService service, BaseComponent beaver) {
      if (beaver.TryGetComponent<Enterer>(out var enterer) && enterer.IsInside) {
        var building = Buildings.GetValue(enterer.CurrentBuilding, e => e.GetComponent<BlockObject>());
        return service.IndoorSmog(building);
      }
      var cell = NavigationCoordinateSystem.WorldToGridInt(beaver.Transform.position);
      return service.SampleAt(new Vector3(cell.x + 0.5f, cell.y + 0.5f, cell.z + 0.5f));
    }

  }
}
