using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using BuildingRules.Core.Blocks;
using Timberborn.AutomationBuildings;
using Timberborn.Localization;
using Timberborn.WaterBuildings;
using Timberborn.WaterSourceSystem;
using UnityEngine;

namespace BuildingRules.Logic {

  internal sealed class GateTarget : IAutomaticTarget {
    public const string Open = "open";
    public const string Closed = "closed";
    private readonly Gate _gate;
    private readonly StateOption[] _options;

    private readonly Func<string> _ruled;

    public GateTarget(Gate gate, ILoc loc, Func<string> ruled) {
      _ruled = ruled;
      _gate = gate;
      _options = new[] {
          new StateOption(Open, loc.T("BuildingRules.State.Open")),
          new StateOption(Closed, loc.T("BuildingRules.State.Closed")),
      };
    }

    public string Setting => Settings.Gate;
    public string TitleLocKey => "BuildingRules.Root.Gate";
    public IReadOnlyList<StateOption> Options => _options;
    public bool Automatic => _gate.AutomatedMode;
    public string Current => _gate.OpenMode ? Open : _gate.ClosedMode ? Closed : _ruled();

    /// <summary>The caller has recorded the state: the game reads it back through the patch.</summary>
    public void Set(string id) {
      if (Automatic) {
        _gate.Evaluate();
      } else {
        _gate.Automate();
      }
    }

    public void Release(string state) {
      if (state == Open) {
        _gate.Open();
      } else {
        _gate.Close();
      }
    }
  }

  internal sealed class FloodgateTarget : IStateTarget, INumberTarget {
    /// <summary>Presets for the pickers (any height can be typed).</summary>
    public const float PresetStep = 0.5f;
    private readonly Floodgate _floodgate;
    private readonly ILoc _loc;
    private readonly StateOption[] _options;

    public FloodgateTarget(Floodgate floodgate, ILoc loc) {
      _floodgate = floodgate;
      _loc = loc;
      var steps = Mathf.RoundToInt(floodgate.MaxHeight / PresetStep);
      _options = Enumerable.Range(0, steps + 1)
          .Select(i => IdOf(i * PresetStep))
          .Select(id => new StateOption(id, Label(id)))
          .ToArray();
    }

    public string Setting => Settings.Floodgate;
    public string TitleLocKey => "BuildingRules.Root.Floodgate";
    public IReadOnlyList<StateOption> Options => _options;
    private LastId<float> _last;
    public string Current => _floodgate.Height is var v && _last.Has(v, out var id) ? id : _last.Keep(v, IdOf(v));

    public void Set(string id) {
      if (ValueOf(id) is { } height) {
        // Not SetHeightAndSynchronize, which would overwrite neighbours with rules: see FloodgateRow.
        _floodgate.SetHeight(Mathf.Clamp(height, 0f, Max));
      }
    }

    public float Min => 0f;
    public float Max => _floodgate.MaxHeight;
    /// <summary>The game's own step in the floodgate panel.</summary>
    public float Step => 0.05f;
    public string Unit => "m";
    public string Other => null;
    public float? ValueOf(string id) => NumberIds.Parse(id);

    /// <summary>"1.5", "1.55": the old ids ("0.0") stay the same.</summary>
    public string IdOf(float value) => NumberIds.Round(value).ToString("0.0#", CultureInfo.InvariantCulture);

    public string Label(string id) =>
        ValueOf(id) is { } h ? _loc.T("BuildingRules.State.Height", h.ToString("0.0#", CultureInfo.CurrentCulture)) : id;
  }

  /// <summary>
  /// A fill valve's target: no limit, or a depth over the floor of its output (the game's manual setting; a wired
  /// signal with the game's automation settings still overrides it).
  /// </summary>
  internal sealed class FillValveTarget : IStateTarget, INumberTarget {
    public const string NoLimit = "none";
    /// <summary>Presets for the pickers (any depth can be typed).</summary>
    public const float PresetStep = 0.25f;
    private readonly FillValve _valve;
    private readonly ILoc _loc;
    private StateOption[] _options = Array.Empty<StateOption>();
    private int _optionsFor = -1;

