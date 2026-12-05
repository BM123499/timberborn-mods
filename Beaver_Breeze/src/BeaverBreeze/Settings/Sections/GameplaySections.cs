using ModSettings.Common;
using ModSettings.Core;
using Timberborn.Modding;

namespace BeaverBreeze.Settings.Sections {
  // Gameplay settings: saved with each game (GameplaySettingsStore); in the main menu, the defaults for new games.

  public class WindSection : BreezeSettingsSection {

    public readonly RangeIntModSetting WindStrengthPercent, RecoveryPercent, LowWindPercent,
                                       GroundDragReductionPercent, EvaporationWindEffectPercent;

    public WindSection(GameplaySettingsStore store, ModSettingsOwnerRegistry registry, ModRepository mods)
        : base(store, registry, mods) {
      PerSave(store);
      WindStrengthPercent = Slider("WindStrengthPercent", 100, 50, 200, Describe(
          "Wind strength (%)",
          "Windmill power on a typical spot of the map compared to vanilla, calibrated per map. 100 = the same "
          + "total wind power as vanilla; good spots give more, sheltered spots less."));
      RecoveryPercent = Slider("RecoveryPercent", 12, 1, 30, Describe(
          "Shelter recovery per tile (%)", "How fast the wind comes back behind obstacles. Lower = longer wind shadows."));
      LowWindPercent = Slider("LowWindPercent", 45, 10, 100, Describe(
          "Wind at the lowest terrain (%)",
          "Free wind at the map's lowest point, rising to 100% above its highest. 100 = no height bonus."));
      GroundDragReductionPercent = Slider("GroundDragReductionPercent", 50, 0, 100, Describe(
          "Ground drag reduction (%)",
          "0 = the ground and roofs the wind passes over slow it down. 100 = only obstacles in the way do."));
      EvaporationWindEffectPercent = Slider("EvaporationWindEffectPercent", 50, 0, 100, Describe(
          "Wind effect on evaporation (%)",
          "Water evaporates faster in wind and slower in shelter. 50 = from 0.5x to 1.5x of vanilla, about vanilla "
          + "on average. 0 = off."));
    }

    public override int Order => 0;
    protected override string Header => "Wind";
  }

  public class WindmillSection : BreezeSettingsSection {

    public readonly ModSetting<bool> RealisticWindmillPower;
    public readonly RangeIntModSetting WindmillFullPowerSpeed, WindmillMaxOutputPercent, WindmillResistancePercent;

    public WindmillSection(GameplaySettingsStore store, ModSettingsOwnerRegistry registry, ModRepository mods)
        : base(store, registry, mods) {
      PerSave(store);
      RealisticWindmillPower = Toggle("RealisticWindmillPower", true, Describe(
          "Realistic power",
          "Power grows with the cube of the wind on every rotor tile, as in real windmills: little in light wind, "
          + "much more in strong wind. Off = vanilla: power follows the wind in a straight line."));
      bool Realistic() => RealisticWindmillPower.Value;
      // Energy over the weather (strength uniform 0-1, no gusts) vs vanilla, from WindmillPower: rotor reading the
      // weather 0.52-0.54, 1.3x the weather 1.06-1.12, 1.4x 1.21-1.27; full power at 0.7 (8.4 m/s) with max 100:
      // 0.99-1.03. Speeds in m/s (WindUnits: the strongest weather = 12 m/s).
      WindmillFullPowerSpeed = Slider("WindmillFullPowerSpeed", 12, 6, 18, Describe(
          "Full power at wind (m/s)",
          "Wind on the rotor at which a windmill makes its max power. 12 = the game's strongest weather (average "
          + "weather is 6 m/s): a lone windmill on open, flat ground gets there only in the strongest weather and "
          + "makes about 55% of vanilla's energy over time; higher rotors get more. At 8 (with max output 100) about "
          + "vanilla's energy.",
          Realistic));
      WindmillMaxOutputPercent = Slider("WindmillMaxOutputPercent", 150, 100, 200, Describe(
          "Max output (%)",
          "Past full-power wind a windmill keeps gaining, up to this share of its max power, so high, exposed rotors "
          + "pay off. At 150: a rotor in 30% more wind than open ground makes about vanilla's energy over time, 40% "
          + "more about 125%. 100 = never above max power.",
          Realistic));
      WindmillResistancePercent = Slider("WindmillResistancePercent", 2, 0, 20, Describe(
          "Air resistance (%)",
          "Turning rotors slow the air through them, so windmills behind other windmills get less wind. At 2%, in a "
          + "row of touching windmills along the wind the 2nd makes about 88% of a lone one's power and the 4th about "
          + "75%. 0 = off."));
    }

