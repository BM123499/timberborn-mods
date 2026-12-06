using System;
using System.Collections.Generic;
using ModSettings.Common;
using ModSettings.Core;
using Timberborn.Modding;
using Timberborn.SettingsSystem;

namespace BeaverCurrents.Settings {
  /// <summary>
  /// One titled section of the mod's settings screen (Mod Settings draws each owner as a section, by Order).
  /// Settings are public fields registered in display order under "BeaverCurrents.{Name}" (a public ModSetting
  /// property would be registered a second time by Mod Settings). Per-save sections (stored in a
  /// <see cref="GameplaySettingsStore"/>) say so in their header: ".NewGames" in the main menu, ".ThisSave" in a game.
  /// </summary>
  public abstract class CurrentsSection : ModSettingsOwner {

    private readonly int _order;
    private readonly string _headerLocKey;
    private List<Action> _rows;

    protected CurrentsSection(ISettings settings, ModSettingsOwnerRegistry registry, ModRepository modRepository,
                              int order, string header)
        : base(settings, registry, modRepository) {
      _order = order;
      var variant = settings is GameplaySettingsStore store ? store.PerGame ? ".ThisSave" : ".NewGames" : "";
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

    protected static ModSettingDescriptor Describe(string name, string tooltip, Func<bool> enabled = null) {
      var d = ModSettingDescriptor.Create(name).SetTooltip(tooltip);
      return enabled != null ? d.SetEnableCondition(enabled) : d;
    }
  }

  /// <summary>The water itself: saved with each game; in the main menu, the defaults for new games.</summary>
  public class WaterSection : CurrentsSection {

    /// <summary>Manning's n of the river bed in thousandths (25 = 0.025); 0 = off.</summary>
    public readonly RangeIntModSetting BedRoughnessThousandths;

    /// <summary>How much of the flow is carried along with the water, in % (0 = off, the game's water).</summary>
    public readonly RangeIntModSetting WaterMomentumPercent;

    public WaterSection(GameplaySettingsStore store, ModSettingsOwnerRegistry registry, ModRepository mods)
        : base(store, registry, mods, 0, "Water") {
      BedRoughnessThousandths = Slider("BedRoughnessThousandths", 25, 0, 60, Describe(
          "River bed roughness (0.001)",
          "The river bed slows the water, more where it is shallow and fast (Manning's rule, roughness n):\n"
          + "deep water runs fast, a thin sheet barely moves. 15 = smooth (n 0.015), 25 = earth,\n"
          + "35 = natural river, 50 = rough and weedy. 0 = off: the game's water, which only slows a little."));
      WaterMomentumPercent = Slider("WaterMomentumPercent", 0, 0, 300, Describe(
          "Water momentum (test, %)",
          "Moving water keeps going where it was heading: a jet crosses a lake, a bend throws the current to the\n"
          + "outer bank, still water forms behind an island. 100 = as real water (water needs about the real\n"
          + "height to speed up, v²/2g); more exaggerates it (the water piles up where it has to speed up).\n"
          + "0 = off: the game's water, which only follows the slope at each tile and spreads out at once.\n"
          + "Test feature: floodgates, dams, waterfalls and water under bridges keep the game's rules."));
    }

    /// <summary>Manning's n of the river bed (s/m^(1/3)); 0 = off.</summary>
    public float BedRoughnessValue => Math.Max(0, BedRoughnessThousandths.Value) / 1000f;
  }

  /// <summary>Water wheels: saved with each game; in the main menu, the defaults for new games.</summary>
  public class WaterWheelSection : CurrentsSection {

    public readonly ModSetting<bool> WheelDragEnabled, RealisticPowerEnabled;
    public readonly RangeIntModSetting WheelLoadingPercent, FullPowerCurrentTenths, TorqueLimitPercent;

