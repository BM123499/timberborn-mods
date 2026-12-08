using System;
using System.Reflection;
using System.Threading;
using BeaverCurrents.Core;
using BeaverCurrents.Water;
using HarmonyLib;
using Timberborn.WaterSystem;

namespace BeaverCurrents.Patches {
  /// <summary>
  /// The mod's changes to the game's water, in one postfix of its per-face flow (OutflowsUpdateTask.GetOutflow, every
  /// water substep: last substep's flow x 0.999 + WaterFlowFactor x dt x the level difference). Runs on the game's
  /// water threads for every face of every wet column, so it only reads shared state. In order:
  /// 1. Momentum (Core/WaterMomentum, setting "Momentum", 100% by default): the flow carried over from the last step
  ///    is the one found upstream instead of this face's own. Only between base-level columns on the same floor, with
  ///    water on both sides, no pressure and no height limit (floodgates and dams keep the game's rules). On the same
  ///    faces, sideways mixing trades momentum with the parallel faces beside it (jets widen, wakes fill in). The face
  ///    leaving the foot of a fall carries the falling water's momentum on (the fall's own face keeps the game's flow).
  /// 2. Water wheels hold the water back by their Betz head loss (Core/WheelBetz): a flow along a wheel's axis, out
  ///    of or into one of its footprint tiles, loses FlowFactor x the head loss per face. Steady, the water backs up
  ///    before the wheel by exactly the head loss. Sideways faces stay free: water goes around a narrow wheel.
  /// 3. The river bed's friction (Core/BedFriction, Manning's rule, setting "Bed roughness"): the flow loses the
  ///    bed's head loss at its speed and depth, solved implicitly (it never reverses the flow).
  /// 4. With momentum on, the final outflow of a base-level column is recorded for the next step
  ///    (<see cref="WaterMomentumState"/>).
  /// Steps 2 and 3 change only positive flows (dam corrections, never positive, are left alone).
  /// </summary>
  [HarmonyPatch]
  internal static class OutflowPatch {

    internal static readonly MethodBase Target = PatchTarget.Find(
        "Timberborn.WaterSystem.OutflowsUpdateTask", "GetOutflow",
        "water wheels won't hold the water back and the river bed has no friction");

    /// <summary>
    /// For the diagnostic dump, only while "Diagnostic files" is on (<see cref="Diagnostics"/>): flows the wheels
    /// changed (exact), and the last change (racy, harmless). Shared writes from every water thread cost time, so
    /// nothing is written otherwise.
    /// </summary>
    internal static volatile bool Diagnostics;
    internal static long Changed;
    internal static float LastBefore, LastAfter, LastLoss;

    /// <summary>The faces momentum works on need this much water at the face, and on each side (m).</summary>
    private const float MomentumFaceDepth = 0.1f, MomentumSideDepth = 0.05f;

    private static bool Prepare() => Target != null;

    private static MethodBase TargetMethod() => Target;

