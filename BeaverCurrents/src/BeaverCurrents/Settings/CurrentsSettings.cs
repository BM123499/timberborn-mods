using System;
using System.Collections.Generic;
using ModSettings.Common;
using ModSettings.Core;
using Timberborn.Modding;
using Timberborn.SettingsSystem;

namespace BeaverCurrents.Settings {
  /// <summary>
  /// The mod's section of the Mod Settings screen (this computer's settings, the same in every game).
  /// Settings are public fields registered in display order under "BeaverCurrents.{Name}" (a public ModSetting
  /// property would be registered a second time by Mod Settings).
  /// </summary>
  public class CurrentsSettings : ModSettingsOwner {

    /// <summary>The last settings built (the game's, in a game), for the patches.</summary>
    public static CurrentsSettings Current { get; private set; }

    public readonly ModSetting<bool> WheelDragEnabled, RealisticPowerEnabled;
    public readonly RangeIntModSetting FullPowerCurrentTenths, MaxOutputPercent;
    public readonly RangeIntModSetting OverlayFullScaleTenths, DepthFullScaleTenths, OverlayOpacityPercent, ArrowSpacing;
    public readonly ModSetting<bool> WriteDiagnostics;

    private List<Action> _rows;

    public CurrentsSettings(ISettings settings, ModSettingsOwnerRegistry registry, ModRepository modRepository)
        : base(settings, registry, modRepository) {
      WheelDragEnabled = Row<ModSetting<bool>, bool>("WheelDragEnabled", new ModSetting<bool>(true, Describe(
          "Water wheels take energy from the water",
          "A water wheel holds the water back by the energy it takes (Betz law): the water rises before it,\n"
          + "or goes around it if the river is wider than the wheel.\n"
          + "Off = the game's wheels, which leave the water as it is.")));
      RealisticPowerEnabled = Row<ModSetting<bool>, bool>("RealisticPowerEnabled", new ModSetting<bool>(true, Describe(
          "Realistic water wheel power",
          "A wheel's power grows with the cube of the current's speed and with the water's depth (up to 2 m),\n"
          + "up to the maximum output.\n"
          + "Off = the game's rule: power in proportion to the flow, with no limit.")));
      FullPowerCurrentTenths = Slider("FullPowerCurrentTenths", 27, 10, 60, Describe(
          "Full power at current (0.1 m/s)",
          "The current ahead of the wheel that gives its full power in 0.5 m of water. 27 = 2.7 m/s\n"
          + "(about a source of strength 1 in a channel as wide as the wheel).",
          () => RealisticPowerEnabled.Value));
      MaxOutputPercent = Slider("MaxOutputPercent", 150, 100, 300, Describe(
          "Water wheel max output (%)",
          "Most a wheel gives in a faster current, in % of its full power.",
          () => RealisticPowerEnabled.Value));
      OverlayFullScaleTenths = Slider("OverlayFullScaleTenths", 20, 5, 60, Describe(
          "Overlay: strongest colour at (0.1 m³/s)",
          "Currents this strong or stronger get the top colour (magenta). 20 = 2 m³/s."));
      DepthFullScaleTenths = Slider("DepthFullScaleTenths", 20, 5, 60, Describe(
          "Depth overlay: deepest colour at (0.1 m)",
          "Water this deep or deeper gets the last colour (violet). The colours change in 8 equal steps up to it:\n"
          + "20 = 2 m, one colour per 0.25 m."));
      OverlayOpacityPercent = Slider("OverlayOpacityPercent", 70, 20, 100, Describe(
          "Overlay opacity (%)", "How strongly the overlay covers the water."));
      ArrowSpacing = Slider("ArrowSpacing", 2, 1, 6, Describe(
          "Overlay arrow spacing (tiles)", "One arrow every this many tiles. 1 = an arrow on every moving tile."));
      WriteDiagnostics = Row<ModSetting<bool>, bool>("WriteDiagnostics", new ModSetting<bool>(true, Describe(
          "Write diagnostic files",
          "Every 10 seconds in a game: BeaverCurrents_dump.txt, _water.csv and _history.csv next to Player.log\n"
          + "(water wheels, stream gauges, the water and the mod's state), for checking the mod.")));
      Current = this;
    }

    public override ModSettingsContext ChangeableOn => ModSettingsContext.All;

    protected override string ModId => "BeaverCurrents";

    public override string HeaderLocKey => "BeaverCurrents.Settings.Header";

    public bool WheelDragOn => WheelDragEnabled.Value;
    public bool RealisticPowerOn => RealisticPowerEnabled.Value;
    public float FullPowerCurrent => FullPowerCurrentTenths.Value / 10f;
    public float MaxOutput => MaxOutputPercent.Value / 100f;
    public float OverlayFullScale => OverlayFullScaleTenths.Value / 10f;
    public float DepthFullScale => DepthFullScaleTenths.Value / 10f;
    public float OverlayOpacity => OverlayOpacityPercent.Value / 100f;

    protected override void OnBeforeLoad() {
      if (_rows == null) {
        return;
      }
      foreach (var row in _rows) {
        row();
      }
    }

    private TSetting Row<TSetting, T>(string id, TSetting setting) where TSetting : ModSetting<T> {
      (_rows ??= new List<Action>()).Add(() => AddCustomModSetting(setting, "BeaverCurrents." + id));
      return setting;
    }

    private RangeIntModSetting Slider(string id, int defaultValue, int min, int max, ModSettingDescriptor d) =>
        Row<RangeIntModSetting, int>(id, new RangeIntModSetting(defaultValue, min, max, d));

    private static ModSettingDescriptor Describe(string name, string tooltip, Func<bool> enabled = null) {
      var d = ModSettingDescriptor.Create(name).SetTooltip(tooltip);
      return enabled != null ? d.SetEnableCondition(enabled) : d;
    }
  }
}
