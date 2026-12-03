#if HARMONY
using System.Reflection;
using BeaverBreeze.Automation;
using HarmonyLib;
using Timberborn.Automation;
using Timberborn.AutomationBuildings;
using UnityEngine;

namespace BeaverBreeze.Patches {
  /// <summary>
  /// A weather station set to follow the local wind or smog (LocalAirStation) outputs that instead of the
  /// weather. UpdateOutputState runs on every automation sample and every setting change (main thread).
  /// </summary>
  [HarmonyPatch]
  internal static class WeatherStationPatch {

    private static MethodBase Target() => AccessTools.Method(typeof(WeatherStation), "UpdateOutputState");

    private static bool Prepare() {
      if (Target() != null) {
        return true;
      }
      Debug.LogWarning("[BeaverBreeze] WeatherStation.UpdateOutputState not found: "
                       + "weather stations will not signal on local wind or smog");
      return false;
    }

    private static MethodBase TargetMethod() => Target();

    private static bool Prefix(WeatherStation __instance) {
      if (!__instance.TryGetComponent<LocalAirStation>(out var local) || !local.TryEvaluate(out var state)) {
        return true;
      }
      if (__instance.TryGetComponent<Automator>(out var automator)) {
        automator.SetState(state);
      }
      return false;
    }

  }
}
#endif
