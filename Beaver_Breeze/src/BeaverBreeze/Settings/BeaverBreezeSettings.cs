using BeaverBreeze.Core;
using BeaverBreeze.Core.AirFlow;
using ModSettings.Common;
using ModSettings.Core;
using Timberborn.Modding;
using Timberborn.SettingsSystem;

namespace BeaverBreeze.Settings {
  /// <summary>Player-facing settings (Mod Settings mod: gear icon in the mod list / in-game options).</summary>
  public class BeaverBreezeSettings : ModSettingsOwner {

    public ModSetting<int> CellSize { get; } = new RangeIntModSetting(
        1, 1, 8,
        ModSettingDescriptor.Create("Wind grid cell size (tiles)")
            .SetTooltip("1 = every tile has its own wind (most detailed). "
                        + "2-8 = coarser and faster, for very large maps. Small buildings may stop casting shelter."));

    public ModSetting<int> WindStrengthPercent { get; } = new RangeIntModSetting(
        100, 50, 200,
        ModSettingDescriptor.Create("Wind strength (%)")
            .SetTooltip("Power of a windmill on a typical spot of the map, compared to vanilla. "
                        + "Calibrated per map: 100 = same total wind power as vanilla, "
                        + "but good spots give more and sheltered spots less."));

    public ModSetting<int> RecoveryPercent { get; } = new RangeIntModSetting(
        12, 1, 30,
        ModSettingDescriptor.Create("Shelter recovery per tile (%)")
            .SetTooltip("How fast wind recovers behind obstacles. Lower = longer wind shadows."));

    public ModSetting<int> LowWindPercent { get; } = new RangeIntModSetting(
        45, 10, 100,
        ModSettingDescriptor.Create("Wind at lowest terrain (%)")
            .SetTooltip("Free wind at the lowest point of the map, rising to 100% above the highest point. "
                        + "100 = no altitude bonus."));

    public ModSetting<int> GroundDragReductionPercent { get; } = new RangeIntModSetting(
        50, 0, 100,
        ModSettingDescriptor.Create("Ground drag reduction (%)")
            .SetTooltip("0 = wind is slowed by the ground and roofs it passes over. "
                        + "100 = only obstacles in the way slow the wind."));

    public ModSetting<bool> ShowOverlay { get; } = new(
        false,
        ModSettingDescriptor.Create("Show wind overlay")
            .SetTooltip("Coloured wind map at one height level. Toggle in game with Alt+O, "
                        + "move the level with Alt+G / Alt+T, Alt+N = 3D view, Alt+H = wind / pressure / smog view, Alt+B = actual wind / pattern."));

    public ModSetting<int> AirVisuals { get; } = new RangeIntModSetting(
        2, 0, 2,
        ModSettingDescriptor.Create("Air visuals (0 off, 1 low, 2 high)")
            .SetTooltip("Shows the air in the world: smog haze and drifting smoke puffs, wind streaks, leaves "
                        + "and dust, and building smoke bent by the local wind. Low = fewer particles and a "
                        + "lighter haze. Hidden while the wind overlay (Alt+O) is shown."));

    public ModSetting<int> AirParticlePercent { get; } = new RangeIntModSetting(
        100, 10, 400,
        ModSettingDescriptor.Create("Air visuals: amount of particles (%)")
            .SetTooltip("How many wind streaks, leaves and smoke puffs can exist at once, as a percentage of "
                        + "the quality setting's amount (100% = 200 streaks, 75 leaves, 125 puffs on high). "
                        + "Fewer is calmer to look at and a little cheaper."));

    public ModSetting<int> AirParticleOpacityPercent { get; } = new RangeIntModSetting(
        70, 10, 150,
        ModSettingDescriptor.Create("Air visuals: particle opacity (%)")
            .SetTooltip("How strongly each wind streak, leaf and smoke puff shows. Lower makes them fainter "
                        + "without changing how many there are."));

    public ModSetting<bool> WindStreaks { get; } = new(
        true,
        ModSettingDescriptor.Create("Air visuals: wind streaks")
            .SetTooltip("Thin white streaks that drift with the local wind: many in gaps and tunnels, none "
                        + "in calm air or shelter."));

