using HarmonyLib;
using Timberborn.ModManagerScene;
using UnityEngine;

namespace BeaverBreeze {
  public class ModStarter : IModStarter {

    public const string HarmonyId = "BeaverBreeze";

    public void StartMod(IModEnvironment modEnvironment) {
      Gpu.GpuShaders.ModPath = modEnvironment.ModPath;
      new Harmony(HarmonyId).PatchAll(typeof(ModStarter).Assembly);
      Debug.Log($"[BeaverBreeze] loaded from {modEnvironment.ModPath}");
    }

  }
}
