using System.Collections.Generic;
using BuildingRules.Core.Blocks;
using Timberborn.Localization;
using Timberborn.PowerManagement;

namespace BuildingRules.Logic {

  /// <summary>A clutch engaged or not (the game's "automated" mode is neither: the logic sets one).</summary>
  internal sealed class ClutchTarget : IStateTarget {
    public const string Engaged = "engaged";
    public const string Disengaged = "disengaged";
    private readonly Clutch _clutch;
    private readonly StateOption[] _options;

    public ClutchTarget(Clutch clutch, ILoc loc) {
      _clutch = clutch;
      _options = new[] {
          new StateOption(Engaged, loc.T("BuildingRules.State.Engaged")),
          new StateOption(Disengaged, loc.T("BuildingRules.State.Disengaged")),
      };
    }

    public string Setting => Settings.Clutch;
    public string TitleLocKey => "BuildingRules.Setting.clutch";
    public IReadOnlyList<StateOption> Options => _options;

    public string Current => _clutch.Mode switch {
      ClutchMode.Engaged => Engaged,
      ClutchMode.Disengaged => Disengaged,
      _ => null,
    };

    public void Set(string id) {
      if (id == Engaged) {
        _clutch.SetMode(ClutchMode.Engaged);
      } else if (id == Disengaged) {
        _clutch.SetMode(ClutchMode.Disengaged);
      }
    }
  }

}
