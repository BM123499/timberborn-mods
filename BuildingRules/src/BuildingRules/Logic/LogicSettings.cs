using ModSettings.Common;
using ModSettings.Core;
using Timberborn.Modding;
using Timberborn.SettingsSystem;

namespace BuildingRules.Logic {

  /// <summary>The mod's settings (Mod Settings screen, main menu and in game; kept on this computer).</summary>
  public class LogicSettings : ModSettingsOwner {

    public const int DefaultCheckInterval = 3;

    /// <summary>Each building's rules run once every this many game ticks.</summary>
    public RangeIntModSetting CheckInterval { get; } = new RangeIntModSetting(DefaultCheckInterval, 1, 10,
        ModSettingDescriptor.CreateLocalized("BuildingRules.Settings.CheckInterval")
            .SetLocalizedTooltip("BuildingRules.Settings.CheckIntervalHint"));

    public LogicSettings(ISettings settings, ModSettingsOwnerRegistry modSettingsOwnerRegistry,
                         ModRepository modRepository)
        : base(settings, modSettingsOwnerRegistry, modRepository) {
    }

    public override ModSettingsContext ChangeableOn => ModSettingsContext.All;

    protected override string ModId => "BuildingRules";
  }
}
