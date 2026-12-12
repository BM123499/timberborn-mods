using BeaverCurrents.Effects;
using BeaverCurrents.Overlay;
using BeaverCurrents.Settings;
using BeaverCurrents.Water;
using Bindito.Core;
using Timberborn.EntityPanelSystem;
using Timberborn.PowerGeneration;
using Timberborn.TemplateInstantiation;

namespace BeaverCurrents {
  [Context("Game")]
  public class BeaverCurrentsConfigurator : Configurator {

    protected override void Configure() {
      Bind<WaterSection>().AsSingleton();
      Bind<WaterWheelSection>().AsSingleton();
      Bind<OverlaySection>().AsSingleton();
      Bind<EffectsSection>().AsSingleton();
      MultiBind<ModSettings.CoreUI.IModSettingElementFactory>().To<StepSliderElementFactory>().AsSingleton();
      MultiBind<ModSettings.CoreUI.IModSettingElementFactory>().To<DevSettingElementFactory>().AsSingleton();
      Bind<GameplaySettingsStore>().To<SavedGameplaySettings>().AsSingleton();
      Bind<CurrentsSettings>().AsSingleton();
      Bind<MapNotice>().AsSingleton();
      Bind<WheelDragMap>().AsSingleton();
      Bind<WheelDemandService>().AsSingleton();
      Bind<FrictionState>().AsSingleton();
      Bind<WaterMomentumState>().AsSingleton();
      Bind<WaterFlowOverlay>().AsSingleton();
      Bind<OverlayModeButton>().AsSingleton();
      Bind<WaterReadout>().AsSingleton();
      Bind<WaterfallEffects>().AsSingleton();
      Bind<Diagnostics.StateDump>().AsSingleton();
      Bind<WheelDragComponent>().AsTransient();
      Bind<WheelMinTorque>().AsTransient();
      Bind<EasedStartModifier>().AsTransient();
      Bind<WheelMinTorqueFragment>().AsSingleton();
      MultiBind<TemplateModule>().ToProvider(ProvideTemplateModule).AsSingleton();
      MultiBind<EntityPanelModule>().ToProvider<EntityPanelModuleProvider>().AsSingleton();
    }

    private static TemplateModule ProvideTemplateModule() {
      var builder = new TemplateModule.Builder();
      builder.AddDecorator<WaterPoweredGenerator, WheelMinTorque>();
      builder.AddDecorator<WaterPoweredGenerator, WheelDragComponent>();
      builder.AddDecorator<Timberborn.WaterSourceSystem.WaterSource, EasedStartModifier>();
      return builder.Build();
    }

    private class EntityPanelModuleProvider : IProvider<EntityPanelModule> {

      private readonly WheelMinTorqueFragment _wheelFragment;

      public EntityPanelModuleProvider(WheelMinTorqueFragment wheelFragment) {
        _wheelFragment = wheelFragment;
      }

      public EntityPanelModule Get() {
        var builder = new EntityPanelModule.Builder();
        builder.AddMiddleFragment(_wheelFragment);
        return builder.Build();
      }
    }
  }

  /// <summary>
  /// Map editor: friction, momentum and the water overlay (no wheels can be built there). The water settings are
  /// saved with the map.
  /// </summary>
  [Context("MapEditor")]
  public class BeaverCurrentsMapEditorConfigurator : Configurator {

    protected override void Configure() {
      Bind<WaterSection>().AsSingleton();
      Bind<WaterWheelSection>().AsSingleton();
      Bind<OverlaySection>().AsSingleton();
      Bind<EffectsSection>().AsSingleton();
      MultiBind<ModSettings.CoreUI.IModSettingElementFactory>().To<StepSliderElementFactory>().AsSingleton();
      MultiBind<ModSettings.CoreUI.IModSettingElementFactory>().To<DevSettingElementFactory>().AsSingleton();
      Bind<GameplaySettingsStore>().To<MapGameplaySettings>().AsSingleton();
      Bind<CurrentsSettings>().AsSingleton();
      Bind<FrictionState>().AsSingleton();
      Bind<WaterMomentumState>().AsSingleton();
      Bind<WheelDragMap>().AsSingleton(); // stays empty: the overlay and the readout ask it about wheels
      Bind<WaterFlowOverlay>().AsSingleton();
      Bind<OverlayModeButton>().AsSingleton();
      Bind<WaterReadout>().AsSingleton();
      Bind<WaterfallEffects>().AsSingleton();
    }
  }

  /// <summary>Main menu: the settings screen; water wheel settings are the defaults for new games.</summary>
  [Context("MainMenu")]
  public class BeaverCurrentsMainMenuConfigurator : Configurator {

    protected override void Configure() {
      Bind<WaterSection>().AsSingleton();
      Bind<WaterWheelSection>().AsSingleton();
      Bind<OverlaySection>().AsSingleton();
      Bind<EffectsSection>().AsSingleton();
      MultiBind<ModSettings.CoreUI.IModSettingElementFactory>().To<StepSliderElementFactory>().AsSingleton();
      MultiBind<ModSettings.CoreUI.IModSettingElementFactory>().To<DevSettingElementFactory>().AsSingleton();
      Bind<GameplaySettingsStore>().To<GlobalGameplaySettings>().AsSingleton();
    }
  }
}
