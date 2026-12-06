using System;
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
  /// 0. Momentum (Core/WaterMomentum, setting "Water momentum", off by default): the flow carried over from the last
  ///    step is the one found upstream instead of this face's own. Only between base-level columns on the same floor,
  ///    with water on both sides, no pressure and no height limit (floodgates, dams keep the game's rules).
  /// 2. The river bed's friction (Core/BedFriction, Manning's rule, setting "River bed roughness"): the flow loses
  ///    the bed's head loss at its speed and depth, solved implicitly (it never reverses the flow).
  /// 3. With momentum on, the final outflow of a base-level column is recorded for the next step
  ///    (<see cref="WaterMomentumState"/>).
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
      var momentum = WaterMomentumState.Strength;
      var direction = -1;
      if (momentum > 0f && origin == index3D && target == targetIndex3D) {
        var stride = WaterMomentumState.Stride;
        direction = stride > 0 ? WaterMomentumState.Direction(target - origin, stride) : -1;
        if (direction >= 0 && __result != 0f) {
          ApplyMomentum(origin, target, direction, stride, momentum, ref __result);
        }
      }
      DragAndFriction(index3D, origin, target, targetIndex3D, ref __result);
      if (direction >= 0) {
        WaterMomentumState.Record(origin, direction, __result);
      }
    }

    /// <summary>The faces momentum works on need this much water at the face, and on each side (m).</summary>
    private const float MomentumFaceDepth = 0.1f, MomentumSideDepth = 0.05f;

    private static void ApplyMomentum(int origin, int target, int direction, int stride, float strength,
                                      ref float result) {
      var own = WaterMomentumState.LastOutflow(origin, direction);
      var dt = WaterMomentumState.DeltaTime;
      var count = BedFrictionState.ColumnCount;
      if (own < 0f || !(dt > 0f) || origin >= count || target >= count) {
        return;
      }
      var columns = BedFrictionState.Columns;
      ref readonly var a = ref columns[origin];
      ref readonly var b = ref columns[target];
      var ha = a.WaterDepth;
      var hb = b.WaterDepth;
      var face = ha > hb ? ha : hb;
      if (a.Floor != b.Floor || a.Overflow > 0f || b.Overflow > 0f || ha < MomentumSideDepth || hb < MomentumSideDepth
          || face < MomentumFaceDepth
          || WaterMomentumState.HeightLimited(target, a.Floor, (int) Math.Ceiling(a.Floor + ha))) {
        return;
      }
      var towardsPlus = direction == WaterMomentumState.Right || direction == WaterMomentumState.Top;
      var low = towardsPlus ? origin : target;
      var flows = new WaterMomentumState.LastFlows(stride);
      var carried = direction == WaterMomentumState.Left || direction == WaterMomentumState.Right
          ? WaterMomentum.CarriedX(flows, low, stride, face, dt)
          : WaterMomentum.CarriedY(flows, low, stride, face, dt);
      var share = WaterMomentum.GravityShare(face, WheelDragMap.FlowFactor, dt);
      result += WaterMomentum.Correction(carried, towardsPlus, own, strength * share);
    }

    private static void DragAndFriction(int index3D, int origin, int target, int targetIndex3D, ref float __result) {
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

    private static void Postfix(float waterFlowFactor, float deltaTime) {
      WheelDragMap.FlowFactor = waterFlowFactor;
      WaterMomentumState.DeltaTime = deltaTime;
    }
  }

  /// <summary>
  /// The start of each water step (ClearBuffersTask.Run, alone between the game's water tasks): momentum's record of
  /// the flows moves on one step (<see cref="WaterMomentumState.NextStep"/>).
  /// </summary>
  [HarmonyPatch]
  internal static class ClearBuffersPatch {

    internal static readonly MethodBase Target = PatchTarget.Find(
        "Timberborn.WaterSystem.ClearBuffersTask", "Run", "water momentum stays off");

    private static bool Prepare() => Target != null;

    private static MethodBase TargetMethod() => Target;

    private static void Postfix() => WaterMomentumState.NextStep();
  }
}
