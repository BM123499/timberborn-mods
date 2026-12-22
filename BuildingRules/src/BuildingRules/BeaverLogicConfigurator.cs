using Timberborn.Attractions;
using Timberborn.Automation;
using Timberborn.Illumination;
using BuildingRules.Logic;
using BuildingRules.UI;
using Bindito.Core;
using Timberborn.DistributionSystem;
using Timberborn.ConstructionSites;
using Timberborn.Explosions;
using Timberborn.FireworkSystem;
using Timberborn.InventorySystem;
using Timberborn.AutomationBuildings;
using Timberborn.WaterSourceSystem;
using Timberborn.Buildings;
using Timberborn.Emptying;
using Timberborn.EntityPanelSystem;
using Timberborn.Gathering;
using Timberborn.Planting;
using Timberborn.PowerManagement;
using Timberborn.TemplateInstantiation;
using Timberborn.WaterBuildings;
using Timberborn.Workshops;
using Timberborn.WorkSystem;

namespace BuildingRules {
  /// <summary>The settings screen in the main menu.</summary>
  [Context("MainMenu")]
  public class BuildingRulesMainMenuConfigurator : Configurator {

    protected override void Configure() {
      Bind<LogicSettings>().AsSingleton();
    }
  }

  [Context("Game")]
  public class BuildingRulesConfigurator : Configurator {

    protected override void Configure() {
      Bind<DistrictFinder>().AsSingleton();
      Bind<SignalFinder>().AsSingleton();
      Bind<BadgeMaker>().AsSingleton();
      Bind<NoticeSounds>().AsSingleton();
      Bind<ReadingServices>().AsSingleton();
      Bind<LogicSettings>().AsSingleton();
      Bind<LogicService>().AsSingleton();
      Bind<GlobalVariables>().AsSingleton();
      Bind<LogicBuilding>().AsTransient();
      Bind<PowerUse>().AsTransient();
      Bind<BlockText>().AsSingleton();
      Bind<Skin>().AsSingleton();
      Bind<LogicEditor>().AsSingleton();
      Bind<LogicOverview>().AsSingleton();
      Bind<CopyRulesTool>().AsSingleton();
      Bind<LogicFragment>().AsSingleton();
      MultiBind<TemplateModule>().ToProvider(ProvideTemplateModule).AsSingleton();
      MultiBind<EntityPanelModule>().ToProvider<EntityPanelModuleProvider>().AsSingleton();
    }

    private static TemplateModule ProvideTemplateModule() {
      var builder = new TemplateModule.Builder();
      // One LogicBuilding per building: the game adds a decorator only once however many subjects match.
      builder.AddDecorator<IFinishedPausable, LogicBuilding>();
      builder.AddDecorator<Manufactory, LogicBuilding>();
      builder.AddDecorator<Gate, LogicBuilding>();
      builder.AddDecorator<Floodgate, LogicBuilding>();
      builder.AddDecorator<Workplace, LogicBuilding>();
      builder.AddDecorator<Emptiable, LogicBuilding>();
      builder.AddDecorator<Clutch, LogicBuilding>();
      builder.AddDecorator<Lever, LogicBuilding>();
      builder.AddDecorator<ITransmitter, LogicBuilding>();
      builder.AddDecorator<CustomizableIlluminator, LogicBuilding>();
      builder.AddDecorator<FillValve, LogicBuilding>();
      builder.AddDecorator<ThrottlingValve, LogicBuilding>();
      // Showers: their pipe depth (pumps get it through their other decorators).
      builder.AddDecorator<WaterInputPipeCoordinates, LogicBuilding>();
      builder.AddDecorator<Attraction, LogicBuilding>();
      builder.AddDecorator<PlantablePrioritizer, LogicBuilding>();
      builder.AddDecorator<GatherablePrioritizer, LogicBuilding>();
      builder.AddDecorator<DistrictDistributionSetting, LogicBuilding>();
      builder.AddDecorator<SingleGoodAllower, LogicBuilding>();
      builder.AddDecorator<FireworkLauncher, LogicBuilding>();
      builder.AddDecorator<Dynamite, LogicBuilding>();
      builder.AddDecorator<IAutomatableNeeder, LogicBuilding>();  // the detonator, which is nothing else
      builder.AddDecorator<UnstableCore, LogicBuilding>();
      builder.AddDecorator<WaterSourceRegulator, LogicBuilding>();
      builder.AddDecorator<WaterSource, LogicBuilding>();
      // Every construction site: pause and warnings while it is built.
      builder.AddDecorator<ConstructionSite, LogicBuilding>();
      builder.AddDecorator<StreamGauge, LogicBuilding>();
      // Workshops' power use (every workshop has the switch; only powered ones use it).
      builder.AddDecorator<WorkplacePowerConsumptionSwitch, PowerUse>();
      return builder.Build();
    }

    private class EntityPanelModuleProvider : IProvider<EntityPanelModule> {
      private readonly LogicFragment _fragment;

      public EntityPanelModuleProvider(LogicFragment fragment) => _fragment = fragment;

      public EntityPanelModule Get() {
        var builder = new EntityPanelModule.Builder();
        // Next to the game's automation section (bottom, order 100).
        builder.AddBottomFragment(_fragment, 101);
        return builder.Build();
      }
    }
  }
}
