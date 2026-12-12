using ModSettings.Common;
using ModSettings.Core;
using System.Linq;
using Timberborn.Modding;
using Timberborn.SettingsSystem;

namespace TimberProfiler.Settings {
  public sealed class RecordingSection : ModSettingsOwner {
    public readonly ModSetting<bool> LiveWhileOpen, AutoRecordOnLoad;
    public readonly ModSetting<bool> WriteCsv;
    public readonly ModSetting<bool> AnnotateIncidents = new ModSetting<bool>(true,
        ModSettingDescriptor.Create("Annotate screenshots")
            .SetTooltip("Add one screenshot observation hook in Methods and Phases.\n"
                + "Report managed screenshot requests overlapping a frame as clues, not proven causes.\n"
                + "Save observation is unavailable until a safe game boundary is validated.\n"
                + "Native screenshot completion and OS screenshots are not observed.\n"
                + "Frame only keeps zero method hooks. Applies to the next session."));
    public readonly ModSetting<bool> PhaseWorkers = new ModSetting<bool>(false,
        ModSettingDescriptor.Create("Time worker batches in Phases")
            .SetTooltip("Only applies to Phases, from the next session.\n"
                + "Time every scheduler worker batch. This can add many callbacks.\n"
                + "Off: omit the worker hook; keep main-thread phases and exact wait.\n"
                + "Worker elapsed overlaps frames and cannot identify an individual mod."));
    public readonly LimitedStringModSetting CaptureMode = new LimitedStringModSetting(1,
        new[] { "Frame only", "Methods", "Phases" }
            .Select(value => new NonLocalizedLimitedStringModSettingValue(value)).ToArray(),
        ModSettingDescriptor.Create("Capture mode")
            .SetTooltip("Frame only: frame times, simulation progress and passive diagnostics; no method hooks or forced load tick.\n"
                + "Methods: detailed game and mod timing.\n"
                + "Phases: shared dispatch and exact wait; worker batches are optional. No individual mod timing.\n"
                + "Applies to the next session."));
    public readonly RangeIntModSetting RecordCapMinutes;
    public RecordingSection(ISettings settings, ModSettingsOwnerRegistry registry, ModRepository mods)
        : base(settings, registry, mods) {
      LiveWhileOpen = new ModSetting<bool>(true, ModSettingDescriptor
          .Create("Measure live while the panel is open")
          .SetTooltip("While the panel is open, measure the game and mods and show the last minute.\n"
              + "No file or time limit. Closing the panel stops live measuring.\n"
              + "Press Record to save a report."));
      AutoRecordOnLoad = new ModSetting<bool>(false, ModSettingDescriptor
          .Create("Record when a save loads")
          .SetTooltip("Start a detailed recording when a game finishes loading.\n"
              + "Stop and save from the profiler panel or the recording key.\n"
              + "The recording cap below also stops and saves it."));
      RecordCapMinutes = new RangeIntModSetting(10, 1, 60, ModSettingDescriptor
          .Create("Recording cap (minutes)")
          .SetTooltip("Automatically stop and save a recording after this many active minutes.\n"
              + "Live measuring has no limit."));
      WriteCsv = new ModSetting<bool>(true, ModSettingDescriptor
          .Create("Write frame CSV")
          .SetTooltip("Save a per-frame CSV alongside the text report.\n"
              + "While recording, buffered chunks are written to a temporary file.\n"
              + "Turn off to avoid per-frame CSV processing and disk writes."));
    }
    protected override string ModId => "TimberProfiler";
    public override string HeaderLocKey => "TimberProfiler.Settings.Recording";
    public override ModSettingsContext ChangeableOn => ModSettingsContext.All;

    public override int Order => 1;
    protected override void OnBeforeLoad() {
      AddCustomModSetting(LiveWhileOpen, "TimberProfiler.LiveWhileOpen");
      AddCustomModSetting(AutoRecordOnLoad, "TimberProfiler.AutoRecordOnLoad");
      AddCustomModSetting(RecordCapMinutes, "TimberProfiler.RecordCapMinutes");
      AddCustomModSetting(WriteCsv, "TimberProfiler.WriteCsv");
      AddCustomModSetting(CaptureMode, "TimberProfiler.CaptureMode");
      AddCustomModSetting(PhaseWorkers, "TimberProfiler.PhaseWorkers");
      AddCustomModSetting(AnnotateIncidents, "TimberProfiler.AnnotateIncidents");
    }
  }
}
