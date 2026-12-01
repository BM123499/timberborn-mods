#if HARMONY
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using BeaverBreeze.Diagnostics;
using BeaverBreeze.Wind;
using HarmonyLib;
using Timberborn.BaseComponentSystem;
using Timberborn.PowerGeneration;
using Timberborn.WindSystem;

namespace BeaverBreeze.Patches {
  /// <summary>
  /// Replaces every read of WindService.WindStrength inside the windmill output
  /// and rotor animation with the local wind at that building. Vanilla logic
  /// (incl. MinRequiredWindStrength cutoff) stays intact and now applies to local wind.
  /// </summary>
  [HarmonyPatch]
  internal static class WindStrengthPatch {

    private static readonly MethodInfo WindStrengthGetter =
        AccessTools.PropertyGetter(typeof(WindService), nameof(WindService.WindStrength));

    private static readonly MethodInfo LocalStrengthMethod =
        AccessTools.Method(typeof(WindStrengthPatch), nameof(LocalStrength));

    private static IEnumerable<MethodBase> TargetMethods() {
      yield return AccessTools.Method(typeof(WindPoweredGenerator), "UpdateOutput");
      yield return AccessTools.Method(typeof(WindRotationAnimator), "UpdateAnimation");
    }

    private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions,
                                                           MethodBase original) {
      var replaced = 0;
      foreach (var instruction in instructions) {
        if (instruction.Calls(WindStrengthGetter)) {
          // stack: [WindService] -> push this -> LocalStrength(WindService, BaseComponent)
          yield return new CodeInstruction(OpCodes.Ldarg_0).MoveLabelsFrom(instruction);
          yield return new CodeInstruction(OpCodes.Call, LocalStrengthMethod);
          replaced++;
        } else {
          yield return instruction;
        }
      }
      UnityEngine.Debug.Log($"[BeaverBreeze] Patched {original.DeclaringType?.Name}.{original.Name}: "
                            + $"{replaced} WindStrength read(s) replaced");
    }

    public static float LocalStrength(WindService windService, BaseComponent self) {
      using var perf = BreezePerf.WindmillWind.Measure();
      var service = LocalWindService.Instance;
      return service != null ? service.GetStrength(self) : windService.WindStrength;
    }

  }
}
#endif
