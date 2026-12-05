using System.Collections.Generic;
using System.Reflection;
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
  [HarmonyPatch(typeof(WindRotationAnimator), "GetTargetTowerRotation")]
  internal static class WindDirectionPatch {

    private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions,
                                                           MethodBase original) =>
        GetterReplacer.Replace(instructions, original,
                               AccessTools.PropertyGetter(typeof(WindService), nameof(WindService.WindDirection)),
                               AccessTools.Method(typeof(WindDirectionPatch), nameof(LocalDirection)));

    public static Vector2 LocalDirection(WindService windService, BaseComponent self) {
      using var perf = BreezePerf.WindmillWind.Measure();
      var service = LocalWindService.Instance;
      return service != null ? service.GetWindDirection(self) : windService.WindDirection;
    }

  }
}
