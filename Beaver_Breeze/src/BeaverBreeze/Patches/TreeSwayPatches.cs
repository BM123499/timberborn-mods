#if HARMONY
using System.Reflection;
using BeaverBreeze.Visuals;
using BeaverBreeze.Wind;
using HarmonyLib;
using Timberborn.NaturalResourcesModelSystem;
using Timberborn.WindSystem;
using UnityEngine;

namespace BeaverBreeze.Patches {
  /// <summary>Hands every plant model to TreeSwayService (sway) and PlantAirService (smog, wind) once initialised.</summary>
  [HarmonyPatch(typeof(NaturalResourceModel), nameof(NaturalResourceModel.PostInitializeEntity))]
  internal static class TreeSwayRegisterPatch {

    private static void Postfix(NaturalResourceModel __instance) {
      TreeSwayService.Register(__instance);
      PlantAirService.Register(__instance);
    }
  }

  /// <summary>
  /// While plants sway with the local wind, the vegetation shader's global _WindStrength (its storm boost, up to
  /// x1.5 everywhere) is held at 0: the sway levels include the boost where the wind is strong.
  /// </summary>
  [HarmonyPatch]
  internal static class TreeSwayGlobalPatch {

    private static readonly int WindStrengthId = Shader.PropertyToID("_WindStrength");

    private static MethodBase TargetMethod() => AccessTools.Method(typeof(WindService), "UpdateShaderProperties");

    private static void Postfix() {
      if (TreeSwayService.Active) {
        Shader.SetGlobalFloat(WindStrengthId, 0f);
      }
    }
  }
}
#endif