    public ModSetting<bool> WindLeaves { get; } = new(
        true,
        ModSettingDescriptor.Create("Air visuals: leaves and dust")
            .SetTooltip("Leaves and dust carried along the ground where the local wind is strong."));

    public ModSetting<bool> LiveAirFlow { get; } = new(
        true,
        ModSettingDescriptor.Create("Live air flow")
            .SetTooltip("Simulates air like the game simulates water: wind squeezes through gaps, goes around "
                        + "and over buildings and slows in front of walls, adapting over time. "
                        + "Off = simpler, instant wind shadows only."));

    public ModSetting<bool> UseGpu { get; } = new(
        true,
        ModSettingDescriptor.Create("Run the air flow on the graphics card")
            .SetTooltip("Much faster: full detail and every step, with little CPU use. Falls back to the CPU "
                        + "automatically if the graphics card does not support it. Only used with live air flow."));

    public ModSetting<int> AirStepsPerTick { get; } = new RangeIntModSetting(
        4, 1, 16,
        ModSettingDescriptor.Create("Air flow steps per tick")
            .SetTooltip("Higher = wind adapts faster to changes, but costs more CPU. Only used with live air flow."));

    public ModSetting<bool> AirAdvection { get; } = new(
        true,
        ModSettingDescriptor.Create("Air momentum (wakes and eddies)")
            .SetTooltip("Moving air keeps going: deeper, longer wind shadows and eddies behind buildings and cliffs. "
                        + "Costs about 4x more CPU per air step. Only used with live air flow."));

    public ModSetting<int> AirWallFrictionPercent { get; } = new RangeIntModSetting(
        0, 0, 10,
        ModSettingDescriptor.Create("Air friction along surfaces (%)")
            .SetTooltip("How much air slows when it brushes along the ground, walls and roofs, per air step. "
                        + "0 = keeps windmill power at vanilla parity. Only used with live air flow."));

    public ModSetting<int> WindmillResistancePercent { get; } = new RangeIntModSetting(
        2, 0, 20,
        ModSettingDescriptor.Create("Windmill air resistance (%)")
            .SetTooltip("Turning rotors take some speed out of the air passing through them, so windmills behind "
                        + "other windmills get less wind, as in real wind farms. At 2% with realistic power, in a row "
                        + "of touching windmills along the wind the 2nd makes about 88% of a lone windmill's power and "
                        + "the 4th about 75%; with 5 tiles between them, about 90% and 83%, in light and strong wind "
                        + "alike. A windmill on its own "
                        + "keeps its full power. 0 = off."));

    public ModSetting<bool> RealisticWindmillPower { get; } = new(
        true,
        ModSettingDescriptor.Create("Realistic windmill power")
            .SetTooltip("Windmills make power like real ones: from the wind on every tile of their rotor (the "
                        + "large windmill's rotor is twice the small one's), growing with the cube of the speed "
                        + "until full power (see \"Windmill full power at wind\"): little in light wind, much more in "
                        + "strong wind. Off = vanilla: power follows the speed in a straight line."));

    public ModSetting<int> WindmillFullPowerPercent { get; } = new RangeIntModSetting(
        100, 50, 150,
        ModSettingDescriptor.Create("Windmill full power at wind (%)")
            .SetTooltip("With realistic windmill power: the wind strength on the rotor at which a windmill makes full "
                        + "power (100 = vanilla's strongest wind). At 100, a windmill on open ground makes about 70-85% "
                        + "in the strongest weather and only tall, exposed rotors reach full power; over time windmills "
                        + "make a bit more than half of vanilla's energy. At 70 they make as much as in vanilla over "
                        + "time, but most reach full power in strong wind. The minimum wind to start is unchanged."));

    public ModSetting<int> WindmillMaxOutputPercent { get; } = new RangeIntModSetting(
        150, 100, 200,
        ModSettingDescriptor.Create("Windmill max output (%)")
            .SetTooltip("With realistic windmill power: above full-power wind a windmill keeps gaining, up to this "
                        + "much of its normal max power, so high, exposed rotors pay off. At 150 (with full power at "
                        + "100%), over time a windmill on the ground makes about 40% of vanilla's energy, at mid height "
                        + "about 100% and near the top of the air about 150%. 100 = never above max power."));

