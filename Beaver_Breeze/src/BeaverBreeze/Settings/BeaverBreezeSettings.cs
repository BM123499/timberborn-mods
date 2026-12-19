using BeaverBreeze.Core;
using BeaverBreeze.Core.AirFlow;
using BeaverBreeze.Settings.Sections;
using ModSettings.Core;

namespace BeaverBreeze.Settings {
  /// <summary>
  /// All player-facing settings in one place for the mod's services. The settings themselves live in the sections
  /// of the settings screen (Settings/Sections, Mod Settings mod: gear icon in the mod list / in-game options):
  /// gameplay sections are saved with each game (GameplaySettingsStore), visuals, performance and debug are this
  /// computer's.
  /// </summary>
  public class BeaverBreezeSettings {

    private readonly WindSection _wind;
    private readonly WindmillSection _windmills;
    private readonly WeatherSection _weather;
    private readonly AirFlowSection _air;
    private readonly SmogSection _smog;
    private readonly SmogEffectsSection _smogEffects;
    private readonly VisualsSection _visuals;
    private readonly PerformanceSection _performance;
    private readonly DebugSection _debug;

    public BeaverBreezeSettings(WindSection wind, WindmillSection windmills, WeatherSection weather,
                                AirFlowSection air, SmogSection smog, SmogEffectsSection smogEffects,
                                VisualsSection visuals, PerformanceSection performance, DebugSection debug) {
      _wind = wind;
      _windmills = windmills;
      _weather = weather;
      _air = air;
      _smog = smog;
      _smogEffects = smogEffects;
      _visuals = visuals;
      _performance = performance;
      _debug = debug;
    }

    // Wind
    public ModSetting<int> WindStrengthPercent => _wind.WindStrengthPercent;
    public ModSetting<int> RecoveryPercent => _wind.RecoveryPercent;
    public ModSetting<int> LowWindPercent => _wind.LowWindPercent;
    public ModSetting<int> GroundDragReductionPercent => _wind.GroundDragReductionPercent;
    public ModSetting<int> EvaporationWindEffectPercent => _wind.EvaporationWindEffectPercent;

    // Windmills
    public ModSetting<bool> RealisticWindmillPower => _windmills.RealisticWindmillPower;
    public ModSetting<int> WindmillFullPowerSpeed => _windmills.WindmillFullPowerSpeed;
    public ModSetting<int> WindmillMaxOutputPercent => _windmills.WindmillMaxOutputPercent;
    public ModSetting<int> WindmillResistancePercent => _windmills.WindmillResistancePercent;

    // Weather
    public ModSetting<int> WindGustsPercent => _weather.WindGustsPercent;
    public ModSetting<bool> SmoothWeatherChanges => _weather.SmoothWeatherChanges;
    public ModSetting<int> WeatherDurationPercent => _weather.WeatherDurationPercent;
    public ModSetting<int> PrevailingWindFrom => _weather.PrevailingWindFrom;  // compass degrees, wind from
    public ModSetting<int> WindDirectionSpread => _weather.WindDirectionSpread;  // ± degrees, 180 = any
    public ModSetting<int> WeakestWind => _weather.WeakestWind;  // m/s
    public ModSetting<int> StrongestWind => _weather.StrongestWind;  // m/s

    // Air flow
    public ModSetting<bool> LiveAirFlow => _air.LiveAirFlow;
    public ModSetting<bool> AirAdvection => _air.AirAdvection;
    public ModSetting<int> AirWallFrictionPercent => _air.AirWallFrictionPercent;
    public ModSetting<int> PlantWindDragPercent => _air.PlantWindDragPercent;

    // Smog
    public ModSetting<bool> SmogEnabled => _smog.SmogEnabled;
    public ModSetting<int> SmogSpeedPercent => _smog.SmogSpeedPercent;
    public ModSetting<int> SmogSettlingPercent => _smog.SmogSettlingPercent;
    public ModSetting<int> SmogVerticalMixingPercent => _smog.SmogVerticalMixingPercent;
    public ModSetting<int> BadwaterSmogBalance => _smog.BadwaterSmogBalance;  // µg/m³
    public ModSetting<int> IndustrySmogPercent => _smog.IndustrySmogPercent;
    public ModSetting<int> PlantSmogUptakePercent => _smog.PlantSmogUptakePercent;