    public FillValveTarget(FillValve valve, ILoc loc) {
      _valve = valve;
      _loc = loc;
    }

    public string Setting => Settings.FillValve;
    public string TitleLocKey => "BuildingRules.Setting.fillvalve";

    /// <summary>The depths reachable from the output's floor (which the water map gives once the game runs).</summary>
    public IReadOnlyList<StateOption> Options {
      get {
        var range = _valve.MaxTargetHeight - _valve.MinTargetHeight;
        if (range != _optionsFor) {
          _optionsFor = range;
          var steps = Mathf.RoundToInt(Mathf.Max(0, range) / PresetStep);
          _options = new[] { new StateOption(NoLimit, Label(NoLimit)) }
              .Concat(Enumerable.Range(0, steps + 1).Select(i => IdOf(i * PresetStep)).Select(id => new StateOption(id, Label(id))))
              .ToArray();
        }
        return _options;
      }
    }

    private LastId<float> _last;
    public string Current => !(_valve.TargetHeightEnabled) ? NoLimit
        : _valve.TargetDepth is var v && _last.Has(v, out var id) ? id : _last.Keep(v, IdOf(v));

    public void Set(string id) {
      if (id == NoLimit) {
        _valve.SetTargetHeightEnabled(false);
      } else if (ValueOf(id) is { } depth) {
        // Not ...AndSynchronize: synchronized neighbours have logic of their own.
        _valve.SetTargetHeightEnabled(true);
        _valve.SetTargetHeight(_valve.MinTargetHeight + Mathf.Clamp(depth, 0f, Max));
      }
    }

    public float Min => 0f;
    public float Max => Mathf.Max(0, _valve.MaxTargetHeight - _valve.MinTargetHeight);
    /// <summary>The game's own step in the fill valve panel.</summary>
    public float Step => 0.05f;
    public string Unit => "m";
    public string Other => NoLimit;
    public float? ValueOf(string id) => id == NoLimit ? null : NumberIds.Parse(id);
    public string IdOf(float depth) => NumberIds.Round(depth).ToString("0.00", CultureInfo.InvariantCulture);

    public string Label(string id) => ValueOf(id) is { } d
        ? _loc.T("BuildingRules.State.FillTo", d.ToString("0.00", CultureInfo.CurrentCulture))
        : _loc.T("BuildingRules.State.NoLimit");
  }

  /// <summary>A throttling valve's outflow limit: none, or a limit (0 closes it).</summary>
  internal sealed class ValveTarget : IStateTarget, INumberTarget {
    public const string NoLimit = "none";
    private readonly ThrottlingValve _valve;
    private readonly ILoc _loc;
    private StateOption[] _options;

    public ValveTarget(ThrottlingValve valve, ILoc loc) {
      _valve = valve;
      _loc = loc;
    }

    public string Setting => Settings.Valve;
    public string TitleLocKey => "BuildingRules.Setting.valve";

    /// <summary>Presets for the pickers, built on first use (the valve reads its spec in its own Awake).</summary>
    public IReadOnlyList<StateOption> Options {
      get {
        if (_options == null) {
          var steps = Mathf.RoundToInt(_valve.MaxOutflowLimit / Step);
          _options = new[] { new StateOption(NoLimit, Label(NoLimit)) }
              .Concat(Enumerable.Range(0, steps + 1).Select(i => IdOf(i * Step)).Select(id => new StateOption(id, Label(id))))
              .ToArray();
        }
        return _options;
      }
    }

    private LastId<float> _last;
    public string Current => !(_valve.OutflowLimitEnabled) ? NoLimit
        : _valve.OutflowLimit is var v && _last.Has(v, out var id) ? id : _last.Keep(v, IdOf(v));

