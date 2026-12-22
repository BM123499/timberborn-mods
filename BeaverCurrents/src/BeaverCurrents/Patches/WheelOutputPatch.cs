using System.Reflection;
using BeaverCurrents.Water;
using HarmonyLib;
using Timberborn.PowerGeneration;

namespace BeaverCurrents.Patches {
  /// <summary>
  /// Water wheels give only the power their network uses: after the game's WaterPoweredGenerator.UpdateGenerator
  /// (every tick, which sets the output multiplier to what the water gives), the wheel cuts it to its network's
  /// demand (<see cref="WheelDragComponent.FollowDemand"/>). Here and not in the wheel's own tick, whose order
  /// against the generator's isn't fixed: the generator would put its multiplier back.
  /// </summary>
  [HarmonyPatch]
  internal static class WheelOutputPatch {

    internal static readonly MethodBase Target = PatchTarget.Find(
        "Timberborn.PowerGeneration.WaterPoweredGenerator", "UpdateGenerator",
        "water wheels give all the power their water gives, used or not");

    private static bool Prepare() => Target != null;

    private static MethodBase TargetMethod() => Target;

    private static void Postfix(WaterPoweredGenerator __instance) {
      var wheel = __instance.GetComponent<WheelDragComponent>();
      if (wheel != null) {
        wheel.FollowDemand();
      }
    }
  }
}
