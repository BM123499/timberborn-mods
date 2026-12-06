using System.Reflection;
using System.Threading;
using BeaverCurrents.Core;
using BeaverCurrents.Water;
using HarmonyLib;

namespace BeaverCurrents.Patches {
  /// <summary>
  /// The mod's changes to the game's water, in one postfix of its per-face flow (OutflowsUpdateTask.GetOutflow,
  /// every water substep: last substep's flow x 0.999 + WaterFlowFactor x dt x the level difference). Only
  /// positive flows change (dam corrections, non-positive, are left alone). Runs on the game's water threads and
  /// only reads shared state.
  /// 1. Water wheels hold the water back by their Betz head loss (Core/WheelBetz): for a flow along a wheel's axis
  ///    out of or into one of its footprint tiles, the level difference loses the wheel's head loss per face (the
  ///    flow loses FlowFactor x that loss). Steady, the water backs up before the wheel by exactly the head loss.
  ///    Sideways faces are left free, so water can go around a wheel that doesn't fill the river.
  /// 2. The river bed's friction (Core/BedFriction, Manning's rule, setting "River bed roughness"): the flow loses
  ///    the bed's head loss at its speed and depth, solved implicitly (it never reverses the flow).
  /// For the diagnostic dump: flows the wheels changed (exact) and the last wheel change (it races, harmless).
  /// Nothing is written per call for friction: shared writes from every water thread would slow the water step.
  /// </summary>
  [HarmonyPatch]
  internal static class OutflowPatch {

    internal static readonly MethodBase Target = PatchTarget.Find(
        "Timberborn.WaterSystem.OutflowsUpdateTask", "GetOutflow",
        "water wheels won't hold the water back and the river bed has no friction");

    internal static long Changed;
    internal static float LastBefore, LastAfter, LastLoss;

    private static bool Prepare() => Target != null;

    private static MethodBase TargetMethod() => Target;

    // origin / target: 2D indices of the columns; index3D / targetIndex3D: their 3D column indices.
    private static void Postfix(int origin, int index3D, int target, int targetIndex3D, ref float __result) {
      if (!(__result > 0f)) {
        return;
      }
      var factor = WheelDragMap.FlowFactor;
      if (factor <= 0f) {
        return;
      }
      var map = WheelDragMap.Current;
      if (map != null) {
        var direction = target - origin;
        var lossOut = map.LossIn(origin, index3D, direction);
        var lossIn = map.LossIn(target, targetIndex3D, direction);
        var loss = lossOut >= lossIn ? lossOut : lossIn;
        if (loss > 0f) {
          LastBefore = __result;
          LastLoss = loss;
          __result -= factor * loss;
          LastAfter = __result;
          Interlocked.Increment(ref Changed);
        }
      }
      var roughness = BedFrictionState.Roughness;
      if (roughness > 0f && __result > 0f) {
        var depth = BedFrictionState.FaceDepth(index3D, targetIndex3D);
        if (depth >= 0f) {
          __result = BedFriction.Apply(__result, depth, roughness, factor);
        }
      }
    }
  }

  /// <summary>Catches the game's flow factor (WaterFlowFactor x substep) when it builds its outflow task.</summary>
  [HarmonyPatch]
  internal static class WaterFlowFactorPatch {

    private static MethodBase TargetMethod() {
      var type = AccessTools.TypeByName("Timberborn.WaterSystem.OutflowsUpdateTask");
      return type == null ? null : AccessTools.FirstConstructor(type, c => c.GetParameters().Length > 5);
    }

    private static bool Prepare() {
      var ctor = TargetMethod();
      if (ctor != null) {
        foreach (var p in ctor.GetParameters()) {
          if (p.Name == "waterFlowFactor" && p.ParameterType == typeof(float)) {
            return true;
          }
        }
      }
      UnityEngine.Debug.LogWarning("[BeaverCurrents] OutflowsUpdateTask(waterFlowFactor) not found: water wheels "
                                   + "won't hold the water back");
      return false;
    }

    private static void Postfix(float waterFlowFactor) => WheelDragMap.FlowFactor = waterFlowFactor;
  }
}
