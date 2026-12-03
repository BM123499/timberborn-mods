#if HARMONY
using System.Reflection;
using BeaverBreeze.Automation;
using HarmonyLib;
using Timberborn.AutomationBuildings;
using Timberborn.CoreUI;
using UnityEngine;
using UnityEngine.UIElements;

namespace BeaverBreeze.Patches {
  /// <summary>
  /// Hides the game's weather station section (Active during / Activate early) while the station is
  /// signalling on the local wind or smog (LocalAirFragment's dropdown); the game's UpdateFragment shows it
  /// again every frame otherwise.
  /// </summary>
  [HarmonyPatch]
  internal static class WeatherStationFragmentPatch {

    private const string FragmentTypeName = "Timberborn.AutomationBuildingsUI.WeatherStationFragment";

    private static AccessTools.FieldRef<object, VisualElement> _root;
    private static AccessTools.FieldRef<object, WeatherStation> _weatherStation;

    private static MethodBase Target() => AccessTools.Method(AccessTools.TypeByName(FragmentTypeName), "UpdateFragment");

    private static bool Prepare() {
      var type = AccessTools.TypeByName(FragmentTypeName);
      if (type != null && Target() != null && AccessTools.Field(type, "_root") != null
          && AccessTools.Field(type, "_weatherStation") != null) {
        _root = AccessTools.FieldRefAccess<VisualElement>(type, "_root");
        _weatherStation = AccessTools.FieldRefAccess<WeatherStation>(type, "_weatherStation");
        return true;
      }
      Debug.LogWarning("[BeaverBreeze] WeatherStationFragment not found: the weather section stays visible "
                       + "in the local wind / smog modes");
      return false;
    }

    private static MethodBase TargetMethod() => Target();

    private static void Postfix(object __instance) {
      var station = _weatherStation(__instance);
      if (station && station.TryGetComponent<LocalAirStation>(out var local) && local.UseLocalAir) {
        _root(__instance)?.ToggleDisplayStyle(false);
      }
    }

  }
}
#endif
