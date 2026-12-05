using ModSettings.Common;
using ModSettings.Core;
using Timberborn.Debugging;
using Timberborn.Modding;
using Timberborn.SettingsSystem;

namespace BeaverBreeze.Settings.Sections {
  // Settings of this computer (the game's settings), the same in every game: visuals, performance, debug.

  public class VisualsSection : BreezeSettingsSection {

    private static readonly string[] Levels = { "Off", "Low", "High" };

    public readonly ModSetting<bool> WindStreaks, WindLeaves, SmogHaze, TreeSway;
    public readonly LimitedStringModSetting AirVisualsLevelSetting;
    public readonly RangeIntModSetting AirParticlePercent, AirParticleOpacityPercent, SmogHazeStrengthPercent,
                                       AirParticleViewSpan;

    public VisualsSection(ISettings settings, ModSettingsOwnerRegistry registry, ModRepository mods,
                          SmogSection smog)
        : base(settings, registry, mods) {
      AirVisualsLevelSetting = Dropdown("AirVisualsLevel", 2, Levels, Describe(
          "Air visuals",
          "Smog haze and puffs, wind streaks, leaves and bent building smoke.\n"
          + "Low = fewer particles, lighter haze."));
      bool HazeAvailable() => IsOn() && smog.IsOn();
      SmogHaze = Toggle("SmogHaze", true, Describe(
          "Smog haze", "See-through haze sheets where there is smog. Off keeps the smoke puffs.", HazeAvailable));
      SmogHazeStrengthPercent = Slider("SmogHazeStrengthPercent", 100, 25, 300, Describe(
          "Haze strength (%)", "How thick the smog haze looks.",
          () => HazeAvailable() && SmogHaze.Value));
      AirParticleViewSpan = Slider("AirParticleViewSpan", 160, 60, 400, Describe(
          "Particle view distance (tiles)",
          "Particles show only this far around the screen centre.\n"
          + "Their number stays the same.\n"
          + "The haze covers the whole map.", IsOn));
      AirParticlePercent = Slider("AirParticlePercent", 100, 10, 400, Describe(
          "Amount of particles (%)",
          "How many streaks, leaves and puffs at once.\n"
          + "100 = 200 streaks, 75 leaves, 125 puffs on High.",
          IsOn));
      AirParticleOpacityPercent = Slider("AirParticleOpacityPercent", 70, 10, 150, Describe(
          "Particle opacity (%)", "How strongly each streak, leaf and puff shows.", IsOn));
      WindStreaks = Toggle("WindStreaks", true, Describe(
          "Wind streaks", "Thin white streaks drifting with the local wind: many in gaps and tunnels, none in shelter.",
          IsOn));
      WindLeaves = Toggle("WindLeaves", true, Describe(
          "Leaves and dust", "Carried along the ground where the local wind is strong.", IsOn));
      TreeSway = Toggle("TreeSway", true, Describe(
          "Plants sway with the local wind",
          "Trees, bushes and crops sway with the wind where they stand:\n"
          + "still behind buildings, hard in gaps and fan jets.\n"
          + "Off = the game's sway, the same everywhere."));
    }

    /// <summary>0 off, 1 low, 2 high.</summary>
    public int AirVisualsLevel => System.Math.Max(0, System.Array.IndexOf(Levels, AirVisualsLevelSetting.Value));

    private bool IsOn() => AirVisualsLevel > 0;

    public override int Order => 6;
    protected override string Header => "Visuals";
  }

  public class PerformanceSection : BreezeSettingsSection {

    public readonly ModSetting<bool> UseGpu;
    public readonly RangeIntModSetting AirStepsPerTick, AirReadbacksPerSecond, SmogStepsPerTick, CellSize;

