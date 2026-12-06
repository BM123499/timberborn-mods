using System.Reflection;
using System.Threading;
using BeaverCurrents.Water;
using HarmonyLib;

namespace BeaverCurrents.Patches {
  /// <summary>
  /// Water wheels hold the water back by their Betz head loss (Core/WheelBetz): a postfix of the game's per-face
  /// flow (OutflowsUpdateTask.GetOutflow, every water substep: last substep's flow x 0.999 + WaterFlowFactor x dt x
  /// the level difference). For a positive flow along a wheel's axis out of or into one of its footprint tiles,
  /// the level difference loses the wheel's head loss per face: the flow loses FlowFactor x that loss. Steady,
  /// the water then backs up before the wheel by exactly the head loss. Sideways faces are left free, so water
  /// can go around a wheel that doesn't fill the river. Runs on the game's water threads; only reads shared
  /// state. Dam corrections (non-positive results) are left alone. Counters for the diagnostic dump: calls
  /// loosely (they race), changed flows exactly.
  /// </summary>
  [HarmonyPatch]
  internal static class WheelDragPatch {

    internal static readonly MethodBase Target = PatchTarget.Find(
        "Timberborn.WaterSystem.OutflowsUpdateTask", "GetOutflow", "water wheels won't hold the water back");

    internal static long Calls;
    internal static long Changed;
    internal static float LastBefore, LastAfter, LastLoss;

    private static bool Prepare() => Target != null;

    private static MethodBase TargetMethod() => Target;

    // origin / target: 2D indices of the columns; index3D / targetIndex3D: their 3D column indices.
    private static void Postfix(int origin, int index3D, int target, int targetIndex3D, ref float __result) {
      Calls++;
      if (!(__result > 0f)) {
        return;
      }
      var map = WheelDragMap.Current;
      var factor = WheelDragMap.FlowFactor;
      if (map == null || factor <= 0f) {
        return;
      }
      var direction = target - origin;
      var lossOut = map.LossIn(origin, index3D, direction);
      var lossIn = map.LossIn(target, targetIndex3D, direction);
      var loss = lossOut >= lossIn ? lossOut : lossIn;
      if (loss <= 0f) {
        return;
      }
      LastBefore = __result;
      LastLoss = loss;
      __result -= factor * loss;
      LastAfter = __result;
      Interlocked.Increment(ref Changed);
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
