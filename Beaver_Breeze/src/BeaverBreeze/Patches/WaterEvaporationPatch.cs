using System.Reflection;
using BeaverBreeze.Diagnostics;
using BeaverBreeze.Wind;
using HarmonyLib;
using Timberborn.Common;

namespace BeaverBreeze.Patches {
  /// <summary>
  /// The game computes a per water column evaporation modifier (soil moisture clusters) into
  /// WaterEvaporationMap and swaps it in on Tick (main thread); the water simulation then reads the
  /// buffered array during the parallel tick. After the swap we multiply it by the local-wind
  /// multiplier. The game rewrites every water column each tick, so nothing compounds.
  /// </summary>
  [HarmonyPatch]
  internal static class WaterEvaporationPatch {

    private static readonly MethodBase Target =
        PatchTarget.Find("Timberborn.SoilMoistureSystem.WaterEvaporationMap", "Tick", "wind evaporation disabled");

    private static AccessTools.FieldRef<object, BufferedArray<float>> _modifiers;
    private static bool _logged;

    private static bool Prepare() {
      var type = Target?.DeclaringType;
      if (type == null || AccessTools.Field(type, "_evaporationModifiers") == null) {
        return false;
      }
      _modifiers = AccessTools.FieldRefAccess<BufferedArray<float>>(type, "_evaporationModifiers");
      return true;
    }

    private static MethodBase TargetMethod() => Target;

    private static void Postfix(object __instance) {
      var multipliers = WindEvaporationService.Instance?.Multipliers;
      var buffer = multipliers == null ? null : _modifiers(__instance);
      if (buffer == null) {
        return;
      }
      using var perf = BreezePerf.EvaporationApply.Measure();
      var modifiers = buffer.Buffered;
      if (modifiers == null || modifiers.Length != multipliers.Length) {
        return;
      }
      for (var i = 0; i < modifiers.Length; i++) {
        modifiers[i] *= multipliers[i];
      }
      if (!_logged) {
        _logged = true;
        UnityEngine.Debug.Log("[BeaverBreeze] Wind evaporation applied to the game's evaporation modifiers");
      }
    }

  }
}
