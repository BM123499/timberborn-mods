#if HARMONY
using System.Reflection;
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

    private static FieldInfo _spreadingRateField;

    private static MethodBase Target() => AccessTools.Method(AccessTools.TypeByName(StarterTypeName), "StartTask");

    private static bool Prepare() {
      _spreadingRateField = AccessTools.Field(AccessTools.TypeByName(StarterTypeName), "_contaminationSpreadingRate");
      if (Target() != null) {
        return true;
      }
      Debug.LogWarning("[BeaverBreeze] Soil task starter not found: smog on soil will not ramp up gradually");
      return false;
    }

    private static MethodBase TargetMethod() => Target();

    private static void Prefix(object __instance, float[] lastTickContaminationCandidates) {
      LastTickCandidates = lastTickContaminationCandidates;
      if (_spreadingRateField?.GetValue(__instance) is float rate && rate > 0f) {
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

    private static MethodBase Target() {
      var type = AccessTools.TypeByName("Timberborn.SoilContaminationSystem.ContaminationCandidatesCountingTask");
      return type == null ? null : AccessTools.Method(type, "GetContaminationCandidate");
    }

    private static bool Prepare() {
      if (Target() != null) {
        return true;
      }
      Debug.LogWarning("[BeaverBreeze] Soil contamination task not found: smog will not contaminate soil");
      return false;
    }

    private static MethodBase TargetMethod() => Target();

    private static void Postfix(int index3D, ref float __result) {
      var soil = SmogService.SoilSmog;
      if (soil != null && (uint) index3D < (uint) soil.Length) {
        var smog = soil[index3D];
        if (smog > __result) {
          // Ramp: at most last tick's candidate + the spreading rate (like badwater).
          var last = SmogSoilRampCapture.LastTickCandidates;
          if (last != null && (uint) index3D < (uint) last.Length) {
            var limit = last[index3D] + SmogSoilRampCapture.SpreadingRate;
            if (smog > limit) {
              smog = limit;
            }
          }
          if (smog > __result) {
            __result = smog;
          }
        }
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

    private static MethodBase Target() {
      var type = AccessTools.TypeByName("Timberborn.WaterSystem.UpdateContaminationTask");
      return type == null ? null : AccessTools.Method(type, "GetContaminationDiffusionChange");
    }

    private static bool Prepare() {
      if (Target() != null) {
        return true;
      }
      Debug.LogWarning("[BeaverBreeze] Water contamination task not found: smog will not contaminate water");
      return false;
    }

    private static MethodBase TargetMethod() => Target();

    private static void Postfix(int index3D, ref float __result) {
      var deposit = SmogService.WaterDeposit;
      if (deposit != null && (uint) index3D < (uint) deposit.Length) {
        __result += deposit[index3D];
      }
    }

  }

  /// <summary>
  /// Beavers in smog may start the game's contamination incubation (3 days, then the
  /// BadwaterContamination need), like wading in badwater but at a lower rate (setting).
  /// Inside a building beavers breathe part of the smog at its door (ExposureOf); water-resistant ones
  /// (bots) are always safe.
  /// </summary>
  [HarmonyPatch]
  internal static class SmogBeaverPatch {

    private const string ApplierTypeName = "Timberborn.BeaverContaminationSystem.ContaminationApplier";

    /// <summary>Vanilla: chance per tick = water contamination * 0.01 (ContaminationApplier).</summary>
    private const float VanillaProbability = 0.01f;

    private static AccessTools.FieldRef<object, IWaterResistor> _waterResistor;
    private static AccessTools.FieldRef<object, ContaminationIncubator> _incubator;
    private static AccessTools.FieldRef<object, Contaminable> _contaminable;

    private static bool Prepare() {
      var type = AccessTools.TypeByName(ApplierTypeName);
      if (type == null) {
        Debug.LogWarning("[BeaverBreeze] ContaminationApplier not found: smog will not contaminate beavers");
        return false;
      }
      _waterResistor = AccessTools.FieldRefAccess<IWaterResistor>(type, "_waterResistor");
      _incubator = AccessTools.FieldRefAccess<ContaminationIncubator>(type, "_contaminationIncubator");
      _contaminable = AccessTools.FieldRefAccess<Contaminable>(type, "_contaminable");
      return true;
    }

    private static MethodBase TargetMethod() => AccessTools.Method(AccessTools.TypeByName(ApplierTypeName), "Tick");

    private static void Postfix(object __instance) {
      var service = SmogService.Instance;
      var rate = service?.BeaverRate ?? 0f;
      if (rate <= 0f) {
        return;
      }
      var resistor = _waterResistor(__instance);
      var incubator = _incubator(__instance);
      var contaminable = _contaminable(__instance);
      if ((resistor != null && resistor.IsWaterResistant) || incubator == null || contaminable == null
          || incubator.IsIncubating || contaminable.IsContaminated) {
        return;
      }
      var smog = ExposureOf(service, (BaseComponent) __instance);
      if (smog < service.HarmfulLevel) {
        return;
      }
      var probability = smog * VanillaProbability * rate;
      if (Random.value < probability) {
        incubator.StartIncubation();
      }
    }

    // The building of each Enterable (a beaver's tick asks every tick).
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Enterable, BlockObject> Buildings = new();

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

  /// <summary>
  /// Beavers in smog (outdoors, or inside a building with smog at its door) use up the "Fresh air" need
  /// (Data/Needs/Need.Beaver.FreshAir): a bar from 1 (full) to -1, fine above 0 and not fine below, like the game's
  /// Sleep need. Not fine: -3 wellbeing and the blueprint's penalties (movement speed -20%, working speed -10%,
  /// life expectancy -0.2, applied by the game's NeedPenaltyManager). It refills by itself (DailyDelta). Hooked on
  /// the per-beaver contamination tick, which every beaver has.
  /// </summary>
  [HarmonyPatch]
  internal static class SmogNeedPatch {

    internal const string NeedId = "FreshAir";

    // The needs panel's Freeze (dev mode) stops a need's own updates (Need._updateEnabled) but not effects:
    // read the flag so smog leaves a frozen Fresh air bar alone too. Null when not found: always applies.
    private static readonly AccessTools.FieldRef<Need, bool> UpdateEnabled =
        AccessTools.Field(typeof(Need), "_updateEnabled") != null
            ? AccessTools.FieldRefAccess<Need, bool>("_updateEnabled") : null;
    private static readonly System.Func<NeedManager, string, Need> GetNeed =
        AccessTools.Method(typeof(NeedManager), "GetNeed", new[] { typeof(string) }) != null
            ? AccessTools.MethodDelegate<System.Func<NeedManager, string, Need>>(
                AccessTools.Method(typeof(NeedManager), "GetNeed", new[] { typeof(string) })) : null;

    private static MethodBase Target() =>
        AccessTools.Method(AccessTools.TypeByName("Timberborn.BeaverContaminationSystem.ContaminationApplier"), "Tick");

    private static bool Prepare() {
      if (Target() != null) {
        return true;
      }
      Debug.LogWarning("[BeaverBreeze] ContaminationApplier not found: smog will not bother beavers");
      return false;
    }

    private static MethodBase TargetMethod() => Target();

    private static void Postfix(object __instance) {
      var service = SmogService.Instance;
      var rate = service?.DiscomfortPerTick ?? 0f;
      if (rate <= 0f) {
        return;
      }
      var beaver = (BaseComponent) __instance;
      var smog = SmogBeaverPatch.ExposureOf(service, beaver);
      if (smog < service.HarmfulLevel || !beaver.TryGetComponent<NeedManager>(out var needs)) {
        return;
      }
      if (IsFrozen(needs)) {
        return;
      }
      needs.ApplyEffect(new InstantEffect(NeedId, -smog * rate, 1));
    }

    private static bool IsFrozen(NeedManager needs) =>
        UpdateEnabled != null && GetNeed?.Invoke(needs, NeedId) is { } need && !UpdateEnabled(need);

  }
}
#endif
