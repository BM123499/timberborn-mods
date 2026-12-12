using System;
using System.Collections.Generic;
using System.Linq;
using BeaverLogic.Core.Blocks;
using Timberborn.Attractions;
using Timberborn.Automation;
using Timberborn.EnterableSystem;
using Timberborn.GoodConsumingBuildingSystem;
using Timberborn.AutomationBuildings;
using Timberborn.Illumination;
using Timberborn.BaseComponentSystem;
using Timberborn.BlockingSystem;
using Timberborn.BlockSystem;
using Timberborn.Buildings;
using Timberborn.ConstructionSites;
using Timberborn.Reproduction;
using Timberborn.Debugging;
using Timberborn.DistributionSystem;
using Timberborn.DwellingSystem;
using Timberborn.DuplicationSystem;
using Timberborn.Explosions;
using Timberborn.FireworkSystem;
using Timberborn.InventorySystem;
using Timberborn.Stockpiles;
using Timberborn.Emptying;
using Timberborn.EntityNaming;
using Timberborn.EntitySystem;
using Timberborn.GameDistricts;
using Timberborn.Gathering;
using Timberborn.Goods;
using Timberborn.Hauling;
using Timberborn.MechanicalSystem;
using Timberborn.Planting;
using Timberborn.PowerManagement;
using Timberborn.StockpilePrioritySystem;
using Timberborn.Localization;
using Timberborn.Persistence;
using Timberborn.StatusSystem;
using Timberborn.WaterBuildings;
using Timberborn.WaterSourceSystem;
using Timberborn.Wonders;
using Timberborn.Fields;
using Timberborn.Workshops;
using Timberborn.WorkSystem;
using Timberborn.WorldPersistence;
using UnityEngine;
using TimberProfiler.Metrics;

namespace BeaverLogic.Logic {

