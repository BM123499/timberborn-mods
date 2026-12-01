#if HARMONY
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

    private const string MapTypeName = "Timberborn.SoilMoistureSystem.WaterEvaporationMap";

    private static FieldInfo _modifiersField;
    private static bool _logged;

    private static bool Prepare() {
      var type = AccessTools.TypeByName(MapTypeName);
      _modifiersField = type == null ? null : AccessTools.Field(type, "_evaporationModifiers");
      if (_modifiersField == null) {
        UnityEngine.Debug.LogWarning("[BeaverBreeze] WaterEvaporationMap not found: wind evaporation disabled");
      }
      return _modifiersField != null;
    }

    private static MethodBase TargetMethod() => AccessTools.Method(AccessTools.TypeByName(MapTypeName), "Tick");

    private static void Postfix(object __instance) {
      var multipliers = WindEvaporationService.Instance?.Multipliers;
      if (multipliers == null || !(_modifiersField.GetValue(__instance) is BufferedArray<float> buffer)) {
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
#endif
