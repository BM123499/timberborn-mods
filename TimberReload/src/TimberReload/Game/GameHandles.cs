using Bindito.Core;
using Timberborn.CoreUI;
using Timberborn.GameSaveRuntimeSystem;
using Timberborn.GameSceneLoading;
using Timberborn.Modding;
using Timberborn.SettlementNameSystem;
using Timberborn.SingletonSystem;

namespace TimberReload.Game
{
    /// <summary>
    /// The game services of the current scene: null between scenes and in the map editor; the game-only ones are null
    /// in the main menu.
    /// </summary>
    internal sealed class GameHandles
    {
        public static GameHandles Current;

        public ModRepository Mods;
        public DialogBoxShower Dialogs;
        public GameLoader Loader;
        public GameSaver Saver;
        public GameSceneLoader SceneLoader;
        public SettlementReferenceService Settlement;
    }

    internal sealed class MenuBinding : ILoadableSingleton, IUnloadableSingleton
    {
        private readonly GameHandles _handles;

        public MenuBinding(ModRepository mods, DialogBoxShower dialogs) =>
            _handles = new GameHandles { Mods = mods, Dialogs = dialogs };

        public void Load() => GameHandles.Current = _handles;

        public void Unload()
        {
            if (GameHandles.Current == _handles)
            {
                GameHandles.Current = null;
            }
        }
    }

    internal sealed class GameBinding : ILoadableSingleton, IUnloadableSingleton
    {
        private readonly GameHandles _handles;

        public GameBinding(ModRepository mods, GameLoader loader, GameSaver saver, GameSceneLoader sceneLoader,
            SettlementReferenceService settlement, DialogBoxShower dialogs) =>
            _handles = new GameHandles
                {
                    Mods = mods, Loader = loader, Saver = saver, SceneLoader = sceneLoader, Settlement = settlement,
                    Dialogs = dialogs
                };

        public void Load() => GameHandles.Current = _handles;

        public void Unload()
        {
            if (GameHandles.Current == _handles)
            {
                GameHandles.Current = null;
            }
        }
    }

    [Context("MainMenu")]
    internal sealed class TimberReloadMenuConfigurator : Configurator
    {
        protected override void Configure() => Bind<MenuBinding>().AsSingleton();
    }

    [Context("Game")]
    internal sealed class TimberReloadGameConfigurator : Configurator
    {
        protected override void Configure() => Bind<GameBinding>().AsSingleton();
    }
}
