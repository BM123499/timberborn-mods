using System;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using BeaverCurrents.Core;
using BeaverCurrents.Water;
using HarmonyLib;
using Timberborn.WaterSystem;

namespace BeaverCurrents.Patches {
  /// <summary>
  /// The mod's changes to the game's water, in one postfix of its per-face flow (OutflowsUpdateTask.GetOutflow: last
  /// substep's flow x 0.999 + WaterFlowFactor x dt x the level difference). It runs on the game's water threads for
  /// every outflow of every wet column, so it only reads shared state and is kept lean. In order:
  /// 1. Momentum (Core/WaterMomentum): the flow carried over comes from upstream, plus sideways mixing, and a fall's
  ///    momentum at its foot. Base-level columns on the same floor only; dams, gates and pressure keep the game's rules.
  /// 2. Water wheels hold the water back by their head loss (WheelDragMap, Core/WheelBetz).
  /// 3. Bed, wall and ceiling friction (Core/Friction), solved implicitly so it never reverses the flow.
  /// 4. With "Realistic spillways", an edge passes at most what a real crest does (Core/Weir): base-level columns open to the sky.
  /// Under pressure, 2 and 3 are scaled like the game's own push (Core/PressureShare), and 4 does nothing.
  /// Steps 2 to 4 change only positive flows (dam corrections, never positive, are left alone).
  /// <see cref="AcceptedFlowsPatch"/> records the outflows the game accepts, for momentum's next step.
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
    private static long _hits, _misses;

    internal static void TakeCacheCounts(out long hits, out long misses) {
      hits = Interlocked.Exchange(ref _hits, 0);
      misses = Interlocked.Exchange(ref _misses, 0);
    }
    internal static float LastBefore, LastAfter, LastLoss;

    /// <summary>The faces momentum works on need this much water at the face, and on each side (m).</summary>
    private const float MomentumFaceDepth = WaterMomentum.MinMixingDepth;

    private static bool Prepare() => Target != null;

    private static MethodBase TargetMethod() => Target;

    // origin / target: 2D indices of the columns; index3D / targetIndex3D: their 3D column indices.
    private static void Postfix(int origin, int index3D, int target, int targetIndex3D, ref float __result) {
      var momentum = WaterMomentumState.Strength;
      var spillways = WaterMomentumState.Spillways;
      if (origin != index3D || target != targetIndex3D || (!(momentum > 0f) && !(spillways && __result > 0f))) {
        DragAndFriction(index3D, origin, target, targetIndex3D, ref __result);
        return;
      }
      var stride = WaterMomentumState.Stride;
      var direction = stride > 0 ? WaterMomentumState.Direction(target - origin, stride) : -1;
      var flows = WaterMomentumState.LastFlows.Capture(stride);
      var own = direction >= 0 ? flows.LastOutflow(origin, direction) : -1f;
      bool checkEdge = spillways && own >= 0f && origin < flows.ColumnCount && target < flows.ColumnCount;
      // A zero outflow can still pick up sideways momentum from a neighboring current.
      if (momentum > 0f && direction >= 0) {
        if (ApplyMomentum(in flows, own, origin, target, direction, stride, momentum, ref __result)) {
          // Momentum already proved equal floors and no height limit across this face.
          checkEdge = false;
        }
      }
      DragAndFriction(index3D, origin, target, targetIndex3D, ref __result);
      if (checkEdge && __result > 0f) {
        LimitAtEdge(in flows, own, origin, target, direction, ref __result);
      }
    }

    // A step in the floor or a floodgate/dam on the target. Reuse this call's accepted flow snapshot.
    private static void LimitAtEdge(in WaterMomentumState.LastFlows flows, float own, int origin, int target,
                                    int direction, ref float result) {
      ref readonly var a = ref flows.Column(origin);
      ref readonly var b = ref flows.Column(target);
      // Covered water (under a bridge, in a cave) and water under pressure keep the game's rules. A dam's or
      // floodgate's own horizontal obstacle is at its base: the water on it stays open to the sky.
      var sky = FrictionState.OpenSkyCeiling;
      if (a.Ceiling < sky || b.Ceiling < sky || a.Overflow > 0f || b.Overflow > 0f) {
        return;
      }
      int floor = Math.Max(a.Floor, b.Floor);
      var gate = WaterMomentumState.HeightLimit(target, floor, (int) Math.Ceiling(a.Floor + a.WaterDepth));
      if (gate < 0f && a.Floor == b.Floor) {
        return;
      }
      // The game measures a gate's top from the target's floor.
      var crest = gate >= 0f ? Math.Max(floor, b.Floor + gate) : floor;
      var back = flows.LastOutflow(target, WaterMomentumState.Opposite(direction));
      result = Weir.Limit(result, a.Floor + a.WaterDepth - crest, GameCarried(own, back), a.WaterDepth,
                          b.Floor + b.WaterDepth - crest, WaterMomentumState.DeltaTime);
    }

