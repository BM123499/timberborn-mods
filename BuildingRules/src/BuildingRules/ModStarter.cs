using Timberborn.ModManagerScene;
using UnityEngine;
using HarmonyLib;

namespace BuildingRules {
  public class ModStarter : IModStarter {

    public void StartMod(IModEnvironment modEnvironment) {
      new Harmony("BuildingRules").PatchAll(typeof(ModStarter).Assembly);
      Debug.Log($"[BuildingRules] started from {modEnvironment.ModPath}");
    }
  }
}
