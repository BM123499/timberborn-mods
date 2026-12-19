using BeaverBreeze.Automation;
using BeaverBreeze.Buildings;
using BeaverBreeze.Diagnostics;
using BeaverBreeze.Overlay;
using BeaverBreeze.Visuals;
using BeaverBreeze.Wind;
using Bindito.Core;
using Timberborn.AutomationBuildings;
using Timberborn.Debugging;
using Timberborn.EntityPanelSystem;
using Timberborn.TemplateCollectionSystem;
using Timberborn.TemplateInstantiation;
using Timberborn.TimbermeshMaterials;

namespace BeaverBreeze {
  [Context("Game")]
  public class BeaverBreezeConfigurator : Configurator {

    protected override void Configure() {
      Bind<LocalWindService>().AsSingleton();
      Bind<WindGridService>().AsSingleton();
      Bind<WindFieldService>().AsSingleton();
      Bind<AirFlowService>().AsSingleton();
      Bind<WindEvaporationService>().AsSingleton();
      Bind<PlantAirService>().AsSingleton();
      Bind<SmogService>().AsSingleton();
      Bind<FanService>().AsSingleton();
      Bind<ManualWindService>().AsSingleton();
      Bind<WindWeatherService>().AsSingleton();
      Bind<WindOverlay>().AsSingleton();
      Bind<AirVisualsService>().AsSingleton();
      Bind<TreeSwayService>().AsSingleton();
      Bind<SmogToggleButton>().AsSingleton();
      MultiBind<IDevModule>().To<WindDevModule>().AsSingleton();
      Bind<OtherFactionBuildings>().AsSingleton();
      MultiBind<ITemplateCollectionIdProvider>().ToExisting<OtherFactionBuildings>();
      MultiBind<IMaterialCollectionIdsProvider>().ToExisting<OtherFactionBuildings>();
      Bind<LocalAirStation>().AsTransient();
      Bind<FanAnimator>().AsTransient();
      Bind<ChimneyModel>().AsTransient();
      Bind<ScrubberAnimator>().AsTransient();
      Bind<ScrubberFragment>().AsSingleton();
      Bind<FanAngle>().AsTransient();
      Bind<LocalAirFragment>().AsSingleton();
      Bind<ChimneyFragment>().AsSingleton();
      Bind<ChimneyHighlightService>().AsSingleton();
      Bind<ChimneySmokeService>().AsSingleton();
      Bind<FanFragment>().AsSingleton();
      MultiBind<TemplateModule>().ToProvider(ProvideTemplateModule).AsSingleton();
      MultiBind<EntityPanelModule>().ToProvider<EntityPanelModuleProvider>().AsSingleton();
    }

    private static TemplateModule ProvideTemplateModule() {
      var builder = new TemplateModule.Builder();
      builder.AddDecorator<WeatherStation, LocalAirStation>();
      builder.AddDecorator<BreezeFanSpec, FanAngle>();
      builder.AddDecorator<BreezeFanSpec, FanAnimator>();
      builder.AddDecorator<BreezeChimneySpec, ChimneyModel>();
      builder.AddDecorator<BreezeScrubberSpec, ScrubberAnimator>();
      return builder.Build();
    }

    private class EntityPanelModuleProvider : IProvider<EntityPanelModule> {

      private readonly LocalAirFragment _localAirFragment;
      private readonly ChimneyFragment _chimneyFragment;
      private readonly FanFragment _fanFragment;
      private readonly ScrubberFragment _scrubberFragment;

      public EntityPanelModuleProvider(LocalAirFragment localAirFragment, ChimneyFragment chimneyFragment,
                                       FanFragment fanFragment, ScrubberFragment scrubberFragment) {
        _scrubberFragment = scrubberFragment;
        _localAirFragment = localAirFragment;
        _chimneyFragment = chimneyFragment;
        _fanFragment = fanFragment;
      }

      public EntityPanelModule Get() {
        var builder = new EntityPanelModule.Builder();
        // Above the game's weather station section (top fragments, order 0): the mode dropdown on top.
        builder.AddTopFragment(_localAirFragment, -1);
        builder.AddMiddleFragment(_chimneyFragment);
        builder.AddMiddleFragment(_fanFragment);
        builder.AddMiddleFragment(_scrubberFragment);
        return builder.Build();
      }

    }

  }
}