    // Conventions. WaterMomentum names a face by the cell on its low side (lower x or y) and signs its flows along
    // +x / +y. An outflow towards +x or +y (Right, Top) leaves its low cell: `low` = origin, values read as they are.
    // One towards -x or -y (Left, Bottom) is the face of the target, read negated: a Left outflow from cell c is the
    // x face of c - 1, and carrying 0.5 m³/s towards -x is carried = -0.5 there.
    private static bool ApplyMomentum(in WaterMomentumState.LastFlows flows, float own, int origin, int target,
                                      int direction, int stride, float strength, ref float result) {
      var dt = WaterMomentumState.DeltaTime;
      if (own < 0f || !(dt > 0f) || origin >= flows.ColumnCount || target >= flows.ColumnCount) {
        Probe(origin, direction, 0f, MomentumProbe.LeftToGame);
        return false;
      }
      ref readonly var a = ref flows.Column(origin);
      ref readonly var b = ref flows.Column(target);
      var ha = a.WaterDepth;
      var hb = b.WaterDepth;
      var face = ha > hb ? ha : hb;
      // Left to the game: a step in the floor (a waterfall or a ledge), water under pressure (Overflow), too little
      // water to carry a current, a one-way limit that blocks the face, and a floodgate or dam on the target (a
      // height limit across the water's levels).
      if (a.Floor != b.Floor || a.Overflow > 0f || b.Overflow > 0f || ha < WaterMomentum.MinCellDepth
          || hb < WaterMomentum.MinCellDepth || face < MomentumFaceDepth
          || WaterMomentumState.DirectionBlocked(origin, target, a.Floor, b.Floor)
          || WaterMomentumState.HeightLimited(target, a.Floor, (int) Math.Ceiling(a.Floor + ha))) {
        Probe(origin, direction, 0f, MomentumProbe.LeftToGame);
        return false;
      }
      var towardsPlus = direction == WaterMomentumState.Right || direction == WaterMomentumState.Top;
      var low = towardsPlus ? origin : target;
      var alongX = direction == WaterMomentumState.Left || direction == WaterMomentumState.Right;
      // The trace and mixing are the face's, whichever side asks: the other side's call may have them already.
      var step = flows.Step;
      var reverseDirection = WaterMomentumState.Opposite(direction);
      var back = flows.LastOutflow(target, reverseDirection);
      var cached = WaterMomentumState.TryFace(alongX, low, step, out var carried, out var mixing);
      if (Diagnostics) {
        Interlocked.Increment(ref (cached ? ref _hits : ref _misses));
      }
      if (!cached) {
        // Same signed net as LastFlows.FlowX/Y. A missing reverse record contributes zero.
        var other = back > 0f ? back : 0f;
        var net = towardsPlus ? own - other : other - own;
        if (alongX) {
          WaterMomentum.FaceX(in flows, low, stride, net, face, dt, out carried, out mixing);
        } else {
          WaterMomentum.FaceY(in flows, low, stride, net, face, dt, out carried, out mixing);
        }
        WaterMomentumState.StoreFace(alongX, low, step, carried, mixing);
      }
      var blend = strength * WaterMomentum.GravityShare(face, WheelDragMap.FlowFactor, dt);
      var original = result;
      var ownCarry = GameCarried(own, back);
      result += Advection(in flows, origin, target, direction, in a, carried, towardsPlus, blend, ownCarry, out var byFall);

      if (mixing != 0f && back >= 0f) {
        // On an unrestricted, wet, level-floor face the two vanilla slope terms cancel.
        // Reconstruct the reverse candidate so both calls split the same change in net flow.
        var reverseAllowed = !WaterMomentumState.DirectionBlocked(target, origin, b.Floor, a.Floor)
            && !WaterMomentumState.HeightLimited(origin, b.Floor, (int) Math.Ceiling(b.Floor + hb));
        if (reverseAllowed) {
          var backCarry = GameCarried(back, own);
          var reverse = WaterMomentum.Carry * (ownCarry + backCarry) - original;
          reverse += Advection(in flows, target, origin, reverseDirection, in b, carried, !towardsPlus, blend,
                               backCarry, out _);
          result = Math.Max(0f, result) + WaterMomentum.MixingChange(mixing, towardsPlus, strength, result, reverse);
        }
      }
      Probe(origin, direction, result - original, byFall ? MomentumProbe.Fall : MomentumProbe.Applied);
      return true;
    }

