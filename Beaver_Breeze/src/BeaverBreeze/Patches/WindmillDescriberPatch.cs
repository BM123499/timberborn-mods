#if HARMONY
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using BeaverBreeze.Core;
using BeaverBreeze.Wind;
using HarmonyLib;
using Timberborn.BaseComponentSystem;
using Timberborn.EntityPanelSystem;
using Timberborn.Localization;
using Timberborn.MechanicalSystem;
using Timberborn.PowerGeneration;
using Timberborn.UIFormatters;
using UnityEngine;
using UnityEngine.UIElements;

namespace BeaverBreeze.Patches {
  /// <summary>
  /// Windmill power in the build menu tooltip from our power rule (LocalWindService.PowerFraction): the game prints
  /// the max power ("300 hp", MechanicalNodeDescriber.DescribeEntity); for wind generators the output section shows
  /// the range, "0–450 hp" (up to the cap of the cube rule), with the curve in its tooltip: power at the average
  /// weather, full power, the cap and the minimum wind, then the rate as the water wheel's "270 hp/m³/s":
  /// "0.17 hp/(m/s)³" with the cube rule (max power / full-power speed³), "25 hp/m/s" in vanilla's straight line.
  /// Other buildings are left alone.
  /// </summary>
  [HarmonyPatch]
  internal static class WindmillDescriberPatch {

    private const string DescriberTypeName = "Timberborn.MechanicalSystemUI.MechanicalNodeDescriber";
    private const string LocKey = "BeaverBreeze.Windmill.";
    private const string PowerClass = "described-amount--power";
    private const string PowerOutputKey = "Mechanical.PowerOutput";
    private const int OutputOrder = int.MaxValue - 1;  // as the game's describer
    private const float AverageWeather = 0.5f;          // the game's weather strength is uniform in 0..1

    private static AccessTools.FieldRef<object, ILoc> _loc;
    private static AccessTools.FieldRef<object, DescribedAmountFactory> _amounts;
    private static AccessTools.FieldRef<object, ProductionItemFactory> _items;
    private static AccessTools.FieldRef<object, MechanicalNodeSpec> _spec;
    private static AccessTools.FieldRef<object, Phrase> _powerPhrase;

    private static MethodBase Target() {
      var type = AccessTools.TypeByName(DescriberTypeName);
      return type == null ? null : AccessTools.Method(type, "DescribeEntity");
    }

    private static bool Prepare() {
      var type = AccessTools.TypeByName(DescriberTypeName);
      try {
        if (type != null && Target() != null && WindmillSpecs.Available) {
          _loc = AccessTools.FieldRefAccess<ILoc>(type, "_loc");
          _amounts = AccessTools.FieldRefAccess<DescribedAmountFactory>(type, "_describedAmountFactory");
          _items = AccessTools.FieldRefAccess<ProductionItemFactory>(type, "_productionItemFactory");
          _spec = AccessTools.FieldRefAccess<MechanicalNodeSpec>(type, "_mechanicalNodeSpec");
          _powerPhrase = AccessTools.FieldRefAccess<Phrase>(type, "_powerOutputPhrase");
          return true;
        }
      } catch (Exception e) {
        Debug.LogWarning($"[BeaverBreeze] {e.Message}");
      }
      Debug.LogWarning("[BeaverBreeze] Mechanical node describer not found: windmill tooltips show vanilla power");
      return false;
    }

    private static MethodBase TargetMethod() => Target();

    private static void Postfix(BaseComponent __instance, ref IEnumerable<EntityDescription> __result) {
      if (LocalWindService.Instance == null || !__instance.TryGetComponent<WindPoweredGenerator>(out _)
          || !WindmillSpecs.TryGetMinStrength(__instance, out var cutIn)) {
        return;
      }
      __result = Replace(__result, __instance, cutIn);
    }

    /// <summary>The game's descriptions, with its power output section swapped for ours.</summary>
    private static IEnumerable<EntityDescription> Replace(IEnumerable<EntityDescription> descriptions,
                                                          BaseComponent describer, float cutIn) {
      foreach (var description in descriptions) {
        if (!description.Output) {
          yield return description;
          continue;
        }
        EntityDescription ours = null;
        try {
          ours = Describe(describer, cutIn);
        } catch (Exception e) {
          Debug.LogWarning($"[BeaverBreeze] Windmill tooltip: {e.Message}");
        }
        yield return ours ?? description;
      }
    }

    private static bool _layoutLogged;

