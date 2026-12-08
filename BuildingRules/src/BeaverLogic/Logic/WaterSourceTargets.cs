using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using BeaverLogic.Core.Blocks;
using Timberborn.Fields;
using Timberborn.Localization;
using Timberborn.WaterSourceSystem;
using Timberborn.WorkSystem;
using UnityEngine;

namespace BeaverLogic.Logic {

  /// <summary>
  /// A water source regulator (built on a water or badwater source): open or closed. Its third mode, "Automated"
  /// (open while its wired signal is On), is the game's: a rule takes it out of that mode, as with the gate.
  /// </summary>
  internal sealed class RegulatorTarget : IStateTarget {
    public const string Open = "open";
    public const string Closed = "closed";
    private readonly WaterSourceRegulator _regulator;
    private readonly StateOption[] _options;

    public RegulatorTarget(WaterSourceRegulator regulator, ILoc loc) {
      _regulator = regulator;
      _options = new[] {
          new StateOption(Open, loc.T("BeaverLogic.State.Open")),
          new StateOption(Closed, loc.T("BeaverLogic.State.Closed")),
      };
    }

    public string Setting => Settings.Regulator;
    public string TitleLocKey => "BeaverLogic.Setting." + Settings.Regulator;
    public IReadOnlyList<StateOption> Options => _options;
    public string Current => _regulator.OpenMode ? Open : _regulator.ClosedMode ? Closed : null;

    public void Set(string id) {
      if (id == Open) {
        _regulator.Open();
      } else if (id == Closed) {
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
    public string TitleLocKey => "BeaverLogic.Setting." + Settings.WaterStrength;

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

    public string Current => IdOf(_source.SpecifiedStrength);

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
        ValueOf(id) is { } v ? _loc.T("BeaverLogic.State.Strength", v.ToString("0.0#", CultureInfo.CurrentCulture)) : id;
  }

  /// <summary>A farmhouse's work: planting first or harvesting first (the game's toggle in its panel).</summary>
  internal sealed class FarmWorkTarget : IStateTarget {
    public const string Planting = "planting";
    public const string Harvesting = "harvesting";
    private readonly FarmHouse _farmHouse;
    private readonly StateOption[] _options;

    public FarmWorkTarget(FarmHouse farmHouse, ILoc loc) {
      _farmHouse = farmHouse;
      _options = new[] {
          new StateOption(Planting, loc.T("BeaverLogic.State.PlantingFirst")),
          new StateOption(Harvesting, loc.T("BeaverLogic.State.HarvestingFirst")),
      };
    }

    public string Setting => Settings.FarmWork;
    public string TitleLocKey => "BeaverLogic.Setting." + Settings.FarmWork;
    public IReadOnlyList<StateOption> Options => _options;
    public string Current => _farmHouse.PlantingPrioritized ? Planting : Harvesting;

    public void Set(string id) {
      if (id == Planting) {
        _farmHouse.PrioritizePlanting();
      } else if (id == Harvesting) {
        _farmHouse.UnprioritizePlanting();
      }
    }
  }

  /// <summary>
  /// A district centre's default worker type: who works in the workplaces built in the district from now on
  /// (beavers or bots; the game's toggle in the district centre's panel, shown once a bot was made).
  /// </summary>
  internal sealed class DistrictWorkerTypeTarget : IStateTarget {
    private readonly DistrictDefaultWorkerType _workerType;
    private readonly StateOption[] _options;

    public DistrictWorkerTypeTarget(DistrictDefaultWorkerType workerType, ILoc loc) {
      _workerType = workerType;
      _options = new[] {
          new StateOption(WorkerTypeTarget.Beaver, loc.T("BeaverLogic.State.Beavers")),
          new StateOption(WorkerTypeTarget.Bot, loc.T("BeaverLogic.State.Bots")),
      };
    }

    public string Setting => Settings.DistrictWorkerType;
    public string TitleLocKey => "BeaverLogic.Setting." + Settings.DistrictWorkerType;
    public IReadOnlyList<StateOption> Options => _options;
    public string Current => _workerType.WorkerType;

    public void Set(string id) {
      if (id == WorkerTypeTarget.Beaver || id == WorkerTypeTarget.Bot) {
        _workerType.SetWorkerType(id);
      }
    }
  }
}