    private static float Advection(in WaterMomentumState.LastFlows flows, int origin, int target, int direction,
                                   in ReadOnlyWaterColumn column, float carried, bool towardsPlus, float blend,
                                   float ownCarry, out bool byFall) {
      var fall = FallInto(flows, origin, target, direction, in column);
      byFall = fall > 0f && (towardsPlus ? fall > carried : -fall < carried);
      if (byFall) {
        carried = towardsPlus ? fall : -fall;
      }
      return WaterMomentum.Correction(carried, towardsPlus, ownCarry, blend);
    }

    /// <summary>
    /// The flow the game carries over on this face (its stored outflow): the accepted outflow less the balancing
    /// share of the accepted flow back across the same face (WaterParametersUpdateTask), never below 0.
    /// </summary>
    private static float GameCarried(float own, float back) {
      var carried = back > 0f ? own - WaterMomentumState.BalancingScaler * back : own;
      return carried > 0f ? carried : 0f;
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
      var pool = foot.Floor + foot.WaterDepth;
      return WaterMomentum.FallCarried(fallFlow, brink.WaterDepth, brink.Floor + brink.WaterDepth - pool,
                                       foot.WaterDepth, brink.Floor - pool);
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
      var loss = map != null && map.HasWheels ? map.FaceLoss(origin, index3D, target, targetIndex3D) : 0f;
      var roughnessSquared = FrictionState.RoughnessSquared;
      if (!(loss > 0f) && !(roughnessSquared > 0f)) {
        return;
      }

      // Read the published count before the array. Both losses use the same pair of 3D columns.
      var count = FrictionState.ColumnCount;
      var columns = FrictionState.Columns;
      var known = (uint) index3D < (uint) count && (uint) targetIndex3D < (uint) count;
      if (known) {
        factor *= FrictionState.PressureShareOf(in columns[index3D], in columns[targetIndex3D]);
      }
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
      if (known && roughnessSquared > 0f && __result > 0f) {
        var depth = FrictionState.DepthOf(in columns[index3D], in columns[targetIndex3D], out var floor, out var ceiling);
        if (depth >= 0f) {
          var walls = FrictionState.FaceWalls(origin, target, floor, depth) + ceiling;
          var k = Friction.CoefficientFromSquare(roughnessSquared, walls);
          __result = Friction.ApplyWithCoefficient(__result, depth, k, factor);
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

    // baseLevelFlows: the game's WaterFlow[] (internal type), what AcceptedFlowsPatch reads.
    private static void Postfix(float waterFlowFactor, float deltaTime, object baseLevelFlows) {
      WheelDragMap.FlowFactor = waterFlowFactor;
      WaterMomentumState.DeltaTime = deltaTime;
      AcceptedFlowsPatch.Flows = baseLevelFlows;
    }
  }

  /// <summary>
  /// Records a base-level column's four outflows once the game has accepted them (OutflowsUpdateTask.UpdateOutflows:
  /// cut to a valve's inflow limit, scaled down to the water the column holds), for momentum's next step
  /// (<see cref="WaterMomentumState"/>). Recording GetOutflow's own result instead overstates a draining column.
  /// </summary>
  [HarmonyPatch]
  internal static class AcceptedFlowsPatch {

    internal static readonly MethodBase Target = PatchTarget.Find(
        "Timberborn.WaterSystem.OutflowsUpdateTask", "UpdateOutflows", "water momentum stays off");

    /// <summary>This step's WaterFlow[] (set when the game builds its outflow task).</summary>
    internal static volatile object Flows;

    private static readonly Action<object, int> RecordColumn = MakeRecorder();

    private static bool Prepare() => Target != null && RecordColumn != null;

    private static MethodBase TargetMethod() => Target;

    private static void Postfix(int index, int index3D) {
      var flows = Flows;
      if (index == index3D && flows != null
          && (WaterMomentumState.Strength > 0f || WaterMomentumState.Spillways
              || WaterMomentumState.RecordForOverlay)) {
        RecordColumn(flows, index);
      }
    }

    // The game's WaterFlow is internal: the code can't name it, so it can't cast the array. Instead a generic Record<T>
    // is closed over the type found by name and reads an element as four floats. That is only right if the struct is
    // exactly bottom, left, top, right as floats at offsets 0, 4, 8, 12: checked here, and if a game update changes
    // it, momentum stays off instead of reading garbage.
    private static Action<object, int> MakeRecorder() {
      var type = AccessTools.TypeByName("Timberborn.WaterSystem.WaterFlow");
      if (type == null || !type.IsValueType || Marshal.SizeOf(type) != 16
          || (int) Marshal.OffsetOf(type, "Bottom") != 0 || (int) Marshal.OffsetOf(type, "Left") != 4
          || (int) Marshal.OffsetOf(type, "Top") != 8 || (int) Marshal.OffsetOf(type, "Right") != 12
          || AccessTools.Field(type, "Bottom")?.FieldType != typeof(float)) {
        UnityEngine.Debug.LogWarning("[BeaverCurrents] Timberborn.WaterSystem.WaterFlow changed: water momentum stays off");
        return null;
      }
      var method = AccessTools.Method(typeof(AcceptedFlowsPatch), nameof(Record)).MakeGenericMethod(type);
      return (Action<object, int>) Delegate.CreateDelegate(typeof(Action<object, int>), method);
    }

    private static void Record<T>(object flows, int cell) where T : struct {
      if (flows is T[] array && (uint) cell < (uint) array.Length) {
        var f = MemoryMarshal.Cast<T, float>(array.AsSpan(cell, 1));
        WaterMomentumState.Record(cell, f[0], f[1], f[2], f[3]);
      }
    }
  }

  /// <summary>Catches the game's pressure factor when it builds its outflow task.</summary>
  [HarmonyPatch]
  internal static class PressureFactorPatch {

    private static MethodBase TargetMethod() {
      var type = AccessTools.TypeByName("Timberborn.WaterSystem.OutflowsUpdateTask");
      return type == null ? null : AccessTools.FirstConstructor(type, c => c.GetParameters().Length > 5);
    }

    private static bool Prepare() {
      var ctor = TargetMethod();
      if (ctor != null) {
        foreach (var p in ctor.GetParameters()) {
          if (p.Name == "overflowPressureFactor" && p.ParameterType == typeof(float)) {
            return true;
          }
        }
      }
      UnityEngine.Debug.LogWarning("[BeaverCurrents] OutflowsUpdateTask(overflowPressureFactor) not found: "
                                   + "friction under pressure assumes the game's 8");
      return false;
    }

    private static void Postfix(float overflowPressureFactor) =>
        FrictionState.PressureFactor = overflowPressureFactor;
  }

  /// <summary>Catches the game's balancing of opposite flows when it builds its water parameters task.</summary>
  [HarmonyPatch]
  internal static class OutflowBalancingPatch {

    private static MethodBase TargetMethod() {
      var type = AccessTools.TypeByName("Timberborn.WaterSystem.WaterParametersUpdateTask");
      return type == null ? null : AccessTools.FirstConstructor(type, c => c.GetParameters().Length > 5);
    }

    private static bool Prepare() {
      var ctor = TargetMethod();
      if (ctor != null) {
        foreach (var p in ctor.GetParameters()) {
          if (p.Name == "outflowBalancingScaler" && p.ParameterType == typeof(float)) {
            return true;
          }
        }
      }
      UnityEngine.Debug.LogWarning("[BeaverCurrents] WaterParametersUpdateTask(outflowBalancingScaler) not found: "
                                   + "momentum assumes the game's 0.8");
      return false;
    }

    private static void Postfix(float outflowBalancingScaler) =>
        WaterMomentumState.BalancingScaler = outflowBalancingScaler;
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