    public void Set(string id) {
      if (id == NoLimit) {
        _valve.SetOutflowLimitEnabled(false);
      } else if (ValueOf(id) is { } limit) {
        _valve.SetOutflowLimitEnabled(true);
        _valve.SetOutflowLimit(Mathf.Clamp(limit, 0f, Max));
      }
    }

    public float Min => 0f;
    public float Max => _valve.MaxOutflowLimit;
    /// <summary>The game's step (0.01) is too fine for − / +: at least 0.1 (any value can be typed).</summary>
    public float Step => Mathf.Max(_valve.OutflowLimitStep, 0.1f);
    public string Unit => "m³/s";
    public string Other => NoLimit;
    public float? ValueOf(string id) => id == NoLimit ? null : NumberIds.Parse(id);
    public string IdOf(float limit) => NumberIds.Round(limit).ToString("0.00", CultureInfo.InvariantCulture);

    public string Label(string id) => ValueOf(id) switch {
      null => _loc.T("BuildingRules.State.NoLimit"),
      <= 0f => _loc.T("BuildingRules.State.ValveClosed"),
      { } f => _loc.T("BuildingRules.State.FlowLimit", f.ToString("0.00", CultureInfo.CurrentCulture)),
    };
  }

  /// <summary>What a mechanical pump moves: water and badwater, water only, or badwater only (the game's toggle).</summary>
  internal sealed class PumpFluidTarget : IStateTarget {
    public const string Both = "both";
    public const string Water = "water";
    public const string Badwater = "badwater";
    private readonly WaterMover _mover;
    private readonly StateOption[] _options;

    public PumpFluidTarget(WaterMover mover, ILoc loc) {
      _mover = mover;
      _options = new[] {
          new StateOption(Both, loc.T("BuildingRules.State.FluidBoth")),
          new StateOption(Water, loc.T("BuildingRules.State.FluidWater")),
          new StateOption(Badwater, loc.T("BuildingRules.State.FluidBadwater")),
      };
    }

    public string Setting => Settings.PumpFluid;
    public string TitleLocKey => "BuildingRules.Setting.pumpfluid";
    public IReadOnlyList<StateOption> Options => _options;

    public string Current => (_mover.CleanWaterMovement, _mover.ContaminatedWaterMovement) switch {
        (true, true) => Both,
        (true, false) => Water,
        (false, true) => Badwater,
        _ => null,
    };

    public void Set(string id) {
      switch (id) {
        case Both:
          _mover.CleanWaterMovement = true;
          _mover.ContaminatedWaterMovement = true;
          break;
        case Water:
          _mover.CleanWaterMovement = true;
          _mover.ContaminatedWaterMovement = false;
          break;
        case Badwater:
          _mover.CleanWaterMovement = false;
          _mover.ContaminatedWaterMovement = true;
          break;
      }
    }
  }

  /// <summary>A mechanical pump's flow rate, from 0 to its maximum (it uses power in proportion).</summary>
  internal sealed class PumpFlowTarget : IStateTarget, INumberTarget {
    private readonly WaterMover _mover;
    private readonly ILoc _loc;
    private StateOption[] _options;

    public PumpFlowTarget(WaterMover mover, ILoc loc) {
      _mover = mover;
      _loc = loc;
    }

    public string Setting => Settings.PumpFlow;
    public string TitleLocKey => "BuildingRules.Setting.pumpflow";

    /// <summary>0, a quarter … the maximum, built on first use (the pump reads its spec in its own Awake).</summary>
    public IReadOnlyList<StateOption> Options =>
        _options ??= Enumerable.Range(0, 5).Select(i => IdOf(Max * i / 4f)).Distinct()
            .Select(id => new StateOption(id, Label(id))).ToArray();

    private LastId<float> _last;
    public string Current => _mover.FlowRate is var v && _last.Has(v, out var id) ? id : _last.Keep(v, IdOf(v));

    public void Set(string id) {
      if (ValueOf(id) is { } rate) {
        _mover.SetFlowRate(Mathf.Clamp(rate, 0f, Max));
      }
    }

