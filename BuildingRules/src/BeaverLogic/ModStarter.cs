using Timberborn.ModManagerScene;
using UnityEngine;
using HarmonyLib;

namespace BeaverLogic {
  public class ModStarter : IModStarter {

    public void StartMod(IModEnvironment modEnvironment) {
      new Harmony("BeaverLogic").PatchAll(typeof(ModStarter).Assembly);
      Debug.Log($"[BeaverLogic] started from {modEnvironment.ModPath}");
    }
  }
}
