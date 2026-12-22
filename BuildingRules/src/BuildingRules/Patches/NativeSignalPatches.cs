using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Timberborn.Automation;
using Timberborn.AutomationBuildings;

namespace BuildingRules.Logic {

  [HarmonyPatch]
  internal static class NativeTransmitterEvaluationPatch {
    private static IEnumerable<MethodBase> TargetMethods() {
      foreach (var name in new[] { "Sample", "EvaluateCombinational", "EvaluateNext", "CommitTick" })
        yield return AccessTools.Method(typeof(Automator), name);
    }
    private static bool Prefix(Automator __instance) => !AutomationControl.Owns(__instance);
  }

  [HarmonyPatch(typeof(Automator), nameof(Automator.SetState))]
  internal static class NativeTransmitterWritePatch {
    private static bool Prefix(Automator __instance) => AutomationControl.CanWrite(__instance);
  }

  /// <summary>Anything else switching an owned lever (the HTTP API, say) is ignored, unless it was taken by hand.</summary>
  [HarmonyPatch(typeof(Lever), nameof(Lever.SwitchState))]
  internal static class NativeLeverSwitchPatch {
    private static bool Prefix(Lever __instance) => AutomationControl.CanWrite(__instance.GetComponent<Automator>());
  }

  [HarmonyPatch]
  internal static class NativeLeverInteractionPatch {
    // The player's clicks (the building's panel and the pinned levers): they take the lever over, like any setting
    // changed by hand, until "Resume logic".
    private static IEnumerable<MethodBase> TargetMethods() {
      foreach (var name in new[] { "Press", "Release" })
        yield return AccessTools.Method(typeof(Lever), name);
    }
    private static bool Prefix(Lever __instance) {
      var automator = __instance.GetComponent<Automator>();
      return AutomationControl.CanWrite(automator) || automator.GetComponent<LogicBuilding>().TakeLeverByHand();
    }
  }

}
