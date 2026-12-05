#if HARMONY
using System.Reflection;
using BeaverBreeze.Settings.Sections;
using HarmonyLib;
using ModSettings.Core;
using UnityEngine;

namespace BeaverBreeze.Patches {
  /// <summary>
  /// The settings screen leaves out our Debug section unless the game is in dev mode (Alt+Shift+Z): Mod Settings
  /// builds one section per owner each time the screen opens (ModSettingsBox.CreateSettingOwnerSection, private).
  /// </summary>
  [HarmonyPatch]
  internal static class DebugSectionPatch {

    private const string BoxTypeName = "ModSettings.CoreUI.ModSettingsBox";

    private static MethodBase Target() {
      var type = AccessTools.TypeByName(BoxTypeName);
      return type == null ? null : AccessTools.Method(type, "CreateSettingOwnerSection", new[] { typeof(ModSettingsOwner) });
    }

    private static bool Prepare() {
      if (Target() != null) {
        return true;
      }
      Debug.LogWarning("[BeaverBreeze] Mod Settings section builder not found: the Debug section always shows");
      return false;
    }

    private static MethodBase TargetMethod() => Target();

    private static bool Prefix(ModSettingsOwner settingsOwner) =>
        !(settingsOwner is DebugSection debug) || debug.DevMode;
  }
}
#endif
