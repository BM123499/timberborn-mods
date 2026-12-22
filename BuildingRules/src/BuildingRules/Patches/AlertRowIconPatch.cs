using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Timberborn.StatusSystem;
using UnityEngine;
using UnityEngine.UIElements;

namespace BuildingRules.Logic {

  /// <summary>
  /// The alert list has one row per alert text and gives it an icon only when it creates it, so a warning whose icon
  /// was changed would keep the old one. This keeps the icon of our rows that of the warnings they count.
  /// </summary>
  [HarmonyPatch]
  internal static class AlertRowIconPatch {
    /// <summary>The alert texts of our warnings; the game's rows are left alone.</summary>
    internal static readonly HashSet<string> Alerts = new();

    private static readonly System.Type Fragment =
        AccessTools.TypeByName("Timberborn.StatusSystemUI.StatusAlertFragment");
    private static readonly System.Type Row =
        AccessTools.TypeByName("Timberborn.StatusSystemUI.StatusAlertFragmentRow");
    private static readonly MethodInfo Update = Fragment?.GetMethod("UpdateAlertFragment");
    private static readonly FieldInfo Rows = Field(Fragment, "_rows");
    private static readonly FieldInfo Aggregator = Field(Fragment, "_statusAggregator");
    private static readonly FieldInfo Visible = Field(typeof(StatusAggregator), "_visibleStatuses");
    private static readonly PropertyInfo Description = Row?.GetProperty("AlertDescription");
    private static readonly PropertyInfo Root = Row?.GetProperty("Root");
    private static bool _warned;

    private static FieldInfo Field(System.Type type, string name) =>
        type?.GetField(name, BindingFlags.NonPublic | BindingFlags.Instance);

    /// <summary>Skips this patch alone if the game's alert list changed.</summary>
    private static bool Prepare() {
      var found = Update != null && Rows != null && Aggregator != null && Visible != null && Description != null
          && Root != null;
      if (!found && !_warned) {
        _warned = true;
        Debug.LogWarning("[BuildingRules] The game's alert list changed: a warning's row may keep an old icon.");
      }
      return found;
    }

    private static MethodBase TargetMethod() => Update;

    private static void Postfix(object __instance) {
      if (Alerts.Count == 0) {
        return;
      }
      var visible = (Dictionary<string, List<StatusInstance>>) Visible.GetValue(Aggregator.GetValue(__instance));
      foreach (var row in (IList) Rows.GetValue(__instance)) {
        var text = (string) Description.GetValue(row);
        if (!Alerts.Contains(text) || !visible.TryGetValue(text, out var statuses) || statuses.Count == 0) {
          continue;
        }
        var image = ((VisualElement) Root.GetValue(row)).Q<Image>("Icon");
        if (image != null && image.sprite != statuses[0].IconSmall) {
          image.sprite = statuses[0].IconSmall;
        }
      }
    }
  }

}
