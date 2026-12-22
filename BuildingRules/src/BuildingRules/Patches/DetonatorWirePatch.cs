using BuildingRules.Core.Blocks;
using HarmonyLib;
using Timberborn.BaseComponentSystem;

namespace BuildingRules.Logic {

  /// <summary>While the rules decide a detonator's detonation, its wire doesn't.</summary>
  [HarmonyPatch]
  internal static class DetonatorWirePatch {
    private static System.Reflection.MethodBase TargetMethod() =>
        AccessTools.Method(AccessTools.TypeByName("Timberborn.AutomationBuildings.Detonator"), "Evaluate");

    private static bool Prefix(BaseComponent __instance) =>
        !(__instance.GetComponent<LogicBuilding>() is { } logic && logic.LogicControls
          && logic.Rules.UsedSettings().Contains(Settings.Detonate));
  }

}
