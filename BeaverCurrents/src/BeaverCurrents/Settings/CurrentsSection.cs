using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using ModSettings.Common;
using ModSettings.Core;
using Timberborn.Modding;
using Timberborn.SettingsSystem;

namespace BeaverCurrents.Settings {
  /// <summary>
  /// One titled section of the mod's settings screen (Mod Settings draws each owner as a section, by Order).
  /// Settings are public fields registered in display order under "BeaverCurrents.{Name}" (a public ModSetting
  /// property would be registered a second time by Mod Settings). Per-save sections (stored in a
  /// <see cref="GameplaySettingsStore"/>) say so in their header: ".NewGames" in the main menu, ".ThisSave" in a game,
  /// ".ThisMap" in the map editor.
  /// </summary>
  public abstract class CurrentsSection : ModSettingsOwner {

    private readonly int _order;
    private readonly string _headerLocKey;
    private List<Action> _rows;

    protected CurrentsSection(ISettings settings, ModSettingsOwnerRegistry registry, ModRepository modRepository,
                              int order, string header)
        : base(settings, registry, modRepository) {
      _order = order;
      var variant = settings is GameplaySettingsStore store ? store.HeaderVariant : "";
      _headerLocKey = "BeaverCurrents.Settings." + header + variant;
    }

    public override ModSettingsContext ChangeableOn => ModSettingsContext.All;

    protected override string ModId => "BeaverCurrents";

    public override int Order => _order;

    public override string HeaderLocKey => _headerLocKey;

    protected override void OnBeforeLoad() {
      if (_rows == null) {
        return;
      }
      foreach (var row in _rows) {
        row();
      }
    }

    protected TSetting Row<TSetting, T>(string id, TSetting setting) where TSetting : ModSetting<T> {
      (_rows ??= new List<Action>()).Add(() => AddCustomModSetting(setting, "BeaverCurrents." + id));
      return setting;
    }

    protected RangeIntModSetting Slider(string id, int defaultValue, int min, int max, ModSettingDescriptor d) =>
        Row<RangeIntModSetting, int>(id, new RangeIntModSetting(defaultValue, min, max, d));

    protected ModSetting<bool> Toggle(string id, bool defaultValue, ModSettingDescriptor d) =>
        Row<ModSetting<bool>, bool>(id, new ModSetting<bool>(defaultValue, d));

    /// <summary>A slider over fixed choices (any spacing), shown by their labels; its value is the position.</summary>
    protected StepSliderModSetting Steps(string id, int defaultIndex, string[] labels, ModSettingDescriptor d) =>
        Row<StepSliderModSetting, int>(id, new StepSliderModSetting(defaultIndex, labels, d));

    // The settings marked with Dev, whichever context made them (weak: a closed scene's settings go with it).
    private static readonly ConditionalWeakTable<ModSetting, object> DevSettings = new();

    /// <summary>
    /// Marks a row for testing the mod: shown only in the game's dev mode (Alt+Shift+Z,
    /// <see cref="DevSettingElementFactory"/>), and read as off outside it (<see cref="CurrentsSettings"/>).
    /// </summary>
    protected static TSetting Dev<TSetting>(TSetting setting) where TSetting : ModSetting {
      DevSettings.AddOrUpdate(setting, null);
      return setting;
    }

    internal static bool IsDev(ModSetting setting) => DevSettings.TryGetValue(setting, out _);

    protected static ModSettingDescriptor Describe(string name, string tooltip, Func<bool> enabled = null) {
      var d = ModSettingDescriptor.Create(name).SetTooltip(tooltip);
      return enabled != null ? d.SetEnableCondition(enabled) : d;
    }
  }

  /// <summary>
  /// The water itself: saved with each game and with each map; in the main menu, the defaults for new games.
  /// </summary>
  public class WaterSection : CurrentsSection {

    // The keys, without the "BeaverCurrents." prefix: these are written into maps too (MapGameplaySettings).
    private const string RoughnessId = "BedRoughnessThousandths", MomentumId = "WaterMomentum",
        EasedStartPercentId = "EasedStartPercent", EasedStartDayId = "EasedStartFullDayStep";
    /// <summary>"Realistic spillways" is on for new games; a save or map that has settings but not this one is older.</summary>
    internal const string SpillwaysId = "RealisticSpillways";