    public ModSetting<int> WindGustsPercent { get; } = new RangeIntModSetting(
        30, 0, 60,
        ModSettingDescriptor.Create("Wind gusts (%)")
            .SetTooltip("The wind's strength rises and falls around the weather's by up to this much, over 30 to "
                        + "90 minutes, and its direction wobbles a little (15 degrees at 30%). 0 = steady wind, as in "
                        + "vanilla."));

    public ModSetting<bool> SmoothWeatherChanges { get; } = new(
        true,
        ModSettingDescriptor.Create("Smooth weather changes")
            .SetTooltip("When the weather changes, the wind moves to its new direction and strength over about an "
                        + "hour instead of at once."));

    public ModSetting<int> WeatherDurationPercent { get; } = new RangeIntModSetting(
        50, 25, 200,
        ModSettingDescriptor.Create("Weather lasts (%)")
            .SetTooltip("How long each weather (wind direction and strength) lasts before the game picks a new "
                        + "one. 100% = vanilla, 5 to 12 hours; 50% = 2.5 to 6 hours. Shorter weather means shorter "
                        + "calms: with realistic windmill power, 50% needs smaller batteries than vanilla."));

    public ModSetting<int> EvaporationWindEffectPercent { get; } = new RangeIntModSetting(
        50, 0, 100,
        ModSettingDescriptor.Create("Wind effect on evaporation (%)")
            .SetTooltip("Water evaporates faster in windy spots and slower in sheltered ones. "
                        + "50 = from 0.5x to 1.5x of vanilla; the map average stays close to vanilla. 0 = off."));

    public ModSetting<bool> SmogEnabled { get; } = new(
        true,
        ModSettingDescriptor.Create("Smog")
            .SetTooltip("Badwater and working industry put smog into the air; the wind carries it downwind. "
                        + "View it with Alt+H (wind, pressure, smog). Needs live air flow."));

    public ModSetting<int> SmogSpeedPercent { get; } = new RangeIntModSetting(
        100, 25, 400,
        ModSettingDescriptor.Create("Smog speed (%)")
            .SetTooltip("How fast the wind carries smog. It also follows the weather: strong wind blows smog "
                        + "away quickly, light wind barely moves it and with no wind it stays put. 100 = about 2 tiles per tick in average wind."));

    public ModSetting<int> SmogSettlingPercent { get; } = new RangeIntModSetting(
        30, 0, 100,
        ModSettingDescriptor.Create("Smog settling in calm air")
            .SetTooltip("How fast smog sinks where the air is still, in hundredths of a level per tick: in calm "
                        + "weather and in the lee of buildings and cliffs smog comes down and collects near the "
                        + "ground, in wind it stays up and travels. 0 = off."));

    public ModSetting<int> SmogVerticalMixingPercent { get; } = new RangeIntModSetting(
        25, 0, 100,
        ModSettingDescriptor.Create("Smog vertical mixing (%)")
            .SetTooltip("How much smog spreads up and down compared to sideways. Low = it stays in a layer near "
                        + "the ground and fills hollows instead of escaping to the sky. 100 = the same in all directions."));

    public ModSetting<int> BadwaterSmogPercent { get; } = new RangeIntModSetting(
        10, 0, 100,
        ModSettingDescriptor.Create("Smog from badwater (%)")
            .SetTooltip("Smog above contaminated water surfaces, relative to the water's contamination. Every "
                        + "polluted water tile emits at ground level, so ponds and lakes add up quickly. 0 = none."));

    public ModSetting<int> IndustrySmogPercent { get; } = new RangeIntModSetting(
        100, 0, 200,
        ModSettingDescriptor.Create("Smog from industry (%)")
            .SetTooltip("Smog from working smelters, steam engines, refineries, explosives and grease factories, "
                        + "metalsmiths and industrial lumber mills. 0 = none."));

    public ModSetting<int> SmogSoilPercent { get; } = new RangeIntModSetting(
        50, 0, 100,
        ModSettingDescriptor.Create("Smog contaminates soil (%)")
            .SetTooltip("Soil under smog becomes contaminated (up to this % of the smog level), harming plants. "
                        + "Contamination barriers protect it. 0 = off."));

