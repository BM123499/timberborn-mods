using BeaverBreeze.Wind;
using HarmonyLib;
using Timberborn.BlockSystem;
using Timberborn.Localization;
using Timberborn.WindSystemUI;
using UnityEngine;
using UnityEngine.UIElements;

namespace BeaverBreeze.Patches {
  /// <summary>
  /// The weathervane's panel shows the local wind at the vane in m/s and where it comes from ("Wind: 7.2 m/s
  /// SW") instead of the global wind strength in percent, and under it the smog at the vane ("Smog: 75 µg/m³",
  /// left out while smog is off).
  /// </summary>
  [HarmonyPatch(typeof(WeathervaneFragment), nameof(WeathervaneFragment.UpdateFragment))]
  internal static class WeathervanePatch {

    private static readonly AccessTools.FieldRef<WeathervaneFragment, Label> LabelRef =
        AccessTools.FieldRefAccess<WeathervaneFragment, Label>("_windStrengthLabel");
    private static readonly AccessTools.FieldRef<WeathervaneFragment, BlockObject> BlockObjectRef =
        AccessTools.FieldRefAccess<WeathervaneFragment, BlockObject>("_blockObject");
    private static readonly AccessTools.FieldRef<WeathervaneFragment, ILoc> LocRef =
        AccessTools.FieldRefAccess<WeathervaneFragment, ILoc>("_loc");

    private static bool Prepare() {
      if (AccessTools.Field(typeof(WeathervaneFragment), "_windStrengthLabel") != null
          && AccessTools.Field(typeof(WeathervaneFragment), "_blockObject") != null
          && AccessTools.Field(typeof(WeathervaneFragment), "_loc") != null) {
        return true;
      }
      Debug.LogWarning("[BeaverBreeze] WeathervaneFragment fields not found: the weathervane shows the global wind");
      return false;
    }

    private static void Postfix(WeathervaneFragment __instance) {
      var wind = LocalWindService.Instance;
      var blockObject = BlockObjectRef(__instance);
      var label = LabelRef(__instance);
      var loc = LocRef(__instance);
      if (wind == null || label == null || loc == null || !blockObject || !blockObject.IsFinished) {
        return;
      }
      var text = WindText.SpeedFrom(loc, wind.GetStrength(blockObject), wind.GetWindDirection(blockObject));
      label.text = loc.T("BeaverBreeze.Weathervane.Wind", text);
      var smog = SmogService.Instance;
      if (smog?.Simulation != null && blockObject.Positioned) {
        // Beaver height in the middle of the vane, like the weather station.
        var level = smog.SampleAt(BuildingBounds.Of(blockObject).GroundCenter);
        label.text += "\n" + loc.T("BeaverBreeze.Weathervane.Smog", SmogText.Level(loc, level));
      }
    }

  }
}
