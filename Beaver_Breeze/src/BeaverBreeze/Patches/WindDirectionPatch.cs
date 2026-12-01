#if HARMONY
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using BeaverBreeze.Diagnostics;
using BeaverBreeze.Wind;
using HarmonyLib;
using Timberborn.BaseComponentSystem;
using Timberborn.WindSystem;
using UnityEngine;

namespace BeaverBreeze.Patches {
  /// <summary>
  /// Turbine heads turn toward the LOCAL wind: replaces the WindService.WindDirection read in
  /// WindRotationAnimator.GetTargetTowerRotation with the live air-flow direction at that turbine.
  /// Visual only; power uses the local speed (see WindStrengthPatch).
  /// </summary>
  [HarmonyPatch]
  internal static class WindDirectionPatch {

    private static readonly MethodInfo WindDirectionGetter =
        AccessTools.PropertyGetter(typeof(WindService), nameof(WindService.WindDirection));

    private static readonly MethodInfo LocalDirectionMethod =
        AccessTools.Method(typeof(WindDirectionPatch), nameof(LocalDirection));

    private static MethodBase TargetMethod() =>
        AccessTools.Method(typeof(WindRotationAnimator), "GetTargetTowerRotation");

    private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) {
      var replaced = 0;
      foreach (var instruction in instructions) {
        if (instruction.Calls(WindDirectionGetter)) {
          // stack: [WindService] -> push this -> LocalDirection(WindService, BaseComponent)
          yield return new CodeInstruction(OpCodes.Ldarg_0).MoveLabelsFrom(instruction);
          yield return new CodeInstruction(OpCodes.Call, LocalDirectionMethod);
          replaced++;
        } else {
          yield return instruction;
        }
      }
      Debug.Log($"[BeaverBreeze] Patched WindRotationAnimator.GetTargetTowerRotation: {replaced} WindDirection read(s) replaced");
    }

    public static Vector2 LocalDirection(WindService windService, BaseComponent self) {
      using var perf = BreezePerf.WindmillWind.Measure();
      var service = LocalWindService.Instance;
      return service != null ? service.GetWindDirection(self) : windService.WindDirection;
    }

  }
}
#endif
