using Bindito.Core;

namespace BeaverBreeze.Settings {
  /// <summary>Settings must exist in the main menu too, so they can be edited there.</summary>
  [Context("Game")]
  [Context("MainMenu")]
  public class BeaverBreezeSettingsConfigurator : Configurator {

    protected override void Configure() {
      Bind<BeaverBreezeSettings>().AsSingleton();
    }

  }
}