    internal static readonly string[] MapSettingIds = {
        RoughnessId, MomentumId, SpillwaysId, EasedStartPercentId, EasedStartDayId,
    };

    /// <summary>
    /// Manning's n of the bed, walls and wetted ceilings in thousandths (25 = 0.025); 0 = off (Core/Friction).
    /// Under the bed's old key: a save keeps its bed roughness; the old wall setting is no longer read.
    /// </summary>
    public readonly RangeIntModSetting RoughnessThousandths;

    /// <summary>How much of the flow is carried along with the water, in % (0 = off, the game's water).</summary>
    public readonly RangeIntModSetting WaterMomentumPercent;

    /// <summary>Ledges, dams and floodgates pass only what a real crest does (Core/Weir).</summary>
    public readonly ModSetting<bool> RealisticSpillways;

    /// <summary>Water sources start weaker and grow to full strength (Core/EasedStart).</summary>
    public readonly RangeIntModSetting EasedStartPercent;
    public readonly StepSliderModSetting EasedStartFullDay;

    /// <summary>"Full strength on day" choices: days 2..150, then never (the last step).</summary>
    public const int EasedStartFirstDay = 2, EasedStartLastDay = 150;
    private const int EasedStartDefaultStep = 60 - EasedStartFirstDay;
    private static readonly string[] EasedStartDayLabels = MakeDayLabels();

    private static string[] MakeDayLabels() {
      var labels = new string[EasedStartLastDay - EasedStartFirstDay + 2];
      for (var i = 0; i < labels.Length - 1; i++) {
        labels[i] = (EasedStartFirstDay + i).ToString(System.Globalization.CultureInfo.InvariantCulture);
      }
      labels[labels.Length - 1] = "Never";
      return labels;
    }

    /// <summary>The day the sources reach full strength; infinity = never.</summary>
    public float EasedStartFullDayValue {
      get {
        var step = Math.Max(0, EasedStartFullDay.Value);
        var day = EasedStartFirstDay + step;
        return day > EasedStartLastDay ? float.PositiveInfinity : day;
      }
    }

    public WaterSection(GameplaySettingsStore store, ModSettingsOwnerRegistry registry, ModRepository mods)
        : base(store, registry, mods, 0, "Water") {
      RoughnessThousandths = Slider(RoughnessId, 25, 0, 60, Describe(
          "Roughness (0.001)",
          "The ground the water touches slows it: the bed, the banks and walls beside it,\n"
          + "and a ceiling when water reaches it. Shallow, fast water is held back most; deep water runs fast.\n"
          + "A 1-tile channel 1 m deep runs at about half the speed of a wide river.\n"
          + "15 = smooth, 25 = earth, 35 = natural river, 50 = rough and weedy.\n"
          + "0 = off (the game's water)."));
      // Its own key: under the old dev one ("WaterMomentumPercent") every save already holds the test default, 0.
      WaterMomentumPercent = Slider(MomentumId, 100, 0, 300, Describe(
          "Momentum (%)",
          "Moving water keeps going: a jet crosses a lake, a bend throws the current to the outer bank.\n"
          + "100 = like real water; more exaggerates it.\n"
          + "0 = off (the game's water).\n"
          + "Water falling off a ledge keeps its speed into the water below.\n"
          + "Floodgates, dams and water under bridges keep the game's rules."));
      RealisticSpillways = Toggle(SpillwaysId, true, Describe(
          "Realistic spillways",
          "Water has to pile up to get over a ledge, a levee, a dam or a floodgate, as in real life:\n"
          + "about 0.7 m above the top for a river of 1 m³/s per tile of width. Lakes rise and fall with\n"
          + "the river, and a wider spillway holds them lower.\n"
          + "Saves from before 1.6.0 start with it off. Turning it on there raises lakes: check your banks.\n"
          + "Off = the game's water."));
      EasedStartPercent = Slider(EasedStartPercentId, 100, 0, 100, Describe(
          "Water at the start (%)",
          "The map's water sources (clean and badwater) start at this share of their strength\n"
          + "and grow day by day to full strength, so you can build before the rivers run at full force.\n"
          + "Drought and badtide still apply on top. Drilled underground sources aren't eased.\n"
          + "0 = dry until they grow. 100 = off (the map's water from the start)."));
      bool Eased() => EasedStartPercent.Value < 100;
      EasedStartFullDay = Steps(EasedStartDayId, EasedStartDefaultStep, EasedStartDayLabels, Describe(
          "Full strength on day",
          "The day the water sources reach the map's strength; they grow evenly until then.\n"
          + "Never = they stay at the starting share for the whole game.\n"
          + "A change in a running game moves the sources to the new strength at once.",
          Eased));
    }

