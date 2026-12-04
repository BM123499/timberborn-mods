using BeaverBreeze.Settings.Sections;
using Bindito.Core;

namespace BeaverBreeze.Settings {
  /// <summary>The settings screen's sections, in the main menu and in game.</summary>
  public abstract class BeaverBreezeSectionsConfigurator : Configurator {

    protected override void Configure() {
      Bind<WindSection>().AsSingleton();
      Bind<WindmillSection>().AsSingleton();
      Bind<WeatherSection>().AsSingleton();
      Bind<AirFlowSection>().AsSingleton();
      Bind<SmogSection>().AsSingleton();
      Bind<SmogEffectsSection>().AsSingleton();
      Bind<VisualsSection>().AsSingleton();
      Bind<PerformanceSection>().AsSingleton();
      Bind<DebugSection>().AsSingleton();
    }
  }

  /// <summary>Main menu: gameplay settings are the defaults for new games, on this computer.</summary>
  [Context("MainMenu")]
  public class BeaverBreezeMainMenuSettingsConfigurator : BeaverBreezeSectionsConfigurator {

    protected override void Configure() {
      base.Configure();
      Bind<GameplaySettingsStore>().To<GlobalGameplaySettings>().AsSingleton();
    }
  }

  /// <summary>In game: gameplay settings are saved with the game.</summary>
  [Context("Game")]
  public class BeaverBreezeSettingsConfigurator : BeaverBreezeSectionsConfigurator {

    protected override void Configure() {
      base.Configure();
      Bind<GameplaySettingsStore>().To<SavedGameplaySettings>().AsSingleton();
      Bind<BeaverBreezeSettings>().AsSingleton();
    }
  }
}