    public ModSetting<int> SmogHarmfulPercent { get; } = new RangeIntModSetting(
        15, 1, 50,
        ModSettingDescriptor.Create("Smog becomes harmful at (%)")
            .SetTooltip("Thinner smog is harmless and shows only as a faint haze. From this level on it uses up "
                        + "beavers' Fresh air, can make them ill (hardcore setting) and contaminates soil (growing "
                        + "with the smog, like badwater, which needs 50% contamination), and the haze turns clearly "
                        + "visible."));

    public ModSetting<int> SmogDiscomfortPercent { get; } = new RangeIntModSetting(
        100, 0, 200,
        ModSettingDescriptor.Create("Smog uses up fresh air (%)")
            .SetTooltip("Beavers in smog use up their Fresh air need. Below 60% of the bar they lose "
                        + "3 wellbeing, move 20% slower and work 10% slower; it refills in clean air within a day. "
                        + "100 = about 2 hours in thick smog. Inside a building beavers breathe part of the smog at "
                        + "its door (setting below). 0 = off."));

    public ModSetting<int> SmogIndoorPercent { get; } = new RangeIntModSetting(
        60, 0, 100,
        ModSettingDescriptor.Create("Smog getting inside buildings (%)")
            .SetTooltip("Beavers inside a building breathe this share of the smog at its door (for Fresh air and "
                        + "the hardcore illness). 0 = buildings are safe, 100 = as bad as outdoors."));

    public ModSetting<int> SmogBeaverRatePercent { get; } = new RangeIntModSetting(
        0, 0, 100,
        ModSettingDescriptor.Create("Hardcore: smog contaminates beavers (%)")
            .SetTooltip("Chance for beavers outdoors in smog to get the badwater contamination illness, compared "
                        + "to wading in badwater of the same strength. Inside a building beavers breathe part of the "
                        + "smog at its door (setting above). 0 = off."));

    public ModSetting<bool> IdleIndustryEmits { get; } = new(
        false,
        ModSettingDescriptor.Create("Debug: idle industry emits smog")
            .SetTooltip("Every finished smelter, steam engine, refinery, explosives or grease factory, metalsmith "
                        + "and industrial lumber mill emits smog even when not working (to test plumes)."));

    public ModSetting<bool> FansWithoutPower { get; } = new(
        false,
        ModSettingDescriptor.Create("Debug: fans run without power")
            .SetTooltip("Every finished fan blows at full speed, powered or not (to test jets in calm air)."));

    public ModSetting<bool> SmogFixedSources { get; } = new(
        false,
        ModSettingDescriptor.Create("Debug: smog sources at a fixed level")
            .SetTooltip("The original model: badwater and industry keep the smog in their cell at a fixed level "
                        + "whatever the wind, instead of emitting at a rate (which builds up in calm air and is "
                        + "diluted by wind). For comparison."));

    public ModSetting<bool> ManualWind { get; } = new(
        false,
        ModSettingDescriptor.Create("Debug: manual wind")
            .SetTooltip("Replaces the game's random wind with the direction and strength below (it stops "
                        + "changing on its own). Hotkeys: Alt+M on/off, Alt+J / Alt+L direction, Alt+I / Alt+K strength."));

    public ModSetting<int> ManualWindDirection { get; } = new RangeIntModSetting(
        0, 0, 359,
        ModSettingDescriptor.Create("Debug: wind direction (degrees)")
            .SetTooltip("Where the wind blows to, on the map grid: 0 = +x, 90 = +y (as in the overlay and "
                        + "windmill report). Only used with manual wind."));

    public ModSetting<int> ManualWindStrengthPercent { get; } = new RangeIntModSetting(
        50, 0, 100,
        ModSettingDescriptor.Create("Debug: wind strength (% of max)")
            .SetTooltip("0 = calm, 100 = the game's strongest wind. Only used with manual wind."));

    public BeaverBreezeSettings(ISettings settings,
                                ModSettingsOwnerRegistry modSettingsOwnerRegistry,
                                ModRepository modRepository)
        : base(settings, modSettingsOwnerRegistry, modRepository) {
    }

    public override ModSettingsContext ChangeableOn => ModSettingsContext.All;

    protected override string ModId => "BeaverBreeze";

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
