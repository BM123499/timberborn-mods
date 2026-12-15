using System;
using HarmonyLib;
using Timberborn.AssetSystem;
using Timberborn.CoreUI;
using UnityEngine;
using UnityEngine.UIElements;

namespace TimberReload.Game
{
    /// <summary>
    /// The root of the current scene's UI and the game's view loader. The title screen and the in-game layout both
    /// build theirs with PanelStack.Initialize.
    /// </summary>
    internal static class PanelHost
    {
        public static VisualElement Root;
        public static VisualElementLoader Loader;
        public static IAssetLoader Assets;
        public static LooseAssetIndex LooseAssets;

        public static void Capture(VisualElement __result, VisualElementLoader ____visualElementLoader)
        {
            Root = __result;
            Loader = ____visualElementLoader;
            Assets = Traverse.Create(Loader).Field("_assetLoader").GetValue<IAssetLoader>();
            try
            {
                LooseAssets = LooseAssetIndex.TryCreate(Assets);
            }
            catch (Exception e)
            {
                LooseAssets = null;
                Debug.LogWarning($"{Log.Prefix} could not inspect the loose asset providers.\n{e}");
            }
        }
    }
}
