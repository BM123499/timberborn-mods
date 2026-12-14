using Bindito.Core;
using Timberborn.GameSaveRuntimeSystem;
using Timberborn.GameSceneLoading;
using Timberborn.Modding;
using Timberborn.SettlementNameSystem;
using Timberborn.SingletonSystem;

namespace TimberReload.Game
{
    /// <summary>The game services of the current scene; the game-only ones are null in the main menu.</summary>
    internal sealed class GameHandles
    {
        public static GameHandles Current;

        public ModRepository Mods;
        public GameLoader Loader;
        public GameSaver Saver;
        public GameSceneLoader SceneLoader;
        public SettlementReferenceService Settlement;
    }

    internal sealed class MenuBinding : ILoadableSingleton
    {
        private readonly ModRepository _mods;

        public MenuBinding(ModRepository mods) => _mods = mods;

        public void Load() => GameHandles.Current = new GameHandles { Mods = _mods };
    }

    [Context("MainMenu")]
    internal sealed class TimberReloadMenuConfigurator : Configurator
    {
        protected override void Configure() => Bind<MenuBinding>().AsSingleton();
    }

    [Context("Game")]
    internal sealed class TimberReloadGameConfigurator : Configurator
    {
        protected override void Configure() => Bind<SpikeHotkey>().AsSingleton();
    }
}
