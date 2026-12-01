using BeaverBreeze.Diagnostics;
using BeaverBreeze.Overlay;
using BeaverBreeze.Wind;
using Bindito.Core;
using Timberborn.Debugging;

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
      Bind<ManualWindService>().AsSingleton();
      Bind<WindOverlay>().AsSingleton();
      Bind<PerfPanel>().AsSingleton();
      MultiBind<IDevModule>().To<WindDevModule>().AsSingleton();
    }

  }
}
