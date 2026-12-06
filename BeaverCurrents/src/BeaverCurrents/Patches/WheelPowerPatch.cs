using System;
using System.Collections.Generic;
using System.Reflection;
using BeaverCurrents.Core;
using BeaverCurrents.Settings;
using HarmonyLib;
using Timberborn.BlockSystem;
using Timberborn.PowerGeneration;
using Timberborn.WaterSystem;
using UnityEngine;

namespace BeaverCurrents.Patches {
  /// <summary>
  /// Water wheel power by the cube rule under a torque limit (Core/WheelBetz.TilePower), replacing the game's
  /// WaterPoweredGenerator.CalculateGeneratedRotation (the game: the flow along the wheel, m³/s per metre, so a
  /// wheel in a 3 m³/s current gives 3x its power). Per water tile, like the game (same direction sign, same
  /// minimum flow): the speed v = flow / depth, the stream ahead U = v / (1 - a) when the wheel holds the water
  /// back (v when drag is off), and the share (water on the paddles / 0.5 m) x (U / full-power current)^3, at most
  /// the torque limit x how fast the wheel turns; the paddles reach half the building's height. The result is the generator's
  /// rotation, which the game uses as the output multiplier and for the animation.
  /// </summary>
  [HarmonyPatch]
  internal static class WheelPowerPatch {

    internal static readonly MethodBase Target = FindTarget();

    private static readonly AccessTools.FieldRef<WaterPoweredGenerator, List<Vector3Int>> GroundedCoordinates =
        AccessTools.FieldRefAccess<WaterPoweredGenerator, List<Vector3Int>>("_groundedCoordinates");

    private static readonly AccessTools.FieldRef<WaterPoweredGenerator, Vector2> ExpectedWaterDirection =
        AccessTools.FieldRefAccess<WaterPoweredGenerator, Vector2>("_expectedWaterDirection");

    private static readonly AccessTools.FieldRef<WaterPoweredGenerator, IThreadSafeWaterMap> WaterMap =
        AccessTools.FieldRefAccess<WaterPoweredGenerator, IThreadSafeWaterMap>("_threadSafeWaterMap");

    // The spec type is internal: its field and MinRequiredOutflow are read by reflection.
    private static readonly FieldInfo SpecField = AccessTools.Field(typeof(WaterPoweredGenerator), "_waterPoweredGeneratorSpec");
    private static readonly PropertyInfo MinOutflowProperty =
        SpecField == null ? null : AccessTools.Property(SpecField.FieldType, "MinRequiredOutflow");

    private static MethodBase FindTarget() {
      var method = AccessTools.Method(typeof(WaterPoweredGenerator), "CalculateGeneratedRotation", Type.EmptyTypes);
      if (method == null) {
        Debug.LogWarning("[BeaverCurrents] WaterPoweredGenerator.CalculateGeneratedRotation() not found: water wheels "
                         + "keep the game's power");
      }
      return method;
    }

    private static bool Prepare() => Target != null;

    internal static float MinRequiredOutflow(WaterPoweredGenerator generator) {
      var spec = SpecField?.GetValue(generator);
      return spec != null && MinOutflowProperty?.GetValue(spec) is float value ? value : 0f;
    }

    private static MethodBase TargetMethod() => Target;

    private static void Postfix(WaterPoweredGenerator __instance, ref float __result) {
      var settings = CurrentsSettings.Current;
      if (settings == null || !settings.RealisticPowerOn) {
        return;
      }
      var cells = GroundedCoordinates(__instance);
      var waterMap = WaterMap(__instance);
      if (cells == null || cells.Count == 0 || waterMap == null) {
        return;
      }
      var direction = ExpectedWaterDirection(__instance);
      var minFlow = MinRequiredOutflow(__instance);
      var heldBack = settings.WheelDragOn;
      var spec = __instance.GetComponent<BlockObjectSpec>();
      var paddles = spec != null ? WheelBetz.PaddleHeightFor(spec.Size.z) : WheelBetz.DefaultPaddleHeight;
      var radius = WheelBetz.RadiusFor(spec != null ? spec.Size.z : 3);
      var sum = 0f;
      foreach (var cell in cells) {
        if (!waterMap.CellIsUnderwater(cell) || !waterMap.TryGetColumnFloor(cell, out var floor)) {
          continue;
        }
        var vector = waterMap.WaterFlowDirection(cell);
        var flow = direction.x != 0f ? vector.x * Math.Sign(direction.x) : vector.y * Math.Sign(direction.y);
        if (Math.Abs(flow) <= minFlow) {
          continue;
        }
        var depth = waterMap.WaterDepth(cell);
        var speed = WheelBetz.Speed(flow, depth);
        WheelBetz.TilePower(speed, WheelBetz.PaddleWetHeight(floor, depth, cell.z, paddles),
                            WheelBetz.PaddleWetMiddle(floor, depth, cell.z, paddles), radius,
                            settings.FullPowerCurrent, settings.TorqueLimit, heldBack, out _, out var capped,
                            settings.WheelInduction);
        sum += Math.Sign(flow) * capped;
      }
      __result = sum / cells.Count;
    }
  }
}
