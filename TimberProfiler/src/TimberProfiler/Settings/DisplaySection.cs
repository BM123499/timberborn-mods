using ModSettings.Common;
using ModSettings.Core;
using System.Collections.Generic;
using System.Linq;
using Timberborn.Modding;
using Timberborn.SettingsSystem;

namespace TimberProfiler.Settings {
  public sealed class DisplaySection : ModSettingsOwner {
    public static readonly string[] Themes = { "Game", "Classic", "Light" };
    public static readonly string[] CompactLayouts = { "Graph", "Frame bar", "Small box" };
    public readonly ModSetting<bool> ShowPanelAtStart, ShowFrameGraph, ShowFrameBar, ShowSources, ShowMethodDetails;
    public readonly ModSetting<bool> ShowSystemDiagnostics;
    public readonly LimitedStringModSetting PanelTheme, CompactLayout;
    private static NonLocalizedLimitedStringModSettingValue[] Options(IEnumerable<string> names) =>
        names.Select(name => new NonLocalizedLimitedStringModSettingValue(name)).ToArray();

    public readonly LimitedStringModSetting Range = new LimitedStringModSetting(1,
        Options(new[] { "Last 10 seconds", "Last minute" }), ModSettingDescriptor.Create("Live results"));
    public DisplaySection(ISettings settings, ModSettingsOwnerRegistry registry, ModRepository mods)
        : base(settings, registry, mods) {
      ShowPanelAtStart = new ModSetting<bool>(false, ModSettingDescriptor
          .Create("Show panel when a save loads")
          .SetTooltip("Open the profiler panel after a game finishes loading."));
      PanelTheme = new LimitedStringModSetting(0, Options(Themes), ModSettingDescriptor
          .Create("Panel theme")
          .SetTooltip("Game: Timberborn's wood and leaves.\n"
              + "Classic: dark and plain.\n"
              + "Light: light and plain."));
      CompactLayout = new LimitedStringModSetting(0, Options(CompactLayouts), ModSettingDescriptor
          .Create("Compact view shows")
          .SetTooltip("The small strip to keep at the side of the screen.\n"
              + "Graph: recent frame times.\n"
              + "Frame bar: game, mods and untimed work per frame.\n"
              + "Small box: numbers only."));
      ShowFrameGraph = new ModSetting<bool>(true, ModSettingDescriptor
          .Create("Show frame graph")
          .SetTooltip("Show the recent frame-time graph in the Summary and Detailed views."));
      ShowFrameBar = new ModSetting<bool>(true, ModSettingDescriptor
          .Create("Show where each frame goes")
          .SetTooltip("Show the bar splitting each frame between the game, mods and untimed work in the Summary view."));
      ShowSources = new ModSetting<bool>(true, ModSettingDescriptor
          .Create("Show game and mod totals")
          .SetTooltip("Show measured main-thread time by source in the Summary and Detailed views."));
      ShowMethodDetails = new ModSetting<bool>(true, ModSettingDescriptor
          .Create("Show selected method details")
          .SetTooltip("Show the detail card below the Detailed method list after selecting a method."));
      ShowSystemDiagnostics = new ModSetting<bool>(true, ModSettingDescriptor
          .Create("Show System tab")
          .SetTooltip("Show diagnostics in the Detailed view:\n"
              + "Colony day, population and speed; CPU and GPU; memory and GC;\n"
              + "parallel wait and optional game timers."));
    }
    protected override string ModId => "TimberProfiler";
    public override string HeaderLocKey => "TimberProfiler.Settings.Display";
    public override ModSettingsContext ChangeableOn => ModSettingsContext.All;

    public override int Order => 0;
    protected override void OnBeforeLoad() {
      AddCustomModSetting(Range, "TimberProfiler.LiveRange");
      AddCustomModSetting(ShowPanelAtStart, "TimberProfiler.ShowPanelAtStart");
      AddCustomModSetting(PanelTheme, "TimberProfiler.PanelTheme");
      AddCustomModSetting(CompactLayout, "TimberProfiler.CompactLayout");
      AddCustomModSetting(ShowFrameGraph, "TimberProfiler.ShowFrameGraph");
      AddCustomModSetting(ShowFrameBar, "TimberProfiler.ShowFrameBar");
      AddCustomModSetting(ShowSources, "TimberProfiler.ShowSources");
      AddCustomModSetting(ShowMethodDetails, "TimberProfiler.ShowMethodDetails");
      AddCustomModSetting(ShowSystemDiagnostics, "TimberProfiler.ShowSystemDiagnostics");
    }
  }
}
