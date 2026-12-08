using BeaverCurrents.Overlay;
using BeaverCurrents.Settings;
using BeaverCurrents.Water;
using Bindito.Core;
using Timberborn.PowerGeneration;
using Timberborn.TemplateInstantiation;

namespace BeaverCurrents {
  [Context("Game")]
  public class BeaverCurrentsConfigurator : Configurator {

    protected override void Configure() {
      Bind<WaterSection>().AsSingleton();
      Bind<WaterWheelSection>().AsSingleton();
      Bind<OverlaySection>().AsSingleton();
      MultiBind<ModSettings.CoreUI.IModSettingElementFactory>().To<StepSliderElementFactory>().AsSingleton();
      MultiBind<ModSettings.CoreUI.IModSettingElementFactory>().To<DevSettingElementFactory>().AsSingleton();
      Bind<GameplaySettingsStore>().To<SavedGameplaySettings>().AsSingleton();
      Bind<CurrentsSettings>().AsSingleton();
      Bind<WheelDragMap>().AsSingleton();
      Bind<WheelDemandService>().AsSingleton();
      Bind<BedFrictionState>().AsSingleton();
      Bind<WaterMomentumState>().AsSingleton();
      Bind<WaterFlowOverlay>().AsSingleton();
      Bind<FlowOverlayButton>().AsSingleton();
      Bind<DepthOverlayButton>().AsSingleton();
      Bind<Diagnostics.StateDump>().AsSingleton();
      Bind<WheelDragComponent>().AsTransient();
      MultiBind<TemplateModule>().ToProvider(ProvideTemplateModule).AsSingleton();
    }

    private static TemplateModule ProvideTemplateModule() {
      var builder = new TemplateModule.Builder();
      builder.AddDecorator<WaterPoweredGenerator, WheelDragComponent>();
      return builder.Build();
    }
  }

  /// <summary>Main menu: the settings screen; water wheel settings are the defaults for new games.</summary>
  [Context("MainMenu")]
  public class BeaverCurrentsMainMenuConfigurator : Configurator {

    protected override void Configure() {
      Bind<WaterSection>().AsSingleton();
      Bind<WaterWheelSection>().AsSingleton();
      Bind<OverlaySection>().AsSingleton();
      MultiBind<ModSettings.CoreUI.IModSettingElementFactory>().To<StepSliderElementFactory>().AsSingleton();
      MultiBind<ModSettings.CoreUI.IModSettingElementFactory>().To<DevSettingElementFactory>().AsSingleton();
      Bind<GameplaySettingsStore>().To<GlobalGameplaySettings>().AsSingleton();
    }
  }
}
