using System.Reflection;
using BeaverBreeze.Settings.Sections;
using HarmonyLib;
using ModSettings.Core;

namespace BeaverBreeze.Patches {
  /// <summary>
  /// The settings screen leaves out our Debug section unless the game is in dev mode (Alt+Shift+Z): Mod Settings
  /// builds one section per owner each time the screen opens (ModSettingsBox.CreateSettingOwnerSection, private).
  /// </summary>
  [HarmonyPatch]
  internal static class DebugSectionPatch {

    private static readonly MethodBase Target =
        PatchTarget.Find("ModSettings.CoreUI.ModSettingsBox", "CreateSettingOwnerSection", "the Debug section always shows",
                         new[] { typeof(ModSettingsOwner) });

    private static bool Prepare() => Target != null;

    private static MethodBase TargetMethod() => Target;

    private static bool Prefix(ModSettingsOwner settingsOwner) =>
        !(settingsOwner is DebugSection debug) || debug.DevMode;
  }
}
