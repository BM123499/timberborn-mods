using ModSettings.Common;
using ModSettings.Core;
using System;
using System.Collections.Generic;
using System.Linq;
using Timberborn.Modding;
using Timberborn.SettingsSystem;

namespace TimberProfiler.Settings {
  /// <summary>Recording preferences shared by all saves on this computer.</summary>
  public sealed class RecordingSection : ModSettingsOwner {
    public static readonly string[] Themes = { "Game", "Classic", "Light" };
    public static readonly string[] CompactLayouts = { "Graph", "Frame bar", "Small box" };

    public readonly ModSetting<bool> AutoRecordOnLoad;
    public readonly ModSetting<bool> SampleHot = new ModSetting<bool>(false, ModSettingDescriptor.Create("Sample skipped methods").SetTooltip("Briefly reinstall timing hooks to estimate hot methods. May cause stutters. Applies next recording."));
    public readonly ModSetting<bool> RecheckHotMethods;
    public readonly ModSetting<bool> ShowPanelAtStart, ShowFrameGraph, ShowFrameBar, ShowSources, ShowMethodDetails;
    public readonly ModSetting<bool> WriteCsv, ProbeComponents, ProbePatches, CollectModMetrics;
    public readonly ModSetting<bool> ShowSystemDiagnostics, ReadGameTimers;
    public readonly RangeIntModSetting RecordCapMinutes, HotMethodLimit, DeepHookLimit;
    public readonly LimitedStringModSetting DeepScanMod, PanelTheme, CompactLayout;

    private static NonLocalizedLimitedStringModSettingValue[] Options(IEnumerable<string> names) =>
        names.Select(name => new NonLocalizedLimitedStringModSettingValue(name)).ToArray();

    public RecordingSection(ISettings settings, ModSettingsOwnerRegistry registry, ModRepository mods)
        : base(settings, registry, mods) {
      AutoRecordOnLoad = new ModSetting<bool>(false, ModSettingDescriptor
          .Create("Record when a save loads")
          .SetTooltip("Start a detailed recording when a game finishes loading. "
              + "Stop and save from the profiler panel or the recording key. "
              + "The recording cap below also stops and saves it."));
      ShowPanelAtStart = new ModSetting<bool>(false, ModSettingDescriptor
          .Create("Show panel when a save loads")
          .SetTooltip("Open the profiler panel after a game finishes loading."));
      PanelTheme = new LimitedStringModSetting(0, Options(Themes), ModSettingDescriptor
          .Create("Panel theme")
          .SetTooltip("Game: Timberborn's wood and leaves. Classic: dark and plain. Light: light and plain."));
      CompactLayout = new LimitedStringModSetting(0, Options(CompactLayouts), ModSettingDescriptor
          .Create("Compact view shows")
          .SetTooltip("Graph: FPS and the recent frame times. Frame bar: how each frame splits between the game, "
              + "mods and untimed work. Small box: FPS and the rating only."));
      ShowFrameGraph = new ModSetting<bool>(true, ModSettingDescriptor
          .Create("Show frame graph")
          .SetTooltip("Show the recent frame-time graph in the Summary and Developer views."));
      ShowFrameBar = new ModSetting<bool>(true, ModSettingDescriptor
          .Create("Show where each frame goes")
          .SetTooltip("Show the bar splitting each frame between the game, mods and untimed work in the Summary view."));
      ShowSources = new ModSetting<bool>(true, ModSettingDescriptor
          .Create("Show game and mod totals")
          .SetTooltip("Show measured main-thread time by source in the Summary and Developer views."));
      ShowMethodDetails = new ModSetting<bool>(true, ModSettingDescriptor
          .Create("Show selected method details")
          .SetTooltip("Show the detail card below the Developer method list after selecting a method."));
      RecordCapMinutes = new RangeIntModSetting(10, 1, 60, ModSettingDescriptor
          .Create("Recording cap (minutes)")
          .SetTooltip("Automatically stop and save after this many active minutes."));
      WriteCsv = new ModSetting<bool>(true, ModSettingDescriptor
          .Create("Write frame CSV")
          .SetTooltip("Save a per-frame CSV alongside the text report. Turn off to reduce memory use during long recordings."));
      CollectModMetrics = new ModSetting<bool>(true, ModSettingDescriptor
          .Create("Collect mod metrics")
          .SetTooltip("Collect counters and timers supplied by participating mods during recordings."));
      ProbeComponents = new ModSetting<bool>(true, ModSettingDescriptor
          .Create("Time component methods")
          .SetTooltip("Include component Tick and Update methods. Applies to the next recording."));
      ProbePatches = new ModSetting<bool>(true, ModSettingDescriptor
          .Create("Time Harmony patches")
          .SetTooltip("Include patched methods and prefix/postfix/finalizer code. Applies to the next recording."));
      ShowSystemDiagnostics = new ModSetting<bool>(true, ModSettingDescriptor
          .Create("Show System tab")
          .SetTooltip("Show the colony (day, population, speed), CPU, GPU, memory, GC, parallel wait, "
              + "and optional game timers in the Developer view."));
      ReadGameTimers = new ModSetting<bool>(true, ModSettingDescriptor
          .Create("Read the game's built-in timers")
          .SetTooltip("When Timberborn is launched with -metrics, read behavior and workplace timers by difference. "
              + "The profiler never resets the game's timers."));
      HotMethodLimit = new RangeIntModSetting(2000, 100, 10000, ModSettingDescriptor
          .Create("Hot method calls per frame")
          .SetTooltip("Stop timing a method after its observed calls per frame exceed this limit. "
              + "Lower values reduce probe overhead. Applies to the next recording."));
      RecheckHotMethods = new ModSetting<bool>(false, ModSettingDescriptor
          .Create("Recheck skipped methods next recording")
          .SetTooltip("Forget methods previously skipped for being called too often. "
              + "The next recording measures them again and updates the saved exclusions. "
              + "This option resets itself when recording starts."));
      var deepOptions = new[] { "Off" }.Concat(AvailableDeepScanMods(mods))
          .Select(name => new NonLocalizedLimitedStringModSettingValue(name)).ToArray();
      DeepScanMod = new LimitedStringModSetting(0, deepOptions, ModSettingDescriptor
          .Create("Deep scan one mod")
          .SetTooltip("Next recording also times ordinary methods, lambdas, and job code in this mod. "
              + "This can make the game slower; use only for diagnosis."));
      DeepHookLimit = new RangeIntModSetting(500, 100, 1500, ModSettingDescriptor
          .Create("Deep scan hook cap")
          .SetTooltip("Maximum extra methods hooked in the selected mod. Applies to the next recording."));
    }

