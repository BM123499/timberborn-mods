using Timberborn.Debugging;

namespace BeaverCurrents.Settings {
  /// <summary>
  /// What the game's services read (Game context only): the water wheel settings saved with this game and this
  /// computer's overlay settings, in the units the code uses.
  /// </summary>
  public class CurrentsSettings {

    /// <summary>The settings of the game being played, for the patches (null outside a game).</summary>
    public static CurrentsSettings Current { get; private set; }

    private readonly WaterSection _water;
    private readonly WaterWheelSection _wheels;
    private readonly OverlaySection _overlay;
    private readonly GameplaySettingsStore _store;
    private readonly EffectsSection _effects;
    private readonly DevModeManager _devMode;

    public CurrentsSettings(WaterSection water, WaterWheelSection wheels, OverlaySection overlay,
                            GameplaySettingsStore store, DevModeManager devMode, EffectsSection effects) {
      _effects = effects;
      _water = water;
      _wheels = wheels;
      _overlay = overlay;
      _store = store;
      _devMode = devMode;
      Current = this;
    }

    /// <summary>True when the water wheel settings come from the save (always, in a game).</summary>
    public bool PerGame => _store.PerGame;

    /// <summary>Manning's n of the bed, walls and wetted ceilings (s/m^(1/3)); 0 = no friction.</summary>
    public float Roughness => _water.RoughnessValue;

    /// <summary>The game's dev mode is on (Alt+Shift+Z): the settings for testing the mod show and act.</summary>
    public bool DevMode => _devMode.Enabled;

    /// <summary>Water momentum in %: 100 = real (scaled to the game's slope push), 0 = off, up to 300.</summary>
    public int WaterMomentumPercent => _water.WaterMomentumPercent.Value;
    public float WaterMomentum => System.Math.Max(0, System.Math.Min(300, WaterMomentumPercent)) / 100f;

    /// <summary>"Realistic spillways": edges pass only what a real crest does (Core/Weir).</summary>
    public bool RealisticSpillwaysOn => _water.RealisticSpillways.Value;

    /// <summary>"Water at the start": the map's water sources grow from a share to full strength; off at 100%.</summary>
    public bool EasedStartOn => _water.EasedStartPercent.Value < 100;
    /// <summary>The sources' strength on day 1 (0 .. 1 of the map's).</summary>
    public float EasedStartShare => System.Math.Max(0, System.Math.Min(100, _water.EasedStartPercent.Value)) / 100f;
    /// <summary>The day the sources reach full strength; infinity = never.</summary>
    public float EasedStartFullDay => _water.EasedStartFullDayValue;

    public bool WheelDragOn => _wheels.WheelDragEnabled.Value;
    /// <summary>How hard wheels load the water, in % of the Betz optimum (100 = a 1/3, the most power).</summary>
    public int WheelLoadingPercent => _wheels.WheelLoadingPercent.Value;
    /// <summary>The wheels' induction a from <see cref="WheelLoadingPercent"/> (0.1 .. 0.5).</summary>
    public float WheelInduction => Core.WheelBetz.InductionForLoading(WheelLoadingPercent);
    /// <summary>Wheels give only the power their network uses (all of it while a battery charges).</summary>
    public bool WheelFollowDemandOn => _wheels.FollowDemandEnabled.Value;
    public int WheelMinOutputPercent => _wheels.MinOutputPercent.Value;
    /// <summary>The least share of what its water gives a wheel gives, used or not (0..1).</summary>
    public float WheelMinOutput => System.Math.Max(0, System.Math.Min(100, WheelMinOutputPercent)) / 100f;
    public bool RealisticPowerOn => _wheels.RealisticPowerEnabled.Value;
    public float FullPowerCurrent => _wheels.FullPowerCurrentTenths.Value / 10f;
    public int TorqueLimitPercent => _wheels.TorqueLimitPercent.Value;
    public float TorqueLimit => TorqueLimitPercent / 100f;

    public float OverlayFullScale => _overlay.OverlayFullScaleTenths.Value / 10f;
    public float DepthFullScale => _overlay.DepthFullScaleTenths.Value / 10f;
    public float PowerFullScale => _overlay.PowerFullScaleKilowatts.Value;
    public int OverlayOpacityPercent => _overlay.OverlayOpacityPercent.Value;
    public float OverlayOpacity => OverlayOpacityPercent / 100f;
    public float OverlayRefreshInterval => _overlay.OverlayRefreshSeconds;
    public bool WaterfallSprayOn => _effects.WaterfallSprayEnabled.Value;
    /// <summary>The spray's amount (1 = 100%).</summary>
    public float WaterfallSprayAmount => _effects.WaterfallSprayPercent.Value / 100f;

    /// <summary>A dev setting: off outside dev mode.</summary>
    public bool WriteDiagnostics => DevMode && _overlay.WriteDiagnostics.Value;
  }
}
