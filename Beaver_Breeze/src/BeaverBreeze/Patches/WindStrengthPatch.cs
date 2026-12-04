#if HARMONY
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using BeaverBreeze.Diagnostics;
using BeaverBreeze.Wind;
using HarmonyLib;
using Timberborn.BaseComponentSystem;
using Timberborn.MechanicalSystem;
using Timberborn.PowerGeneration;
using Timberborn.WindSystem;

namespace BeaverBreeze.Patches {
  /// <summary>
  /// Replaces every read of WindService.WindStrength inside the rotor animation with the local wind at that
  /// building (its rotor's average). Power output is WindPowerPatch.
  /// </summary>
  [HarmonyPatch]
  internal static class WindStrengthPatch {

    private static readonly MethodInfo WindStrengthGetter =
        AccessTools.PropertyGetter(typeof(WindService), nameof(WindService.WindStrength));

    private static readonly MethodInfo LocalStrengthMethod =
        AccessTools.Method(typeof(WindStrengthPatch), nameof(LocalStrength));

    private static IEnumerable<MethodBase> TargetMethods() {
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

  /// <summary>
  /// Windmill power from the local wind on its rotor (LocalWindService.PowerFraction): tile by tile, linear as
  /// vanilla or by the cube rule ("Realistic windmill power"), nothing below the windmill's minimum. Replaces
  /// WindPoweredGenerator.UpdateOutput (which set max power x the global strength above the minimum).
  /// </summary>
  [HarmonyPatch(typeof(WindPoweredGenerator), "UpdateOutput")]
  internal static class WindPowerPatch {

    private sealed class Parts {
      public float CutIn;
      public MechanicalNode Node;
    }

    // WindPoweredGeneratorSpec is internal: its minimum through reflection, once per windmill.
    private static readonly FieldInfo SpecField = AccessTools.Field(typeof(WindPoweredGenerator), "_windPoweredGeneratorSpec");
    private static PropertyInfo _minProperty;

    private static readonly ConditionalWeakTable<WindPoweredGenerator, Parts> PartsOf = new();

    private static bool Prefix(WindPoweredGenerator __instance) {
      var service = LocalWindService.Instance;
      if (service == null || SpecField == null) {
        return true;
      }
      if (!PartsOf.TryGetValue(__instance, out var parts)) {
        var spec = SpecField.GetValue(__instance);
        _minProperty ??= spec?.GetType().GetProperty("MinRequiredWindStrength");
        var node = __instance.GetComponent<MechanicalNode>();
        if (spec == null || node == null || !(_minProperty?.GetValue(spec) is float min)) {
          return true;  // not awake yet: vanilla this time, try again next tick
        }
        PartsOf.Add(__instance, parts = new Parts { CutIn = min, Node = node });
      }
      using var perf = BreezePerf.WindmillWind.Measure();
      parts.Node.SetOutputMultiplier(service.PowerFraction(__instance, parts.CutIn));
      return false;
    }
  }
}
#endif
