using System.Collections.Generic;
using System.Linq;
using BuildingRules.Core.Blocks;
using HarmonyLib;
using Timberborn.BaseComponentSystem;
using Timberborn.Explosions;
using Timberborn.FireworkSystem;
using Timberborn.Localization;
using UnityEngine;

namespace BuildingRules.Logic {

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
    public string TitleLocKey => "BuildingRules.Setting.detonate";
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
        Debug.LogWarning("[BuildingRules] The detonator's arming was not found: no detonation action on it.");
        return null;
      }
      return target;
    }

    public string Setting => Settings.Detonate;
    public string TitleLocKey => "BuildingRules.Setting.detonate";
    public IReadOnlyList<StateOption> Options => _options;
    public string Current => (bool) _armed.GetValue(_detonator) ? DynamiteTarget.Detonate : DynamiteTarget.Wait;

    public void Set(string id) {
      if (id != Current) {
        (id == DynamiteTarget.Detonate ? _arm : _disarm).Invoke(_detonator, null);
      }
    }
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
    public string TitleLocKey => "BuildingRules.Setting.detonate";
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
        new StateOption(DynamiteTarget.Wait, loc.T("BuildingRules.State.Wait")),
        new StateOption(DynamiteTarget.Detonate, loc.T("BuildingRules.State.Detonate")),
    };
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
    public string TitleLocKey => "BuildingRules.Setting.firework";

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
          new StateOption(Once, loc.T("BuildingRules.State.FireOnce")),
          new StateOption(Continuous, loc.T("BuildingRules.State.FireContinuous")),
      };
    }

    public string Setting => Settings.FireworkMode;
    public string TitleLocKey => "BuildingRules.Setting.fireworkmode";
    public IReadOnlyList<StateOption> Options => _options;
    public string Current => _launcher.IsContinuous ? Continuous : Once;
    public void Set(string id) => _launcher.SetContinuous(id == Continuous);
  }

}