    private static IEnumerable<string> AvailableDeepScanMods(ModRepository mods) {
      try {
        return mods.EnabledMods.Where(mod => mod.DisplayName != "Timber Profiler")
            .Select(mod => mod.DisplayName).Distinct().OrderBy(name => name).ToArray();
      } catch (NullReferenceException) {
        // The main-menu container may be built before ModRepository initializes EnabledMods.
        return Array.Empty<string>();
      }
    }

    protected override string ModId => "TimberProfiler";
    public override string HeaderLocKey => "TimberProfiler.Settings.Recording";
    public override ModSettingsContext ChangeableOn => ModSettingsContext.All;

    protected override void OnBeforeLoad() {
      AddCustomModSetting(AutoRecordOnLoad, "TimberProfiler.AutoRecordOnLoad");
      AddCustomModSetting(ShowPanelAtStart, "TimberProfiler.ShowPanelAtStart");
      AddCustomModSetting(PanelTheme, "TimberProfiler.PanelTheme");
      AddCustomModSetting(CompactLayout, "TimberProfiler.CompactLayout");
      AddCustomModSetting(ShowFrameGraph, "TimberProfiler.ShowFrameGraph");
      AddCustomModSetting(ShowFrameBar, "TimberProfiler.ShowFrameBar");
      AddCustomModSetting(ShowSources, "TimberProfiler.ShowSources");
      AddCustomModSetting(ShowMethodDetails, "TimberProfiler.ShowMethodDetails");
      AddCustomModSetting(RecordCapMinutes, "TimberProfiler.RecordCapMinutes");
      AddCustomModSetting(WriteCsv, "TimberProfiler.WriteCsv");
      AddCustomModSetting(CollectModMetrics, "TimberProfiler.CollectModMetrics");
      AddCustomModSetting(ProbeComponents, "TimberProfiler.ProbeComponents");
      AddCustomModSetting(ProbePatches, "TimberProfiler.ProbePatches");
      AddCustomModSetting(ShowSystemDiagnostics, "TimberProfiler.ShowSystemDiagnostics");
      AddCustomModSetting(ReadGameTimers, "TimberProfiler.ReadGameTimers");
      AddCustomModSetting(HotMethodLimit, "TimberProfiler.HotMethodLimit");
      AddCustomModSetting(SampleHot, "TimberProfiler.SampleHot");
      AddCustomModSetting(RecheckHotMethods, "TimberProfiler.RecheckHotMethods");
      AddCustomModSetting(DeepScanMod, "TimberProfiler.DeepScanMod");
      AddCustomModSetting(DeepHookLimit, "TimberProfiler.DeepHookLimit");
    }
  }
}
