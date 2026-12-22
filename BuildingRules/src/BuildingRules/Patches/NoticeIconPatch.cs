using System.Reflection;
using HarmonyLib;
using Timberborn.StatusSystem;
using UnityEngine;

namespace BuildingRules.Logic {

  /// <summary>
  /// Gives a status a made warning icon. The game loads a status's icon by name from its own assets, and hands it to
  /// the alert list as soon as the status is created: so the icon is replaced in between.
  /// </summary>
  [HarmonyPatch(typeof(StatusInstanceFactory), nameof(StatusInstanceFactory.CreateStatus))]
  internal static class NoticeIconPatch {
    /// <summary>Set while our status is being registered.</summary>
    internal static Sprite Icon;

    private static readonly FieldInfo Large = Backing("IconLarge");
    private static readonly FieldInfo Small = Backing("IconSmall");
    private static bool _warned;

    private static FieldInfo Backing(string property) =>
        typeof(StatusInstance).GetField($"<{property}>k__BackingField", BindingFlags.NonPublic | BindingFlags.Instance);

    private static void Postfix(StatusInstance __result) {
      if (!Icon) {
        return;
      }
      if (Large == null || Small == null) {
        if (!_warned) {
          _warned = true;
          Debug.LogWarning("[BuildingRules] The game's status icons changed: made warning icons show the default icon.");
        }
        return;
      }
      Large.SetValue(__result, Icon);
      Small.SetValue(__result, Icon);
    }
  }

}
