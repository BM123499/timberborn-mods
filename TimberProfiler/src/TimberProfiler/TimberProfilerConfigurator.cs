using Bindito.Core;
using TimberProfiler.Settings;
using TimberProfiler.UI;

namespace TimberProfiler {
  [Context("Game")]
  public sealed class TimberProfilerConfigurator : Configurator {
    protected override void Configure() {
      Bind<RecordingSection>().AsSingleton();
      Bind<DisplaySection>().AsSingleton();
      Bind<AdvancedTimingSection>().AsSingleton();
      Bind<Recorder>().AsSingleton();
      Bind<GameDiagnostics>().AsSingleton();
      Bind<GameSkin>().AsSingleton();
      Bind<ProfilerPanel>().AsSingleton();
      Bind<ProfilerHotkeys>().AsSingleton();
      Bind<LoadTick>().AsSingleton();
    }
  }

  [Context("MainMenu")]
  public sealed class TimberProfilerMainMenuConfigurator : Configurator {
    protected override void Configure() {
      Bind<RecordingSection>().AsSingleton();
      Bind<DisplaySection>().AsSingleton();
      Bind<AdvancedTimingSection>().AsSingleton();
    }
  }
}