    public PerformanceSection(ISettings settings, ModSettingsOwnerRegistry registry, ModRepository mods,
                              AirFlowSection air, SmogSection smog)
        : base(settings, registry, mods) {
      UseGpu = Toggle("UseGpu", true, Describe(
          "Air flow on the graphics card",
          "Much faster, with little CPU use. Falls back to the CPU if the graphics card can't run it.", air.IsLive));
      AirStepsPerTick = Slider("AirStepsPerTick", 4, 1, 16, Describe(
          "Air flow steps per tick", "Higher = the air adapts faster to changes but costs more.", air.IsLive));
      AirReadbacksPerSecond = Slider("AirReadbacksPerSecond", 2, 1, 10, Describe(
          "Air data refreshes per second",
          "How often air and smog are copied back from the graphics card.\n"
          + "Higher = fresher, but costs main-thread time.", () => air.IsLive() && UseGpu.Value));
      SmogStepsPerTick = Slider("SmogStepsPerTick", 0, 0, 16, Describe(
          "Smog steps per tick",
          "0 = automatic: as many as the air on the graphics card, 2 on the CPU.\n"
          + "Fewer = cheaper, but smog lags in strong wind.", smog.IsOn));
      CellSize = Slider("CellSize", 1, 1, 8, Describe(
          "Wind grid cell size (tiles)",
          "1 = every tile has its own wind.\n"
          + "2-8 = coarser and faster; small buildings may stop sheltering."));
    }

    public override int Order => 7;
    protected override string Header => "Performance";
  }

  /// <summary>
  /// Developer tools: shown on the settings screen only in the game's dev mode (Alt+Shift+Z; DebugSectionPatch), and
  /// they act only in dev mode (BeaverBreezeSettings.DevMode), as do their Alt+ keys.
  /// </summary>
  public class DebugSection : BreezeSettingsSection {

    private readonly DevModeManager _devMode;

    public readonly ModSetting<bool> ShowOverlay, ManualWind, IdleIndustryEmits, FansWithoutPower, SmogFixedSources;
    public readonly RangeIntModSetting ManualWindFrom, ManualWindSpeed;

    public DebugSection(ISettings settings, ModSettingsOwnerRegistry registry, ModRepository mods,
                        AirFlowSection air, SmogSection smog, DevModeManager devMode)
        : base(settings, registry, mods) {
      _devMode = devMode;
      ShowOverlay = Toggle("ShowOverlay", false, Describe(
          "Wind overlay",
          "Coloured map of the wind.\n"
          + "Alt+O on/off, Alt+G / Alt+T level, Alt+N 3D.\n"
          + "Alt+H wind / pressure / smog, Alt+C arrow spacing."));
      ManualWind = Toggle("ManualWind", false, Describe(
          "Manual wind",
          "Replaces the weather with the values below.\n"
          + "Alt+M on/off, Alt+J / Alt+L direction, Alt+I / Alt+K speed."));
      bool Manual() => ManualWind.Value;
      ManualWindFrom = Slider("ManualWindFrom", 90, 0, 359, Describe(
          "Wind from (°)",
          "Where the wind comes from.\n"
          + "0 = N, 90 = E, 180 = S, 270 = W.",
          Manual));
      ManualWindSpeed = Slider("ManualWindSpeed", 6, 0, 12, Describe(
          "Wind speed (m/s)", "0 = calm, 6 = the average weather, 12 = the game's strongest wind.", Manual));
      IdleIndustryEmits = Toggle("IdleIndustryEmits", false, Describe(
          "Idle industry emits smog", "Every finished smog-making building emits even when not working.",
          smog.IsOn));
      FansWithoutPower = Toggle("FansWithoutPower", false, Describe(
          "Fans run without power", "Every finished fan blows at full speed, powered or not.", air.IsLive));
      SmogFixedSources = Toggle("SmogFixedSources", false, Describe(
          "Smog sources at a fixed level",
          "The old model: sources hold a fixed level instead of emitting at a rate.", smog.IsOn));
    }

    /// <summary>The game's dev mode is on: the section shows and its settings and keys act.</summary>
    public bool DevMode => _devMode.Enabled;

    public override int Order => 8;
    protected override string Header => "Debug";
  }
}
