using Timberborn.ModManagerScene;
using UnityEngine;

namespace BeaverLogic {
  public class ModStarter : IModStarter {

    public void StartMod(IModEnvironment modEnvironment) {
      Debug.Log($"[BeaverLogic] started from {modEnvironment.ModPath}");
    }
  }
}
