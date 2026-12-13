using System;
using System.Collections.Generic;
using BuildingRules.Core.Blocks;
using Timberborn.Localization;
using Timberborn.PowerManagement;

namespace BuildingRules.Logic {

  /// <summary>A clutch engaged or not.</summary>
  internal sealed class ClutchTarget : IAutomaticTarget {
    public const string Engaged = "engaged";
    public const string Disengaged = "disengaged";
    private readonly Clutch _clutch;
    private readonly StateOption[] _options;

    private readonly Func<string> _ruled;

    public ClutchTarget(Clutch clutch, ILoc loc, Func<string> ruled) {
      _ruled = ruled;
      _clutch = clutch;
      _options = new[] {
          new StateOption(Engaged, loc.T("BuildingRules.State.Engaged")),
          new StateOption(Disengaged, loc.T("BuildingRules.State.Disengaged")),
      };
    }

    public string Setting => Settings.Clutch;
    public string TitleLocKey => "BuildingRules.Setting.clutch";
    public IReadOnlyList<StateOption> Options => _options;

    public bool Automatic => _clutch.Mode == ClutchMode.Automated;

    public string Current => _clutch.Mode switch {
      ClutchMode.Engaged => Engaged,
      ClutchMode.Disengaged => Disengaged,
      _ => _ruled(),
    };

    public void Set(string id) {
      if (Automatic) {
        _clutch.Evaluate();
      } else {
        _clutch.SetMode(ClutchMode.Automated);
      }
    }

    public void Release(string state) =>
        _clutch.SetMode(state == Engaged ? ClutchMode.Engaged : ClutchMode.Disengaged);
  }

}
