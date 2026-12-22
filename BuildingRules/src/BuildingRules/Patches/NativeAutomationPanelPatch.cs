using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using BuildingRules.Logic;
using HarmonyLib;
using Timberborn.BaseComponentSystem;
using UnityEngine.UIElements;

namespace BuildingRules.UI {

  /// <summary>Hide native producer settings after the game refreshes them; restore styles on selection changes.</summary>
  [HarmonyPatch]
  internal static class NativeAutomationPanelPatch {
    private sealed class ViewState {
      public bool Hidden;
      public StyleEnum<Position> Position;
      public StyleEnum<Visibility> Visibility;
      public StyleLength Left;
    }
    private static readonly ConditionalWeakTable<VisualElement, ViewState> States = new();
    private static readonly Dictionary<Type, (FieldInfo Root, FieldInfo[] Entities)> Fields = new();

    private static IEnumerable<MethodBase> TargetMethods() {
      Assembly.Load("Timberborn.AutomationBuildingsUI");
      Assembly.Load("Timberborn.AutomationUI");
      foreach (var name in new[] { "WeatherStation", "Chronometer", "ContaminationSensor", "DepthSensor",
          "FlowSensor", "PopulationCounter", "PowerMeter", "ResourceCounter", "ScienceCounter", "Relay",
          "Memory", "Timer" }) {  // not the lever: its switch is how the player takes it by hand
        var type = AccessTools.TypeByName("Timberborn.AutomationBuildingsUI." + name + "Fragment");
        foreach (var method in new[] { "UpdateFragment", "ClearFragment" })
          yield return AccessTools.Method(type, method) ?? throw new MissingMethodException(name, method);
      }
      var reset = AccessTools.TypeByName("Timberborn.AutomationUI.SequentialTransmitterResetFragment");
      foreach (var method in new[] { "UpdateFragment", "ClearFragment" })
        yield return AccessTools.Method(reset, method) ?? throw new MissingMethodException("SequentialTransmitterResetFragment", method);
    }

    private static void Postfix(object __instance) {
      var type = __instance.GetType();
      if (!Fields.TryGetValue(type, out var fields)) {
        var declared = AccessTools.GetDeclaredFields(type);
        Fields[type] = fields = (declared.FirstOrDefault(f => f.Name == "_root"),
            declared.Where(f => typeof(BaseComponent).IsAssignableFrom(f.FieldType)).ToArray());
      }
      var root = fields.Root?.GetValue(__instance) as VisualElement;
      if (root == null) return;
      var hide = false;
      foreach (var field in fields.Entities) {
        if (field.GetValue(__instance) is BaseComponent component && component
            && component.GetComponent<LogicBuilding>() is { } logic && logic.UsesModOutput) {
          hide = true;
          break;
        }
      }
      var state = States.GetValue(root, _ => new ViewState());
      if (hide == state.Hidden) return;
      if (hide) {
        state.Position = root.style.position;
        state.Visibility = root.style.visibility;
        state.Left = root.style.left;
        root.style.position = Position.Absolute;
        root.style.visibility = Visibility.Hidden;
        root.style.left = -10000f;  // children that set themselves visible would otherwise float over the panel
      } else {
        root.style.position = state.Position;
        root.style.visibility = state.Visibility;
        root.style.left = state.Left;
      }
      state.Hidden = hide;
    }
  }

}
