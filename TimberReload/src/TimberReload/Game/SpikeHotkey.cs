using System;
using System.Linq;
using Timberborn.GameSaveRuntimeSystem;
using Timberborn.GameSceneLoading;
using Timberborn.Modding;
using Timberborn.SettlementNameSystem;
using Timberborn.SingletonSystem;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

namespace TimberReload.Game
{
    /// <summary>Spike: Ctrl+Shift+L reloads Beaver Currents and loads the current save again.</summary>
    internal sealed class SpikeHotkey : ILoadableSingleton, IUpdatableSingleton
    {
        private const string ModId = "BeaverCurrents";

        private readonly GameHandles _handles;

        public SpikeHotkey(ModRepository mods, GameLoader loader, GameSaver saver, GameSceneLoader sceneLoader,
            SettlementReferenceService settlement) =>
            _handles = new GameHandles
                { Mods = mods, Loader = loader, Saver = saver, SceneLoader = sceneLoader, Settlement = settlement };

        public void Load() => GameHandles.Current = _handles;

        public void UpdateSingleton()
        {
            var keyboard = Keyboard.current;
            if (keyboard == null || !keyboard.ctrlKey.isPressed || !keyboard.shiftKey.isPressed
                || !keyboard.lKey.wasPressedThisFrame)
            {
                return;
            }

            var save = _handles.Loader.LoadedSave;
            var mod = _handles.Mods.EnabledMods.FirstOrDefault(m => m.Manifest.Id == ModId);
            if (!ModReloader.Ready || save == null || mod == null)
            {
                Debug.LogWarning($"{Log.Prefix} can't reload: ready {ModReloader.Ready}, "
                    + $"loaded save {save != null}, {ModId} enabled {mod != null}.");
                return;
            }

            try
            {
                ModReloader.SetPending(ModReloader.Prepare(mod));
            }
            catch (Exception e)
            {
                Debug.LogWarning($"{Log.Prefix} {ModId} not reloaded, restart the game.\n{e}");
                return;
            }

            SceneManager.sceneUnloaded += OnSceneUnloaded;
            _handles.SceneLoader.StartSaveGameInstantly(save);
        }

        // Only to see in the log whether the old scene is gone before the commit.
        private static void OnSceneUnloaded(Scene scene)
        {
            SceneManager.sceneUnloaded -= OnSceneUnloaded;
            Debug.Log($"{Log.Prefix} scene {scene.name} unloaded.");
        }
    }
}