    /// <summary>
    /// The amount and the power icon sit in a box sized for short texts: a longer amount squeezed the icon (8 px of
    /// its 20). Keep the icon whole and let the box grow (logs the layout once, to check in Player.log).
    /// </summary>
    private static void KeepIcon(VisualElement output) {
      output.style.flexShrink = 0f;
      output.style.maxWidth = StyleKeyword.None;
      var icon = output.Q("Icon");
      if (icon != null) {
        icon.style.flexShrink = 0f;
      }
      var label = output.Q<Label>("Amount");
      if (label == null || _layoutLogged) {
        return;
      }
      label.style.flexShrink = 0f;
      label.RegisterCallback<GeometryChangedEvent>(_ => {
        if (_layoutLogged) {
          return;
        }
        _layoutLogged = true;
        var sb = new System.Text.StringBuilder($"[BeaverBreeze] Windmill tooltip layout: box {output.layout}");
        foreach (var child in output.Children()) {
          sb.Append($", {child.GetType().Name} '{child.name}' {child.layout}");
        }
        Debug.Log(sb.ToString());
      });
    }

    private static EntityDescription Describe(BaseComponent describer, float cutIn) {
      var loc = _loc(describer);
      var spec = _spec(describer);
      var phrase = _powerPhrase(describer);
      var wind = LocalWindService.Instance;
      if (loc == null || spec == null || wind == null) {
        return null;
      }
      var max = spec.PowerOutput;
      var cube = wind.RealisticPower;
      var (rated, cap) = cube ? wind.PowerCurve() : (1f, 1f);
      string Power(float fraction) => loc.T(phrase, Mathf.RoundToInt(max * fraction));
      string Speed(float strength) =>
          WindText.MetersPerSecond(loc, WindUnits.ToMetersPerSecond(strength), "0.#");
      var average = WindmillPower.Uniform(AverageWeather, cutIn, rated, cube, cap);

      // The range, "0–450 hp": nothing in calm air, up to the cap of the cube rule (max power in a straight line).
      var amount = loc.T(LocKey + "Range", Power(cube ? cap : 1f));
      // The rate in the tooltip, as the water wheel's "270 hp/m³/s": hp per (m/s)³ with the cube rule, hp per m/s in
      // a straight line.
      var fullSpeed = WindUnits.ToMetersPerSecond(rated);
      var rate = cube ? max / (fullSpeed * fullSpeed * fullSpeed) : max / fullSpeed;
      var rateText = loc.T(LocKey + (cube ? "PerCubedSpeed" : "PerSpeed"),
                           rate.ToString(rate < 1f ? "G2" : "0.#", CultureInfo.InvariantCulture));
      string curve;
      if (!cube) {
        curve = string.Format(loc.T(LocKey + "Linear"), Power(average), Speed(AverageWeather), Power(1f),
                              Speed(1f), Speed(cutIn));
      } else if (cap > 1.001f) {
        curve = string.Format(loc.T(LocKey + "Cube"), Power(average), Speed(AverageWeather), Power(1f),
                              Speed(rated), Power(cap), Speed(WindmillPower.CapStrength(rated, cap)), Speed(cutIn));
      } else {
        curve = string.Format(loc.T(LocKey + "CubeNoCap"), Power(average), Speed(AverageWeather), Power(1f),
                              Speed(rated), Speed(cutIn));
      }
      var tooltip = loc.T(PowerOutputKey, amount) + "\n" + curve + "\n" + loc.T(LocKey + "Rate", rateText);
      var output = _amounts(describer).CreatePlain(PowerClass, amount, tooltip);
      KeepIcon(output);
      return EntityDescription.CreateOutputSection(_items(describer).CreateOutput(output), OutputOrder);
    }

  }

  /// <summary>WindPoweredGeneratorSpec (internal): the windmill's minimum wind strength.</summary>
  internal static class WindmillSpecs {

    private static readonly Type SpecType =
        AccessTools.TypeByName("Timberborn.PowerGeneration.WindPoweredGeneratorSpec");

    private static readonly PropertyInfo MinProperty = SpecType?.GetProperty("MinRequiredWindStrength");

    public static bool Available => MinProperty != null;

    /// <summary>MinRequiredWindStrength of the entity's spec; false if it has none.</summary>
    public static bool TryGetMinStrength(BaseComponent component, out float min) {
      min = 0f;
      if (MinProperty == null) {
        return false;
      }
      foreach (var part in component.AllComponents) {
        if (part != null && SpecType.IsInstanceOfType(part) && MinProperty.GetValue(part) is float value) {
          min = value;
          return true;
        }
      }
      return false;
    }
  }
}
#endif
