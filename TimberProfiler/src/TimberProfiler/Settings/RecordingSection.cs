using ModSettings.Common;
using ModSettings.Core;
using Timberborn.Modding;
using Timberborn.SettingsSystem;

namespace TimberProfiler.Settings {
  public sealed class RecordingSection : ModSettingsOwner {
    public readonly ModSetting<bool> LiveWhileOpen, AutoRecordOnLoad, TickOnLoad;
    public readonly ModSetting<bool> WriteCsv;
    public readonly RangeIntModSetting RecordCapMinutes;
    public RecordingSection(ISettings settings, ModSettingsOwnerRegistry registry, ModRepository mods)
        : base(settings, registry, mods) {
      LiveWhileOpen = new ModSetting<bool>(true, ModSettingDescriptor
          .Create("Measure live while the panel is open")
          .SetTooltip("While the panel is open, measure the game and mods and show the last minute. "
              + "Nothing is written to a file and there is no time limit; closing the panel stops it. "
              + "Press Record to save a report."));
      AutoRecordOnLoad = new ModSetting<bool>(false, ModSettingDescriptor
          .Create("Record when a save loads")
          .SetTooltip("Start a detailed recording when a game finishes loading. "
              + "Stop and save from the profiler panel or the recording key. "
              + "The recording cap below also stops and saves it."));
      TickOnLoad = new ModSetting<bool>(false, ModSettingDescriptor
          .Create("Run one tick after loading")
          .SetTooltip("Run one game tick right after a save loads, even while the game is paused. "
              + "With \"Record when a save loads\" on, it waits until the recording has started, so the tick is measured."));
      RecordCapMinutes = new RangeIntModSetting(10, 1, 60, ModSettingDescriptor
          .Create("Recording cap (minutes)")
          .SetTooltip("Automatically stop and save a recording after this many active minutes. "
              + "Live measuring has no limit."));
      WriteCsv = new ModSetting<bool>(true, ModSettingDescriptor
          .Create("Write frame CSV")
          .SetTooltip("Save a per-frame CSV alongside the text report. Turn off to reduce memory use during long recordings."));
    }
    protected override string ModId => "TimberProfiler";
    public override string HeaderLocKey => "TimberProfiler.Settings.Recording";
    public override ModSettingsContext ChangeableOn => ModSettingsContext.All;

    public override int Order => 1;
    protected override void OnBeforeLoad() {
      AddCustomModSetting(LiveWhileOpen, "TimberProfiler.LiveWhileOpen");
      AddCustomModSetting(AutoRecordOnLoad, "TimberProfiler.AutoRecordOnLoad");
      AddCustomModSetting(TickOnLoad, "TimberProfiler.TickOnLoad");
      AddCustomModSetting(RecordCapMinutes, "TimberProfiler.RecordCapMinutes");
      AddCustomModSetting(WriteCsv, "TimberProfiler.WriteCsv");
    }
  }
}
