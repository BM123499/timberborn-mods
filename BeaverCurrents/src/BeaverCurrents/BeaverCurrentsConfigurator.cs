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
      Bind<CurrentsSettings>().AsSingleton();
      Bind<WheelDragMap>().AsSingleton();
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

  /// <summary>Main menu: the settings screen.</summary>
  [Context("MainMenu")]
  public class BeaverCurrentsMainMenuConfigurator : Configurator {

    protected override void Configure() {
      Bind<CurrentsSettings>().AsSingleton();
    }
  }
}