    public float Min => 0f;
    public float Max => _mover.MaxFlowRate;
    /// <summary>The game's slider steps 0.01; − / + step 0.05 (any value can be typed).</summary>
    public float Step => 0.05f;
    public string Unit => "m³/s";
    public string Other => null;
    public float? ValueOf(string id) => NumberIds.Parse(id);
    public string IdOf(float rate) => NumberIds.Round(rate).ToString("0.00", CultureInfo.InvariantCulture);

    public string Label(string id) => ValueOf(id) is { } f
        ? _loc.T("BuildingRules.State.FlowLimit", f.ToString("0.00", CultureInfo.CurrentCulture))
        : id;
  }

  /// <summary>How deep a pump's pipe goes: no limit (as deep as it reaches), or a limit in whole metres.</summary>
  internal sealed class PumpDepthTarget : IStateTarget, INumberTarget {
    public const string NoLimit = "none";
    private readonly WaterInputPipeCoordinates _pipe;
    private readonly WaterInputPipeSpec _spec;
    private readonly ILoc _loc;
    private StateOption[] _options;

    public PumpDepthTarget(WaterInputPipeCoordinates pipe, WaterInputPipeSpec spec, ILoc loc) {
      _pipe = pipe;
      _spec = spec;
      _loc = loc;
    }

    public string Setting => Settings.PumpDepth;
    public string TitleLocKey => "BuildingRules.Setting.pumpdepth";

    public IReadOnlyList<StateOption> Options =>
        _options ??= new[] { new StateOption(NoLimit, Label(NoLimit)) }
            .Concat(Enumerable.Range(0, _spec.MaxDepth + 1).Select(d => IdOf(d)).Select(id => new StateOption(id, Label(id))))
            .ToArray();

    private LastId<int> _last;
    public string Current => !(_pipe.UseDepthLimit) ? NoLimit
        : _pipe.DepthLimit is var v && _last.Has(v, out var id) ? id : _last.Keep(v, IdOf(v));

    public void Set(string id) {
      if (id == NoLimit) {
        _pipe.DisableDepthLimit();
      } else if (ValueOf(id) is { } depth) {
        _pipe.SetDepthLimit(Mathf.Clamp(Mathf.RoundToInt(depth), 0, _spec.MaxDepth));
      }
    }

    public float Min => 0f;
    public float Max => _spec.MaxDepth;
    public float Step => 1f;
    public string Unit => "m";
    public string Other => NoLimit;
    public float? ValueOf(string id) => id == NoLimit ? null : NumberIds.Parse(id);
    public string IdOf(float depth) => Mathf.RoundToInt(depth).ToString(CultureInfo.InvariantCulture);

    public string Label(string id) => ValueOf(id) is { } d
        ? _loc.T("BuildingRules.State.DepthLimit", Mathf.RoundToInt(d).ToString(CultureInfo.CurrentCulture))
        : _loc.T("BuildingRules.State.NoLimit");
  }

  /// <summary>
  /// A water source regulator (built on a water or badwater source): open or closed. Its third mode, "Automated"
  /// (open while its wired signal is On), is the game's: a rule takes it out of that mode, as with the gate.
  /// </summary>
  internal sealed class RegulatorTarget : IAutomaticTarget {
    public const string Open = "open";
    public const string Closed = "closed";
    private readonly WaterSourceRegulator _regulator;
    private readonly StateOption[] _options;

    private readonly Func<string> _ruled;

    public RegulatorTarget(WaterSourceRegulator regulator, ILoc loc, Func<string> ruled) {
      _ruled = ruled;
      _regulator = regulator;
      _options = new[] {
          new StateOption(Open, loc.T("BuildingRules.State.Open")),
          new StateOption(Closed, loc.T("BuildingRules.State.Closed")),
      };
    }

    public string Setting => Settings.Regulator;
    public string TitleLocKey => "BuildingRules.Setting." + Settings.Regulator;
    public IReadOnlyList<StateOption> Options => _options;
    public bool Automatic => _regulator.AutomatedMode;
    public string Current => _regulator.OpenMode ? Open : _regulator.ClosedMode ? Closed : _ruled();

