using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text;
using BeaverCurrents.Core;
using BeaverCurrents.Settings;
using BeaverCurrents.Water;
using HarmonyLib;
using Timberborn.BaseComponentSystem;
using Timberborn.BlockSystem;
using Timberborn.EntityPanelSystem;
using Timberborn.Localization;
using Timberborn.MechanicalSystem;
using Timberborn.PowerGeneration;
using Timberborn.UIFormatters;
using UnityEngine;
using UnityEngine.UIElements;

namespace BeaverCurrents.Patches {
  /// <summary>
  /// Water wheel power in the build menu tooltip from our power rule (Core/WheelCurve, as Beaver Breeze does for
  /// windmills): the game prints "540 hp/m³/s" (power in proportion to the flow, MechanicalNodeDescriber.DescribeEntity);
  /// with realistic power the output section shows "540 hp at 2.5 m/s" (full power and the current ahead of the wheel
  /// that gives it in 0.5 m of water), with the curve in its tooltip: the minimum current, the cube rule, the torque
  /// limit and past it, deeper water, and the rate "35 hp/(m/s)³". Realistic power off, or other buildings: the game's.
  /// </summary>
  [HarmonyPatch]
  internal static class WheelDescriberPatch {

    private const string DescriberTypeName = "Timberborn.MechanicalSystemUI.MechanicalNodeDescriber";
    private const string LocKey = "BeaverCurrents.WaterWheel.";
    private const string PowerClass = "described-amount--power";
    private const string PowerOutputKey = "Mechanical.PowerOutput";
    private const int OutputOrder = int.MaxValue - 1;  // as the game's describer

    /// <summary>The faster current the tooltip shows past the torque limit (m/s), at least.</summary>
    private const float BeyondSpeed = 4f;

    private static AccessTools.FieldRef<object, ILoc> _loc;
    private static AccessTools.FieldRef<object, DescribedAmountFactory> _amounts;
    private static AccessTools.FieldRef<object, ProductionItemFactory> _items;
    private static AccessTools.FieldRef<object, MechanicalNodeSpec> _spec;

    /// <summary>
    /// Plain hp: the describer's own power phrase carries the water wheel's alternative unit ("hp/m³/s").
    /// </summary>
    private static readonly Phrase PowerPhrase = Phrase.New().FormatPower<int>();

    private static readonly MethodBase Target =
        PatchTarget.Find(DescriberTypeName, "DescribeEntity", "water wheel tooltips show the game's power");

    private static bool Prepare() {
      var type = Target?.DeclaringType;
      if (type == null) {
        return false;
      }
      try {
        _loc = AccessTools.FieldRefAccess<ILoc>(type, "_loc");
        _amounts = AccessTools.FieldRefAccess<DescribedAmountFactory>(type, "_describedAmountFactory");
        _items = AccessTools.FieldRefAccess<ProductionItemFactory>(type, "_productionItemFactory");
        _spec = AccessTools.FieldRefAccess<MechanicalNodeSpec>(type, "_mechanicalNodeSpec");
        return true;
      } catch (Exception e) {
        Debug.LogWarning($"[BeaverCurrents] MechanicalNodeDescriber fields not found ({e.Message}): water wheel "
                         + "tooltips show the game's power");
        return false;
      }
    }

    private static MethodBase TargetMethod() => Target;

    private static void Postfix(BaseComponent __instance, ref IEnumerable<EntityDescription> __result) {
      var settings = CurrentsSettings.Current;
      if (settings == null || !settings.RealisticPowerOn
          || !__instance.TryGetComponent<WaterPoweredGenerator>(out var generator)) {
        return;
      }
      __result = Replace(__result, __instance, generator, settings);
    }

    /// <summary>The game's descriptions, with its power output section swapped for ours.</summary>
    private static IEnumerable<EntityDescription> Replace(IEnumerable<EntityDescription> descriptions,
                                                          BaseComponent describer, WaterPoweredGenerator generator,
                                                          CurrentsSettings settings) {
      foreach (var description in descriptions) {
        if (!description.Output) {
          yield return description;
          continue;
        }
        EntityDescription ours = null;
        try {
          ours = Describe(describer, generator, settings);
        } catch (Exception e) {
          Debug.LogWarning($"[BeaverCurrents] Water wheel tooltip: {e.Message}");
        }
        yield return ours ?? description;
      }
    }

