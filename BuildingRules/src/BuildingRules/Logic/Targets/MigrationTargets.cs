using System.Collections.Generic;
using BuildingRules.Core.Blocks;
using Timberborn.GameDistrictsMigration;
using Timberborn.Localization;

namespace BuildingRules.Logic {

  /// <summary>Whether a district lets one group of its population leave, or arrive (the game's migration toggles).</summary>
  internal sealed class MigrationAllowTarget : IStateTarget {
    public const string Allow = "allow";
    public const string Block = "block";
    private readonly PopulationDistributor _distributor;
    private readonly bool _immigration;
    private readonly StateOption[] _options;

    public MigrationAllowTarget(string setting, PopulationDistributor distributor, bool immigration, ILoc loc) {
      Setting = setting;
      _distributor = distributor;
      _immigration = immigration;
      _options = new[] {
          new StateOption(Allow, loc.T("BuildingRules.State.MigrationAllow")),
          new StateOption(Block, loc.T("BuildingRules.State.MigrationBlock")),
      };
    }

    public string Setting { get; }
    public string TitleLocKey => "BuildingRules.Setting." + Setting;
    public IReadOnlyList<StateOption> Options => _options;
    private bool Allowed => _immigration ? _distributor.AllowImmigration : _distributor.AllowEmigration;
    public string Current => Allowed ? Allow : Block;

    public void Set(string id) {
      if (id != Allow && id != Block || id == Current) {
        return;
      }
      if (_immigration) {
        _distributor.ToggleAllowImmigrationAndMigrate();
      } else {
        _distributor.ToggleAllowEmigrationAndMigrate();
      }
    }
  }

}