    /// <summary>Manning's n of the bed, walls and ceilings (s/m^(1/3)); 0 = off.</summary>
    public float RoughnessValue => Math.Max(0, RoughnessThousandths.Value) / 1000f;
  }

  /// <summary>Water wheels: saved with each game; in the main menu, the defaults for new games.</summary>
  public class WaterWheelSection : CurrentsSection {

    public readonly ModSetting<bool> WheelDragEnabled, FollowDemandEnabled, RealisticPowerEnabled;
    public readonly RangeIntModSetting WheelLoadingPercent, MinOutputPercent, FullPowerCurrentTenths,
                                       TorqueLimitPercent;

    // Greyed out in the map editor: no wheels there.
    public override ModSettingsContext ChangeableOn => ModSettingsContext.MainMenu | ModSettingsContext.Game;

    public WaterWheelSection(GameplaySettingsStore store, ModSettingsOwnerRegistry registry, ModRepository mods)
        : base(store, registry, mods, 1, "WaterWheels") {
      WheelDragEnabled = Toggle("WheelDragEnabled", true, Describe(
          "Wheels slow the water",
          "A wheel holds the water back by the energy it takes.\n"
          + "The water rises before it, or goes around it in a wide river.\n"
          + "Off = the game's wheels, which leave the water as it is."));
      WheelLoadingPercent = Slider("WheelLoadingPercent", 100, 30, 150, Describe(
          "Loading (%)",
          "How hard a wheel brakes the water. 100 = the most power (it takes 59% of the water's energy).\n"
          + "Lighter holds the water back less and gives less power.\n"
          + "In a wide river: 75 = 95% of the power and 84% of the water held back; 60 = 86% and 72%.\n"
          + "In a channel as wide as the wheel: 60 = about 56% of the power.\n"
          + "No change for a wheel at its torque limit."));
      FollowDemandEnabled = Toggle("WheelFollowDemand", true, Describe(
          "Follow demand",
          "A wheel takes from the water only the power its network uses,\n"
          + "after the other generators, and holds the water back only by that.\n"
          + "While a battery on the network isn't full, it takes all it can.\n"
          + "Off = every wheel always takes all the power its water gives."));
      MinOutputPercent = Slider("WheelMinOutputPercent", 5, 0, 100, Describe(
          "Minimum output (%)",
          "The least a wheel gives, used or not, as a share of what its water gives:\n"
          + "its axle and paddles always take some energy, and hold the water back a little.\n"
          + "Real wheels lose a few %. 0 = an idle wheel leaves the water alone.\n"
          + "Each wheel's panel can set it higher for that wheel.\n"
          + "100 = every wheel always gives all its water offers.",
          () => FollowDemandEnabled.Value));
      RealisticPowerEnabled = Toggle("RealisticPowerEnabled", false, Describe(
          "Realistic power",
          "Power grows with the current cubed and with the water on the paddles, up to the torque limit.\n"
          + "The paddles reach half the wheel's height; water above them passes free.\n"
          + "Off = the game's rule: power follows the flow, with no limit."));
      bool Realistic() => RealisticPowerEnabled.Value;
      FullPowerCurrentTenths = Slider("FullPowerCurrentTenths", 25, 10, 60, Describe(
          "Full power at current (0.1 m/s)",
          "The current ahead of the wheel for max power, in 0.5 m of water.\n"
          + "25 = 2.5 m/s: with the paddles under water, about the game's power at 1.5 m/s.",
          Realistic));
      TorqueLimitPercent = Slider("TorqueLimitPercent", 150, 50, 400, Describe(
          "Torque limit (%)",
          "The most a wheel's axle carries, compared to its torque at full power.\n"
          + "Past it, a faster current adds power only in step with the speed,\n"
          + "and the wheel holds the water back less.",
          Realistic));
    }
  }

