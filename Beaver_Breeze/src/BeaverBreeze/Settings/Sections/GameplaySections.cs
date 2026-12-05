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
          "Windmill power on a typical spot, compared to vanilla.\n"
          + "100 = vanilla's total; good spots give more, sheltered spots less."));
      RecoveryPercent = Slider("RecoveryPercent", 12, 1, 30, Describe(
          "Shelter recovery per tile (%)", "How fast the wind comes back behind obstacles.\n"
          + "Lower = longer wind shadows."));
      LowWindPercent = Slider("LowWindPercent", 45, 10, 100, Describe(
          "Wind at the lowest terrain (%)",
          "Wind at the map's lowest point, rising to 100% at its highest.\n"
          + "100 = no height bonus."));
      GroundDragReductionPercent = Slider("GroundDragReductionPercent", 50, 0, 100, Describe(
          "Ground drag reduction (%)",
          "0 = ground and roofs slow the wind.\n"
          + "100 = only obstacles do."));
      EvaporationWindEffectPercent = Slider("EvaporationWindEffectPercent", 50, 0, 100, Describe(
          "Wind effect on evaporation (%)",
          "Water evaporates faster in wind, slower in shelter.\n"
          + "50 = 0.5x to 1.5x of vanilla.\n"
          + "0 = off."));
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
          "Power grows with the wind cubed on each rotor tile: little in light wind, much more in strong wind.\n"
          + "Off = vanilla: power follows the wind."));
      bool Realistic() => RealisticWindmillPower.Value;
      // Energy over the weather (strength uniform 0-1, no gusts) vs vanilla, from WindmillPower: rotor reading the
      // weather 0.52-0.54, 1.3x the weather 1.06-1.12, 1.4x 1.21-1.27; full power at 0.7 (8.4 m/s) with max 100:
      // 0.99-1.03. Speeds in m/s (WindUnits: the strongest weather = 12 m/s).
      WindmillFullPowerSpeed = Slider("WindmillFullPowerSpeed", 12, 6, 18, Describe(
          "Full power at wind (m/s)",
          "Wind on the rotor for max power.\n"
          + "12 = the strongest weather.\n"
          + "8 = about vanilla's energy (max output 100).",
          Realistic));
      WindmillMaxOutputPercent = Slider("WindmillMaxOutputPercent", 150, 100, 200, Describe(
          "Max output (%)",
          "Past full power, windmills keep gaining up to this share of max power.\n"
          + "At 150, a rotor in 30% more wind makes about vanilla's energy.\n"
          + "100 = never above max power.",
          Realistic));
      WindmillResistancePercent = Slider("WindmillResistancePercent", 2, 0, 20, Describe(
          "Air resistance (%)",
          "Rotors slow the air through them, so windmills behind windmills get less.\n"
          + "At 2%, in a row: the 2nd makes about 88%, the 4th 75%.\n"
          + "0 = off."));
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
          "Wind strength rises and falls by up to this much over 30-90 minutes; its direction wobbles.\n"
          + "0 = steady (vanilla)."));
      SmoothWeatherChanges = Toggle("SmoothWeatherChanges", true, Describe(
          "Smooth changes", "A new weather's direction and strength arrive over about an hour instead of at once."));
      WeatherDurationPercent = Slider("WeatherDurationPercent", 50, 25, 200, Describe(
          "Weather lasts (%)",
          "How long each weather lasts.\n"
          + "100 = vanilla, 5-12 hours.\n"
          + "50 = 2.5-6 hours."));
    }

    public override int Order => 2;
    protected override string Header => "Weather";
  }

  public class AirFlowSection : BreezeSettingsSection {

    public readonly ModSetting<bool> LiveAirFlow, AirAdvection;
    public readonly RangeIntModSetting AirWallFrictionPercent, PlantWindDragPercent;

    public AirFlowSection(GameplaySettingsStore store, ModSettingsOwnerRegistry registry, ModRepository mods)
        : base(store, registry, mods) {
      PerSave(store);
      LiveAirFlow = Toggle("LiveAirFlow", true, Describe(
          "Live air flow",
          "Air flows like water: through gaps, around and over buildings.\n"
          + "Fans, carousels and smog need it.\n"
          + "Off = simple wind shadows."));
      AirAdvection = Toggle("AirAdvection", true, Describe(
          "Air momentum",
          "Moving air keeps going: longer shadows and eddies behind buildings.\n"
          + "Costs about 4x more per air step.", IsLive));
      AirWallFrictionPercent = Slider("AirWallFrictionPercent", 0, 0, 10, Describe(
          "Friction along surfaces (%)",
          "How much air slows along ground, walls and roofs.\n"
          + "0 keeps windmill power at vanilla parity.", IsLive));
      PlantWindDragPercent = Slider("PlantWindDragPercent", 100, 0, 300, Describe(
          "Plants slow the wind (%)",
          "Trees, bushes and crops let the wind through but slow it, tree crowns the most:\n"
          + "forests are calm inside and shelter what is behind them.\n"
          + "0 = off.", IsLive));
    }

    public bool IsLive() => LiveAirFlow.Value;

    public override int Order => 3;
    protected override string Header => "AirFlow";
  }

  public class SmogSection : BreezeSettingsSection {

    private readonly AirFlowSection _air;

    public readonly ModSetting<bool> SmogEnabled;
    public readonly RangeIntModSetting SmogSpeedPercent, SmogSettlingPercent, SmogVerticalMixingPercent,
                                       BadwaterSmogBalancePercent, IndustrySmogPercent, PlantSmogUptakePercent;

    public SmogSection(GameplaySettingsStore store, ModSettingsOwnerRegistry registry, ModRepository mods,
                       AirFlowSection air)
        : base(store, registry, mods) {
      PerSave(store);
      _air = air;
      SmogEnabled = Toggle("SmogEnabled", true, Describe(
          "Smog",
          "Badwater and working industry make smog; the wind carries it.\n"
          + "Needs live air flow.", air.IsLive));
      SmogSpeedPercent = Slider("SmogSpeedPercent", 100, 25, 400, Describe(
          "Drift speed (%)",
          "How fast the wind carries smog.\n"
          + "100 = about 2 tiles per tick in average wind.",
          IsOn));
      SmogSettlingPercent = Slider("SmogSettlingPercent", 30, 0, 100, Describe(
          "Settling in calm air",
          "How fast smog sinks in still air: it collects near the ground and behind buildings.\n"
          + "0 = off.", IsOn));
      SmogVerticalMixingPercent = Slider("SmogVerticalMixingPercent", 25, 0, 100, Describe(
          "Vertical mixing (%)",
          "Up-and-down spread compared to sideways.\n"
          + "Low = smog stays low and fills hollows.\n"
          + "100 = the same in every direction.", IsOn));
      BadwaterSmogBalancePercent = Slider("BadwaterSmogBalancePercent", 100, 0, 200, Describe(
          "From badwater (%)",
          "Contaminated water gives off smog until the air holds this share of its contamination.\n"
          + "Shallow, windy water gives it off faster.\n"
          + "0 = none.", IsOn));
      IndustrySmogPercent = Slider("IndustrySmogPercent", 100, 0, 200, Describe(
          "From industry (%)",
          "Smog from smelters, steam engines, refineries, explosives and grease factories, metalsmiths and "
          + "industrial lumber mills.\n"
          + "0 = none.", IsOn));
      PlantSmogUptakePercent = Slider("PlantSmogUptakePercent", 100, 0, 300, Describe(
          "Plants take in smog (%)",
          "Trees, bushes and crops clean the air around them, trees the most.\n"
          + "100 = a grown tree's crown takes in about 4% of its smog per tick.\n"
          + "0 = off.", IsOn));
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
          "Below this, smog is a faint haze.\n"
          + "From it on, it uses up Fresh air, contaminates soil and can make beavers ill (hardcore).", smog.IsOn));
      SmogDiscomfortPercent = Slider("SmogDiscomfortPercent", 100, 0, 200, Describe(
          "Uses up Fresh air (%)",
          "How fast smog uses up Fresh air. 100 = about 4 hours in thick smog.\n"
          + "0 = off.",
          smog.IsOn));
      SmogIndoorPercent = Slider("SmogIndoorPercent", 60, 0, 100, Describe(
          "Gets inside buildings (%)",
          "Share of the outside smog beavers breathe indoors.\n"
          + "0 = buildings are safe, 100 = like outdoors.", smog.IsOn));
      SmogSoilPercent = Slider("SmogSoilPercent", 50, 0, 100, Describe(
          "Contaminates soil (%)",
          "Soil under harmful smog is contaminated up to this share of it.\n"
          + "Contamination barriers protect it.\n"
          + "0 = off.", smog.IsOn));
      SmogWaterPercent = Slider("SmogWaterPercent", 100, 0, 300, Describe(
          "Contaminates water (%)",
          "Thick smog settles into the water below, mostly in still air.\n"
          + "100 = about 0.1 a day into still, shallow water under thick smog.\n"
          + "Water gets at most a third as dirty as the smog.\n"
          + "0 = off.", smog.IsOn));
      SmogBeaverRatePercent = Slider("SmogBeaverRatePercent", 0, 0, 100, Describe(
          "Hardcore: makes beavers ill (%)",
          "Chance for beavers in smog to get the badwater illness, compared to wading in badwater as strong.\n"
          + "0 = off.", smog.IsOn));
    }

    public override int Order => 5;
    protected override string Header => "SmogEffects";
  }
}
