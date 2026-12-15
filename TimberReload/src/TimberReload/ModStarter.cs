using System;
using HarmonyLib;
using Timberborn.ModManagerScene;
using TimberReload.Core;
using TimberReload.Game;
using UnityEngine;

namespace TimberReload
{
    public class ModStarter : IModStarter
    {
        public void StartMod(IModEnvironment modEnvironment)
        {
            var harmony = new Harmony("TimberReload");
            try
            {
                // The two places the game scans every loaded assembly, when it builds a scene.
                Retired.FilterScan(harmony, Find("Bindito.Core.Internal.ContainerDefinition:FindConfigurators"));
                Retired.FilterScan(harmony, Find("Timberborn.BlueprintSystem.SpecTypeCache:Create"));
                harmony.Patch(Find("Bindito.Core.Internal.ContainerDefinition:InstallAll"),
                    prefix: new HarmonyMethod(typeof(ModReloader), nameof(ModReloader.CommitPending)));
                harmony.Patch(Find("Timberborn.CoreUI.PanelStack:Initialize"),
                    postfix: new HarmonyMethod(typeof(PanelHost), nameof(PanelHost.Capture)));
                ModReloader.Ready = true;
                ModWatcher.Create(modEnvironment.ModPath);
                Debug.Log($"{Log.Prefix} loaded from {modEnvironment.ModPath}");
            }
            catch (Exception e)
            {
                Debug.LogWarning($"{Log.Prefix} can't reload mods, the game may have changed.\n{e}");
            }
        }

        private static System.Reflection.MethodInfo Find(string name) =>
            AccessTools.Method(name) ?? throw new InvalidOperationException("Game method not found: " + name);
    }

    internal static class Log
    {
        public const string Prefix = "[TimberReload]";
    }
}