    public void Set(string id) {
      if (Automatic) {
        _regulator.Evaluate();
      } else {
        _regulator.Automate();
      }
    }

    public void Release(string state) {
      if (state == Open) {
        _regulator.Open();
      } else {
        _regulator.Close();
      }
    }
  }

  /// <summary>
  /// A water source's strength (the game lets players set it only in dev mode or the map editor): any value from 0 to
  /// the source's maximum (the game's maximum per tile × its tiles), kept to two decimals.
  /// </summary>
  internal sealed class WaterStrengthTarget : IStateTarget, INumberTarget {
    private readonly WaterSource _source;
    private readonly WaterStrengthService _strengths;
    private readonly ILoc _loc;
    private StateOption[] _options;
    private float _optionsMax = -1f;

    public WaterStrengthTarget(WaterSource source, WaterStrengthService strengths, ILoc loc) {
      _source = source;
      _strengths = strengths;
      _loc = loc;
    }

    public string Setting => Settings.WaterStrength;
    public string TitleLocKey => "BuildingRules.Setting." + Settings.WaterStrength;

    /// <summary>
    /// Presets in the range maps use (the maps' sources are 0.5, 1, 1.2 or 1.5): the game's limit (8 per tile) is far above them,
    /// so it only bounds typed values.
    /// </summary>
    private static readonly float[] Presets = { 0f, 0.5f, 1f, 1.5f, 2f };

    public IReadOnlyList<StateOption> Options {
      get {
        if (!Mathf.Approximately(_optionsMax, Max)) {
          _optionsMax = Max;
          _options = Presets.Select(p => IdOf(Mathf.Min(p, Max))).Distinct()
              .Select(id => new StateOption(id, Label(id))).ToArray();
        }
        return _options;
      }
    }

    private LastId<float> _last;
    public string Current => _source.SpecifiedStrength is var v && _last.Has(v, out var id) ? id : _last.Keep(v, IdOf(v));

    public void Set(string id) {
      if (ValueOf(id) is { } strength) {
        _source.SetSpecifiedStrength(Mathf.Clamp(strength, 0f, Max));
      }
    }

    public float Min => 0f;

    /// <summary>The game's own limit (<c>WaterSource.LimitStrength</c>); the tiles are known once it is placed.</summary>
    public float Max => _strengths.MaxWaterSourceStrength * Math.Max(1, _source.Coordinates.IsDefault ? 1 : _source.Coordinates.Length);

    public float Step => 0.05f;
    public string Unit => "";
    public string Other => null;
    public float? ValueOf(string id) => NumberIds.Parse(id);
    public string IdOf(float value) => NumberIds.Round(value).ToString("0.0#", CultureInfo.InvariantCulture);

    public string Label(string id) =>
        ValueOf(id) is { } v ? _loc.T("BuildingRules.State.Strength", v.ToString("0.0#", CultureInfo.CurrentCulture)) : id;
  }

  /// <summary>
  /// A stream gauge's "Reset" button: reset while a rule says so (the greatest depth then follows the depth). It
  /// always reads "keep", so it is never taken as changed by hand.
  /// </summary>
  internal sealed class DepthResetTarget : IStateTarget {
    public const string Keep = "keep";
    public const string Reset = "reset";
    private readonly StreamGauge _gauge;

    public DepthResetTarget(StreamGauge gauge, ILoc loc) {
      _gauge = gauge;
      Options = new[] { new StateOption(Keep, loc.T("BuildingRules.State.KeepDepth")),
          new StateOption(Reset, loc.T("BuildingRules.State.ResetDepth")) };
    }

    public string Setting => Settings.ResetDepth;
    public string TitleLocKey => "BuildingRules.Setting." + Settings.ResetDepth;
    public IReadOnlyList<StateOption> Options { get; }
    public string Current => Keep;

    public void Set(string state) {
      if (state == Reset) _gauge.ResetHighestWaterLevel();
    }
  }

}
