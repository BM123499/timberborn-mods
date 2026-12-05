using System;
using System.Collections.Generic;
using ModSettings.Common;
using ModSettings.Core;
using Timberborn.Modding;
using Timberborn.SettingsSystem;

namespace BeaverBreeze.Settings.Sections {
  /// <summary>
  /// One titled section of the mod's settings screen (Mod Settings draws each owner as a section, by Order).
  /// Settings are public fields, not properties: Mod Settings registers every public ModSetting property under
  /// its own key, and ours are registered here instead, in display order and under the keys the settings had when
  /// they were all in one class ("BeaverBreezeSettings.Name"), so players keep their values.
  /// </summary>
  public abstract class BreezeSettingsSection : ModSettingsOwner {

    private readonly int _order;
    private readonly string _headerLocKey;
    private List<Action> _rows;

    /// <summary>
    /// A section at position `order` with the header BeaverBreeze.Settings.{header}. Per-save sections (stored in a
    /// GameplaySettingsStore) say so in their header: ".NewGames" in the main menu, ".ThisSave" in a game.
    /// </summary>
    protected BreezeSettingsSection(ISettings settings, ModSettingsOwnerRegistry modSettingsOwnerRegistry,
                                    ModRepository modRepository, int order, string header)
        : base(settings, modSettingsOwnerRegistry, modRepository) {
      _order = order;
      var variant = settings is GameplaySettingsStore store ? store.PerGame ? ".ThisSave" : ".NewGames" : "";
      _headerLocKey = "BeaverBreeze.Settings." + header + variant;
    }

    public override ModSettingsContext ChangeableOn => ModSettingsContext.All;

    protected override string ModId => "BeaverBreeze";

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

    /// <summary>Adds a setting row (stored under "BeaverBreezeSettings." + id).</summary>
    protected TSetting Row<TSetting, T>(string id, TSetting setting) where TSetting : ModSetting<T> {
      (_rows ??= new List<Action>()).Add(() => AddCustomModSetting(setting, "BeaverBreezeSettings." + id));
      return setting;
    }

    protected RangeIntModSetting Slider(string id, int defaultValue, int min, int max, ModSettingDescriptor d) =>
        Row<RangeIntModSetting, int>(id, new RangeIntModSetting(defaultValue, min, max, d));

    protected ModSetting<bool> Toggle(string id, bool defaultValue, ModSettingDescriptor d) =>
        Row<ModSetting<bool>, bool>(id, new ModSetting<bool>(defaultValue, d));

    protected LimitedStringModSetting Dropdown(string id, int defaultIndex, string[] values, ModSettingDescriptor d) {
      var options = new NonLocalizedLimitedStringModSettingValue[values.Length];
      for (var i = 0; i < values.Length; i++) {
        options[i] = new NonLocalizedLimitedStringModSettingValue(values[i]);
      }
      return Row<LimitedStringModSetting, string>(id, new LimitedStringModSetting(defaultIndex, options, d));
    }

    /// <summary>A setting's name and tooltip, greyed out while `enabled` is false.</summary>
    protected static ModSettingDescriptor Describe(string name, string tooltip, Func<bool> enabled = null) {
      var d = ModSettingDescriptor.Create(name).SetTooltip(tooltip);
      return enabled != null ? d.SetEnableCondition(enabled) : d;
    }
  }
}
