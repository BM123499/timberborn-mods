using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using BuildingRules.Core.Blocks;
using Timberborn.DistributionSystem;
using Timberborn.Localization;
using UnityEngine;

namespace BuildingRules.Logic {

  /// <summary>A district's import of one good (the district centre's distribution panel): off, auto or forced.</summary>
  internal sealed class ImportTarget : IStateTarget {
    public const string Off = "off";
    public const string Auto = "auto";
    public const string Forced = "forced";
    private readonly DistrictDistributionSetting _district;
    private readonly string _good;
    private readonly StateOption[] _options;

    public ImportTarget(DistrictDistributionSetting district, string good, ILoc loc) {
      _district = district;
      _good = good;
      _options = new[] {
          new StateOption(Off, loc.T("BuildingRules.State.ImportOff")),
          new StateOption(Auto, loc.T("BuildingRules.State.ImportAuto")),
          new StateOption(Forced, loc.T("BuildingRules.State.ImportForced")),
      };
    }

    public string Setting => Settings.ForGood(Settings.Import, _good);
    public string TitleLocKey => "BuildingRules.Setting.import";
    public IReadOnlyList<StateOption> Options => _options;

    public string Current => DistrictSettings.Find(_district, _good)?.ImportOption switch {
      ImportOption.Disabled => Off,
      ImportOption.Auto => Auto,
      ImportOption.Forced => Forced,
      _ => null,
    };

    public void Set(string id) {
      var option = id switch {
        Off => ImportOption.Disabled,
        Auto => ImportOption.Auto,
        Forced => ImportOption.Forced,
        _ => (ImportOption?) null,
      };
      if (option.HasValue) {
        DistrictSettings.Find(_district, _good)?.SetImportOption(option.Value);
      }
    }
  }

  /// <summary>
  /// A district's export of one good: it exports what is over this fill rate (0 to 100 %), or not at all (the game's
  /// threshold of 1).
  /// </summary>
  internal sealed class ExportTarget : IStateTarget, INumberTarget {
    public const string None = "none";
    private readonly DistrictDistributionSetting _district;
    private readonly string _good;
    private readonly ILoc _loc;
    private readonly StateOption[] _options;

    public ExportTarget(DistrictDistributionSetting district, string good, ILoc loc) {
      _district = district;
      _good = good;
      _loc = loc;
      _options = new[] { None, "0", "25", "50", "75" }.Select(id => new StateOption(id, Label(id))).ToArray();
    }

    public string Setting => Settings.ForGood(Settings.Export, _good);
    public string TitleLocKey => "BuildingRules.Setting.export";
    public IReadOnlyList<StateOption> Options => _options;

    public string Current => DistrictSettings.Find(_district, _good) is { } setting
        ? setting.ExportThreshold >= 1f ? None : IdOf(setting.ExportThreshold * 100f)
        : null;

    public void Set(string id) {
      var setting = DistrictSettings.Find(_district, _good);
      if (setting == null) {
        return;
      }
      if (id == None) {
        setting.SetExportThreshold(1f);
      } else if (ValueOf(id) is { } percent) {
        setting.SetExportThreshold(Mathf.Clamp(percent, 0f, Max) / 100f);
      }
    }

    public float Min => 0f;
    /// <summary>100 % exports nothing: that is "no export".</summary>
    public float Max => 99f;
    public float Step => 5f;
    public string Unit => "%";
    public string Other => None;
    public float? ValueOf(string id) => id == None ? null : NumberIds.Parse(id);
    public string IdOf(float value) => Mathf.Round(value).ToString("0", CultureInfo.InvariantCulture);

    public string Label(string id) => ValueOf(id) is { } percent
        ? _loc.T("BuildingRules.State.ExportOver", percent.ToString("0", CultureInfo.CurrentCulture))
        : _loc.T("BuildingRules.State.NoExport");
  }

  internal static class DistrictSettings {
    /// <summary>The district's setting for a good, or null (a good it has no setting for, as before it's initialized).</summary>
    public static GoodDistributionSetting Find(DistrictDistributionSetting district, string good) {
      foreach (var setting in district.GoodDistributionSettings) {
        if (setting.GoodId == good) {
          return setting;
        }
      }
      return null;
    }
  }

}
