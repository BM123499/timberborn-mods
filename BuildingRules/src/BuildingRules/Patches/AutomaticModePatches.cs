using BuildingRules.Core.Blocks;
using HarmonyLib;
using Timberborn.Automation;
using Timberborn.AutomationBuildings;
using Timberborn.PowerManagement;
using Timberborn.WaterSourceSystem;

namespace BuildingRules.Logic {

  // A building the rules hold on "Automatic" follows their state, not its wire. Each patch only changes the answer
  // while the building is on "Automatic" and the rules set it.

  [HarmonyPatch(typeof(Gate), nameof(Gate.IsOpenByAutomation), MethodType.Getter)]
  internal static class AutomaticGatePatch {
    private static void Postfix(Gate __instance, ref bool __result) {
      if (__instance.AutomatedMode && __instance.GetComponent<LogicBuilding>()?.Ruled(Settings.Gate) is { } state) {
        __result = state == GateTarget.Open;
      }
    }
  }

  [HarmonyPatch(typeof(Clutch), nameof(Clutch.IsEngaged), MethodType.Getter)]
  internal static class AutomaticClutchPatch {
    private static void Postfix(Clutch __instance, ref bool __result) {
      if (__instance.Mode == ClutchMode.Automated
          && __instance.GetComponent<LogicBuilding>()?.Ruled(Settings.Clutch) is { } state) {
        __result = state == ClutchTarget.Engaged;
      }
    }
  }

  /// <summary>
  /// The regulator reads its wire inside this method, so the wire's answer is replaced for as long as it runs (and
  /// only then: a "wired input" condition still reads the real wire).
  /// </summary>
  [HarmonyPatch(typeof(WaterSourceRegulator), "UpdateOpenState")]
  internal static class AutomaticRegulatorPatch {
    internal static ConnectionState? Wire;

    private static void Prefix(WaterSourceRegulator __instance) {
      if (__instance.AutomatedMode
          && __instance.GetComponent<LogicBuilding>()?.Ruled(Settings.Regulator) is { } state) {
        Wire = state == RegulatorTarget.Open ? ConnectionState.On : ConnectionState.Off;
      }
    }

    private static void Finalizer() => Wire = null;
  }

  [HarmonyPatch(typeof(Automatable), nameof(Automatable.State), MethodType.Getter)]
  internal static class AutomaticRegulatorWirePatch {
    private static void Postfix(ref ConnectionState __result) {
      if (AutomaticRegulatorPatch.Wire is { } wire) __result = wire;
    }
  }

  /// <summary>No "nothing is wired to this" warning on a building the rules hold on "Automatic".</summary>
  [HarmonyPatch(typeof(Automatable), nameof(Automatable.IsNeeded))]
  internal static class AutomaticNeedPatch {
    private static void Postfix(Automatable __instance, ref bool __result) {
      if (__result && __instance.GetComponent<LogicBuilding>() is { } building
          && (building.Ruled(Settings.Gate) ?? building.Ruled(Settings.Clutch) ?? building.Ruled(Settings.Regulator)) != null) {
        __result = false;
      }
    }
  }

}