    // origin / target: 2D indices of the columns; index3D / targetIndex3D: their 3D column indices.
    private static void Postfix(int origin, int index3D, int target, int targetIndex3D, ref float __result) {
      var momentum = WaterMomentumState.Strength;
      var direction = -1;
      // A 3D index equal to its 2D index is a base-level column: the only flows the game keeps per direction, so
      // the only ones momentum can follow.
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

    private static void ApplyMomentum(int origin, int target, int direction, int stride, float strength,
                                      ref float result) {
      var dt = WaterMomentumState.DeltaTime;
      var flows = WaterMomentumState.LastFlows.Capture(stride);
      var own = flows.LastOutflow(origin, direction);
      if (own < 0f || !(dt > 0f) || origin >= flows.ColumnCount || target >= flows.ColumnCount) {
        Probe(origin, direction, 0f, MomentumProbe.LeftToGame);
        return;
      }
      ref readonly var a = ref flows.Column(origin);
      ref readonly var b = ref flows.Column(target);
      var ha = a.WaterDepth;
      var hb = b.WaterDepth;
      var face = ha > hb ? ha : hb;
      // Left to the game: a step in the floor (a waterfall or a ledge), water under pressure (Overflow), too little
      // water to carry a current, and a floodgate or dam on the target (a height limit across the water's levels).
      if (a.Floor != b.Floor || a.Overflow > 0f || b.Overflow > 0f || ha < MomentumSideDepth || hb < MomentumSideDepth
          || face < MomentumFaceDepth
          || WaterMomentumState.HeightLimited(target, a.Floor, (int) Math.Ceiling(a.Floor + ha))) {
        Probe(origin, direction, 0f, MomentumProbe.LeftToGame);
        return;
      }
      // WaterMomentum names a face by the cell on its low side and signs its flow along +x / +y.
      var towardsPlus = direction == WaterMomentumState.Right || direction == WaterMomentumState.Top;
      var low = towardsPlus ? origin : target;
      var alongX = direction == WaterMomentumState.Left || direction == WaterMomentumState.Right;
      var carried = alongX
          ? WaterMomentum.CarriedX(flows, low, stride, face, dt)
          : WaterMomentum.CarriedY(flows, low, stride, face, dt);
      var mixing = alongX
          ? WaterMomentum.MixingX(flows, low, stride, face, dt)
          : WaterMomentum.MixingY(flows, low, stride, face, dt);
      var fall = FallInto(flows, origin, target, direction, in a);
      var byFall = fall > 0f && (towardsPlus ? fall > carried : -fall < carried);
      if (byFall) {
        carried = towardsPlus ? fall : -fall;
      }
      var share = WaterMomentum.GravityShare(face, WheelDragMap.FlowFactor, dt);
      var change = WaterMomentum.Correction(carried, towardsPlus, own, strength * share)
                   + WaterMomentum.MixingChange(mixing, towardsPlus, strength);
      result += change;
      Probe(origin, direction, change, byFall ? MomentumProbe.Fall : MomentumProbe.Applied);
    }

    /// <summary>Records what momentum did to the face, only while the momentum overlay is shown.</summary>
    private static void Probe(int origin, int direction, float change, byte kind) {
      if (MomentumProbe.On) {
        MomentumProbe.Write(origin, direction, change, kind);
      }
    }

    /// <summary>
    /// When the origin is the foot of a fall in this face's direction (the tile behind it stands on a higher floor
    /// and poured into it last step), the flow its momentum carries on (Core/WaterMomentum.FallCarried); else 0.
    /// </summary>
    private static float FallInto(in WaterMomentumState.LastFlows flows, int origin, int target, int direction,
                                  in ReadOnlyWaterColumn foot) {
      var behind = origin - (target - origin);
      if (behind < 0 || behind >= flows.ColumnCount) {
        return 0f;
      }
      ref readonly var brink = ref flows.Column(behind);
      if (brink.Floor <= foot.Floor || brink.Overflow > 0f) {
        return 0f;
      }
      var fallFlow = flows.LastOutflow(behind, direction);
      if (!(fallFlow > 0f)) {
        return 0f;
      }
      var drop = brink.Floor + brink.WaterDepth - (foot.Floor + foot.WaterDepth);
      return WaterMomentum.FallCarried(fallFlow, brink.WaterDepth, drop, foot.WaterDepth);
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
        // A face into or out of a wheel tile: the larger of the two sides' losses (both, inside the footprint).
        var direction = target - origin;
        var lossOut = map.LossIn(origin, index3D, direction);
        var lossIn = map.LossIn(target, targetIndex3D, direction);
        var loss = lossOut >= lossIn ? lossOut : lossIn;
        if (loss > 0f) {
          var before = __result;
          __result -= factor * loss;
          if (Diagnostics) {
            LastBefore = before;
            LastLoss = loss;
            LastAfter = __result;
            Interlocked.Increment(ref Changed);
          }
        }
      }
      var roughness = BedFrictionState.Roughness;
      var wallRoughness = BedFrictionState.WallRoughness;
      if ((roughness > 0f || wallRoughness > 0f) && __result > 0f) {
        var depth = BedFrictionState.FaceDepth(index3D, targetIndex3D);
        if (depth >= 0f) {
          var walls = wallRoughness > 0f
              ? BedFrictionState.FaceWalls(origin, target, index3D, targetIndex3D, depth)
              : 0f;
          __result = BedFriction.Apply(__result, depth, roughness, factor, walls, wallRoughness);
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
