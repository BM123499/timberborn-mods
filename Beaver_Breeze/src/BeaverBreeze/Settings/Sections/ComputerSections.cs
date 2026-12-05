using ModSettings.Common;
using ModSettings.Core;
using Timberborn.Modding;
using Timberborn.SettingsSystem;

namespace BeaverBreeze.Settings.Sections {
  // Settings of this computer (the game's settings), the same in every game: visuals, performance, debug.

  public class VisualsSection : BreezeSettingsSection {

    private static readonly string[] Levels = { "Off", "Low", "High" };

    public readonly ModSetting<bool> ShowOverlay, WindStreaks, WindLeaves, SmogHaze;
    public readonly LimitedStringModSetting AirVisualsLevelSetting;
    public readonly RangeIntModSetting AirParticlePercent, AirParticleOpacityPercent, SmogHazeStrengthPercent,
                                       AirParticleViewSpan;

    public VisualsSection(ISettings settings, ModSettingsOwnerRegistry registry, ModRepository mods,
                          SmogSection smog)
        : base(settings, registry, mods) {
      ShowOverlay = Toggle("ShowOverlay", false, Describe(
          "Wind overlay",
          "Coloured map of the wind. In game: Alt+O on/off, Alt+G / Alt+T level, Alt+N 3D, Alt+H wind / pressure / "
          + "smog, Alt+B actual wind / pattern."));
      AirVisualsLevelSetting = Dropdown("AirVisualsLevel", 2, Levels, Describe(
          "Air visuals",
          "Smog haze and smoke puffs, wind streaks, leaves and dust, and building smoke bent by the local wind. "
          + "Low = fewer particles and a lighter haze. Hidden while the wind overlay shows."));
      bool HazeAvailable() => IsOn() && smog.IsOn();
      SmogHaze = Toggle("SmogHaze", true, Describe(
          "Smog haze", "See-through haze sheets where there is smog. Off keeps the smoke puffs.", HazeAvailable));
      SmogHazeStrengthPercent = Slider("SmogHazeStrengthPercent", 100, 25, 300, Describe(
          "Haze strength (%)", "How thick the smog haze looks. Higher = denser and easier to see.",
          () => HazeAvailable() && SmogHaze.Value));
      AirParticleViewSpan = Slider("AirParticleViewSpan", 160, 60, 400, Describe(
          "Particle view distance (tiles)",
          "Streaks, leaves and puffs appear only within this area around the screen centre. Their number does not "
          + "grow with it, so a larger area means thinner particles: raise the amount with it. The haze always "
          + "covers the whole map.", IsOn));
      AirParticlePercent = Slider("AirParticlePercent", 100, 10, 400, Describe(
          "Amount of particles (%)",
          "How many streaks, leaves and puffs can exist at once. 100 = 200 streaks, 75 leaves and 125 puffs on High.",
          IsOn));
      AirParticleOpacityPercent = Slider("AirParticleOpacityPercent", 70, 10, 150, Describe(
          "Particle opacity (%)", "How strongly each streak, leaf and puff shows.", IsOn));
      WindStreaks = Toggle("WindStreaks", true, Describe(
          "Wind streaks", "Thin white streaks drifting with the local wind: many in gaps and tunnels, none in shelter.",
          IsOn));
      WindLeaves = Toggle("WindLeaves", true, Describe(
          "Leaves and dust", "Carried along the ground where the local wind is strong.", IsOn));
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
          "How often the graphics card's air and smog are copied back for windmills, beavers, soil and the visuals. "
          + "Higher = fresher, but each copy costs main-thread time.", () => air.IsLive() && UseGpu.Value));
      SmogStepsPerTick = Slider("SmogStepsPerTick", 0, 0, 16, Describe(
          "Smog steps per tick",
          "0 = automatic: as many as the air flow's on the graphics card, 2 on the CPU. Fewer = cheaper; smog moves at "
          + "most 2 cells per step, so with very few it lags behind strong wind.", smog.IsOn));
      CellSize = Slider("CellSize", 1, 1, 8, Describe(
          "Wind grid cell size (tiles)",
          "1 = every tile has its own wind. 2-8 = coarser and faster, for very large maps; small buildings may stop "
          + "casting shelter."));
    }

    public override int Order => 7;
    protected override string Header => "Performance";
  }

  public class DebugSection : BreezeSettingsSection {

    public readonly ModSetting<bool> ManualWind, IdleIndustryEmits, FansWithoutPower, SmogFixedSources;
    public readonly RangeIntModSetting ManualWindFrom, ManualWindSpeed;

    public DebugSection(ISettings settings, ModSettingsOwnerRegistry registry, ModRepository mods,
                        AirFlowSection air, SmogSection smog)
        : base(settings, registry, mods) {
      ManualWind = Toggle("ManualWind", false, Describe(
          "Manual wind",
          "Replaces the game's weather with the direction and strength below. In game: Alt+M on/off, Alt+J / Alt+L "
          + "direction, Alt+I / Alt+K strength."));
      bool Manual() => ManualWind.Value;
      ManualWindFrom = Slider("ManualWindFrom", 90, 0, 359, Describe(
          "Wind from (°)",
          "Where the wind comes from, as in weather reports: 0 = from north, 90 = from east (blowing toward map +x), "
          + "180 = from south, 270 = from west.",
          Manual));
      ManualWindSpeed = Slider("ManualWindSpeed", 6, 0, 12, Describe(
          "Wind speed (m/s)", "0 = calm, 6 = the average weather, 12 = the game's strongest wind.", Manual));
      IdleIndustryEmits = Toggle("IdleIndustryEmits", false, Describe(
          "Idle industry emits smog", "Every finished smog-making building emits even when not working, to test plumes.",
          smog.IsOn));
      FansWithoutPower = Toggle("FansWithoutPower", false, Describe(
          "Fans run without power", "Every finished fan blows at full speed, powered or not.", air.IsLive));
      SmogFixedSources = Toggle("SmogFixedSources", false, Describe(
          "Smog sources at a fixed level",
          "The original model, for comparison: sources hold their cell at a fixed level whatever the wind, instead "
          + "of emitting at a rate.", smog.IsOn));
    }

    public override int Order => 8;
    protected override string Header => "Debug";
  }
}
