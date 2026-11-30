using BeaverBreeze.Wind;
using Bindito.Core;

namespace BeaverBreeze {
  [Context("Game")]
  public class BeaverBreezeConfigurator : Configurator {

    protected override void Configure() {
      Bind<LocalWindService>().AsSingleton();
    }

  }
}
