using System;
using System.Collections.Generic;
using System.Linq;
using BuildingRules.Core.Blocks;
using TimberProfiler.Metrics;
using Timberborn.Attractions;
using Timberborn.Automation;
using Timberborn.AutomationBuildings;
using Timberborn.BaseComponentSystem;
using Timberborn.BlockSystem;
using Timberborn.BlockingSystem;
using Timberborn.Buildings;
using Timberborn.ConstructionSites;
using Timberborn.Debugging;
using Timberborn.DuplicationSystem;
using Timberborn.DwellingSystem;
using Timberborn.Emptying;
using Timberborn.EnterableSystem;
using Timberborn.EntityNaming;
using Timberborn.EntitySystem;
using Timberborn.FireworkSystem;
using Timberborn.GameDistricts;
using Timberborn.GoodConsumingBuildingSystem;
using Timberborn.Goods;
using Timberborn.Illumination;
using Timberborn.InventorySystem;
using Timberborn.Localization;
using Timberborn.MechanicalSystem;
using Timberborn.Reproduction;
using Timberborn.StatusSystem;
using Timberborn.Stockpiles;
using Timberborn.WaterBuildings;
using Timberborn.WaterSourceSystem;
using Timberborn.Wonders;
using Timberborn.WorkSystem;
using Timberborn.Workshops;
using Timberborn.WorldPersistence;
using UnityEngine;

namespace BuildingRules.Logic {