  /// <summary>
  /// A building's logic: rules ("When … → actions") and a default per setting (<see cref="RuleSet"/>). "Works" blocks
  /// the building (a blocker of its own, next to the player's pause and the game's automation, so any of them
  /// stops it); the other settings (recipe, gate, floodgate height, workers, priority, haulers, emptying) are set to
  /// the state the rules pick. When the player changes a setting by hand, the logic stops setting it, so we never
  /// fight the player; the other settings keep running.
  /// </summary>
  public class LogicBuilding : BaseComponent, IAwakableComponent, IInitializableEntity, IFinishedStateListener,
                               IUnfinishedStateListener, IDeletableEntity, IPersistentEntity, IPostLoadableEntity, IDuplicable<LogicBuilding> {

    private static readonly ComponentKey Key = new("BeaverLogic.Program");
    private static readonly PropertyKey<string> ProgramKey = new("Program");
    private static readonly PropertyKey<bool> EnabledKey = new("Enabled");
    private static readonly PropertyKey<bool> ModOutputKey = new("ModOutput");
    private Automator _output;
    public bool IsSignalProducer => _output;
    public bool UsesModOutput { get; private set; }
    public bool ColorLocked => GetComponent<CustomizableIlluminator>() is { } light && light && light.IsLocked;
    private static readonly PropertyKey<string> LastSetKey = new("LastSet");
    private static readonly PropertyKey<string> SettingsKey = new("Settings");
    private static readonly PropertyKey<string> VariablesKey = new("Variables");
    private static readonly PropertyKey<int> FinishedBatchesKey = new("FinishedBatches");

    /// <summary>The "paused" state of the first saves' recipe programs (now a "works" action).</summary>
    private const string OldPausedState = "paused";
    public const string GlobalHeightPrefix = "global/";

    /// <summary>What the logic last did to a setting (to notice the player changing it by hand).</summary>
    public sealed class SettingRun {
      /// <summary>The state the logic last set; null = none yet.</summary>
      public string LastSet;
      /// <summary>The player changed it by hand: not set until an edit or "turn on".</summary>
      public bool Stopped;
    }

    private readonly ILoc _loc;
    private readonly IGoodService _goods;
    private readonly ReadingServices _services;
    private readonly LogicService _logicService;
    private readonly FireworkSpecService _fireworks;
    private readonly DevModeManager _devMode;
    private readonly WaterStrengthService _waterStrengths;
    private readonly IlluminationService _illumination;
    /// <summary>A map's water source (not a building): its logic is shown and edited only in dev mode.</summary>
    private bool _devOnlyEntity;

    private BlockObject _blockObject;
    private BlockableObject _blockableObject;
    private PausableBuilding _pausableBuilding;
    private bool _hasFinishedPausable;
    private bool _hasUnfinishedPausable;
    private ConstructionSite _site;
    /// <summary>Nothing to control once built (a path, a levee): only the warning, so no panel until it has rules.</summary>
    private bool _bare;
    private AutoEmptiableBlockerToggle _emptiableToggle;
    private StatusToggle _pausedStatus;
    private NoticeTarget _notice;
    /// <summary>A powered workshop's power use (null elsewhere): ours alone, like the warning.</summary>
    private PowerUse _powerUse;
    private readonly BadgeMaker _badges;
    private readonly NoticeSounds _sounds;
    private bool _blocking;
    private readonly Dictionary<string, IStateTarget> _targets = new();
    private readonly List<string> _available = new();
    private readonly HashSet<string> _devOnly = new();
    private StateOption[] _worksOptions = Array.Empty<StateOption>();
    private readonly Dictionary<string, SettingRun> _runs = new();
    /// <summary>This building's own variables (one never set reads 0).</summary>
    private readonly Dictionary<string, float> _locals = new();
    private readonly Dictionary<string, ValueExpr> _parsedValues = new();
    /// <summary>Drop the variables no rule names at the next evaluation (the program changed or was loaded).</summary>
    private bool _tidyVariables = true;
    /// <summary>Two evaluations, filled in turn: <see cref="Last"/> stays whole while the next one is worked out.</summary>
    private readonly RuleEvaluation[] _evaluations = { new(), new() };
    private int _nextEvaluation;
    private PreparedRules _prepared;
    private int _finishedBatches;
    private string _unreadableProgram;
    private string _unreadableSettings;
    private string _unreadableVariables;
    private string _unreadableLastSet;
    private bool _unreadableEnabled;

    public RuleSet Rules { get; private set; } = new();
    public bool LogicOn { get; private set; }
    public string UnreadableProgram => _unreadableProgram;
    public BuildingReadings Readings { get; private set; }

    /// <summary>The last evaluation: null before the first, or while off.</summary>
    public RuleEvaluation Last { get; private set; }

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
      var emptiable = GetComponent<AutoEmptiableBlocker>();
      _emptiableToggle = emptiable ? emptiable.CreateToggle() : null;
      _pausedStatus = StatusToggle.CreatePriorityStatusWithFloatingIcon("PausedByAutomation", _loc.T("BeaverLogic.Status.Paused"));

      var manufactory = GetComponent<Manufactory>();
      if (manufactory) {
        manufactory.RecipeChanged += (_, _) => _finishedBatches = 0;
        manufactory.ProductionFinished += (_, _) => {
          if (_finishedBatches < int.MaxValue) _finishedBatches++;
        };
      }
      if (manufactory && manufactory.ProductionRecipes.Length > 1) {
        Add(new RecipeTarget(manufactory, _loc));
      }
      if (GetComponent<Gate>() is { } gate && gate) {
        Add(new GateTarget(gate, _loc));
      }
      if (GetComponent<Floodgate>() is { } floodgate && floodgate) {
        Add(new FloodgateTarget(floodgate, _loc));
      }
      if (GetComponent<Workplace>() is { } workplace && workplace && workplace.MaxWorkers > 1) {
        Add(new WorkersTarget(workplace, _loc));
      }
      // Only where both may work (not where the spec allows a single type, like the bot assembler's).
      if (GetComponent<WorkplaceWorkerType>() is { } workerType && workerType
          && GetComponent<WorkplaceSpec>() is { } workplaceSpec && !workplaceSpec.DisallowOtherWorkerTypes) {
        Add(new WorkerTypeTarget(workerType, _loc));
      }
      if (GetComponent<WorkplacePriority>() is { } priority && priority) {
        Add(new PriorityTarget(priority, _loc));
      }
      if (GetComponent<HaulPrioritizable>() is { } haul && haul) {
        Add(new HaulersTarget(haul, _loc));
      }
      // Storage only: a building that empties itself while paused (AutoEmptiable) would fight the control.
      if (GetComponent<Emptiable>() is { } storage && storage && !GetComponent<AutoEmptiable>()) {
        Add(new EmptyingTarget(storage, GetComponent<StockpilePriority>(), _loc));
      }
      if (GetComponent<Clutch>() is { } clutch && clutch) {
        Add(new ClutchTarget(clutch, _loc));
      }
      if (GetComponent<ITransmitter>() != null) {
        _output = GetComponent<Automator>();
        Add(new SignalTarget(_output, _loc));
      }
      if (GetComponent<CustomizableIlluminator>() is { } light && light) {
        Add(new ColorTarget(light, _illumination, _loc));
      }
      if (GetComponent<FillValve>() is { } fillValve && fillValve) {
        Add(new FillValveTarget(fillValve, _loc));
      }
      if (GetComponent<ThrottlingValve>() is { } valve && valve) {
        Add(new ValveTarget(valve, _loc));
      }
      // Mechanical pumps: fluid and flow rate; every pump with a pipe (mechanical or worked): its depth limit.
      if (GetComponent<WaterMover>() is { } mover && mover) {
        Add(new PumpFluidTarget(mover, _loc));
        Add(new PumpFlowTarget(mover, _loc));
      }
      if (GetComponent<WaterInputPipeCoordinates>() is { } pipe && pipe && GetComponent<WaterInputPipeSpec>() is { } pipeSpec) {
        Add(new PumpDepthTarget(pipe, pipeSpec, _loc));
      }
      if (GetComponent<WaterSourceRegulator>() is { } regulator && regulator) {
        Add(new RegulatorTarget(regulator, _loc));
      }
      // A water source of the map: dev mode only, as in the game's panel (its strength; contamination is left out:
      // the game doesn't save it and badtide rewrites it every tick).
      if (GetComponent<WaterSource>() is { } source && source) {
        Add(new WaterStrengthTarget(source, _waterStrengths, _loc));
        _devOnly.Add(Settings.WaterStrength);
        _devOnlyEntity = true;
      }
      if (GetComponent<FarmHouse>() is { } farmHouse && farmHouse) {
        Add(new FarmWorkTarget(farmHouse, _loc));
      }
      if (GetComponent<DistrictDefaultWorkerType>() is { } districtWorkerType && districtWorkerType) {
        Add(new DistrictWorkerTypeTarget(districtWorkerType, _loc));
      }
      if (GetComponent<PlantablePrioritizer>() is { } planting && planting
          && GetComponent<PlanterBuilding>() is { } planter && planter) {
        Add(new PlantingTarget(planting, planter, _loc));
      }
      if (GetComponent<GatherablePrioritizer>() is { } gathering && gathering
          && GetComponent<GathererFlag>() is { } flag && flag) {
        Add(new GatheringTarget(gathering, flag, _loc, _goods));
      }
      // The district centre: import and export, a setting per good.
      if (GetComponent<DistrictDistributionSetting>() is { } district && district) {
        foreach (var good in _goods.Goods) {
          Add(new ImportTarget(district, good, _loc));
          Add(new ExportTarget(district, good, _loc));
        }
      }
      if (GetComponent<SingleGoodAllower>() is { } allower && allower && GetComponent<Stockpile>() is { } stockpile && stockpile) {
        Add(new StoredGoodTarget(allower, stockpile, _loc, _goods));
      }
      if (GetComponent<FireworkLauncher>() is { } launcher && launcher) {
        Add(new FireworkTarget(launcher, _fireworks));
        Add(new FireworkModeTarget(launcher, _loc));
        Add(new WholeNumberTarget(Settings.FireworkHeading, FireworkLimits.MinHeading, FireworkLimits.MaxHeading, 5, "°",
            "BeaverLogic.State.Degrees", () => launcher.Heading, launcher.SetHeading, _loc, -90, 0, 90, 180));
        Add(new WholeNumberTarget(Settings.FireworkPitch, FireworkLimits.MinPitch, FireworkLimits.MaxPitch, 1, "°",
            "BeaverLogic.State.Degrees", () => launcher.Pitch, launcher.SetPitch, _loc, -30, -15, 0, 15, 30));
        Add(new WholeNumberTarget(Settings.FireworkDistance, FireworkLimits.MinFlightDistance, FireworkLimits.MaxFlightDistance, 1,
            "m", "BeaverLogic.State.Meters", () => launcher.FlightDistance, launcher.SetFlightDistance, _loc, 10, 20, 30, 40));
      }
      if (GetComponent<Dynamite>() is { } dynamite && dynamite) {
        Add(new DynamiteTarget(dynamite, _loc));
      }
      if (DetonatorTarget.Of(this, _loc) is { } detonator) {
        Add(detonator);
      }
      if (GetComponent<UnstableCore>() is { } core && core) {
        // The game shows these only in dev mode or the map editor (UnstableCoreFragment, UnstableCoreDebugFragment).
        Add(new CoreDetonateTarget(core, _loc));
        Add(new WholeNumberTarget(Settings.CoreRadius, core.MinExplosionRadius, core.MaxExplosionRadius, 1, "m",
            "BeaverLogic.State.Meters", () => core.ExplosionRadius, core.SetRadius, _loc,
            core.MinExplosionRadius, core.MaxExplosionRadius));
        _devOnly.Add(Settings.Detonate);
        _devOnly.Add(Settings.CoreRadius);
      }
      if (GetComponent<PowerUse>() is { } powerUse && powerUse && powerUse.Applies) {
        _powerUse = powerUse;
        Add(new WholeNumberTarget(Settings.PowerUse, 0, PowerUse.Full, 5, "%", "BeaverLogic.State.Percent",
            () => powerUse.Percent, powerUse.Set, _loc, 25, 50, 75, 100));
      }
      var gauge = GetComponent<StreamGauge>();
      if (gauge) {
        Add(new DepthResetTarget(gauge, _loc));
      }
      _notice = new NoticeTarget(_loc, _badges, _sounds);
      Add(_notice);
      _bare = !_hasFinishedPausable && _targets.Count == 1;
      if (_pausableBuilding && _blockableObject && (_hasFinishedPausable || _hasUnfinishedPausable)) {
        _available.Add(Settings.Works);
        _worksOptions = new[] {
            new StateOption(Settings.Work, _loc.T("BeaverLogic.State.Work")),
            new StateOption(Settings.Pause, _loc.T("BeaverLogic.State.Pause")),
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

    /// <summary>The setting's short name key ("BeaverLogic.Setting.Recipe").</summary>
    public string NameLocKey(string setting) => "BeaverLogic.Setting." + setting;

    public IReadOnlyList<StateOption> Options(string setting) =>
        setting == Settings.Works ? _worksOptions : Target(setting)?.Options ?? Array.Empty<StateOption>();

    public string StateLabel(string setting, string state) => setting == Settings.Floodgate
            && state != null && state.StartsWith(GlobalHeightPrefix, StringComparison.Ordinal)
                ? _loc.T(_services.Globals.Writers(state.Substring(GlobalHeightPrefix.Length)) > 0
                    ? "BeaverLogic.State.GlobalHeight" : "BeaverLogic.State.GlobalHeightMissing",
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

    public bool AnyStopped => _runs.Values.Any(r => r.Stopped);

    /// <summary>The player has this lever's output: the logic leaves it alone until resumed.</summary>
    public bool LeverByHand => _runs.TryGetValue(Settings.Lever, out var run) && run.Stopped;

    /// <summary>
    /// The player clicked a lever whose output the rules decide: hand it over. False (the click does nothing) while
    /// the rules don't set the output, or before their first round after a load.
    /// </summary>
    public bool TakeLeverByHand() {
      if (!UsesModOutput || Last == null || !Rules.UsedSettings().Contains(Settings.Lever)) {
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

    private bool? _wasSynchronized;

    /// <summary>A floodgate whose own rules set its height (a synchronized neighbour leaves it alone).</summary>
    public bool ControlsHeight => LogicControls
        && Rules.Walk().SelectMany(e => e.Rule.Actions).Concat(Rules.Otherwise).Any(a => a.Setting == Settings.Floodgate);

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
      _runs.Clear();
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
      var terminal = GetComponent<PausableBuildingTerminal>();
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
      _unreadableLastSet = null;
      LogicOn = enabled;
      if (IsSignalProducer) UsesModOutput = enabled;
      _runs.Clear();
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
      _runs.Clear();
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

    /// <summary>Runs the rules and applies them. Called by <see cref="LogicService"/> about once a second.</summary>
    public void Evaluate() {
      ApplyControl();
      if (!Running) {
        ClearOutputs();
        return;
      }
      // Timings of each reading only in dev mode: they cost time, and the profiler allocates for each one it gets.
      BuildingReadings.TimeEachReading = _devMode.Enabled;
      // Bytes are counted around the work alone: every profiler publish allocates, so none may fall inside.
      long bytes = 0;
      using var whole = PerfKit.Measure("Beaver Logic evaluation");
      PerfKit.Count("Beaver Logic evaluations");
      using (PerfKit.Measure("Beaver Logic rule engine")) {
        var start = AllocatedBytes();
        var into = _evaluations[_nextEvaluation];
        _nextEvaluation = 1 - _nextEvaluation;
        Last = RuleEvaluator.Evaluate(_prepared, Readings, into);
        bytes += AllocatedBytes() - start;
      }
      using (PerfKit.Measure("Beaver Logic variables")) {
        var start = AllocatedBytes();
        RunVariables();
        bytes += AllocatedBytes() - start;
      }
      using (PerfKit.Measure("Beaver Logic applying settings")) {
        var start = AllocatedBytes();
        ApplyResults();
        bytes += AllocatedBytes() - start;
      }
      if (AllocationCounter.Works && !BuildingReadings.TimeEachReading) {
        PerfKit.Count("Beaver Logic bytes allocated", bytes);
      }
    }

    private static long AllocatedBytes() => AllocationCounter.Works ? GC.GetAllocatedBytesForCurrentThread() : 0;

    /// <summary>
    /// Whether the runtime counts this thread's allocations: checked once by allocating 16 KB (Unity's runtime might
    /// not count them, or not finely), and written to the log.
    /// </summary>
    private static class AllocationCounter {
      public static readonly bool Works = Check();

      private static bool Check() {
        try {
          var before = GC.GetAllocatedBytesForCurrentThread();
          var block = new byte[16384];
          var after = GC.GetAllocatedBytesForCurrentThread();
          var works = block.Length > 0 && after - before >= 16384 && after - before < 65536;
          Debug.Log($"[BeaverLogic] Allocation counter {(works ? "works" : "doesn't work")} (16 KB counted as {after - before} bytes).");
          return works;
        } catch (Exception e) {
          Debug.Log($"[BeaverLogic] No allocation counter: {e.Message}");
          return false;
        }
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
      var floodgate = setting == Settings.Floodgate ? GetComponent<Floodgate>() : null;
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
      if (run.LastSet != null && current != run.LastSet) {
        run.Stopped = true;
        run.LastSet = null;
        return true;
      }
      if (current != state) {
        target.Set(state);
      }
      run.LastSet = target.Current ?? state;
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

    public void Save(IEntitySaver entitySaver) {
      // Every path and levee has one of these: save nothing until there is something to keep.
      if (_bare && Rules.IsEmpty && _unreadableProgram == null) return;
      var saver = entitySaver.GetComponent(Key);
      if (IsSignalProducer) saver.Set(ModOutputKey, UsesModOutput);
      if (_unreadableProgram != null) {
        saver.Set(ProgramKey, _unreadableProgram);
        saver.Set(EnabledKey, _unreadableEnabled);
        if (_unreadableSettings != null) saver.Set(SettingsKey, _unreadableSettings);
        if (_unreadableVariables != null) saver.Set(VariablesKey, _unreadableVariables);
        if (_unreadableLastSet != null) saver.Set(LastSetKey, _unreadableLastSet);
        return;
      }
      saver.Set(ProgramKey, RuleText.Write(Rules));
      saver.Set(EnabledKey, LogicOn);
      saver.Set(FinishedBatchesKey, _finishedBatches);
      var runs = _runs.Where(p => p.Value.LastSet != null || p.Value.Stopped)
          .Select(p => $"{Uri.EscapeDataString(p.Key)}|{(p.Value.LastSet == null ? "" : "=" + Uri.EscapeDataString(p.Value.LastSet))}|{(p.Value.Stopped ? 1 : 0)}");
      saver.Set(SettingsKey, string.Join("\n", runs));
      // Variables: "v|name|value" (this building's) and "g|name|value" (what it gives a global one).
      var variables = _locals.Select(p => ("v", p.Key, p.Value))
          .Concat(_services.Globals.NamesOf(this).Select(n => ("g", n, _services.Globals.TryGet(n, this, out var v) ? v : 0f)))
          .Select(t => $"{t.Item1}|{Uri.EscapeDataString(t.Item2)}|{t.Item3.ToString("R", System.Globalization.CultureInfo.InvariantCulture)}");
      saver.Set(VariablesKey, string.Join("\n", variables));
    }

    public void Load(IEntityLoader entityLoader) {
      if (!entityLoader.TryGetComponent(Key, out var loader)) {
        return;
      }
      UsesModOutput = IsSignalProducer && loader.Has(ModOutputKey) && loader.Get(ModOutputKey);
      _finishedBatches = loader.Has(FinishedBatchesKey) ? loader.Get(FinishedBatchesKey) : 0;
      if (loader.Has(ProgramKey)) {
        var text = loader.Get(ProgramKey);
        if (!RuleText.TryRead(text, out var rules, FirstSaveSetting)) {
          _unreadableProgram = text;
          _unreadableSettings = loader.Has(SettingsKey) ? loader.Get(SettingsKey) : null;
          _unreadableVariables = loader.Has(VariablesKey) ? loader.Get(VariablesKey) : null;
          _unreadableLastSet = loader.Has(LastSetKey) ? loader.Get(LastSetKey) : null;
          _unreadableEnabled = loader.Has(EnabledKey) && loader.Get(EnabledKey);
          LogicOn = false;
          UpdateSchedule();
          Debug.LogWarning($"[BeaverLogic] {DisplayName} has logic this version can't read; its saved program is preserved.");
          return;
        }
        Rules = Supported(rules);
        Prepare();
      }
      LogicOn = loader.Has(EnabledKey) && loader.Get(EnabledKey);
      if (IsSignalProducer) {
        UsesModOutput &= LogicOn;
        LogicOn = UsesModOutput;
      }
      UpdateSchedule();
      _runs.Clear();
      if (loader.Has(SettingsKey)) {
        foreach (var line in loader.Get(SettingsKey).Split('\n')) {
          var parts = line.Split('|');
          if (parts.Length == 3) {
            _runs[Uri.UnescapeDataString(parts[0])] = new SettingRun {
                LastSet = parts[1].Length == 0 ? null : Uri.UnescapeDataString(parts[1].Substring(1)),
                Stopped = parts[2] == "1",
            };
          }
        }
      } else if (loader.Has(LastSetKey) && Rules.UsedSettings().FirstOrDefault(s => s != Settings.Works) is { } setting) {
        var lastSet = loader.Get(LastSetKey);
        _runs[setting] = new SettingRun { LastSet = lastSet == OldPausedState ? null : lastSet };
      }
      _locals.Clear();
      if (loader.Has(VariablesKey)) {
        foreach (var line in loader.Get(VariablesKey).Split('\n')) {
          var parts = line.Split('|');
          if (parts.Length != 3 || !float.TryParse(parts[2], System.Globalization.NumberStyles.Float,
                  System.Globalization.CultureInfo.InvariantCulture, out var value)) {
            continue;
          }
          var name = Uri.UnescapeDataString(parts[1]);
          if (parts[0] == "g") {
            _services.Globals.Set(name, this, value);
          } else if (parts[0] == "v") {
            _locals[name] = value;
          }
        }
      }
    }

    /// <summary>
    /// The first saves had one program: "works when…", or the building's one several-state setting, whose
    /// "paused" rows are dropped ("works" does that now).
    /// </summary>
    private string FirstSaveSetting(BlockProgram program) {
      if (program.Mode == ProgramMode.WorksWhen) {
        return CanPause ? Settings.Works : null;
      }
      program.Rows.RemoveAll(r => r.State == OldPausedState);
      var setting = _targets.Keys.FirstOrDefault(s => s is Settings.Recipe or Settings.Gate or Settings.Floodgate);
      if (setting != null && program.Otherwise == OldPausedState) {
        program.Otherwise = Current(setting);
      }
      return setting;
    }

    public void DuplicateFrom(LogicBuilding source) {
      UsesModOutput = IsSignalProducer && source.UsesModOutput;
      // The rules, not the values: its variables start again.
      _locals.Clear();
      _finishedBatches = 0;
      _services.Globals.RemoveAll(this);
      SetProgram(RuleText.Copy(source.Rules), source.LogicOn);
      if (IsSignalProducer && !UsesModOutput && !IsSite) AutomationControl.RestoreNative(_output);
    }

    public string DisplayName => GetComponent<NamedEntity>() is { } named ? named.EntityName : "a building";
    public string DistrictName => GetComponent<DistrictBuilding>() is { } building
        && building.GetInstantOrConstructionDistrict() is { } district ? district.DistrictName : "";
  }
}