    /// <summary>
    /// The amount and the power icon sit in a box sized for short texts: a longer amount squeezes the icon. Keep the
    /// icon and the amount whole and let the box grow.
    /// </summary>
    private static void KeepIcon(VisualElement output) {
      output.style.flexShrink = 0f;
      output.style.maxWidth = StyleKeyword.None;
      var icon = output.Q("Icon");
      if (icon != null) {
        icon.style.flexShrink = 0f;
      }
      var label = output.Q<Label>("Amount");
      if (label != null) {
        label.style.flexShrink = 0f;
      }
    }

    private static EntityDescription Describe(BaseComponent describer, WaterPoweredGenerator generator,
                                              CurrentsSettings settings) {
      var loc = _loc(describer);
      var spec = _spec(describer);
      if (loc == null || spec == null) {
        return null;
      }
      var max = spec.PowerOutput;
      var block = generator.GetComponent<BlockObjectSpec>();
      var height = block != null ? block.Size.z : 3;
      var paddles = WheelBetz.PaddleHeightFor(height);
      var rated = settings.FullPowerCurrent;
      var curve = new WheelCurve(rated, settings.TorqueLimit, settings.WheelInduction, settings.WheelDragOn, paddles,
                                 WheelBetz.RadiusFor(height));
      const float depth = WheelBetz.RatedDepth;

      string Power(float share) => loc.T(PowerPhrase, Mathf.RoundToInt(max * share));
      string Speed(float speed) => string.Format(loc.T(LocKey + "MetersPerSecond"), Number(speed));
      string Depth(float meters) => string.Format(loc.T(LocKey + "Meters"), Number(meters));
      string At(float speed, float inDepth) {
        var key = curve.TorqueLimited(speed + 1e-3f, inDepth) ? "AtTorqueLimit" : "At";
        return string.Format(loc.T(LocKey + key), Power(curve.Power(speed, inDepth)), Speed(speed));
      }

      var amount = string.Format(loc.T(LocKey + "Amount"), Power(curve.Power(rated, depth)), Speed(rated));
      var text = new StringBuilder();
      text.Append(loc.T(PowerOutputKey, amount)).Append('\n');
      text.Append(string.Format(loc.T(LocKey + "Cube"), Depth(depth))).Append('\n');
      var min = curve.MinCurrent(WaterWheelFields.MinRequiredOutflow(generator), depth);
      if (min > 0.05f) {
        text.Append(string.Format(loc.T(LocKey + "NoneBelow"), Speed(min))).Append('\n');
      }
      // The current halved, the rated current, the torque limit and a faster current, in order of speed.
      var points = new List<float> { rated / 2f, rated };
      var limit = curve.TorqueLimitSpeed(depth);
      var limited = !float.IsNaN(limit) && limit < 2f * BeyondSpeed;
      if (limited && Math.Abs(limit - rated) > 0.05f && Math.Abs(limit - rated / 2f) > 0.05f) {
        points.Add(limit);
      }
      points.Sort();
      foreach (var speed in points) {
        text.Append(At(speed, depth)).Append('\n');
      }
      if (limited) {
        var beyond = Math.Max(BeyondSpeed, (float) Math.Ceiling(limit + 0.5f));
        text.Append(string.Format(loc.T(LocKey + "Beyond"), Power(curve.Power(beyond, depth)), Speed(beyond)))
            .Append('\n');
      }
      if (paddles > depth + 0.01f) {
        text.Append(string.Format(loc.T(LocKey + "Deeper"), Depth(paddles), At(rated, paddles))).Append('\n');
      }
      var rate = WheelCurve.Rate(max, rated);
      text.Append(string.Format(loc.T(LocKey + "Rate"), rate.ToString(rate < 1f ? "G2" : "0.#",
                                                                       CultureInfo.InvariantCulture), Depth(depth)));
      if (settings.WheelFollowDemandOn) {
        text.Append('\n').Append(loc.T(LocKey + "FollowsDemand"));
      }
      var output = _amounts(describer).CreatePlain(PowerClass, amount, text.ToString());
      KeepIcon(output);
      return EntityDescription.CreateOutputSection(_items(describer).CreateOutput(output), OutputOrder);
    }

    private static string Number(float value) => value.ToString("0.#", CultureInfo.InvariantCulture);
  }
}
