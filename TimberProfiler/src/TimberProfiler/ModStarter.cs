using HarmonyLib;
using Timberborn.ModManagerScene;
using UnityEngine;

namespace TimberProfiler {
  public sealed class ModStarter : IModStarter {
    public void StartMod(IModEnvironment environment) {
      new Harmony("TimberProfiler").PatchAll(typeof(ModStarter).Assembly);
      Debug.Log("[TimberProfiler] loaded from " + environment.ModPath);
    }
  }
}