    // Smog effects
    public ModSetting<int> SmogHarmfulLevel => _smogEffects.SmogHarmfulLevel;  // µg/m³
    public ModSetting<int> SmogDiscomfortPercent => _smogEffects.SmogDiscomfortPercent;
    public ModSetting<int> SmogIndoorPercent => _smogEffects.SmogIndoorPercent;
    public ModSetting<int> SmogSoilLevel => _smogEffects.SmogSoilLevel;  // µg/m³
    public ModSetting<int> SmogSoilPercent => _smogEffects.SmogSoilPercent;
    public ModSetting<int> SmogWaterPercent => _smogEffects.SmogWaterPercent;
    public ModSetting<int> SmogBeaverRatePercent => _smogEffects.SmogBeaverRatePercent;

    // Visuals
    /// <summary>Air visuals: 0 off, 1 low, 2 high.</summary>
    public int AirVisualsLevel => _visuals.AirVisualsLevel;

    public ModSetting<int> AirParticlePercent => _visuals.AirParticlePercent;
    public ModSetting<int> AirParticleOpacityPercent => _visuals.AirParticleOpacityPercent;
    public ModSetting<bool> WindStreaks => _visuals.WindStreaks;
    public ModSetting<bool> WindLeaves => _visuals.WindLeaves;
    public ModSetting<bool> SmogHaze => _visuals.SmogHaze;
    public ModSetting<bool> TreeSway => _visuals.TreeSway;
    public ModSetting<int> SmogHazeStrengthPercent => _visuals.SmogHazeStrengthPercent;
    public ModSetting<int> AirParticleViewSpan => _visuals.AirParticleViewSpan;

    // Performance
    public ModSetting<bool> UseGpu => _performance.UseGpu;
    public ModSetting<int> AirStepsPerTick => _performance.AirStepsPerTick;
    public ModSetting<int> AirReadbacksPerSecond => _performance.AirReadbacksPerSecond;

    /// <summary>Seconds between copies of the GPU air / smog back to the CPU.</summary>
    public float AirReadbackInterval => 1f / System.Math.Max(1, AirReadbacksPerSecond.Value);

    /// <summary>0 = automatic (the air flow's steps on the GPU, 2 on the CPU).</summary>
    public ModSetting<int> SmogStepsPerTick => _performance.SmogStepsPerTick;
    public ModSetting<int> CellSize => _performance.CellSize;

    // Debug: the settings act, and their Alt+ keys work, only in the game's dev mode. Read toggles with Debug(...).
    /// <summary>The game's dev mode is on (Alt+Shift+Z).</summary>
    public bool DevMode => _debug.DevMode;

    /// <summary>A debug toggle's value: always false outside dev mode.</summary>
    public bool Debug(ModSetting<bool> setting) => DevMode && setting.Value;

    public ModSetting<bool> ShowOverlay => _debug.ShowOverlay;
    public ModSetting<bool> ManualWind => _debug.ManualWind;
    public ModSetting<int> ManualWindFrom => _debug.ManualWindFrom;
    public ModSetting<int> ManualWindSpeed => _debug.ManualWindSpeed;
    public ModSetting<bool> IdleIndustryEmits => _debug.IdleIndustryEmits;
    public ModSetting<bool> FansWithoutPower => _debug.FansWithoutPower;

    public SweepParams ToSweepParams() {
      var p = SweepParams.Default;
      p.RecoveryPerTile = RecoveryPercent.Value / 100f;
      p.BaseFraction = LowWindPercent.Value / 100f;
      p.SolidNeighbourFactor = GroundDragReductionPercent.Value / 100f;
      return p;
    }

    public AirFlowParams ToAirFlowParams() {
      var p = AirFlowParams.Default;
      if (!AirAdvection.Value) {
        p.Advection = 0f;
      }
      p.WallFriction = AirWallFrictionPercent.Value / 100f;
      return p;
    }
  }
}
