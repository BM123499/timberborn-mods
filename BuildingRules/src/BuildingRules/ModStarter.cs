using System;
using Timberborn.ModManagerScene;
using UnityEngine;
using HarmonyLib;

namespace BuildingRules {
  public class ModStarter : IModStarter {

    public void StartMod(IModEnvironment modEnvironment) {
      Patch();
      Debug.Log($"[BuildingRules] started from {modEnvironment.ModPath}");
    }

    /// <summary>
    /// Installs the patches one class at a time, so one that a game update broke doesn't keep the others out (as
    /// <c>PatchAll</c> would: it stops at the first failure).
    /// </summary>
    private static void Patch() {
      var harmony = new Harmony("BuildingRules");
      foreach (var type in AccessTools.GetTypesFromAssembly(typeof(ModStarter).Assembly)) {
        // Only the classes PatchAll would take: Harmony reads a method named Prepare in any other as its own hook.
        if (!type.IsDefined(typeof(HarmonyPatch), false)) {
          continue;
        }
        try {
          harmony.CreateClassProcessor(type).Patch();
        } catch (Exception e) {
          Debug.LogWarning($"[BuildingRules] {type.Name} could not be applied, the game may have changed: what it does "
              + $"is off.\n{e}");
        }
      }
    }
  }
}