    public WaterWheelSection(GameplaySettingsStore store, ModSettingsOwnerRegistry registry, ModRepository mods)
        : base(store, registry, mods, 1, "WaterWheels") {
      WheelDragEnabled = Toggle("WheelDragEnabled", true, Describe(
          "Water wheels take energy from the water",
          "A water wheel holds the water back by the energy it takes (Betz law): the water rises before it,\n"
          + "or goes around it if the river is wider than the wheel.\n"
          + "Off = the game's wheels, which leave the water as it is."));
      WheelLoadingPercent = Slider("WheelLoadingPercent", 100, 30, 150, Describe(
          "Water wheel loading (%)",
          "How hard a wheel brakes the water, in % of the Betz optimum (100: it takes 59% of the water's energy,\n"
          + "the most any wheel can). Lighter, it holds the water back less and gives less power.\n"
          + "In a river wider than the wheel (the water can go around it): 75% = 95% of the power and 84% of the\n"
          + "water held back; 60% = 86% and 72%; 30% = 55% and 41%. Heavier: 150% = 84% and 112%.\n"
          + "In a channel as wide as the wheel all the water goes through it: power and water held back fall\n"
          + "together (60% = about 56% of the power and 59% of the water held back).\n"
          + "A wheel at its torque limit doesn't change. The water always loses exactly the energy the wheel takes."));
      RealisticPowerEnabled = Toggle("RealisticPowerEnabled", true, Describe(
          "Realistic water wheel power",
          "A wheel's power grows with the cube of the current's speed and with the water on its paddles\n"
          + "(they reach half the wheel's height; water above them passes free), up to the torque limit.\n"
          + "Off = the game's rule: power in proportion to the flow, with no limit."));
      bool Realistic() => RealisticPowerEnabled.Value;
      FullPowerCurrentTenths = Slider("FullPowerCurrentTenths", 25, 10, 60, Describe(
          "Full power at current (0.1 m/s)",
          "The current ahead of the wheel that gives its full power in 0.5 m of water. 25 = 2.5 m/s:\n"
          + "with its paddles under water, a wheel then gives about the game's power at 1.5 m/s.",
          Realistic));
      TorqueLimitPercent = Slider("TorqueLimitPercent", 150, 50, 400, Describe(
          "Water wheel torque limit (%)",
          "The most a wheel's axle and gears carry, in % of its torque at full power. Past it, a faster current\n"
          + "only adds power in step with how fast the wheel turns, and the wheel holds the water back less.",
          Realistic));
    }
  }

  /// <summary>Overlays and diagnostics: this computer's settings, the same in every game.</summary>
  public class OverlaySection : CurrentsSection {

    /// <summary>The overlay's redraw intervals (s; 0 = every frame) and their labels on the slider.</summary>
    private static readonly float[] RefreshSeconds = { 0f, 0.1f, 0.2f, 0.3f, 0.5f, 1f, 2f, 3f };
    private static readonly string[] RefreshLabels =
        { "every frame", "0.1 s", "0.2 s", "0.3 s", "0.5 s", "1 s", "2 s", "3 s" };

    public readonly RangeIntModSetting OverlayFullScaleTenths, DepthFullScaleTenths, OverlayOpacityPercent;
    public readonly StepSliderModSetting OverlayRefresh;
    public readonly ModSetting<bool> WriteDiagnostics;

    public OverlaySection(ISettings settings, ModSettingsOwnerRegistry registry, ModRepository mods)
        : base(settings, registry, mods, 2, "Overlay") {
      OverlayFullScaleTenths = Slider("OverlayFullScaleTenths", 20, 5, 60, Describe(
          "Overlay: strongest colour at (0.1 m³/s)",
          "Currents this strong or stronger get the top colour (magenta). 20 = 2 m³/s."));
      DepthFullScaleTenths = Slider("DepthFullScaleTenths", 20, 5, 60, Describe(
          "Depth overlay: deepest colour at (0.1 m)",
          "Water this deep or deeper gets the last colour (violet). The colours change in 8 equal steps up to it:\n"
          + "20 = 2 m, one colour per 0.25 m."));
      OverlayOpacityPercent = Slider("OverlayOpacityPercent", 70, 20, 100, Describe(
          "Overlay opacity (%)", "How strongly the overlay covers the water."));
      OverlayRefresh = Steps("OverlayRefreshStep", 3, RefreshLabels, Describe(
          "Overlay refresh",
          "How often the shown overlay is redrawn from the water.\n"
          + "More often follows the water more closely but costs more on large maps."));
      WriteDiagnostics = Toggle("WriteDiagnostics", true, Describe(
          "Write diagnostic files",
          "Every 10 seconds in a game: BeaverCurrents_dump.txt, _water.csv and _history.csv next to Player.log\n"
          + "(water wheels, stream gauges, the water and the mod's state), for checking the mod."));
    }

    /// <summary>The chosen redraw interval (s; 0 = every frame).</summary>
    public float OverlayRefreshSeconds =>
        RefreshSeconds[Math.Max(0, Math.Min(RefreshSeconds.Length - 1, OverlayRefresh.Value))];
  }
}
