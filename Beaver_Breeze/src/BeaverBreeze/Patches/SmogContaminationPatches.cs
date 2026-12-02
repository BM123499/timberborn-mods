#if HARMONY
using System.Reflection;
using BeaverBreeze.Wind;
using HarmonyLib;
using Timberborn.BaseComponentSystem;
using Timberborn.BeaverContaminationSystem;
using Timberborn.EnterableSystem;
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
  /// Beavers outdoors in smog may start the game's contamination incubation (3 days, then the
  /// BadwaterContamination need), like wading in badwater but at a lower rate (setting).
  /// Beavers inside buildings and water-resistant ones (bots) are safe.
  /// </summary>
  [HarmonyPatch]
  internal static class SmogBeaverPatch {

    private const string ApplierTypeName = "Timberborn.BeaverContaminationSystem.ContaminationApplier";

    /// <summary>Vanilla: chance per tick = water contamination * 0.01 (ContaminationApplier).</summary>
    private const float VanillaProbability = 0.01f;

    private const float MinSmog = 0.05f;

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
      var component = (BaseComponent) __instance;
      if (component.TryGetComponent<Enterer>(out var enterer) && enterer.IsInside) {
        return;
      }
      var cell = NavigationCoordinateSystem.WorldToGridInt(component.Transform.position);
      var smog = service.SampleAt(new Vector3(cell.x + 0.5f, cell.y + 0.5f, cell.z + 0.5f));
      if (smog < MinSmog) {
        return;
      }
      var probability = smog * VanillaProbability * rate;
      if (Random.value < probability) {
        incubator.StartIncubation();
      }
    }

  }
}
#endif