    public override int Order => 1;
    protected override string Header => "Windmills";
  }

  public class WeatherSection : BreezeSettingsSection {

    public readonly RangeIntModSetting WindGustsPercent, WeatherDurationPercent;
    public readonly ModSetting<bool> SmoothWeatherChanges;

    public WeatherSection(GameplaySettingsStore store, ModSettingsOwnerRegistry registry, ModRepository mods)
        : base(store, registry, mods) {
      PerSave(store);
      WindGustsPercent = Slider("WindGustsPercent", 30, 0, 60, Describe(
          "Gusts (%)",
          "The wind's strength rises and falls around the weather's by up to this much over 30 to 90 minutes, and "
          + "its direction wobbles a little. 0 = steady, as in vanilla."));
      SmoothWeatherChanges = Toggle("SmoothWeatherChanges", true, Describe(
          "Smooth changes", "A new weather's direction and strength arrive over about an hour instead of at once."));
      WeatherDurationPercent = Slider("WeatherDurationPercent", 50, 25, 200, Describe(
          "Weather lasts (%)",
          "How long each weather lasts. 100 = vanilla, 5 to 12 hours; 50 = 2.5 to 6 hours, so calms are shorter "
          + "and batteries can be smaller."));
    }

    public override int Order => 2;
    protected override string Header => "Weather";
  }

  public class AirFlowSection : BreezeSettingsSection {

    public readonly ModSetting<bool> LiveAirFlow, AirAdvection;
    public readonly RangeIntModSetting AirWallFrictionPercent;

    public AirFlowSection(GameplaySettingsStore store, ModSettingsOwnerRegistry registry, ModRepository mods)
        : base(store, registry, mods) {
      PerSave(store);
      LiveAirFlow = Toggle("LiveAirFlow", true, Describe(
          "Live air flow",
          "Air flows like the game's water: it squeezes through gaps, goes around and over buildings and slows in "
          + "front of walls. Fans, carousels and smog need it. Off = simple wind shadows only."));
      AirAdvection = Toggle("AirAdvection", true, Describe(
          "Air momentum",
          "Moving air keeps going: longer wind shadows and eddies behind buildings and cliffs. Costs about 4x more "
          + "per air step.", IsLive));
      AirWallFrictionPercent = Slider("AirWallFrictionPercent", 0, 0, 10, Describe(
          "Friction along surfaces (%)",
          "How much air slows as it brushes along ground, walls and roofs, per air step. 0 keeps windmill power at "
          + "vanilla parity.", IsLive));
    }

    public bool IsLive() => LiveAirFlow.Value;

    public override int Order => 3;
    protected override string Header => "AirFlow";
  }

  public class SmogSection : BreezeSettingsSection {

    private readonly AirFlowSection _air;

    public readonly ModSetting<bool> SmogEnabled;
    public readonly RangeIntModSetting SmogSpeedPercent, SmogSettlingPercent, SmogVerticalMixingPercent,
                                       BadwaterSmogBalancePercent, IndustrySmogPercent;

