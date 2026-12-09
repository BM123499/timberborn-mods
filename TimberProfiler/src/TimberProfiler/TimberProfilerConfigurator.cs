using Bindito.Core;

namespace TimberProfiler {
  [Context("Game")]
  public sealed class TimberProfilerConfigurator : Configurator {
    protected override void Configure() {
      Bind<Recorder>().AsSingleton();
      Bind<ProfilerPanel>().AsSingleton();
    }
  }
}
