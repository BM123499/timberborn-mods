using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using BeaverLogic.Core.Blocks;
using HarmonyLib;
using Timberborn.BaseComponentSystem;
using Timberborn.DistributionSystem;
using Timberborn.Explosions;
using Timberborn.FireworkSystem;
using Timberborn.Goods;
using Timberborn.InventorySystem;
using Timberborn.Localization;
using Timberborn.Stockpiles;
using UnityEngine;

namespace BeaverLogic.Logic {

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
          new StateOption(Off, loc.T("BeaverLogic.State.ImportOff")),
          new StateOption(Auto, loc.T("BeaverLogic.State.ImportAuto")),
          new StateOption(Forced, loc.T("BeaverLogic.State.ImportForced")),
      };
    }

    public string Setting => Settings.ForGood(Settings.Import, _good);
    public string TitleLocKey => "BeaverLogic.Setting.import";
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
    public string TitleLocKey => "BeaverLogic.Setting.export";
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
        ? _loc.T("BeaverLogic.State.ExportOver", percent.ToString("0", CultureInfo.CurrentCulture))
        : _loc.T("BeaverLogic.State.NoExport");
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

  /// <summary>
  /// The good a single-good storage accepts (a pile, a tank, a warehouse), or nothing. Haulers empty out the old good,
  /// like a change in the storage's own panel.
  /// </summary>
  internal sealed class StoredGoodTarget : IStateTarget {
    public const string Nothing = "none";
    private readonly SingleGoodAllower _allower;
    private readonly Stockpile _stockpile;
    private readonly ILoc _loc;
    private readonly IGoodService _goods;
    private StateOption[] _options;

    public StoredGoodTarget(SingleGoodAllower allower, Stockpile stockpile, ILoc loc, IGoodService goods) {
      _allower = allower;
      _stockpile = stockpile;
      _loc = loc;
      _goods = goods;
    }

    public string Setting => Settings.StoredGood;
    public string TitleLocKey => "BeaverLogic.Setting.storedgood";

    /// <summary>Built on first use: the storage's inventory is made after it awakes.</summary>
    public IReadOnlyList<StateOption> Options {
      get {
        if (_options == null && _stockpile.Inventory != null) {
          _options = new[] { new StateOption(Nothing, _loc.T("BeaverLogic.State.NothingStored")) }
              .Concat(Goods().Select(g => new StateOption(g, _goods.GetGoodOrNull(g)?.PluralDisplayName.Value ?? g)))
              .ToArray();
        }
        return _options ?? Array.Empty<StateOption>();
      }
    }

    private IEnumerable<string> Goods() => _stockpile.Inventory.AllowedGoods.Select(g => g.StorableGood.GoodId);

    public string Current => _allower.AllowedGood ?? Nothing;

    public void Set(string id) {
      if (id == Nothing) {
        _allower.Disallow();
      } else if (_stockpile.Inventory != null && Goods().Contains(id)) {
        _allower.Allow(id);
      }
    }
  }

  /// <summary>The firework a launcher fires.</summary>
  internal sealed class FireworkTarget : IStateTarget {
    private readonly FireworkLauncher _launcher;
    private readonly FireworkSpecService _specs;
    private StateOption[] _options;

    public FireworkTarget(FireworkLauncher launcher, FireworkSpecService specs) {
      _launcher = launcher;
      _specs = specs;
    }

    public string Setting => Settings.Firework;
    public string TitleLocKey => "BeaverLogic.Setting.firework";

    public IReadOnlyList<StateOption> Options => _options ??= _specs.GetFireworkIds()
        .Select(id => new StateOption(id, _specs.GetFireworkSpec(id).DisplayName.Value))
        .ToArray();

    public string Current => _launcher.FireworkId;

    public void Set(string id) {
      if (_specs.HasSpec(id)) {
        _launcher.SetFireworkId(id);
      }
    }
  }

  /// <summary>How a launcher fires on its wired signal: once each time it turns on, or continuously while on.</summary>
  internal sealed class FireworkModeTarget : IStateTarget {
    public const string Once = "once";
    public const string Continuous = "continuous";
    private readonly FireworkLauncher _launcher;
    private readonly StateOption[] _options;

    public FireworkModeTarget(FireworkLauncher launcher, ILoc loc) {
      _launcher = launcher;
      _options = new[] {
          new StateOption(Once, loc.T("BeaverLogic.State.FireOnce")),
          new StateOption(Continuous, loc.T("BeaverLogic.State.FireContinuous")),
      };
    }

    public string Setting => Settings.FireworkMode;
    public string TitleLocKey => "BeaverLogic.Setting.fireworkmode";
    public IReadOnlyList<StateOption> Options => _options;
    public string Current => _launcher.IsContinuous ? Continuous : Once;
    public void Set(string id) => _launcher.SetContinuous(id == Continuous);
  }

  /// <summary>A whole-number setting (a firework's heading, pitch or distance, an unstable core's radius).</summary>
  internal sealed class WholeNumberTarget : IStateTarget, INumberTarget {
    private readonly Func<int> _get;
    private readonly Action<int> _set;
    private readonly string _labelKey;
    private readonly ILoc _loc;
    private readonly StateOption[] _options;

    public WholeNumberTarget(string setting, int min, int max, int step, string unit, string labelKey, Func<int> get,
                             Action<int> set, ILoc loc, params int[] presets) {
      Setting = setting;
      Min = min;
      Max = max;
      Step = step;
      Unit = unit;
      _labelKey = labelKey;
      _get = get;
      _set = set;
      _loc = loc;
      _options = presets.Select(p => IdOf(p)).Select(id => new StateOption(id, Label(id))).ToArray();
    }

    public string Setting { get; }
    public string TitleLocKey => "BeaverLogic.Setting." + Setting;
    public IReadOnlyList<StateOption> Options => _options;
    public string Current => IdOf(_get());

    public void Set(string id) {
      if (ValueOf(id) is { } value) {
        _set(Mathf.Clamp(Mathf.RoundToInt(value), (int) Min, (int) Max));
      }
    }

    public float Min { get; }
    public float Max { get; }
    public float Step { get; }
    public string Unit { get; }
    public string Other => null;
    public float? ValueOf(string id) => NumberIds.Parse(id);
    public string IdOf(float value) => Mathf.RoundToInt(value).ToString(CultureInfo.InvariantCulture);

    public string Label(string id) =>
        ValueOf(id) is { } v ? _loc.T(_labelKey, Mathf.RoundToInt(v).ToString(CultureInfo.CurrentCulture)) : id;
  }

  /// <summary>Dynamite: wait (disarmed), or detonate (as the game's detonator does).</summary>
  internal sealed class DynamiteTarget : IStateTarget {
    public const string Wait = "wait";
    public const string Detonate = "detonate";
    private readonly Dynamite _dynamite;
    private readonly StateOption[] _options;

    public DynamiteTarget(Dynamite dynamite, ILoc loc) {
      _dynamite = dynamite;
      _options = DetonateOptions.Of(loc);
    }

    public string Setting => Settings.Detonate;
    public string TitleLocKey => "BeaverLogic.Setting.detonate";
    public IReadOnlyList<StateOption> Options => _options;
    public string Current => _dynamite.IsTriggered ? Detonate : Wait;

    public void Set(string id) {
      if (id == Detonate) {
        _dynamite.Trigger();
      } else if (id == Wait && _dynamite.IsTriggered) {
        _dynamite.Disarm();
      }
    }
  }

  /// <summary>
  /// A detonator: wait, or detonate the dynamite under it. It runs the game's own arm / disarm (its light, the goods it
  /// keeps), which are private: the detonator's class is internal.
  /// </summary>
  internal sealed class DetonatorTarget : IStateTarget {
    private readonly object _detonator;
    private readonly System.Reflection.FieldInfo _armed;
    private readonly System.Reflection.MethodInfo _arm;
    private readonly System.Reflection.MethodInfo _disarm;
    private readonly StateOption[] _options;

    private DetonatorTarget(object detonator, ILoc loc) {
      _detonator = detonator;
      var type = detonator.GetType();
      _armed = AccessTools.Field(type, "_isArmed");
      _arm = AccessTools.Method(type, "Arm");
      _disarm = AccessTools.Method(type, "Disarm");
      _options = DetonateOptions.Of(loc);
    }

    /// <summary>Null for anything that isn't a detonator, or if a game update renames its parts.</summary>
    public static DetonatorTarget Of(BaseComponent building, ILoc loc) {
      var detonator = building.AllComponents.FirstOrDefault(c => c.GetType().Name == "Detonator");
      if (detonator == null) {
        return null;
      }
      var target = new DetonatorTarget(detonator, loc);
      if (target._armed == null || target._arm == null || target._disarm == null) {
        Debug.LogWarning("[BeaverLogic] The detonator's arming was not found: no detonation action on it.");
        return null;
      }
      return target;
    }

    public string Setting => Settings.Detonate;
    public string TitleLocKey => "BeaverLogic.Setting.detonate";
    public IReadOnlyList<StateOption> Options => _options;
    public string Current => (bool) _armed.GetValue(_detonator) ? DynamiteTarget.Detonate : DynamiteTarget.Wait;

    public void Set(string id) {
      if (id != Current) {
        (id == DynamiteTarget.Detonate ? _arm : _disarm).Invoke(_detonator, null);
      }
    }
  }

  /// <summary>While the rules decide a detonator's detonation, its wire doesn't.</summary>
  [HarmonyPatch]
  internal static class DetonatorWirePatch {
    private static System.Reflection.MethodBase TargetMethod() =>
        AccessTools.Method(AccessTools.TypeByName("Timberborn.AutomationBuildings.Detonator"), "Evaluate");

    private static bool Prefix(BaseComponent __instance) =>
        !(__instance.GetComponent<LogicBuilding>() is { } logic && logic.LogicControls
          && logic.Rules.UsedSettings().Contains(Settings.Detonate));
  }

  /// <summary>An unstable core: wait, or detonate now (it can't be disarmed).</summary>
  internal sealed class CoreDetonateTarget : IStateTarget {
    private readonly UnstableCore _core;
    private readonly StateOption[] _options;
    private bool _detonated;

    public CoreDetonateTarget(UnstableCore core, ILoc loc) {
      _core = core;
      _options = DetonateOptions.Of(loc);
    }

    public string Setting => Settings.Detonate;
    public string TitleLocKey => "BeaverLogic.Setting.detonate";
    public IReadOnlyList<StateOption> Options => _options;
    public string Current => _detonated ? DynamiteTarget.Detonate : DynamiteTarget.Wait;

    public void Set(string id) {
      if (id == DynamiteTarget.Detonate && !_detonated) {
        _detonated = true;
        _core.Activate();
      }
    }
  }

  internal static class DetonateOptions {
    public static StateOption[] Of(ILoc loc) => new[] {
        new StateOption(DynamiteTarget.Wait, loc.T("BeaverLogic.State.Wait")),
        new StateOption(DynamiteTarget.Detonate, loc.T("BeaverLogic.State.Detonate")),
    };
  }
}
