using ModSettings.Common;
using ModSettings.Core;
using System.Linq;
using Timberborn.Modding;
using Timberborn.SettingsSystem;

namespace TimberProfiler.Settings {
  public sealed class AdvancedTimingSection : ModSettingsOwner {
    public readonly ModSetting<bool> SampleHot = new ModSetting<bool>(false, ModSettingDescriptor
        .Create("Sample skipped methods")
        .SetTooltip("Briefly reinstall timing hooks to estimate hot methods.\n"
            + "May cause stutters. Applies to the next recording."));
    public readonly ModSetting<bool> RecheckHotMethods;
    public readonly ModSetting<bool> HookOnLoad;
    public readonly ModSetting<bool> ProbeComponents, ProbePatches, CollectModMetrics;
    public readonly ModSetting<bool> ReadGameTimers;
    public readonly RangeIntModSetting HotMethodLimit, DeepHookLimit;
    public LimitedStringModSetting DeepScanMod;
    private readonly ModRepository _mods;
    public AdvancedTimingSection(ISettings settings, ModSettingsOwnerRegistry registry, ModRepository mods)
        : base(settings, registry, mods) {
      HookOnLoad = new ModSetting<bool>(true, ModSettingDescriptor
          .Create("Hook on save load")
          .SetTooltip("Install timing hooks when a colony save loads, then run one measured game tick even while paused.\n"
              + "Without automatic recording: brief live measurement, no file.\n"
              + "With \"Record when a save loads\" on, the tick is included in that recording."));
      RecheckHotMethods = new ModSetting<bool>(false, ModSettingDescriptor
          .Create("Recheck skipped methods next recording")
          .SetTooltip("Forget methods previously skipped for being called too often.\n"
              + "The next recording measures them again and updates the saved exclusions.\n"
              + "This option resets itself when recording starts."));
      ProbeComponents = new ModSetting<bool>(true, ModSettingDescriptor
          .Create("Time component methods")
          .SetTooltip("Include component Tick and Update methods.\n"
              + "Applies to the next recording."));
      ProbePatches = new ModSetting<bool>(true, ModSettingDescriptor
          .Create("Time Harmony patches")
          .SetTooltip("Include patched methods and prefix/postfix/finalizer code.\n"
              + "Applies to the next recording."));
      CollectModMetrics = new ModSetting<bool>(true, ModSettingDescriptor
          .Create("Collect mod metrics")
          .SetTooltip("Collect counters and timers supplied by participating mods during recordings."));
      ReadGameTimers = new ModSetting<bool>(true, ModSettingDescriptor
          .Create("Read the game's built-in timers")
          .SetTooltip("With the -metrics launch option, read behavior and workplace timers by difference.\n"
              + "The profiler never resets the game's timers."));
      HotMethodLimit = new RangeIntModSetting(1000, 100, 10000, ModSettingDescriptor
          .Create("Hot method calls per frame")
          .SetTooltip("Stop timing a method after its observed calls per frame exceed this limit.\n"
              + "Lower values reduce probe overhead.\n"
              + "Applies to the next recording."));
      DeepHookLimit = new RangeIntModSetting(500, 100, 1500, ModSettingDescriptor
          .Create("Deep scan hook cap")
          .SetTooltip("Maximum extra methods hooked in the selected mod.\n"
              + "Applies to the next recording."));
      _mods = mods;
    }
    protected override string ModId => "TimberProfiler";
    public override string HeaderLocKey => "TimberProfiler.Settings.AdvancedTiming";
    public override ModSettingsContext ChangeableOn => ModSettingsContext.All;

    public override int Order => 2;
    protected override void OnBeforeLoad() {
      // Keep the existing key so moving this setting retains its saved value.
      AddCustomModSetting(HookOnLoad, "TimberProfiler.TickOnLoad");
      AddCustomModSetting(RecheckHotMethods, "TimberProfiler.RecheckHotMethods");
      AddCustomModSetting(ProbeComponents, "TimberProfiler.ProbeComponents");
      AddCustomModSetting(ProbePatches, "TimberProfiler.ProbePatches");
      AddCustomModSetting(CollectModMetrics, "TimberProfiler.CollectModMetrics");
      AddCustomModSetting(ReadGameTimers, "TimberProfiler.ReadGameTimers");
      AddCustomModSetting(HotMethodLimit, "TimberProfiler.HotMethodLimit");
      if (!_mods.Mods.IsDefault) {
        var deepOptions = new[] { "Off" }.Concat(SourceMap.BuildLabels(_mods.EnabledMods).Where(pair => pair.Key.Manifest.Id != ModId).Select(pair => pair.Value).OrderBy(name => name))
            .Select(name => new NonLocalizedLimitedStringModSettingValue(name)).ToArray();
        DeepScanMod = new LimitedStringModSetting(0, deepOptions, ModSettingDescriptor
            .Create("Deep scan one mod")
            .SetTooltip("Next recording also times ordinary methods, lambdas, and job code in this mod.\n"
                + "This can make the game slower; use only for diagnosis."));
        AddCustomModSetting(DeepScanMod, "TimberProfiler.DeepScanMod");
      }
      AddCustomModSetting(DeepHookLimit, "TimberProfiler.DeepHookLimit");
      AddCustomModSetting(SampleHot, "TimberProfiler.SampleHot");
    }
  }
}
