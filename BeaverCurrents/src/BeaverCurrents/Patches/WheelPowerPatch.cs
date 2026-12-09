using System;
using System.Reflection;
using BeaverCurrents.Core;
using BeaverCurrents.Settings;
using BeaverCurrents.Water;
using HarmonyLib;
using Timberborn.BlockSystem;
using Timberborn.PowerGeneration;
using UnityEngine;

namespace BeaverCurrents.Patches {
  /// <summary>
  /// Water wheel power by the cube rule under a torque limit (<see cref="WheelBetz.TilePower"/>), replacing the game's
  /// WaterPoweredGenerator.CalculateGeneratedRotation, where power follows the flow (a 3 m³/s current gives 3x).
  /// Per water tile, with the game's direction sign and minimum flow: the speed v = flow / depth, the share of full
  /// power from the water on the paddles (half the building's height) and the current ahead of the wheel, at most
  /// the torque limit. The average over the tiles is the generator's rotation: the game's output multiplier and
  /// animation speed.
  /// </summary>
  [HarmonyPatch]
  internal static class WheelPowerPatch {

    internal static readonly MethodBase Target = FindTarget();

    private static MethodBase FindTarget() {
      var method = AccessTools.Method(typeof(WaterPoweredGenerator), "CalculateGeneratedRotation", Type.EmptyTypes);
      if (method == null) {
        Debug.LogWarning("[BeaverCurrents] WaterPoweredGenerator.CalculateGeneratedRotation() not found: water wheels "
                         + "keep the game's power");
      }
      return method;
    }

    private static bool Prepare() => Target != null;

    private static MethodBase TargetMethod() => Target;

    private static void Postfix(WaterPoweredGenerator __instance, ref float __result) {
      var settings = CurrentsSettings.Current;
      if (settings == null || !settings.RealisticPowerOn) {
        return;
      }
      var cells = WaterWheelFields.GroundedCoordinates(__instance);
      var waterMap = WaterWheelFields.WaterMap(__instance);
      if (cells == null || cells.Count == 0 || waterMap == null) {
        return;
      }
      var direction = WaterWheelFields.ExpectedWaterDirection(__instance);
      var heldBack = settings.WheelDragOn;
      // The wheel's sizes and minimum flow, kept by its drag component (the game's spec is read by reflection).
      float minFlow, paddles, radius;
      var wheel = __instance.GetComponent<WheelDragComponent>();
      if (wheel != null) {
        minFlow = wheel.MinRequiredOutflow;
        paddles = wheel.PaddleHeight;
        radius = wheel.Radius;
      } else {
        minFlow = WaterWheelFields.MinRequiredOutflow(__instance);
        var spec = __instance.GetComponent<BlockObjectSpec>();
        paddles = spec != null ? WheelBetz.PaddleHeightFor(spec.Size.z) : WheelBetz.DefaultPaddleHeight;
        radius = WheelBetz.RadiusFor(spec != null ? spec.Size.z : 3);
      }
      var fullPowerCurrent = settings.FullPowerCurrent;
      var torqueLimit = settings.TorqueLimit;
      var induction = settings.WheelInduction;
      var sum = 0f;
      foreach (var cell in cells) {
        if (!waterMap.CellIsUnderwater(cell) || !waterMap.TryGetColumnFloor(cell, out var floor)) {
          continue;
        }
        // The flow along the wheel's axis, positive when it turns the wheel the expected way (as the game).
        var vector = waterMap.WaterFlowDirection(cell);
        var flow = direction.x != 0f ? vector.x * Math.Sign(direction.x) : vector.y * Math.Sign(direction.y);
        if (Math.Abs(flow) <= minFlow) {
          continue;
        }
        var depth = waterMap.WaterDepth(cell);
        var speed = WheelBetz.Speed(flow, depth);
        WheelBetz.TilePower(speed, WheelBetz.PaddleWetHeight(floor, depth, cell.z, paddles),
                            WheelBetz.PaddleWetMiddle(floor, depth, cell.z, paddles), radius,
                            fullPowerCurrent, torqueLimit, heldBack, out _, out var capped, induction);
        sum += Math.Sign(flow) * capped;
      }
      __result = sum / cells.Count;
    }
  }
}
