using HarmonyLib;
using Timberborn.ModManagerScene;
using UnityEngine;

namespace BeaverCurrents {
  public class ModStarter : IModStarter {

    public const string HarmonyId = "BeaverCurrents";

    public void StartMod(IModEnvironment modEnvironment) {
      new Harmony(HarmonyId).PatchAll(typeof(ModStarter).Assembly);
      Debug.Log($"[BeaverCurrents] loaded from {modEnvironment.ModPath}");
    }
  }
}
