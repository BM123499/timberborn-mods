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
using Timberborn.TemplateInstantiation;

namespace BeaverBreeze {
  [Context("Game")]
  public class BeaverBreezeConfigurator : Configurator {

    protected override void Configure() {
      Bind<LocalWindService>().AsSingleton();
      Bind<WindGridService>().AsSingleton();
      Bind<WindFieldService>().AsSingleton();
      Bind<AirFlowService>().AsSingleton();
      Bind<WindEvaporationService>().AsSingleton();
      Bind<SmogService>().AsSingleton();
      Bind<FanService>().AsSingleton();
      Bind<ManualWindService>().AsSingleton();
      Bind<WindOverlay>().AsSingleton();
      Bind<AirVisualsService>().AsSingleton();
      Bind<PerfPanel>().AsSingleton();
      MultiBind<IDevModule>().To<WindDevModule>().AsSingleton();
      Bind<LocalAirStation>().AsTransient();
      Bind<FanAnimator>().AsTransient();
      Bind<FanModel>().AsTransient();
      Bind<FanAngle>().AsTransient();
      Bind<LocalAirFragment>().AsSingleton();
      Bind<FanFragment>().AsSingleton();
      MultiBind<TemplateModule>().ToProvider(ProvideTemplateModule).AsSingleton();
      MultiBind<EntityPanelModule>().ToProvider<EntityPanelModuleProvider>().AsSingleton();
    }

    private static TemplateModule ProvideTemplateModule() {
      var builder = new TemplateModule.Builder();
      builder.AddDecorator<WeatherStation, LocalAirStation>();
      builder.AddDecorator<BreezeFanSpec, FanAngle>();
      builder.AddDecorator<BreezeFanSpec, FanAnimator>();
      builder.AddDecorator<BreezeFanSpec, FanModel>();
      return builder.Build();
    }

    private class EntityPanelModuleProvider : IProvider<EntityPanelModule> {

      private readonly LocalAirFragment _localAirFragment;
      private readonly FanFragment _fanFragment;

      public EntityPanelModuleProvider(LocalAirFragment localAirFragment, FanFragment fanFragment) {
        _localAirFragment = localAirFragment;
        _fanFragment = fanFragment;
      }

      public EntityPanelModule Get() {
        var builder = new EntityPanelModule.Builder();
        // Above the game's weather station section (top fragments, order 0): the mode dropdown on top.
        builder.AddTopFragment(_localAirFragment, -1);
        builder.AddMiddleFragment(_fanFragment);
        return builder.Build();
      }

    }

  }
}