    public SmogSection(GameplaySettingsStore store, ModSettingsOwnerRegistry registry, ModRepository mods,
                       AirFlowSection air)
        : base(store, registry, mods) {
      PerSave(store);
      _air = air;
      SmogEnabled = Toggle("SmogEnabled", true, Describe(
          "Smog",
          "Badwater and working industry put smog into the air and the wind carries it. See it in the wind overlay "
          + "with Alt+H. Needs live air flow.", air.IsLive));
      SmogSpeedPercent = Slider("SmogSpeedPercent", 100, 25, 400, Describe(
          "Drift speed (%)",
          "How fast the wind carries smog; it also follows the weather. 100 = about 2 tiles per tick in average wind.",
          IsOn));
      SmogSettlingPercent = Slider("SmogSettlingPercent", 30, 0, 100, Describe(
          "Settling in calm air",
          "How fast smog sinks where the air is still, in hundredths of a level per tick: it collects near the "
          + "ground in calm weather and in the lee of buildings. 0 = off.", IsOn));
      SmogVerticalMixingPercent = Slider("SmogVerticalMixingPercent", 25, 0, 100, Describe(
          "Vertical mixing (%)",
          "How much smog spreads up and down compared to sideways. Low = it stays near the ground and fills hollows. "
          + "100 = the same in every direction.", IsOn));
      BadwaterSmogBalancePercent = Slider("BadwaterSmogBalancePercent", 100, 0, 200, Describe(
          "From badwater (%)",
          "Contaminated water gives off smog as it evaporates, until the air above it holds this share of its "
          + "contamination (100: pure badwater, the thickest smog; half-contaminated water, half). Shallow and "
          + "windy water gives it off faster, and wind carries it away. 0 = none.", IsOn));
      IndustrySmogPercent = Slider("IndustrySmogPercent", 100, 0, 200, Describe(
          "From industry (%)",
          "Smog from working smelters, steam engines, refineries, explosives and grease factories, metalsmiths and "
          + "industrial lumber mills. 0 = none.", IsOn));
    }

    public bool IsOn() => SmogEnabled.Value && _air.IsLive();

    public override int Order => 4;
    protected override string Header => "Smog";
  }

  public class SmogEffectsSection : BreezeSettingsSection {

    public readonly RangeIntModSetting SmogHarmfulPercent, SmogDiscomfortPercent, SmogIndoorPercent, SmogSoilPercent,
                                       SmogWaterPercent, SmogBeaverRatePercent;

    public SmogEffectsSection(GameplaySettingsStore store, ModSettingsOwnerRegistry registry, ModRepository mods,
                              SmogSection smog)
        : base(store, registry, mods) {
      PerSave(store);
      SmogHarmfulPercent = Slider("SmogHarmfulPercent", 15, 1, 50, Describe(
          "Harmful from (%)",
          "Thinner smog is only a faint haze. From this level on it uses up Fresh air, contaminates soil and can make "
          + "beavers ill (hardcore), and the haze shows clearly.", smog.IsOn));
      SmogDiscomfortPercent = Slider("SmogDiscomfortPercent", 100, 0, 200, Describe(
          "Uses up Fresh air (%)",
          "Beavers in smog use up their Fresh air need: below half the bar they lose 3 wellbeing, move 20% and "
          + "work 10% slower, and their life expectancy drops by 20% (they age faster); from empty it takes 16 hours "
          + "to get back above half. 100 = about 4 hours in thick smog. 0 = off.",
          smog.IsOn));
      SmogIndoorPercent = Slider("SmogIndoorPercent", 60, 0, 100, Describe(
          "Gets inside buildings (%)",
          "Beavers inside a building breathe this share of the smog outside its door. 0 = buildings are safe, "
          + "100 = as bad as outdoors.", smog.IsOn));
      SmogSoilPercent = Slider("SmogSoilPercent", 50, 0, 100, Describe(
          "Contaminates soil (%)",
          "Soil under harmful smog is contaminated up to this share of the smog, harming plants. Contamination "
          + "barriers protect it. 0 = off.", smog.IsOn));
      SmogWaterPercent = Slider("SmogWaterPercent", 100, 0, 300, Describe(
          "Contaminates water (%)",
          "Smog thicker than what the water below would give off settles into it, mostly in still air. Still water "
          + "1 deep under thick, still smog gains about 0.1 contamination a day at 100; deep, flowing or spring-fed "
          + "water stays cleaner. Water gets at most a third as dirty as the smog over it. 0 = off.", smog.IsOn));
      SmogBeaverRatePercent = Slider("SmogBeaverRatePercent", 0, 0, 100, Describe(
          "Hardcore: makes beavers ill (%)",
          "Chance for beavers in smog to get the badwater contamination illness, compared to wading in badwater as "
          + "strong. 0 = off.", smog.IsOn));
    }

    public override int Order => 5;
    protected override string Header => "SmogEffects";
  }
}
