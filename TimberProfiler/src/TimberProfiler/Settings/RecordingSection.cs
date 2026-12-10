using ModSettings.Common;
using ModSettings.Core;
using Timberborn.Modding;
using Timberborn.SettingsSystem;

namespace TimberProfiler.Settings {
  /// <summary>Recording preferences shared by all saves on this computer.</summary>
  public sealed class RecordingSection : ModSettingsOwner {
    public readonly ModSetting<bool> AutoRecordOnLoad;

    public RecordingSection(ISettings settings, ModSettingsOwnerRegistry registry, ModRepository mods)
        : base(settings, registry, mods) {
      AutoRecordOnLoad = new ModSetting<bool>(false, ModSettingDescriptor
          .Create("Record when a save loads")
          .SetTooltip("Start a detailed recording when a game finishes loading. "
              + "Stop and save from the profiler panel or F9. "
              + "Recording stops and saves automatically after 10 minutes."));
    }

    protected override string ModId => "TimberProfiler";
    public override string HeaderLocKey => "TimberProfiler.Settings.Recording";
    public override ModSettingsContext ChangeableOn => ModSettingsContext.All;

    protected override void OnBeforeLoad() {
      AddCustomModSetting(AutoRecordOnLoad, "TimberProfiler.AutoRecordOnLoad");
    }
  }
}