  /// <summary>
  /// A building's logic: rules ("When … → actions") and a default per setting (<see cref="RuleSet"/>).
  /// Each check (<see cref="Evaluate"/>): the rules pick a state per setting, the variables are worked out, and the
  /// states are applied. "Works" is a blocker of its own, next to the player's pause and the game's automation, so
  /// any of them stops the building; the other settings are set on the building (<see cref="IStateTarget"/>).
  /// A setting the player changes by hand is left alone from then on (<see cref="SettingRun"/>); the rest keep running.
  /// </summary>
  public partial class LogicBuilding : BaseComponent, IAwakableComponent, IInitializableEntity, IFinishedStateListener,
                               IUnfinishedStateListener, IDeletableEntity, IPersistentEntity, IPostLoadableEntity, IDuplicable<LogicBuilding> {
    public const string GlobalHeightPrefix = "global/";

    /// <summary>
    /// What the logic last did to a setting. If the building's state isn't <see cref="LastSet"/> at the next check,
    /// someone else changed it: the setting stops until "Resume", an edit, or the logic is turned on again.
    /// </summary>
    public sealed class SettingRun {
      /// <summary>The state the logic last set; null = none yet.</summary>
      public string LastSet;
      /// <summary>The player changed it by hand: not set until an edit or "turn on".</summary>
      public bool Stopped;
      /// <summary>Set since it was loaded or started (not saved).</summary>
      public bool Applied;
    }

    // Game services.
    private readonly ILoc _loc;
    private readonly IGoodService _goods;
    private readonly ReadingServices _services;
    private readonly LogicService _logicService;
    private readonly FireworkSpecService _fireworks;
    private readonly DevModeManager _devMode;
    private readonly WaterStrengthService _waterStrengths;
    private readonly IlluminationService _illumination;
    private readonly BadgeMaker _badges;
    private readonly NoticeSounds _sounds;

    // The building's parts, found in Awake (null when it hasn't them).
    private BlockObject _blockObject;
    private BlockableObject _blockableObject;
    private PausableBuilding _pausableBuilding;
    private ConstructionSite _site;
    private Automator _output;
    private AutoEmptiableBlockerToggle _emptiableToggle;
    private StatusToggle _pausedStatus;
    private NoticeTarget _notice;
    private Floodgate _floodgate;
    private PausableBuildingTerminal _terminal;
    /// <summary>A powered workshop's power use (null elsewhere): ours alone, like the warning.</summary>
    private PowerUse _powerUse;
    private bool _hasFinishedPausable;
    private bool _hasUnfinishedPausable;
    /// <summary>Nothing to control once built (a path, a levee): only the warning, so no panel until it has rules.</summary>
    private bool _bare;
    /// <summary>A map's water source (not a building): its logic is shown and edited only in dev mode.</summary>
    private bool _devOnlyEntity;

    // What it can set.
    private readonly Dictionary<string, IStateTarget> _targets = new();
    private readonly List<string> _available = new();
    private readonly HashSet<string> _devOnly = new();
    private StateOption[] _worksOptions = Array.Empty<StateOption>();

    // The program and what running it keeps.
    public RuleSet Rules { get; private set; } = new();
    private PreparedRules _prepared;
    /// <summary>Some rule sets the floodgate's height.</summary>
    private bool _setsHeight;
    public bool LogicOn { get; private set; }
    public bool UsesModOutput { get; private set; }
    private readonly Dictionary<string, SettingRun> _runs = new();
    /// <summary>This building's own variables (one never set reads 0).</summary>
    private readonly Dictionary<string, float> _locals = new();
    private readonly Dictionary<string, ValueExpr> _parsedValues = new();
    /// <summary>Drop the variables no rule names at the next evaluation (the program changed or was loaded).</summary>
    private bool _tidyVariables = true;
    /// <summary>Two evaluations, filled in turn: <see cref="Last"/> stays whole while the next one is worked out.</summary>
    private readonly RuleEvaluation[] _evaluations = { new(), new() };
    private int _nextEvaluation;
    /// <summary>The last evaluation: null before the first, or while off.</summary>
    public RuleEvaluation Last { get; private set; }
    private int _finishedBatches;
    private bool _blocking;
    private bool? _wasSynchronized;

    // A saved program this version can't read, kept to be saved again.
    private string _unreadableProgram;
    private string _unreadableSettings;
    private string _unreadableVariables;
    private bool _unreadableEnabled;

    public bool IsSignalProducer => _output;
    public bool ColorLocked => GetComponent<CustomizableIlluminator>() is { } light && light && light.IsLocked;

    public string UnreadableProgram => _unreadableProgram;
    public BuildingReadings Readings { get; private set; }

    public bool IsFinished => _blockObject && _blockObject.IsFinished;

    /// <summary>A construction site: its rules run, but only pause, the warning and variables apply.</summary>
    public bool IsSite => _blockObject && _blockObject.IsUnfinished && _site;

    /// <summary>The settings this building has, in <see cref="Settings.Order"/>.</summary>
    public IReadOnlyList<string> Available => _available;

    public bool HasSettings => _available.Count > 0;

    /// <summary>Shown in the panel now: a water source's logic only in dev mode (its rules still run).</summary>
    public bool Shown => HasSettings && (!_devOnlyEntity || _devMode.Enabled)
        && (IsSite || IsFinished && (!_bare || !Rules.IsEmpty || _unreadableProgram != null));

    /// <summary>
    /// A setting players can't change outside dev mode (an unstable core's detonation and radius, as in the game's own
    /// panel): not offered in the editor, and its actions are shown but locked. Rules already holding it still run.
    /// </summary>
    public bool Locked(string setting) => _devOnly.Contains(setting) && !_devMode.Enabled
        || setting == Settings.Color && ColorLocked
        || setting == Settings.Works && IsFinished && !_hasFinishedPausable;

    /// <summary>The settings the editor offers now: <see cref="Available"/> without the locked ones.</summary>
    public IEnumerable<string> Offered => _available.Where(s => !Locked(s));

    /// <summary>Raised after an edit, an enable/disable, a setting stopping or a load (not after each evaluation).</summary>
    public event EventHandler ProgramChanged;

    public LogicBuilding(ILoc loc, IGoodService goods, ReadingServices services, LogicService logicService,
                         FireworkSpecService fireworks, DevModeManager devMode, BadgeMaker badges,
                         NoticeSounds sounds, WaterStrengthService waterStrengths, IlluminationService illumination) {
      _illumination = illumination;
      _waterStrengths = waterStrengths;
      _badges = badges;
      _sounds = sounds;
      _fireworks = fireworks;
      _devMode = devMode;
      _loc = loc;
      _goods = goods;
      _services = services;
      _logicService = logicService;
      Prepare();
    }

    public void Awake() {
      _blockObject = GetComponent<BlockObject>();
      _blockableObject = GetComponent<BlockableObject>();
      _pausableBuilding = GetComponent<PausableBuilding>();
      // GetComponents: GetComponent<T> throws when a building has several (the explosives factory has two).
      var pausables = new List<IFinishedPausable>();
      GetComponents(pausables);
      // Attractions with no pause of their own (showers, the lido, campfires…): the game closes a blocked
      // attraction (Attraction.IsUsable), so ours can still pause it.
      _hasFinishedPausable = pausables.Count > 0 || GetComponent<Attraction>();
      var unfinishedPausables = new List<IUnfinishedPausable>();
      GetComponents(unfinishedPausables);
      _hasUnfinishedPausable = unfinishedPausables.Count > 0;
      _site = GetComponent<ConstructionSite>();
      _floodgate = GetComponent<Floodgate>();
      _terminal = GetComponent<PausableBuildingTerminal>();
      var emptiable = GetComponent<AutoEmptiableBlocker>();
      _emptiableToggle = emptiable ? emptiable.CreateToggle() : null;
      _pausedStatus = StatusToggle.CreatePriorityStatusWithFloatingIcon("PausedByAutomation", _loc.T("BuildingRules.Status.Paused"));

      var manufactory = GetComponent<Manufactory>();
      var gauge = GetComponent<StreamGauge>();
      FindTargets(manufactory, gauge);
      _bare = !_hasFinishedPausable && _targets.Count == 1;
      if (_pausableBuilding && _blockableObject && (_hasFinishedPausable || _hasUnfinishedPausable)) {
        _available.Add(Settings.Works);
        _worksOptions = new[] {
            new StateOption(Settings.Work, _loc.T("BuildingRules.State.Work")),
            new StateOption(Settings.Pause, _loc.T("BuildingRules.State.Pause")),
        };
      }
      _available.AddRange(_targets.Keys);
      _available.Sort(Settings.Compare);

      Readings = new BuildingReadings(_services, _blockObject, GetComponent<DistrictBuilding>(), manufactory,
          GetComponent<Automatable>(), GetComponent<MechanicalNode>(), GetComponent<Workplace>(), WaterSpots.For(this, _blockObject),
          StateNow, GetComponent<Attraction>(), GetComponent<Enterable>(), GetComponent<GoodConsumingBuilding>(),
          YieldCounter.For(this, _services.Blocks), GetComponent<WorkshopProductivityCounter>(),
          name => _locals.TryGetValue(name, out var value) ? value : 0f, GetComponent<Stockpile>(),
          () => _finishedBatches, gauge, _site, GetComponent<BreedingPod>(),
          GetComponent<WonderInventory>(), GetComponent<Inventories>(), GetComponent<Dwelling>(),
          PlantingCounter.For(this, _services.Planting));
    }

    private void Add(IStateTarget target) => _targets[target.Setting] = target;

    public void InitializeEntity() {
      var statusSubject = GetComponent<StatusSubject>();
      if (statusSubject) {
        statusSubject.RegisterStatus(_pausedStatus);
        _notice.Register(statusSubject);
      }
    }

    public void PostLoadEntity() {
      if (UsesModOutput) Evaluate();
      else if (IsSignalProducer) ClearOutputs();
    }

    /// <summary>Whether it can be switched off (the "works" setting).</summary>
    public bool CanPause => _pausableBuilding && _blockableObject
        && (IsSite ? _hasUnfinishedPausable : _hasFinishedPausable);

    /// <summary>Whether a rule here can set it: one of its settings, or a variable.</summary>
    public bool Has(string setting) =>
        _available.Contains(setting) || Settings.IsVariable(setting) && !string.IsNullOrEmpty(Settings.GoodOf(setting));

    /// <summary>
    /// A variable's value now: this building's own (never set: 0), or the value it gives a global one (null when it
    /// gives none).
    /// </summary>
    public float? VariableValue(string setting) {
      var name = Settings.GoodOf(setting) ?? "";
      if (!Settings.IsGlobal(setting)) {
        return _locals.TryGetValue(name, out var local) ? local : 0f;
      }
      return _services.Globals.TryGet(name, this, out var value) ? value : null;
    }

    /// <summary>The target of a several-state setting; null for "works".</summary>
    public IStateTarget Target(string setting) => setting != null && _targets.TryGetValue(setting, out var t) ? t : null;

    /// <summary>The setting's short name key ("BuildingRules.Setting.Recipe").</summary>
    public string NameLocKey(string setting) => "BuildingRules.Setting." + setting;

    public IReadOnlyList<StateOption> Options(string setting) =>
        setting == Settings.Works ? _worksOptions : Target(setting)?.Options ?? Array.Empty<StateOption>();

    public string StateLabel(string setting, string state) => setting == Settings.Floodgate
            && state != null && state.StartsWith(GlobalHeightPrefix, StringComparison.Ordinal)
                ? _loc.T(_services.Globals.Writers(state.Substring(GlobalHeightPrefix.Length)) > 0
                    ? "BuildingRules.State.GlobalHeight" : "BuildingRules.State.GlobalHeightMissing",
                    state.Substring(GlobalHeightPrefix.Length))
        : setting == Settings.Notice ? _notice.Label(state)
        : Target(setting) is ColorTarget color ? color.Label(state)
        : Target(setting) is INumberTarget number ? number.Label(state)
        : Options(setting).FirstOrDefault(o => o.Id == state).Label ?? state;

    /// <summary>The state a setting is in now (for new defaults and actions).</summary>
    public string Current(string setting) {
      if (setting == Settings.Works) {
        return Settings.Work;
      }
      if (Settings.IsVariable(setting)) {
        return ValueExpr.Keep;
      }
      var target = Target(setting);
      return target?.Current ?? (target != null && target.Options.Count > 0 ? target.Options[0].Id : "");
    }

    /// <summary>
    /// The state a setting is in now, for "this building's … is …" conditions: whoever set it. "works" is paused
    /// while anything pauses the building (the player, a wire, this program); the warning is not readable.
    /// </summary>
    private string StateNow(string setting) {
      if (setting == Settings.Works) {
        return CanPause ? (_blockableObject.IsUnblocked ? Settings.Work : Settings.Pause) : null;
      }
      return setting == Settings.Notice || Settings.IsVariable(setting) ? null : Target(setting)?.Current;
    }

    public SettingRun Run(string setting) => _runs.TryGetValue(setting, out var run) ? run : null;

    public string Observed(string setting) => StateNow(setting);

    /// <summary>The state the rules hold a setting in; null when they don't (off, taken by hand, not set yet).</summary>
    public string Ruled(string setting) =>
        LogicControls && _runs.TryGetValue(setting, out var run) && !run.Stopped ? run.LastSet : null;

    /// <summary>Forgets what was set and stopped; an "Automatic" building the rules held is given its mode back.</summary>
    private void ClearRuns() {
      foreach (var pair in _runs) {
        if (!pair.Value.Stopped && pair.Value.LastSet != null && Target(pair.Key) is IAutomaticTarget { Automatic: true } target) {
          target.Release(pair.Value.LastSet);
        }
      }
      _runs.Clear();
    }

    public bool AnyStopped {
      get {
        foreach (var run in _runs.Values) {
          if (run.Stopped) return true;
        }
        return false;
      }
    }

    /// <summary>The settings the rules set, in <see cref="Settings.Order"/> (worked out once per change).</summary>
    public IReadOnlyList<string> UsedSettings => _prepared.Settings;

    /// <summary>The player has this lever's output: the logic leaves it alone until resumed.</summary>
    public bool LeverByHand => _runs.TryGetValue(Settings.Lever, out var run) && run.Stopped;

    /// <summary>
    /// The player clicked a lever whose output the rules decide: hand it over. False (the click does nothing) while
    /// the rules don't set the output, or before their first round after a load.
    /// </summary>
    public bool TakeLeverByHand() {
      if (!UsesModOutput || Last == null || !_prepared.Settings.Contains(Settings.Lever)) {
        return false;
      }
      if (!_runs.TryGetValue(Settings.Lever, out var run)) {
        _runs[Settings.Lever] = run = new SettingRun();
      }
      run.Stopped = true;
      run.LastSet = null;
      ProgramChanged?.Invoke(this, EventArgs.Empty);
      return true;
    }

    /// <summary>Returns just one manually changed setting to this program's control.</summary>
    public void Resume(string setting) {
      if (!LogicOn || !_runs.TryGetValue(setting, out var run) || !run.Stopped) {
        return;
      }
      run.Stopped = false;
      run.LastSet = null;
      if (Last != null && Last.Results.TryGetValue(setting, out var result)) {
        Apply(setting, result.State);
      }
      ProgramChanged?.Invoke(this, EventArgs.Empty);
    }

    public void OnEnterUnfinishedState() {
      _logicService.RegisterFinished(this);  // the overview lists sites too
      UpdateSchedule();
    }

    /// <summary>Built, or deleted: the pause of the construction phase is lifted until the next round.</summary>
    public void OnExitUnfinishedState() {
      _logicService.Unregister(this);
      _logicService.UnregisterFinished(this);
      SetBlocked(false);
    }

    public void OnEnterFinishedState() {
      _logicService.RegisterFinished(this);
      UpdateSchedule();
      ApplyControl();
    }

    /// <summary>A floodgate whose own rules set its height (a synchronized neighbour leaves it alone).</summary>
    public bool ControlsHeight => _setsHeight && LogicControls;

    /// <summary>True while this building's rules, not the game's wire, decide whether it works.</summary>
    public bool LogicControls => Running && IsFinished;

    /// <summary>The rules are being run: on a built building, or on a construction site.</summary>
    public bool Running => LogicOn && (IsFinished || IsSite) && !Rules.IsEmpty && _unreadableProgram == null
        && (!IsSignalProducer || UsesModOutput);

    public void SetOutputController(bool useMod) {
      if (useMod && _unreadableProgram != null) return;
      if (!IsSignalProducer || UsesModOutput == useMod) return;
      UsesModOutput = useMod;
      LogicOn = useMod;
      ClearRuns();
      UpdateSchedule();
      if (useMod) {
        if (!IsSite) AutomationControl.Write(_output, false);
        Evaluate();
      } else {
        ClearOutputs();
        if (!IsSite) AutomationControl.RestoreNative(_output);
      }
      ProgramChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// One controller at a time: while the logic runs, the wire's pause is switched off (the wire is still readable
    /// as a condition); otherwise the game's own wire pause works as usual.
    /// </summary>
    private void ApplyControl() {
      var terminal = _terminal;
      if (terminal == null || !IsFinished) {
        return;
      }
      var logic = LogicControls;
      if (terminal.Enabled == logic) {
        if (logic) {
          terminal.DisableComponent();
        } else {
          terminal.EnableComponent();
        }
        terminal.Evaluate();
      }
    }

    public void OnExitFinishedState() {
      _logicService.Unregister(this);
      _logicService.UnregisterFinished(this);
      _services.Globals.RemoveAll(this);
      SetBlocked(false);
      _notice.Set(NoticeState.None);
      SetPowerUse(null);
      ApplyControl();
    }

    public void DeleteEntity() {
      _logicService.Unregister(this);
      _logicService.UnregisterFinished(this);
      _services.Globals.RemoveAll(this);
      _notice.Set(NoticeState.None);
    }

    /// <summary>Keeps what this building can do: actions on settings it has, a default for each.</summary>
    private RuleSet Supported(RuleSet rules) {
      foreach (var entry in rules.Walk()) {
        entry.Rule.Actions.RemoveAll(a => !Has(a.Setting));
      }
      rules.Tidy(Current);
      return rules;
    }

    /// <summary>Drops the actions on settings this building doesn't have (rules pasted from another one); how many.</summary>
    public int DropUnsupported(RuleSet rules, List<(string Rule, string Setting)> details = null) {
      var dropped = 0;
      foreach (var entry in rules.Walk()) {
        if (details != null) {
          foreach (var action in entry.Rule.Actions.Where(a => !Has(a.Setting))) {
            details.Add((entry.Number, action.Setting));
          }
        }
        dropped += entry.Rule.Actions.RemoveAll(a => !Has(a.Setting));
      }
      if (details != null) {
        foreach (var action in rules.Otherwise.Where(a => !Has(a.Setting))) {
          details.Add(("Otherwise", action.Setting));
        }
      }
      return dropped + rules.Otherwise.RemoveAll(a => !Has(a.Setting));
    }

    /// <summary>Replaces the rules (from the editor): every setting runs again. Keeps the logic on or off.</summary>
    public void SetRules(RuleSet rules) {
      SetProgram(rules, LogicOn);
    }

    /// <summary>Commits an editor draft once, using its final enabled state.</summary>
    public void SetProgram(RuleSet rules, bool enabled) {
      var wasModOutput = UsesModOutput;
      Rules = Supported(rules);
      Prepare();
      _unreadableProgram = null;
      _unreadableSettings = null;
      _unreadableVariables = null;
      LogicOn = enabled;
      if (IsSignalProducer) UsesModOutput = enabled;
      ClearRuns();
      UpdateSchedule();
      ApplyControl();
      if (LogicOn) {
        Evaluate();
      } else {
        ClearOutputs();
      }
      if (wasModOutput && !UsesModOutput && !IsSite) AutomationControl.RestoreNative(_output);
      ProgramChanged?.Invoke(this, EventArgs.Empty);
    }

    public void SetEnabled(bool enabled) {
      if (IsSignalProducer) {
        SetOutputController(enabled);
        return;
      }
      if (LogicOn == enabled || enabled && _unreadableProgram != null) {
        return;
      }
      LogicOn = enabled;
      ClearRuns();
      UpdateSchedule();
      if (LogicOn) {
        Evaluate();
      } else {
        ClearOutputs();
      }
      ProgramChanged?.Invoke(this, EventArgs.Empty);
    }

    private void UpdateSchedule() {
      if (Running) {
        _logicService.Register(this);
      } else {
        _logicService.Unregister(this);
      }
    }

    private void ClearOutputs() {
      if (UsesModOutput && _output && !IsSite) AutomationControl.Write(_output, false);
      Last = null;
      SetBlocked(false);
      _notice.Set(NoticeState.None);
      SetPowerUse(null);
      _services.Globals.RemoveAll(this);
    }

    /// <summary>
    /// Runs the rules and applies them. Called by <see cref="LogicService"/> every "ticks between checks", and at
    /// once after an edit or a load.
    /// </summary>
    public void Evaluate() {
      ApplyControl();
      if (!Running) {
        ClearOutputs();
        return;
      }
      // Timings of each reading only in dev mode: they cost time, and the profiler allocates for each one it gets.
      BuildingReadings.TimeEachReading = _devMode.Enabled;
      using var whole = PerfKit.Measure("Building Rules evaluation");
      PerfKit.Count("Building Rules evaluations");
      using (PerfKit.Measure("Building Rules rule engine")) {
        var into = _evaluations[_nextEvaluation];
        _nextEvaluation = 1 - _nextEvaluation;
        Last = RuleEvaluator.Evaluate(_prepared, Readings, into);
      }
      using (PerfKit.Measure("Building Rules variables")) {
        RunVariables();
      }
      using (PerfKit.Measure("Building Rules applying settings")) {
        ApplyResults();
      }
    }

    private void ApplyResults() {
      var blocked = false;
      var stopped = false;
      var notice = NoticeState.None;
      string powerUse = null;
      var signalOn = false;
      foreach (var pair in Last.Results) {
        if (pair.Key == Settings.Works) {
          blocked = CanPause && pair.Value.State == Settings.Pause;
        } else if (pair.Key == Settings.Notice) {
          notice = pair.Value.State;  // ours alone: the player can't change it, so it never stops
        } else if (pair.Key == Settings.PowerUse) {
          powerUse = pair.Value.State;  // ours alone too
        } else if (pair.Key == Settings.Lever && UsesModOutput) {
          signalOn = pair.Value.State == "on";
        } else if (Settings.IsVariable(pair.Key)) {
          // Set by RunVariables.
        } else if (IsFinished) {
          // A construction site keeps the other settings for when it is built.
          stopped |= Apply(pair.Key, pair.Value.State);
        }
      }
      if (UsesModOutput && IsFinished && !LeverByHand) AutomationControl.Write(_output, signalOn);
      SetBlocked(blocked);
      _notice.Set(notice);
      SetPowerUse(IsFinished ? powerUse : null);
      if (stopped) {
        ProgramChanged?.Invoke(this, EventArgs.Empty);
      }
    }

    /// <summary>
    /// Sets the variables the rules picked, in the order the rules name them: the conditions read last round's
    /// values, a value reads the ones set before it this round ("spare", then "need = spare x 0.5"). A value that
    /// can't be worked out (÷ 0, a reading missing) and "keep" leave it as it is. Variables no rule names any more are
    /// dropped (a global one: this building stops giving it a value).
    /// </summary>
    private void RunVariables() {
      var named = _prepared.Variables;
      foreach (var (setting, name, global) in _prepared.VariableNames) {
        if (!Last.Results.TryGetValue(setting, out var result) || ParsedValue(result.State) is not { } expr) {
          continue;
        }
        var value = expr.Evaluate(Readings);
        if (!value.HasValue) {
          continue;
        }
        if (global) {
          _services.Globals.Set(name, this, value.Value);
        } else {
          _locals[name] = value.Value;
        }
      }
      // The variables named change only with the program: drop the others once after it changed (or was loaded).
      if (!_tidyVariables) {
        return;
      }
      _tidyVariables = false;
      foreach (var name in _services.Globals.NamesOf(this)) {
        if (!named.Contains(Settings.VariableOf(name, true))) {
          _services.Globals.Remove(name, this);
        }
      }
      foreach (var name in _locals.Keys.ToList()) {
        if (!named.Contains(Settings.VariableOf(name, false))) {
          _locals.Remove(name);
        }
      }
    }

    /// <summary>Takes in <see cref="Rules"/> after they changed.</summary>
    private void Prepare() {
      _prepared = new PreparedRules(Rules);
      _setsHeight = _prepared.Settings.Contains(Settings.Floodgate) || Rules.Default(Settings.Floodgate) != null;
      _parsedValues.Clear();
      _tidyVariables = true;
    }

    /// <summary>A variable's value text parsed once (null: "keep", or not a value).</summary>
    private ValueExpr ParsedValue(string state) {
      if (state == null) return null;
      if (!_parsedValues.TryGetValue(state, out var expr)) {
        _parsedValues[state] = expr = ValueExpr.TryParse(state, out var parsed) ? parsed : null;
      }
      return expr;
    }

    /// <summary>Sets a setting; returns true when it just stopped (the player changed it by hand).</summary>
    private bool Apply(string setting, string state) {
      var target = Target(setting);
      if (target == null || string.IsNullOrEmpty(state)) {
        return false;
      }
      if (setting == Settings.Color && ColorLocked) return false;
      if (setting == Settings.Floodgate && state.StartsWith(GlobalHeightPrefix, StringComparison.Ordinal)) {
        var name = state.Substring(GlobalHeightPrefix.Length);
        var height = _services.Globals.Read(name, Combine.Average);
        if (!height.HasValue || float.IsNaN(height.Value) || float.IsInfinity(height.Value)) {
          return false;
        }
        var number = (INumberTarget) target;
        state = number.IdOf(Mathf.Clamp(height.Value, number.Min, number.Max));
      }
      if (!_runs.TryGetValue(setting, out var run)) {
        _runs[setting] = run = new SettingRun();
      }
      var floodgate = setting == Settings.Floodgate ? _floodgate : null;
      if (floodgate) {
        // Ticking "Synchronize" gives this gate its neighbour's height: that's not a height set by hand.
        if (_wasSynchronized == false && floodgate.IsSynchronized) {
          run.LastSet = null;
        }
        _wasSynchronized = floodgate.IsSynchronized;
      }
      if (run.Stopped) {
        return false;
      }
      var current = target.Current;
      var automatic = target as IAutomaticTarget;
      // By hand: the state isn't the one set, or an "Automatic" building was switched to a mode of the player's.
      if (run.LastSet != null && (current != run.LastSet || run.Applied && automatic is { Automatic: false })) {
        run.Stopped = true;
        run.LastSet = null;
        return true;
      }
      if (automatic != null) {
        // Recorded first: the building reads the state from here. Set again after a load, when it may still be
        // following its wire.
        var changed = current != state || !automatic.Automatic || !run.Applied;
        run.LastSet = state;
        run.Applied = true;
        if (changed) target.Set(state);
      } else {
        if (current != state) {
          target.Set(state);
        }
        run.LastSet = target.Current ?? state;
      }
      // Every round, not only on a change: a gate added to the row or ticked later follows too.
      if (floodgate) {
        FloodgateRow.Follow(floodgate, _services.Blocks);
      }
      return false;
    }

    /// <summary>The power use a rule sets; full when none does or the logic is off (the game has no setting for it).</summary>
    private void SetPowerUse(string state) {
      if (_powerUse) {
        _powerUse.Set(state != null && int.TryParse(state, System.Globalization.NumberStyles.Integer,
            System.Globalization.CultureInfo.InvariantCulture, out var percent) ? percent : PowerUse.Full);
      }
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

    public string DisplayName => GetComponent<NamedEntity>() is { } named ? named.EntityName : "a building";
    public string DistrictName => GetComponent<DistrictBuilding>() is { } building
        && building.GetInstantOrConstructionDistrict() is { } district ? district.DistrictName : "";
  }

}
