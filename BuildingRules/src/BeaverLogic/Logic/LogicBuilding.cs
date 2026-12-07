using System;
using System.Collections.Generic;
using BeaverLogic.Core.Blocks;
using Timberborn.Automation;
using Timberborn.AutomationBuildings;
using Timberborn.BaseComponentSystem;
using Timberborn.BlockingSystem;
using Timberborn.BlockSystem;
using Timberborn.Buildings;
using Timberborn.DuplicationSystem;
using Timberborn.Emptying;
using Timberborn.EntityNaming;
using Timberborn.EntitySystem;
using Timberborn.GameDistricts;
using Timberborn.Localization;
using Timberborn.Persistence;
using Timberborn.StatusSystem;
using Timberborn.WaterBuildings;
using Timberborn.Workshops;
using Timberborn.WorldPersistence;
using UnityEngine;

namespace BeaverLogic.Logic {

  /// <summary>
  /// A building's program. On/off: blocks the building (a blocker of its own, next to the player's pause and the
  /// game's automation, so any of them stops it). Several states: sets the gate, floodgate height or recipe; when
  /// the player changes it by hand the program turns itself off, so we never fight the player.
  /// </summary>
  public class LogicBuilding : BaseComponent, IAwakableComponent, IInitializableEntity, IFinishedStateListener,
                               IDeletableEntity, IPersistentEntity, IDuplicable<LogicBuilding> {

    /// <summary>The "paused" state of a workshop's recipe program.</summary>
    public const string PausedState = "paused";

    private static readonly ComponentKey Key = new("BeaverLogic.Program");
    private static readonly PropertyKey<string> ProgramKey = new("Program");
    private static readonly PropertyKey<bool> EnabledKey = new("Enabled");
    private static readonly PropertyKey<string> LastSetKey = new("LastSet");

    private readonly ILoc _loc;
    private readonly ReadingServices _services;
    private readonly LogicService _logicService;

    private BlockObject _blockObject;
    private BlockableObject _blockableObject;
    private PausableBuilding _pausableBuilding;
    private bool _hasFinishedPausable;
    private AutoEmptiableBlockerToggle _emptiableToggle;
    private StatusToggle _pausedStatus;
    private bool _blocking;
    private string _lastSet;

    public BlockProgram Program { get; private set; } = BlockProgram.WorksWhen(null);
    public bool LogicOn { get; private set; }
    public BuildingReadings Readings { get; private set; }
    public IStateTarget StateTarget { get; private set; }

    /// <summary>The last evaluation (null before the first, or while off).</summary>
    public Evaluation Last { get; private set; }

    /// <summary>Set when the program turned itself off because the player changed the state by hand.</summary>
    public bool StoppedByPlayer { get; private set; }

    public bool IsFinished => _blockObject && _blockObject.IsFinished;

    /// <summary>Raised after an edit, an enable/disable or a load (not after each evaluation).</summary>
    public event EventHandler ProgramChanged;

    public LogicBuilding(ILoc loc, ReadingServices services, LogicService logicService) {
      _loc = loc;
      _services = services;
      _logicService = logicService;
    }

    public void Awake() {
      _blockObject = GetComponent<BlockObject>();
      _blockableObject = GetComponent<BlockableObject>();
      _pausableBuilding = GetComponent<PausableBuilding>();
      // GetComponents: GetComponent<T> throws when a building has several (the explosives factory has two).
      var pausables = new List<IFinishedPausable>();
      GetComponents(pausables);
      _hasFinishedPausable = pausables.Count > 0;
      var emptiable = GetComponent<AutoEmptiableBlocker>();
      _emptiableToggle = emptiable ? emptiable.CreateToggle() : null;
      _pausedStatus = StatusToggle.CreatePriorityStatusWithFloatingIcon("PausedByAutomation", _loc.T("BeaverLogic.Status.Paused"));

      var manufactory = GetComponent<Manufactory>();
      var gate = GetComponent<Gate>();
      var floodgate = GetComponent<Floodgate>();
      if (gate) {
        StateTarget = new GateTarget(gate, _loc);
      } else if (floodgate) {
        StateTarget = new FloodgateTarget(floodgate, _loc);
      } else if (manufactory && manufactory.ProductionRecipes.Length > 1) {
        StateTarget = new RecipeTarget(manufactory, _loc);
      }
      Readings = new BuildingReadings(_services, _blockObject, GetComponent<DistrictBuilding>(), manufactory,
          GetComponent<Automatable>(), hasWater: true);
      if (!CanPause && StateTarget != null) {
        Program = BlockProgram.States(StateTarget.Options.Count > 0 ? StateTarget.Options[0].Id : "");
      }
    }

    public void InitializeEntity() {
      var statusSubject = GetComponent<StatusSubject>();
      if (statusSubject) {
        statusSubject.RegisterStatus(_pausedStatus);
      }
    }

    /// <summary>Whether it can be switched off (a "works when…" program, or a "paused" state).</summary>
    public bool CanPause => _pausableBuilding && _blockableObject && _hasFinishedPausable;

    public bool CanUseStates => StateTarget != null;

    /// <summary>The states a several-state program can pick, "paused" first when the building can pause.</summary>
    public IReadOnlyList<StateOption> StateOptions {
      get {
        var options = new List<StateOption>();
        if (CanPause) {
          options.Add(new StateOption(PausedState, _loc.T("BeaverLogic.State.Paused")));
        }
        if (StateTarget != null) {
          options.AddRange(StateTarget.Options);
        }
        return options;
      }
    }

    public void OnEnterFinishedState() {
      _logicService.Register(this);
    }

    public void OnExitFinishedState() {
      _logicService.Unregister(this);
      SetBlocked(false);
    }

    public void DeleteEntity() {
      _logicService.Unregister(this);
    }

    /// <summary>Replaces the program (from the editor). Keeps it on or off.</summary>
    public void SetProgram(BlockProgram program) {
      Program = program;
      _lastSet = null;
      StoppedByPlayer = false;
      Last = null;
      Evaluate();
      ProgramChanged?.Invoke(this, EventArgs.Empty);
    }

    public void SetEnabled(bool enabled) {
      if (LogicOn == enabled) {
        return;
      }
      LogicOn = enabled;
      _lastSet = null;
      StoppedByPlayer = false;
      Last = null;
      Evaluate();
      ProgramChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Runs the program and applies it. Called by <see cref="LogicService"/> about once a second.</summary>
    public void Evaluate() {
      if (!LogicOn || !IsFinished) {
        Last = null;
        SetBlocked(false);
        return;
      }
      Last = Evaluator.Evaluate(Program, Readings);
      if (Program.Mode == ProgramMode.WorksWhen) {
        SetBlocked(CanPause && !Last.Works);
        return;
      }
      var state = Last.State;
      if (state == PausedState) {
        SetBlocked(CanPause);
        return;
      }
      SetBlocked(false);
      if (StateTarget == null || string.IsNullOrEmpty(state)) {
        return;
      }
      var current = StateTarget.Current;
      if (_lastSet != null && current != _lastSet) {
        StopByPlayer();
        return;
      }
      if (current != state) {
        StateTarget.Set(state);
      }
      _lastSet = StateTarget.Current ?? state;
    }

    private void StopByPlayer() {
      LogicOn = false;
      StoppedByPlayer = true;
      _lastSet = null;
      Last = null;
      SetBlocked(false);
      ProgramChanged?.Invoke(this, EventArgs.Empty);
    }

    private void SetBlocked(bool blocked) {
      if (!_blockableObject) {
        return;
      }
      if (blocked != _blocking) {
        _blocking = blocked;
        if (blocked) {
          _blockableObject.Block(this);
        } else {
          _blockableObject.Unblock(this);
        }
      }
      var showStatus = blocked && !(_pausableBuilding && _pausableBuilding.Paused);
      _pausedStatus.Toggle(showStatus);
      if (showStatus) {
        _emptiableToggle?.Block();
      } else {
        _emptiableToggle?.Unblock();
      }
    }

    public void Save(IEntitySaver entitySaver) {
      var saver = entitySaver.GetComponent(Key);
      saver.Set(ProgramKey, ProgramText.Write(Program));
      saver.Set(EnabledKey, LogicOn);
      if (_lastSet != null) {
        saver.Set(LastSetKey, _lastSet);
      }
    }

    public void Load(IEntityLoader entityLoader) {
      if (!entityLoader.TryGetComponent(Key, out var loader)) {
        return;
      }
      if (loader.Has(ProgramKey)) {
        var text = loader.Get(ProgramKey);
        if (ProgramText.TryRead(text, out var program) && Supports(program.Mode)) {
          Program = program;
        } else {
          Debug.LogWarning($"[BeaverLogic] {DisplayName} has a program this version can't read; it is kept off: {text}");
          return;
        }
      }
      LogicOn = loader.Has(EnabledKey) && loader.Get(EnabledKey);
      _lastSet = loader.Has(LastSetKey) ? loader.Get(LastSetKey) : null;
    }

    public void DuplicateFrom(LogicBuilding source) {
      if (!Supports(source.Program.Mode)) {
        return;
      }
      Program = ProgramText.Copy(source.Program);
      LogicOn = source.LogicOn;
      _lastSet = null;
      StoppedByPlayer = false;
      Last = null;
      Evaluate();
      ProgramChanged?.Invoke(this, EventArgs.Empty);
    }

    public bool Supports(ProgramMode mode) => mode == ProgramMode.WorksWhen ? CanPause : CanUseStates;

    private string DisplayName => GetComponent<NamedEntity>() is { } named ? named.EntityName : "a building";
  }
}