  /// <summary>Overlays and diagnostics: this computer's settings, the same in every game.</summary>
  public class OverlaySection : CurrentsSection {

    /// <summary>The overlay's redraw intervals (s; 0 = every frame) and their labels on the slider.</summary>
    private static readonly float[] RefreshSeconds = { 0f, 0.1f, 0.2f, 0.3f, 0.5f, 1f, 2f, 3f };
    private static readonly string[] RefreshLabels =
        { "every frame", "0.1 s", "0.2 s", "0.3 s", "0.5 s", "1 s", "2 s", "3 s" };

    public readonly RangeIntModSetting OverlayFullScaleTenths, DepthFullScaleTenths, PowerFullScaleKilowatts,
        OverlayOpacityPercent;
    public readonly StepSliderModSetting OverlayRefresh;
    public readonly ModSetting<bool> WriteDiagnostics;

    public OverlaySection(ISettings settings, ModSettingsOwnerRegistry registry, ModRepository mods)
        : base(settings, registry, mods, 2, "Overlay") {
      OverlayFullScaleTenths = Slider("OverlayFullScaleTenths", 20, 5, 60, Describe(
          "Flow: top colour at (0.1 m³/s)",
          "Currents this strong or stronger get the top colour (magenta).\n"
          + "20 = 2 m³/s."));
      DepthFullScaleTenths = Slider("DepthFullScaleTenths", 20, 5, 60, Describe(
          "Depth: top colour at (0.1 m)",
          "Water this deep or deeper gets the last colour (violet), in 8 equal steps.\n"
          + "20 = 2 m, one colour per 0.25 m."));
      PowerFullScaleKilowatts = Slider("PowerFullScaleKilowatts", 10, 1, 50, Describe(
          "Water power: top colour at (kW)",
          "Water carrying this much power or more through a tile gets the top colour (yellow).\n"
          + "The power of the moving water, ½ x density x speed³ x depth per metre of width:\n"
          + "2.5 m/s in 0.5 m of water carries 3.9 kW."));
      OverlayOpacityPercent = Slider("OverlayOpacityPercent", 70, 20, 100, Describe(
          "Opacity (%)", "How strongly the overlay covers the water."));
      OverlayRefresh = Steps("OverlayRefreshStep", 3, RefreshLabels, Describe(
          "Refresh",
          "How often the overlay is redrawn from the water.\n"
          + "More often follows the water closely but costs more on large maps."));
      WriteDiagnostics = Dev(Toggle("WriteDiagnostics", false, Describe(
          "Diagnostic files",
          "Every 10 seconds in a game: BeaverCurrents_dump.txt and _history.csv next to Player.log.\n"
          + "Water wheels, stream gauges and the mod's state, for checking the mod.")));
    }

    /// <summary>The chosen redraw interval (s; 0 = every frame).</summary>
    public float OverlayRefreshSeconds =>
        RefreshSeconds[Math.Max(0, Math.Min(RefreshSeconds.Length - 1, OverlayRefresh.Value))];
  }

  /// <summary>Visual effects (this computer's).</summary>
  public class EffectsSection : CurrentsSection {

    public readonly ModSetting<bool> WaterfallSprayEnabled;
    public readonly RangeIntModSetting WaterfallSprayPercent;

    public EffectsSection(ISettings settings, ModSettingsOwnerRegistry registry, ModRepository mods)
        : base(settings, registry, mods, 3, "Effects") {
      WaterfallSprayEnabled = Toggle("WaterfallSpray", true, Describe(
          "Waterfall spray",
          "Spray and mist where water falls off a ledge, a dam or a floodgate.\n"
          + "Only the look: the water isn't changed."));
      WaterfallSprayPercent = Slider("WaterfallSprayPercent", 100, 25, 300, Describe(
          "Spray amount (%)",
          "How many droplets and mist puffs the falls throw up. More costs more with many falls in view.",
          () => WaterfallSprayEnabled.Value));
    }
  }
}
