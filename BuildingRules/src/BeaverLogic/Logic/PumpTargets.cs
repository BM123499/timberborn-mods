using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using BeaverLogic.Core.Blocks;
using Timberborn.Localization;
using Timberborn.WaterBuildings;
using UnityEngine;

namespace BeaverLogic.Logic {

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
          new StateOption(Both, loc.T("BeaverLogic.State.FluidBoth")),
          new StateOption(Water, loc.T("BeaverLogic.State.FluidWater")),
          new StateOption(Badwater, loc.T("BeaverLogic.State.FluidBadwater")),
      };
    }

    public string Setting => Settings.PumpFluid;
    public string TitleLocKey => "BeaverLogic.Setting.pumpfluid";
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
    public string TitleLocKey => "BeaverLogic.Setting.pumpflow";

    /// <summary>0, a quarter … the maximum, built on first use (the pump reads its spec in its own Awake).</summary>
    public IReadOnlyList<StateOption> Options =>
        _options ??= Enumerable.Range(0, 5).Select(i => IdOf(Max * i / 4f)).Distinct()
            .Select(id => new StateOption(id, Label(id))).ToArray();

    public string Current => IdOf(_mover.FlowRate);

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
        ? _loc.T("BeaverLogic.State.FlowLimit", f.ToString("0.00", CultureInfo.CurrentCulture))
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
    public string TitleLocKey => "BeaverLogic.Setting.pumpdepth";

    public IReadOnlyList<StateOption> Options =>
        _options ??= new[] { new StateOption(NoLimit, Label(NoLimit)) }
            .Concat(Enumerable.Range(0, _spec.MaxDepth + 1).Select(d => IdOf(d)).Select(id => new StateOption(id, Label(id))))
            .ToArray();

    public string Current => _pipe.UseDepthLimit ? IdOf(_pipe.DepthLimit) : NoLimit;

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
        ? _loc.T("BeaverLogic.State.DepthLimit", Mathf.RoundToInt(d).ToString(CultureInfo.CurrentCulture))
        : _loc.T("BeaverLogic.State.NoLimit");
  }
}
