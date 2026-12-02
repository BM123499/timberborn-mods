#if HARMONY
using HarmonyLib;
#endif
using Timberborn.ModManagerScene;
using UnityEngine;

namespace BeaverBreeze {
  public class ModStarter : IModStarter {

    public const string HarmonyId = "BeaverBreeze";

    public void StartMod(IModEnvironment modEnvironment) {
      Gpu.GpuShaders.ModPath = modEnvironment.ModPath;
#if HARMONY
      new Harmony(HarmonyId).PatchAll(typeof(ModStarter).Assembly);
      Debug.Log($"[BeaverBreeze] loaded from {modEnvironment.ModPath} (Harmony patches applied)");
#else
      Debug.Log($"[BeaverBreeze] loaded from {modEnvironment.ModPath} (built WITHOUT Harmony)");
#endif
    }

  }
}
