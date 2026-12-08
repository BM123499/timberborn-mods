using System;
using System.Reflection;
using BeaverCurrents.Core;
using BeaverCurrents.Water;
using HarmonyLib;
using Timberborn.Common;

namespace BeaverCurrents.Patches {
  /// <summary>
  /// Turbulent mixing of contamination (Core/ContaminationMixing), with water momentum on: added to the contamination
  /// change the game computes per water column in each water step (UpdateContaminationTask
  /// .GetContaminationDiffusionChange, worker threads), after it carried contamination with the flow. The game then
  /// caps the result at its maximum. Base-level columns only, like momentum; Beaver Breeze's smog adds to the same
  /// value, and the two add up.
  /// </summary>
  [HarmonyPatch]
  internal static class ContaminationMixingPatch {

    internal static readonly MethodBase Target = PatchTarget.Find(
        "Timberborn.WaterSystem.UpdateContaminationTask", "GetContaminationDiffusionChange",
        "badwater won't mix across the current");

    private static bool Prepare() => Target != null && ContaminationBufferPatch.Found;

    private static MethodBase TargetMethod() => Target;

    private static void Postfix(int index, int index3D, ref float __result) {
      var strength = WaterMomentumState.Strength;
      if (!(strength > 0f) || index != index3D || !ContaminationBufferPatch.Ready) {
        return;
      }
      var stride = WaterMomentumState.Stride;
      var dt = WaterMomentumState.DeltaTime;
      if (stride <= 0 || !(dt > 0f)) {
        return;
      }
      var cells = new MixingCells(WaterMomentumState.LastFlows.Capture(stride), ContaminationBufferPatch.Buffer);
      if (index >= cells.Flows.ColumnCount || !cells.Open(index)) {
        return;
      }
      __result += Math.Min(1f, strength)
                  * ContaminationMixing.CellChange(cells, index, stride, BedFrictionState.Roughness, dt);
    }

    /// <summary>The water around a cell as the mixing reads it: last step's flows, this step's contamination.</summary>
    private readonly struct MixingCells : IMixingCells {

      public readonly WaterMomentumState.LastFlows Flows;
      private readonly ReadOnlyArray<float> _contamination;
      private readonly int _length;

      public MixingCells(WaterMomentumState.LastFlows flows, ReadOnlyArray<float> contamination) {
        Flows = flows;
        _contamination = contamination;
        _length = contamination.AsSpan.Length;
      }

      public float FlowX(int cell) => Flows.FlowX(cell);
      public float FlowY(int cell) => Flows.FlowY(cell);
      public float Depth(int cell) => Flows.Depth(cell);

      public float Contamination(int cell) => (uint) cell < (uint) _length ? _contamination[cell] : 0f;

      /// <summary>Free water: no pressure, no gate or dam height limit.</summary>
      public bool Open(int cell) {
        ref readonly var c = ref Flows.Column(cell);
        return c.Overflow <= 0f
               && !WaterMomentumState.HeightLimited(cell, c.Floor, (int) Math.Ceiling(c.Floor + c.WaterDepth));
      }

      public bool Connected(int cell, int neighbour) {
        if ((uint) neighbour >= (uint) Flows.ColumnCount || (uint) neighbour >= (uint) _length) {
          return false;
        }
        ref readonly var a = ref Flows.Column(cell);
        ref readonly var b = ref Flows.Column(neighbour);
        var direction = neighbour - cell;
        return a.Floor == b.Floor && Open(neighbour)
               && WaterMomentumState.AllowsAxis(cell, a.Floor, direction)
               && WaterMomentumState.AllowsAxis(neighbour, b.Floor, direction);
      }
    }
  }

  /// <summary>
  /// Catches the game's contamination buffer (this step's contamination after the flow carried it, per 3D column)
  /// when it builds its contamination update task, for <see cref="ContaminationMixingPatch"/>.
  /// </summary>
  [HarmonyPatch]
  internal static class ContaminationBufferPatch {

    private static readonly MethodBase Constructor = FindConstructor();

    internal static bool Found => Constructor != null;

    internal static ReadOnlyArray<float> Buffer;
    internal static volatile bool Ready;

    private static MethodBase FindConstructor() {
      var type = AccessTools.TypeByName("Timberborn.WaterSystem.UpdateContaminationTask");
      var ctor = type == null ? null : AccessTools.FirstConstructor(type, c => {
        foreach (var p in c.GetParameters()) {
          if (p.Name == "contaminationsBuffer" && p.ParameterType == typeof(ReadOnlyArray<float>)) {
            return true;
          }
        }
        return false;
      });
      if (ctor == null) {
        UnityEngine.Debug.LogWarning("[BeaverCurrents] UpdateContaminationTask(contaminationsBuffer) not found: "
                                     + "badwater won't mix across the current");
      }
      return ctor;
    }

    private static bool Prepare() => Constructor != null;

    private static MethodBase TargetMethod() => Constructor;

    private static void Postfix(ReadOnlyArray<float> contaminationsBuffer) {
      Buffer = contaminationsBuffer;
      Ready = true;
    }
  }
}
