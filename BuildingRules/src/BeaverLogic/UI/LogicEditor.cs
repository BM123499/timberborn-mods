using Timberborn.EntitySystem;
using Timberborn.Automation;
using System;
using System.Collections.Generic;
using System.Linq;
using BeaverLogic.Core;
using BeaverLogic.Core.Blocks;
using BeaverLogic.Logic;
using Timberborn.CoreUI;
using Timberborn.Goods;
using Timberborn.InputSystem;
using Timberborn.GoodsUI;
using Timberborn.SingletonSystem;
using Timberborn.StatusSystem;
using Timberborn.Workshops;
using UnityEngine;
using UnityEngine.UIElements;
using TimberProfiler.Metrics;

namespace BeaverLogic.UI {

  /// <summary>
  /// The block editor window, in the game's dialog frame: the building's rules "When &lt;condition&gt; → actions"
  /// (ALL / ANY / NONE containers that nest, atomic conditions; actions set one of the building's settings; rules
  /// inside rules), and a default per setting. A click on a "+" slot opens a picker of what fits there; ✕ removes.
  /// It edits a copy: Done (or Enter) applies it, Cancel / Escape drops it. Drawn with the game's images and text
  /// classes (<see cref="Skin"/>).
  /// </summary>
  public partial class LogicEditor : IPanelController, ILoadableSingleton {

    private const float StepIcon = 18f;
    /// <summary>A rule's ↑ ↓ ✕, at the end of its condition's band.</summary>
    private const float RuleIcon = 24f;
    /// <summary>The height of every box in a block (buttons, dropdowns, add slots, tags); − +, number fields aside.</summary>
    private const float BoxHeight = 24f;

    /// <summary>Width of a rule's number column (light, number, note).</summary>
    private const float NumberColumn = 40f;
    /// <summary>Between a rule's number column and its condition's edge.</summary>
    private const float RuleGap = 4f;
    /// <summary>A rule's light or checkmark, px square.</summary>
    private const float RuleLight = 16f;
    /// <summary>The scroll bars' width (the game's are about twice that).</summary>
    private const float ScrollerWidth = 10f;
    /// <summary>Choices side by side in the picker window (5: presets and counts often come in fives).</summary>
    private const int PickerColumns = 5;
    /// <summary>A rule's "Then" edge and tag while it sets nothing now (bright amber while it does).</summary>
    private static readonly Color ThenIdle = new(0.86f, 0.68f, 0.45f);

    private readonly PanelStack _panelStack;
    private readonly VisualElementLoader _loader;
    private readonly Skin _skin;
    private readonly BlockText _text;
    private readonly IGoodService _goods;
    private readonly GoodDescriber _goodDescriber;
    private readonly GoodsGroupSpecService _goodGroups;
    private readonly BadgeMaker _badges;
    private readonly NoticeSounds _sounds;
    private readonly StatusSpriteLoader _statusSprites;
    private readonly InputBoxShower _inputBox;
    private readonly InputBlocker _inputBlocker;
    private readonly DistrictFinder _districtFinder;
    private readonly SignalFinder _signals;
    private readonly GlobalVariables _globals;
    /// <summary>
    /// The variable actions' values being edited, as objects (their chips change them in place); written back into
    /// the actions' states before each redraw and on Done / Copy (<see cref="FlushValues"/>).
    /// </summary>
    private readonly Dictionary<RuleAction, ValueExpr> _values = new();
    /// <summary>A number field has the focus: the game's keys are blocked until it loses it (or the editor redraws).</summary>
    private bool _typing;
    private readonly Dictionary<string, Sprite> _statusSpriteCache = new();

    /// <summary>The longest warning text (the game's input box allows 24 characters; we raise it).</summary>
    private const int NoticeTextLimit = 60;

    private VisualElement _root;
    private ScrollView _program;
    private GameButton _enabledButton;
    private VisualElement _picker;
    /// <summary>The header's "Result now" chips.</summary>
    private VisualElement _now;
    /// <summary>What Copy / Paste did, until the next change.</summary>
    private Label _message;
    private string _messageText;

    /// <summary>Rules folded to one line (the editor's own view state, not saved).</summary>
    private readonly HashSet<Rule> _collapsed = new();
    /// <summary>With more rules than this, a rule that sets nothing now starts folded.</summary>
    private const int FoldAbove = 5;

    private LogicBuilding _building;
    private RuleSet _edit;
    private bool _enabled;
    private RuleEvaluation _evaluation;

    public LogicEditor(PanelStack panelStack, VisualElementLoader loader, Skin skin, BlockText text,
                       IGoodService goods, GoodDescriber goodDescriber, StatusSpriteLoader statusSprites,
                       InputBoxShower inputBox, InputBlocker inputBlocker, DistrictFinder districtFinder,
                       GoodsGroupSpecService goodGroups, BadgeMaker badges,
                       NoticeSounds sounds, GlobalVariables globals, SignalFinder signals) {
      _signals = signals;
      _globals = globals;
      _badges = badges;
      _sounds = sounds;
      _goodGroups = goodGroups;
      _districtFinder = districtFinder;
      _inputBlocker = inputBlocker;
      _statusSprites = statusSprites;
      _inputBox = inputBox;
      _panelStack = panelStack;
      _loader = loader;
      _skin = skin;
      _text = text;
      _goods = goods;
      _goodDescriber = goodDescriber;
    }

    public bool IsOpen => _building != null;

    public void Load() {
      // The game's dialog box: its frame, and its Cancel / Confirm buttons.
      _root = _loader.LoadVisualElement("Core/DialogBox");
      _skin.AddStyles(_root);
      // The root is the game's dark backdrop: fill the screen (it shrank to the frame's width), frame centred.
      _root.style.position = Position.Absolute;
      _root.style.left = _root.style.right = _root.style.top = _root.style.bottom = 0;
      _root.style.width = StyleKeyword.Auto;
      _root.style.height = StyleKeyword.Auto;
      _root.style.alignItems = Align.Center;
      _root.style.justifyContent = Justify.Center;
      var frame = _root.Q(className: "sliced-border");
      frame.style.width = 1140;
      frame.style.height = 740;
      frame.style.alignItems = Align.Stretch;
      frame.style.overflow = Overflow.Visible;  // the title ribbon sticks out above it
      var content = _root.Q("Content");
      // The dialog keeps its content in a narrow centred column: stretch everything from the frame down.
      for (var e = content; e != null && e != frame; e = e.parent) {
        e.style.width = StyleKeyword.Auto;
        e.style.maxWidth = StyleKeyword.None;
        e.style.alignSelf = Align.Stretch;
        e.style.alignItems = Align.Stretch;
        e.style.flexGrow = 1;
        e.style.minHeight = 0;
        e.style.marginTop = e.style.marginBottom = 0;
        e.style.paddingTop = e.style.paddingBottom = 0;
      }
      // The dialog's own padding leaves a wide empty band above and below: just clear of the frame's edge instead.
      frame.style.paddingTop = 30;
      frame.style.paddingBottom = 24;
      _root.Q("Message")?.ToggleDisplayStyle(false);
      _root.Q("InfoButton")?.ToggleDisplayStyle(false);
      // The dialog's own Cancel / Confirm row is hidden: ours sit at the top right (Escape / Enter still work).
      _root.Q<Button>("CancelButton")?.parent?.ToggleDisplayStyle(false);

      var window = Layout.Column();
      window.style.flexGrow = 1;
      window.style.minHeight = 0;
      content.Add(window);

      var header = Layout.Row(14);
      header.style.flexWrap = Wrap.NoWrap;
      header.style.paddingBottom = 8;
      header.style.marginTop = 16;  // clear of the title ribbon (the copy / paste message sits in the middle)
      window.Add(header);
      _skin.TitleRibbon(frame, _text.T("Editor.Title"));
      _enabledButton = Layout.Add(header, _skin.Button("", () => {
        _enabled = !_enabled;
        Render();
      }));
      var headSpace = Layout.Add(header, new VisualElement());
      headSpace.style.flexGrow = 1;
      _message = Layout.Add(header, Skin.Text("", Skin.Small, Skin.Yellow));
      _message.style.flexShrink = 1;
      _message.style.whiteSpace = WhiteSpace.Normal;
      _message.style.maxWidth = 220;
      var copy = Layout.Add(header, _skin.Button(_text.T("Editor.Copy"), CopyRules));
      copy.tooltip = _text.T("Editor.CopyHint");
      var paste = Layout.Add(header, _skin.Button(_text.T("Editor.Paste"), PasteRules));
      paste.tooltip = _text.T("Editor.PasteHint");
      var cancel = Layout.Add(header, _skin.Button(_text.T("Editor.Cancel"), OnUICancelled));
      cancel.style.minWidth = 110;
      cancel.style.minHeight = 32;
      var done = Layout.Add(header, _skin.Button(_text.T("Editor.Done"), () => OnUIConfirmed(), selected: true));
      done.style.minWidth = 110;
      done.style.minHeight = 32;

      // What each setting is now: a strip of tiles under the header (not chips crowding the title row).
      _now = Layout.Row(8);
      _now.style.flexWrap = Wrap.NoWrap;  // one line: the tiles shrink, the rest are counted
      _now.style.paddingBottom = 10;
      window.Add(_now);

      _program = new ScrollView(ScrollViewMode.Vertical);
      _program.AddToClassList("game-scroll-view");
      _program.style.flexGrow = 1;
      _program.style.minHeight = 0;
      Skin.ThinScroller(_program, ScrollerWidth);
      window.Add(_program);
    }

    public void Open(LogicBuilding building) {
      _building = building;
      _edit = RuleText.Copy(building.Rules);
      _values.Clear();
      WrapConditions(_edit);
      _messageText = null;
      if (_edit.IsEmpty) {
        // A first rule to fill in: "When ALL OF (…) → Work". Its default is the building's state now (an empty
        // rule never matches: Done before filling it in changes nothing).
        var rule = new Rule(new Group(GroupKind.All));
        if (building.CanPause) {
          rule.Put(new RuleAction(Settings.Works, Settings.Work));
        }
        _edit.Rules.Add(rule);
      }
      // A building without logic yet starts on: opening the editor is asking for some.
      _enabled = building.LogicOn || building.Rules.IsEmpty;
      ClosePicker();
      _collapsed.Clear();
      Render();
      FoldIdleRules();
      _panelStack.PushOverlay(this);
    }

    /// <summary>A long list opens with the rules that decide something now (and the first) unfolded.</summary>
    private void FoldIdleRules() {
      var entries = _edit.Walk();
      if (entries.Count <= FoldAbove) {
        return;
      }
      foreach (var entry in entries.Where(e => e.Depth == 0 && e.Index > 0)) {
        if (!_evaluation.Results.Values.Any(r => r.Rule == entry.Index)) {
          _collapsed.Add(entry.Rule);
        }
      }
      Render();
    }

    /// <summary>A rule's condition is always a container (same meaning: "All of these" around a lone block).</summary>
    private static void WrapConditions(RuleSet rules) {
      foreach (var entry in rules.Walk()) {
        if (entry.Rule.Condition is not Group) {
          entry.Rule.Condition = entry.Rule.Condition == null
              ? new Group(GroupKind.All) : new Group(GroupKind.All, entry.Rule.Condition);
        }
      }
    }

    /// <summary>The rules being edited, as text on the clipboard: for another building, or to share.</summary>
    private void CopyRules() {
      FlushValues();
      GUIUtility.systemCopyBuffer = RuleText.Share(_edit, _text.T("Editor.CopyComment", _building.DisplayName));
      _messageText = _text.T("Editor.Copied");
      Render();
    }

    /// <summary>
    /// Rules from the clipboard replace the ones being edited (Cancel still drops them). Actions on settings this
    /// building doesn't have are left out; conditions stay (shown as not for this building, like a removed good).
    /// </summary>
    private void PasteRules() {
      if (!RuleText.TryReadShared(GUIUtility.systemCopyBuffer, out var pasted)) {
        _messageText = _text.T("Editor.PasteBad");
        Render();
        return;
      }
      var details = new List<(string Rule, string Setting)>();
      var dropped = _building.DropUnsupported(pasted, details);
      WrapConditions(pasted);
      if (pasted.IsEmpty) {
        pasted.Rules.Add(new Rule(new Group(GroupKind.All)));
      }
      _edit = pasted;
      _values.Clear();
      ClosePicker();
      _messageText = dropped > 0
          ? _text.T("Editor.PastedDropped", dropped) + " · "
              + string.Join(", ", details.Select(d => d.Rule + " · " + _text.SettingName(d.Setting)))
          : _text.T("Editor.Pasted");
      Render();
    }

    public VisualElement GetPanel() => _root;

    public bool OnUIConfirmed() {
      if (_building == null) {
        return false;
      }
      var building = _building;
      FlushValues();
      Close();
      building.SetProgram(_edit, _enabled);
      return true;
    }

    public void OnUICancelled() {
      if (_picker != null) {
        ClosePicker();
        return;
      }
      Close();
    }

    private void Close() {
      StopTyping();
      if (_building == null) {
        return;
      }
      _building = null;
      _panelStack.Pop(this);
    }

    // ---------------------------------------------------------------- rendering

    private void Render() {
      using var timing = PerfKit.Measure("Beaver Logic editor render");
      StopTyping();
      if (_building == null) {
        return;
      }
      _evaluation = EvaluateInPlace();
      // A Copy / Paste message shows once: the next change clears it.
      _message.text = _messageText ?? (_building.IsSite ? _text.T("Panel.Construction")
          : _building.ColorLocked ? _text.T("Editor.ColorLocked") : "");
      _messageText = null;
      _enabledButton.Text = _text.T(_enabled ? "Editor.On" : "Editor.Off");
      _enabledButton.Selected = _enabled;
      RenderProgram();
    }

    /// <summary>Lights for the edited copy. Its latches move as if it ran now; the copy is what gets applied.</summary>
    private RuleEvaluation EvaluateInPlace() {
      FlushValues();
      _edit.Tidy(_building.Current);
      return RuleEvaluator.Evaluate(_edit, _building.Readings);
    }

    private string SettingName(string setting) => _text.SettingName(setting);

    /// <summary>"Recipe: Grilled potatoes"; "Work" / "Pause" for works.</summary>
    private string ActionLabel(RuleAction action) {
      var state = _text.StateLabel(_building, action.Setting, action.State);
      return action.Setting == Settings.Works ? state : _text.T("Action", SettingName(action.Setting), state);
    }

    /// <summary>The conditions this building can use, under captions (a null factory is a caption).</summary>
    private IEnumerable<(string, Func<Node>)> ConditionFactories() {
      var readings = _building.Readings;
      var good = DefaultGood();
      // Goods held outside a workshop (a breeding pod, an engine, a gatherer's flag); storages have their own.
      var holds = !readings.HasRecipes && !readings.HasStockpile;
      var inputs = holds ? readings.HeldGoods(true) : new List<string>();
      var outputs = holds ? readings.HeldGoods(false) : new List<string>();
      if (readings.HasRecipes || readings.HasWorkers || readings.UsesPower || readings.HasVisitors || readings.HasSupply
          || readings.Yields != null || readings.HasProductivity || readings.HasStockpile
          || readings.HasConstruction || readings.HasBreeding || readings.Wonder || readings.IsHome
          || readings.Planting != null || inputs.Count > 0 || outputs.Count > 0) {
        yield return (_text.T("Picker.ThisBuilding"), null);
      }
      if (readings.HasConstruction) {
        yield return (_text.MeasureName(Measure.ConstructionProgress),
            () => new MeasureCondition(Measure.ConstructionProgress, "", Direction.AtLeast, 100));
      }
      if (readings.HasBreeding) {
        yield return (_text.MeasureName(Measure.BreedingProgress),
            () => new MeasureCondition(Measure.BreedingProgress, "", Direction.Above, 90));
      }
      if (inputs.Count > 0) {
        // One entry; the good is picked on the condition. A wonder starts at the full amount it asks for.
        var first = inputs[0];
        var needed = WonderNeeds(first);
        yield return (_text.MeasureName(Measure.InputStock), () => needed is { } amount
            ? new MeasureCondition(Measure.InputStock, first, Direction.AtLeast, amount)
            : new MeasureCondition(Measure.InputStock, first, Direction.Below, 1));
      }
      if (outputs.Count > 0) {
        yield return (_text.MeasureName(Measure.OutputStock),
            () => new MeasureCondition(Measure.OutputStock, "", Direction.Above, 0));
      }
      if (readings.IsHome) {
        yield return (_text.MeasureName(Measure.Residents),
            () => new MeasureCondition(Measure.Residents, "", Direction.Below, 1));
        yield return (_text.MeasureName(Measure.FreeBedsHere),
            () => new MeasureCondition(Measure.FreeBedsHere, "", Direction.Above, 0));
      }
      if (readings.Planting != null) {
        yield return (_text.MeasureName(Measure.SpotsToPlant),
            () => new MeasureCondition(Measure.SpotsToPlant, "", Direction.Above, 0));
      }
      if (readings.HasRecipes) {
        yield return (_text.T("Leaf.Inputs"), () => new InputsCondition());
        yield return (_text.T("State.MissingInputs"), () => new BuildingStateCondition(BuildingState.MissingInputs));
        yield return (_text.T("State.OutputFull"), () => new BuildingStateCondition(BuildingState.OutputFull));
        yield return (_text.MeasureName(Measure.OutputStock), () => new MeasureCondition(Measure.OutputStock, "", Direction.Below, 20));
        yield return (_text.MeasureName(Measure.InputStock), () => new MeasureCondition(Measure.InputStock, good, Direction.Above, 0));
        yield return (_text.MeasureName(Measure.ProductionProgress),
            () => new MeasureCondition(Measure.ProductionProgress, "", Direction.Above, 90));
        yield return (_text.MeasureName(Measure.FinishedBatches),
            () => new MeasureCondition(Measure.FinishedBatches, "", Direction.Above, 10));
      }
      if (readings.HasStockpile) {
        yield return (_text.MeasureName(Measure.StockpileFill),
            () => new MeasureCondition(Measure.StockpileFill, "", Direction.Above, 70, 30));
        yield return (_text.MeasureName(Measure.StockpileStock),
            () => new MeasureCondition(Measure.StockpileStock, "", Direction.Above, 100));
      }
      if (readings.HasProductivity) {
        yield return (_text.MeasureName(Measure.Productivity),
            () => new MeasureCondition(Measure.Productivity, "", Direction.Below, 50));
      }
      if (readings.Yields is { } yields) {
        var first = yields.Goods.FirstOrDefault(g => _goods.HasGood(g)) ?? "";
        yield return (_text.MeasureName(Measure.ReadyToCollect),
            () => new MeasureCondition(Measure.ReadyToCollect, first, Direction.Below, 20));
      }
      if (readings.UsesPower) {
        yield return (_text.T("State.NoPower"), () => new BuildingStateCondition(BuildingState.NoPower));
      }
      if (readings.HasWorkers) {
        yield return (_text.MeasureName(Measure.Workers), () => new MeasureCondition(Measure.Workers, "", Direction.Below, 1));
      }
      if (readings.HasVisitors) {
        yield return (_text.MeasureName(Measure.Visitors), () => new MeasureCondition(Measure.Visitors, "", Direction.Above, 0));
        yield return (_text.T("State.Full"), () => new BuildingStateCondition(BuildingState.Full));
      }
      if (readings.HasSupply) {
        yield return (_text.MeasureName(Measure.SupplyHours), () => new MeasureCondition(Measure.SupplyHours, "", Direction.Below, 12));
      }
      // "This building's recipe is …": every setting it has but the warning (ours alone).
      // Not the district's import / export (a setting per good: too many to list).
      var settings = _building.Offered.Where(s => s != Settings.Notice && s != Settings.ResetDepth && Settings.GoodOf(s) == null).ToList();
      if (settings.Count > 0) {
        yield return (_text.T("Picker.Settings"), null);
        foreach (var setting in settings) {
          var st = setting;
          if (_building.Target(st) is INumberTarget number) {
            // A range around its value now (its minimum when it has none, as "no limit").
            yield return (_text.T("Field.SettingBetween", SettingName(st)), () => {
              var now = number.ValueOf(_building.Current(st)) ?? number.Min;
              return SettingCondition.Range(st, now, now);
            });
          } else {
            yield return (_text.T("Field.SettingIs", SettingName(st)), () => new SettingCondition(st, _building.Current(st)));
          }
        }
      }
      // Always offered: a building without a doorway has no district, so these read all districts there.
      yield return (_text.T("Picker.District"), null);
      yield return (_text.MeasureName(Measure.DistrictStock), () => new MeasureCondition(Measure.DistrictStock, good, Direction.Below, 200, 150));
      yield return (_text.MeasureName(Measure.DistrictFillRate), () => new MeasureCondition(Measure.DistrictFillRate, good, Direction.Below, 90, 70));
      yield return (_text.MeasureName(Measure.DistrictCapacity), () => new MeasureCondition(Measure.DistrictCapacity, good, Direction.Below, 500));
      yield return (_text.MeasureName(Measure.DistrictProduced), () => new MeasureCondition(Measure.DistrictProduced, good, Direction.Below, 20) { Days = 3 });
      yield return (_text.MeasureName(Measure.DistrictConsumed), () => new MeasureCondition(Measure.DistrictConsumed, good, Direction.Above, 20) { Days = 3 });
      yield return (_text.MeasureName(Measure.DistrictNet), () => new MeasureCondition(Measure.DistrictNet, good, Direction.Below, 0) { Days = 3 });
      yield return (_text.MeasureName(Measure.DistrictWellbeing), () => new MeasureCondition(Measure.DistrictWellbeing, "", Direction.Below, 10));
      var need = _text.Needs.FirstOrDefault()?.Id ?? "";
      yield return (_text.MeasureName(Measure.DistrictNeed), () => new MeasureCondition(Measure.DistrictNeed, need, Direction.Below, 50));
      yield return (_text.T("Picker.Population"), null);
      yield return (_text.MeasureName(Measure.DistrictPopulation), () => new MeasureCondition(Measure.DistrictPopulation, "", Direction.Below, 50));
      yield return (_text.MeasureName(Measure.DistrictBeavers), () => new MeasureCondition(Measure.DistrictBeavers, "", Direction.Below, 50));
      yield return (_text.MeasureName(Measure.DistrictAdults), () => new MeasureCondition(Measure.DistrictAdults, "", Direction.Below, 50));
      yield return (_text.MeasureName(Measure.DistrictChildren), () => new MeasureCondition(Measure.DistrictChildren, "", Direction.Below, 50));
      yield return (_text.MeasureName(Measure.DistrictBots), () => new MeasureCondition(Measure.DistrictBots, "", Direction.Below, 10));
      yield return (_text.MeasureName(Measure.DistrictContaminated), () => new MeasureCondition(Measure.DistrictContaminated, "", Direction.Above, 0));
      yield return (_text.MeasureName(Measure.DistrictContaminatedAdults), () => new MeasureCondition(Measure.DistrictContaminatedAdults, "", Direction.Above, 0));
      yield return (_text.MeasureName(Measure.DistrictContaminatedChildren), () => new MeasureCondition(Measure.DistrictContaminatedChildren, "", Direction.Above, 0));
      yield return (_text.T("Picker.Work"), null);
      yield return (_text.MeasureName(Measure.DistrictJobs), () => new MeasureCondition(Measure.DistrictJobs, "", Direction.Below, 50));
      yield return (_text.MeasureName(Measure.DistrictEmployed), () => new MeasureCondition(Measure.DistrictEmployed, "", Direction.Below, 50));
      yield return (_text.MeasureName(Measure.DistrictUnemployed), () => new MeasureCondition(Measure.DistrictUnemployed, "", Direction.Above, 0));
      yield return (_text.MeasureName(Measure.DistrictVacancies), () => new MeasureCondition(Measure.DistrictVacancies, "", Direction.Above, 0));
      yield return (_text.MeasureName(Measure.DistrictHealthyWorkers), () => new MeasureCondition(Measure.DistrictHealthyWorkers, "", Direction.Below, 50));
      yield return (_text.MeasureName(Measure.DistrictUnhealthyWorkers), () => new MeasureCondition(Measure.DistrictUnhealthyWorkers, "", Direction.Above, 0));
      yield return (_text.T("Picker.Housing"), null);
      yield return (_text.MeasureName(Measure.DistrictBeds), () => new MeasureCondition(Measure.DistrictBeds, "", Direction.Below, 50));
      yield return (_text.MeasureName(Measure.DistrictOccupiedBeds), () => new MeasureCondition(Measure.DistrictOccupiedBeds, "", Direction.Below, 50));
      yield return (_text.MeasureName(Measure.DistrictFreeBeds), () => new MeasureCondition(Measure.DistrictFreeBeds, "", Direction.Below, 5));
      yield return (_text.MeasureName(Measure.DistrictHomeless), () => new MeasureCondition(Measure.DistrictHomeless, "", Direction.Above, 0));
      if (readings.HasPower) {
        yield return (_text.T("Picker.Power"), null);
        yield return (_text.MeasureName(Measure.BatteryCharge), () => new MeasureCondition(Measure.BatteryCharge, "", Direction.Below, 20, 60));
        yield return (_text.MeasureName(Measure.PowerSupply), () => new MeasureCondition(Measure.PowerSupply, "", Direction.Below, 100));
        yield return (_text.MeasureName(Measure.PowerDemand), () => new MeasureCondition(Measure.PowerDemand, "", Direction.Above, 100));
        yield return (_text.MeasureName(Measure.PowerMet), () => new MeasureCondition(Measure.PowerMet, "", Direction.Below, 100));
        yield return (_text.MeasureName(Measure.PowerSurplus), () => new MeasureCondition(Measure.PowerSurplus, "", Direction.Below, 0));
        yield return (_text.MeasureName(Measure.BatteryStored), () => new MeasureCondition(Measure.BatteryStored, "", Direction.Below, 500));
        yield return (_text.MeasureName(Measure.BatteryCapacity), () => new MeasureCondition(Measure.BatteryCapacity, "", Direction.Below, 1000));
        if (readings.IsGenerator) {
          yield return (_text.MeasureName(Measure.OwnPowerOutput), () => new MeasureCondition(Measure.OwnPowerOutput, "", Direction.Below, 100));
        }
      }
      yield return (_text.T("Picker.Time"), null);
      yield return (_text.T("Palette.Season"), () => new SeasonCondition(Season.Temperate));
      yield return (_text.MeasureName(Measure.DaysUntilHazard), () => new MeasureCondition(Measure.DaysUntilHazard, "", Direction.Below, 2));
      yield return (_text.MeasureName(Measure.DaysUntilTemperate), () => new MeasureCondition(Measure.DaysUntilTemperate, "", Direction.Below, 1));
      yield return (_text.MeasureName(Measure.HazardDuration), () => new MeasureCondition(Measure.HazardDuration, "", Direction.Above, 5));
      yield return (_text.T("Palette.Hours"), () => new HoursCondition(6, 18));
      yield return (_text.T("Leaf.WorkingHours"), () => new WorkingHoursCondition(true));
      yield return (_text.MeasureName(Measure.DayNumber), () => new MeasureCondition(Measure.DayNumber, "", Direction.AtLeast, 10));
      yield return (_text.MeasureName(Measure.CycleNumber), () => new MeasureCondition(Measure.CycleNumber, "", Direction.AtLeast, 2));
      if (readings.HasIntakeWater || readings.HasOutletWater) {
        yield return (_text.T("Picker.Water"), null);
        // The intake's (upstream, only spot) first, then the outlet's (downstream).
        var water = new[] { (Measure.WaterDepth, Direction.Above, 1f), (Measure.WaterFlow, Direction.Above, 0.5f),
                            (Measure.WaterContamination, Direction.Below, 10f) };
        foreach (var outlet in new[] { false, true }) {
          if (outlet ? !readings.HasOutletWater : !readings.HasIntakeWater) {
            continue;
          }
          foreach (var (kind, direction, threshold) in water) {
            var measure = outlet ? WaterMeasures.Outlet(kind) : kind;
            var d = direction;
            var t = threshold;
            yield return (_text.MeasureName(measure, readings.WaterNaming), () => new MeasureCondition(measure, "", d, t));
          }
        }
        if (readings.HasStreamGauge) {
          yield return (_text.MeasureName(Measure.GreatestWaterDepth),
              () => new MeasureCondition(Measure.GreatestWaterDepth, "", Direction.Above, 1));
        }
      }
      yield return (_text.T("Picker.Other"), null);
      yield return (_text.MeasureName(Measure.SciencePoints), () => new MeasureCondition(Measure.SciencePoints, "", Direction.Above, 1000));
      if (SignalSources().Any()) {
        yield return (_text.T("Leaf.Signal"), () => new SignalCondition());
      }
      yield return (_text.T("Leaf.True"), () => new ConstantCondition(true));
      yield return (_text.T("Leaf.False"), () => new ConstantCondition(false));
      var locals = KnownVariables(false);
      var globals = KnownVariables(true);
      if (locals.Count + globals.Count > 0) {
        yield return (_text.T("Picker.VariablesRead"), null);
        foreach (var name in locals) {
          var n = name;
          yield return (n, () => new MeasureCondition(Measure.Variable, n, Direction.Above, 0));
        }
        foreach (var name in globals) {
          var n = name;
          yield return (_text.T("Picker.GlobalNamed", n), () => new MeasureCondition(Measure.GlobalVariable, n, Direction.Above, 0));
        }
      }
    }

    /// <summary>
    /// The variables the rules being edited name (set or read), and for global ones also those any building sets now.
    /// </summary>
    private List<string> KnownVariables(bool global) {
      var names = new HashSet<string>();
      var kind = global ? Settings.Global : Settings.Local;
      foreach (var action in _edit.Walk().SelectMany(e => e.Rule.Actions).Concat(_edit.Otherwise)) {
        if (Settings.Base(action.Setting) == kind && Settings.GoodOf(action.Setting) is { Length: > 0 } name) {
          names.Add(name);
        }
        if (Settings.IsVariable(action.Setting) && ValueOf(action) is { } expr) {
          foreach (var read in expr.Readings()) {
            if (read.Measure == (global ? Measure.GlobalVariable : Measure.Variable) && read.Good.Length > 0) {
              names.Add(read.Good);
            }
          }
        }
      }
      foreach (var m in _edit.AllNodes().OfType<MeasureCondition>()) {
        if (m.Measure == (global ? Measure.GlobalVariable : Measure.Variable) && m.Good.Length > 0) {
          names.Add(m.Good);
        }
      }
      if (global) {
        names.UnionWith(_globals.Names);
      }
      return names.OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>How much of a good this building's wonder asks for; null when it isn't one or doesn't ask.</summary>
    private int? WonderNeeds(string good) {
      var wonder = _building.Readings.Wonder;
      if (wonder) {
        foreach (var required in wonder.RequiredGoods) {
          if (required.Id == good) {
            return required.Amount;
          }
        }
      }
      return null;
    }

    private string DefaultGood() {
      var recipe = _building.GetComponent<Timberborn.Workshops.Manufactory>() is { } m && m ? m.CurrentRecipe : null;
      if (recipe != null && recipe.ProducesProducts) {
        return recipe.Products[0].Id;
      }
      return _goods.HasGood("Log") ? "Log" : _goods.Goods.FirstOrDefault() ?? "";
    }

    private static Label Caption(string text) {
      var caption = Skin.Text(text.ToUpperInvariant(), Skin.Small, Skin.Yellow, Skin.Bold);
      caption.style.marginTop = 6;
      return caption;
    }

    private void RenderProgram() {
      DefaultToAllDistricts();
      RefreshSignals();
      var offset = _program.scrollOffset;
      _program.Clear();
      RenderNow();
      var content = Layout.Column();
      Skin.Padding(content, 2, 4);
      content.userData = 12f;
      _program.Add(content);
      var entries = _edit.Walk();
      foreach (var entry in entries.Where(e => e.Depth == 0)) {
        Layout.Add(content, RenderRule(entry, entries));
      }
      Layout.Add(content, Slot(_text.T("Rule.Add"), () => {
        _edit.Rules.Add(new Rule(new Group(GroupKind.All)));
        Render();
      }));
      Layout.Add(content, RenderOtherwise());
      _program.schedule.Execute(() => _program.scrollOffset = offset);
    }

    /// <summary>A building without a doorway has no "this district": its district conditions say all districts.</summary>
    private void DefaultToAllDistricts() {
      if (_building.Readings.HasDistrict) {
        return;
      }
      foreach (var m in _edit.AllNodes().OfType<MeasureCondition>()) {
        if (DistrictMeasures.IsDistrict(m.Measure) && m.District.IsOwn) {
          m.District = DistrictScope.All;
        }
      }
    }

    /// <summary>The settlement's signal sources but this building's own.</summary>
    private IEnumerable<Automator> SignalSources() {
      var own = _building.GetComponent<Automator>();
      return _signals.Sources.Where(source => source != own);
    }

    /// <summary>Keeps the chosen sources' saved names (and ids, for rules from another game) as they are now.</summary>
    private void RefreshSignals() {
      foreach (var signal in _edit.AllNodes().OfType<SignalCondition>()) {
        var source = _signals.Find(signal.Id, signal.Name);
        if (source) {
          signal.Id = source.AutomatorId;
          signal.Name = source.AutomatorName;
        }
      }
    }

    private IEnumerable<(string, VisualElement, Action)> SignalChoices(SignalCondition signal) {
      foreach (var source in SignalSources().OrderBy(s => s.SortingKey)) {
        var chosen = source;
        var image = source.GetComponent<LabeledEntity>() is { } labeled ? Icon(labeled.Image) : null;
        yield return (source.AutomatorName, image, () => {
          signal.Id = chosen.AutomatorId;
          signal.Name = chosen.AutomatorName;
        });
      }
    }

    /// <summary>Most result tiles shown; the rest are counted in a last note.</summary>
    private const int MaxNowTiles = 6;

    /// <summary>Under the header: a tile per setting (its name, what it is now, which rule or the default set it).</summary>
    private void RenderNow() {
      _now.Clear();
      // Off: the header's button already says so, and there is nothing to show under it.
      _now.ToggleDisplayStyle(_enabled);
      if (!_enabled) {
        return;
      }
      if (_evaluation.Results.Count == 0) {
        Layout.Add(_now, Skin.Text(_text.T("Rule.NothingYet"), Skin.Small));
      }
      var ordered = _evaluation.Results.OrderBy(p => Settings.Rank(p.Key)).ToList();
      foreach (var pair in ordered.Take(MaxNowTiles)) {
        var by = pair.Value.Rule < 0 ? _text.T("Rule.ByDefault") : _text.T("Rule.ByRule", pair.Value.Number);
        // A variable: its value now (the building's, from its last round).
        var what = Settings.IsVariable(pair.Key)
            ? (_building.VariableValue(pair.Key) is { } v ? BlockText.VariableNumber(v) : "–")
            : _text.StateLabel(_building, pair.Key, pair.Value.State);
        var tile = Layout.Add(_now, Layout.Column());
        tile.userData = 0f;
        tile.style.flexBasis = 150;
        tile.style.minWidth = 0;
        tile.style.flexShrink = 1;
        tile.style.overflow = Overflow.Hidden;
        _skin.Chip(tile, pair.Key != Settings.Works || pair.Value.State == Settings.Work);
        Skin.Padding(tile, 4, 12);
        tile.Add(Skin.Text(SettingName(pair.Key).ToUpperInvariant(), Skin.Small, Skin.Yellow));
        tile.Add(Skin.Text(what, Skin.Normal, Skin.Bold));
        tile.Add(Skin.Text(by, Skin.Small));
        foreach (var line in tile.Query<Label>().ToList()) {
          line.style.whiteSpace = WhiteSpace.NoWrap;
          line.style.overflow = Overflow.Hidden;
          line.style.textOverflow = TextOverflow.Ellipsis;
        }
      }
      if (ordered.Count > MaxNowTiles) {
        var more = Layout.Add(_now, Skin.Text(_text.T("Panel.More", ordered.Count - MaxNowTiles), Skin.Small, Skin.Yellow));
        more.style.flexShrink = 0;
        more.style.whiteSpace = WhiteSpace.NoWrap;
      }
    }

    /// <summary>
    /// A rule on one row: [light, number] [its condition] [→ actions, ↑ ↓ ✕]; the rules inside it below, indented
    /// under the condition column.
    /// </summary>
    private VisualElement RenderRule(RuleEntry entry, List<RuleEntry> entries) {
      var rule = entry.Rule;
      var index = entry.Index;
      var siblings = _edit.ListOf(rule);
      var position = siblings.IndexOf(rule);
      var value = index < _evaluation.RuleValues.Count && _evaluation.RuleValues[index];
      var active = index < _evaluation.Active.Count && _evaluation.Active[index];
      var decides = _enabled && _evaluation.Results.Values.Any(r => r.Rule == index);

      if (_collapsed.Contains(rule)) {
        return RenderFoldedRule(entry, value, decides);
      }
      var box = Layout.Column();
      box.userData = 5f;
      if (entry.Depth % 2 == 0) {
        _skin.BrownBox(box);
      } else {
        _skin.Frame(box);
      }
      Skin.Padding(box, 9, 10);

      // The rule's first row: its light (a checkmark when it sets a setting now), its name (what the building's
      // panel shows for it; empty: "Rule 3"), and its commands as icons.
      var nameRow = Layout.Add(box, Layout.Row(6));
      nameRow.style.flexWrap = Wrap.NoWrap;
      nameRow.style.alignItems = Align.Center;
      GlyphButton(nameRow, "minus", _text.T("Rule.Fold"), () => _collapsed.Add(rule));
      var mark = Layout.Add(nameRow, decides ? _skin.Checkmark(RuleLight)
          : _skin.Light(!rule.Enabled || Evaluator.IsEmpty(rule.Condition) ? null : value, RuleLight));
      if (decides) {
        mark.tooltip = _text.T("Rule.Decides");
      } else if (value && !active && entry.Parent >= 0) {
        mark.tooltip = _text.T("Rule.OuterFalse", entries[entry.Parent].Number);
      }
      var defaultName = _text.T("Rule.DefaultName", entry.Number);
      var nameField = Layout.Add(nameRow, InputField(rule.Name.Length > 0 ? rule.Name : defaultName, text => {
        text = (text ?? "").Trim();
        rule.Name = text == defaultName ? "" : text;
      }, RuleNameLimit, 120, false));
      nameField.style.flexGrow = 1;
      nameField.style.flexShrink = 1;
      nameField.tooltip = _text.T("Rule.NameHint");
      RuleCommands(nameRow, rule, siblings, position);
      var row = Layout.Add(box, Layout.Row(RuleGap));
      row.style.flexWrap = Wrap.NoWrap;
      row.style.alignItems = Align.FlexStart;
      row.style.marginTop = 6;
      if (!rule.Enabled) {
        row.style.opacity = 0.5f;
      }

      // The body: the condition (with the rule's ↑ ↓ ✕ at its top right), and under it the actions on one row.
      var body = Layout.Add(row, Layout.Column());
      body.userData = 10f;
      body.style.flexGrow = 1;
      body.style.flexShrink = 1;
      body.style.minWidth = 0;
      var head = Layout.Add(body, Layout.Row(4));
      head.style.flexWrap = Wrap.NoWrap;
      head.style.alignItems = Align.FlexStart;
      var condition = Layout.Add(head, RenderGroup((Group) rule.Condition, root: true));
      condition.style.flexGrow = 1;
      condition.style.flexShrink = 1;
      condition.style.minWidth = 0;

      // The actions under the condition, drawn like it: an amber edge, a "Then" tag with "+ action" and
      // "+ rule inside" beside it, a line per action.
      var acts = Layout.Add(body, Layout.Column());
      acts.userData = 0f;
      acts.style.borderLeftWidth = 4;
      acts.style.borderLeftColor = Skin.Amber;
      var thenHead = Layout.Add(acts, Band(Layout.Row(6)));
      thenHead.style.flexWrap = Wrap.NoWrap;
      thenHead.style.alignItems = Align.Center;
      // A plain label, not a button-looking chip: bright while the rule sets a setting now, muted otherwise.
      var thenColor = decides ? Skin.Amber : ThenIdle;
      acts.style.borderLeftColor = thenColor;
      var thenTag = Layout.Add(thenHead, Skin.Text(_text.T("Rule.Then").ToUpperInvariant(), Skin.Normal, Skin.Bold));
      thenTag.style.color = thenColor;
      thenTag.style.letterSpacing = 3;
      thenTag.style.marginLeft = 4;
      Layout.Add(thenHead, Spacer());
      Layout.Add(thenHead, Slot(_text.T("Slot.Action"), () => OpenPicker(_text.T("Picker.Action"), ActionChoices(rule.Put))))
          .style.alignSelf = Align.Center;
      Layout.Add(thenHead, Slot(_text.T("Rule.AddInside"), () => {
        rule.Children.Add(new Rule(new Group(GroupKind.All)));
        Render();
      })).style.alignSelf = Align.Center;
      foreach (var action in rule.Actions.ToList()) {
        var a = action;
        SettingResult r = null;
        // Faded while this rule counts but another one (one inside it, or an earlier one) sets the setting.
        var overruled = _enabled && active && _evaluation.Results.TryGetValue(a.Setting, out r) && r.Rule >= 0 && r.Rule != index;
        var line = Layout.Add(acts, Lined(ActionLine(a, () => {
          rule.Actions.Remove(a);
          Render();
        }, overruled ? _text.T("Rule.Overruled", r.Number) : null), acts));
        line.style.alignSelf = Align.Stretch;
        Skin.Padding(line, 5, 10);
      }

      // Nested rules inside the "Then" edge, under its actions.
      foreach (var child in entries.Where(e => e.Parent == index)) {
        var nested = Layout.Add(acts, RenderRule(child, entries));
        nested.style.marginTop = 8;
        nested.style.marginLeft = nested.style.marginRight = 10;
      }
      return box;
    }

    private string NoticeKindLabel(string state) => _text.T(NoticeState.Parse(state).Kind switch {
      NoticeState.Alert => "State.NoticeAlert",
      NoticeState.Icon => "State.NoticeIcon",
      _ => "State.NoticeNone",
    });

    /// <summary>The "…" menu of a rule: disable, duplicate, move, delete.</summary>
    /// <summary>The rule's commands as icons on its name row: move, duplicate, turn off, then delete apart at the end.</summary>
    private void RuleCommands(VisualElement row, Rule rule, List<Rule> siblings, int position) {
      GlyphButton(row, "up", _text.T("Rule.MoveUp"), () => (siblings[position], siblings[position - 1]) = (siblings[position - 1], siblings[position]),
          position > 0);
      GlyphButton(row, "down", _text.T("Rule.MoveDown"), () => (siblings[position], siblings[position + 1]) = (siblings[position + 1], siblings[position]),
          position < siblings.Count - 1);
      GlyphButton(row, "copy", _text.T("Rule.Duplicate"), () => {
        var copy = new RuleSet();
        copy.Rules.Add(rule);
        siblings.Insert(position + 1, RuleText.Copy(copy).Rules[0]);
      });
      OnOffButton(row, rule);
      var delete = GlyphButton(row, "cross", _text.T("Rule.Delete"), () => siblings.RemoveAt(position));
      delete.style.marginLeft = 10;
    }

    /// <summary>The rule's on / off button: a green "On" while it applies, a red "Off" when it is turned off.</summary>
    private void OnOffButton(VisualElement row, Rule rule) {
      var button = Layout.Add(row, _skin.Button(_text.T(rule.Enabled ? "Rule.OnShort" : "Rule.DisableShort"), () => {
        FlushValues();
        rule.Enabled = !rule.Enabled;
        Render();
      }).Compact());
      button.tooltip = _text.T(rule.Enabled ? "Rule.Disable" : "Rule.Enable");
      button.style.minHeight = 26;
      button.style.minWidth = 38;
      Skin.Padding(button, 2, 6);
      button.Label.style.color = rule.Enabled ? new Color(0.45f, 0.95f, 0.55f) : new Color(1f, 0.45f, 0.4f);
    }

    /// <summary>A 26 px square button with a drawn icon, so every command is the same size and weight.</summary>
    private GameButton GlyphButton(VisualElement row, string kind, string tooltip, Action action, bool enabled = true) {
      var button = Layout.Add(row, _skin.Button("", () => {
        FlushValues();
        action();
        Render();
      }).Compact());
      button.tooltip = tooltip;
      button.style.minWidth = button.style.width = 26;
      button.style.minHeight = button.style.height = 26;
      Skin.Padding(button, 0, 0);
      button.style.justifyContent = Justify.Center;
      button.style.alignItems = Align.Center;
      var glyph = Glyph(kind);
      button.SetIcon(glyph);
      glyph.style.marginRight = 0;  // SetIcon leaves room for a label; there is none
      button.Label.ToggleDisplayStyle(false);
      button.SetEnabled(enabled);
      return button;
    }

    /// <summary>A 14 px icon drawn from bars: a chevron, a minus, a plus, a cross or two squares.</summary>
    private static VisualElement Glyph(string kind) {
      var color = kind == "cross" ? new Color(0.96f, 0.5f, 0.42f) : Skin.Highlight;
      var icon = new VisualElement();
      icon.style.width = icon.style.height = 14;
      icon.style.marginRight = 0;
      icon.pickingMode = PickingMode.Ignore;
      VisualElement Bar(float left, float top, float width, float height, float degrees = 0) {
        var bar = new VisualElement();
        bar.style.position = Position.Absolute;
        bar.style.left = left;
        bar.style.top = top;
        bar.style.width = width;
        bar.style.height = height;
        bar.style.backgroundColor = color;
        bar.style.rotate = new Rotate(new Angle(degrees));
        bar.pickingMode = PickingMode.Ignore;
        icon.Add(bar);
        return bar;
      }
      switch (kind) {
        case "minus":
          Bar(1, 6, 12, 2);
          break;
        case "plus":
          Bar(1, 6, 12, 2);
          Bar(6, 1, 2, 12);
          break;
        case "cross":
          Bar(1, 6, 12, 2, 45);
          Bar(1, 6, 12, 2, -45);
          break;
        case "up":
          Bar(0, 6, 9, 2, -45);
          Bar(5, 6, 9, 2, 45);
          break;
        case "down":
          Bar(0, 6, 9, 2, 45);
          Bar(5, 6, 9, 2, -45);
          break;
        default:
          for (var i = 0; i < 2; i++) {
            var square = new VisualElement();
            square.style.position = Position.Absolute;
            square.style.left = square.style.top = i * 4;
            square.style.width = square.style.height = 9;
            square.style.borderLeftWidth = square.style.borderRightWidth = square.style.borderTopWidth = square.style.borderBottomWidth = 2;
            square.style.borderLeftColor = square.style.borderRightColor = square.style.borderTopColor = square.style.borderBottomColor = color;
            if (i == 1) {
              square.style.backgroundColor = new Color(0.2f, 0.12f, 0.1f);
            }
            icon.Add(square);
          }
          break;
      }
      return icon;
    }

    /// <summary>A rule folded to one line: [light, number] when → actions, and a button to unfold it.</summary>
    private const int RuleNameLimit = 40;

    /// <summary>What the building's panel calls a rule: the player's name, else "Rule 3".</summary>
    internal string RuleName(Rule rule, string number) => rule.Name.Length > 0 ? rule.Name : _text.T("Rule.DefaultName", number);

    private VisualElement RenderFoldedRule(RuleEntry entry, bool value, bool decides) {
      var rule = entry.Rule;
      var box = Layout.Row(RuleGap);
      box.style.flexWrap = Wrap.NoWrap;
      if (entry.Depth % 2 == 0) {
        _skin.BrownBox(box);
      } else {
        _skin.Frame(box);
      }
      Skin.Padding(box, 7, 10);
      GlyphButton(box, "plus", _text.T("Rule.Unfold"), () => _collapsed.Remove(rule));
      var number = Layout.Add(box, Layout.Row(4));
      number.style.flexWrap = Wrap.NoWrap;
      number.style.minWidth = 0f;
      number.style.flexShrink = 0;
      Layout.Add(number, decides ? _skin.Checkmark(RuleLight) : _skin.Light(!rule.Enabled || Evaluator.IsEmpty(rule.Condition) ? null : value, RuleLight));
      // Folded, a rule is its name.
      var summary = Layout.Add(box, Skin.Text(RuleName(rule, entry.Number), Skin.Normal, Skin.Bold));
      summary.style.flexGrow = 1;
      summary.style.flexShrink = 1;
      summary.style.minWidth = 0;
      summary.style.whiteSpace = WhiteSpace.NoWrap;
      summary.style.overflow = Overflow.Hidden;
      summary.style.textOverflow = TextOverflow.Ellipsis;
      if (!rule.Enabled) {
        box.style.opacity = 0.6f;
      }
      OnOffButton(box, rule);
      return box;
    }

    /// <summary>The default of every setting the rules name, on one line; faded while a rule sets it.</summary>
    private VisualElement RenderOtherwise() {
      var row = Layout.Row(6);
      row.style.alignItems = Align.Center;
      _skin.GreenBox(row);
      Skin.Padding(row, 5, 10);
      var title = Layout.Add(row, Skin.Text(_text.T("Rule.Otherwise"), Skin.Normal, Skin.Bold));
      title.tooltip = _text.T("Rule.OtherwiseHint");
      Layout.Add(row, Skin.Text("→", Skin.Normal, Skin.Bold, Skin.Yellow));
      if (_edit.Otherwise.Count == 0) {
        Layout.Add(row, Skin.Text(_text.T("Rule.NoDefaults"), Skin.Small));
      }
      foreach (var action in _edit.Otherwise) {
        SettingResult r = null;
        var overruled = _enabled && _evaluation.Results.TryGetValue(action.Setting, out r) && r.Rule >= 0;
        Layout.Add(row, ActionLine(action, null, overruled ? _text.T("Rule.Overruled", r.Number) : null));
      }
      return row;
    }

    private void SwapRules(List<Rule> rules, int a, int b) {
      (rules[a], rules[b]) = (rules[b], rules[a]);
      Render();
    }

    /// <summary>
    /// An action as a line, like a condition: [icon] Setting [state ▾] ✕. The state button picks another state
    /// (or removes it); faded with a tooltip while another rule sets the setting.
    /// </summary>
    private VisualElement ActionLine(RuleAction action, Action remove, string overruledBy) {
      var line = Layout.Row(6);
      line.style.flexWrap = Wrap.NoWrap;
      line.style.alignSelf = Align.FlexStart;
      line.style.maxWidth = Length.Percent(100);
      Skin.Padding(line, 1, 4);
      var icon = ActionIcon(action, 18);
      if (icon != null) {
        icon.style.flexShrink = 0;
        if (action.Setting == Settings.Notice && NoticeBadge.IsBadge(NoticeState.Parse(action.State).Sprite)) {
          icon.tooltip = _text.T("Picker.MakeIcon");
          icon.RegisterCallback<ClickEvent>(_ => {
            _skin.ClickSound();
            OpenBadgePicker(action);
          });
        }
        Layout.Add(line, icon);
      }
      Layout.Add(line, Skin.Text(SettingName(action.Setting), Skin.Normal, Skin.Bold)).style.flexShrink = 0;
      if (_building.Locked(action.Setting)) {
        // Dev mode only: shown, not changed (it can still be removed).
        var state = Layout.Add(line, Skin.Text(_building.StateLabel(action.Setting, action.State), Skin.Normal, Skin.Yellow));
        state.tooltip = _text.T(action.Setting == Settings.Color && _building.ColorLocked
            ? "Editor.ColorLocked" : "Editor.DevOnly");
      } else if (Settings.IsVariable(action.Setting)) {
        VariableAction(line, action);
      } else if (_building.Target(action.Setting) is INumberTarget number) {
        NumberAction(line, action, number);
      } else {
        // A warning's button names only its kind (Icon, Icon and alert, None): its text has a field of its own.
        var stateText = action.Setting == Settings.Notice ? NoticeKindLabel(action.State)
            : _building.StateLabel(action.Setting, action.State);
        var state = Layout.Add(line, Choice(stateText, SettingName(action.Setting),
            () => StateChoices(action), amber: true));
        state.style.flexShrink = 1;
        if (action.Setting == Settings.Notice && NoticeState.Parse(action.State).Shown) {
          NoticeTextField(line, action);
        }
      }
      if (overruledBy != null) {
        line.style.opacity = 0.55f;
        line.tooltip = overruledBy;
      }
      if (remove != null) {
        Layout.Add(line, Spacer());
        var cross = Layout.Add(line, _skin.Cross(16, remove));
        cross.tooltip = _text.T("Picker.RemoveAction");
      }
      EvenAll(line);
      return line;
    }

    /// <summary>
    /// A number action (floodgate height, fill depth, outflow limit): [No limit] toggle when the setting has one, and
    /// − value + (typed or stepped, any value from 0 to the building's maximum) while it is a number.
    /// </summary>
    private void NumberAction(VisualElement line, RuleAction action, INumberTarget number) {
      if (action.Setting == Settings.Floodgate) {
        var globals = KnownVariables(true);
        var name = action.State.StartsWith(LogicBuilding.GlobalHeightPrefix, StringComparison.Ordinal)
            ? action.State.Substring(LogicBuilding.GlobalHeightPrefix.Length) : null;
        if (name != null) {
          Layout.Add(line, Skin.Text(_text.T("State.GlobalHeight", name), Skin.Small));
          Layout.Add(line, _skin.Button(_text.T("State.FixedHeight"), () => {
            action.State = number.IdOf(number.ValueOf(_building.Observed(action.Setting)) ?? 0f);
            Render();
          }));
          return;
        }
        if (globals.Count > 0) {
          Layout.Add(line, Choice(_text.T("State.UseGlobal"), _text.T("State.UseGlobal"),
              () => globals.Select(n => (n, (VisualElement) null,
                  (Action) (() => action.State = LogicBuilding.GlobalHeightPrefix + n))), amber: true));
        }
      }
      var value = number.ValueOf(action.State);
      if (number.Other != null) {
        Layout.Add(line, _skin.Button(number.Label(number.Other), () => {
          action.State = value.HasValue
              ? number.Other
              : number.IdOf(number.ValueOf(_building.Current(action.Setting)) ?? Mathf.Clamp(1f, number.Min, number.Max));
          Render();
        }, selected: !value.HasValue));
      }
      if (!value.HasValue) {
        return;
      }
      var current = value.Value;
      Layout.Add(line, SettingStepper(number, () => current, v => action.State = number.IdOf(v)));
      // "Closed" for a valve at 0, beside the number.
      var label = number.Label(action.State);
      if (current <= 0f && number.Other != null) {
        Layout.Add(line, Skin.Text(label, Skin.Small, Skin.Yellow));
      }
    }

    /// <summary>The states of an action's setting.</summary>
    private IEnumerable<(string, VisualElement, Action)> StateChoices(RuleAction action) =>
        action.Setting == Settings.Notice ? NoticeChoices(action) : StateOptionChoices(action);

    /// <summary>
    /// A warning: its kind (none, icon, icon and alert), then the game's status icons, then its text (the game's
    /// input box); each keeps the other two.
    /// </summary>
    private IEnumerable<(string, VisualElement, Action)> NoticeChoices(RuleAction action) {
      var notice = NoticeState.Parse(action.State);
      foreach (var option in _building.Options(Settings.Notice)) {
        var kind = option.Id;
        var state = notice.WithKind(kind).ToString();
        yield return (option.Label, ActionIcon(new RuleAction(Settings.Notice, state), 24), () => action.State = state);
      }
      yield return (_text.T("Picker.OwnIcon"), null, null);
      var made = NoticeBadge.TryParse(notice.Sprite, out var current) ? current : NoticeBadge.Default;
      yield return (_text.T("Picker.MakeIconButton"), BadgeIcon(made), () => Later(() => OpenBadgePicker(action)));
      yield return (_text.T("Picker.NoticeIcon"), null, null);
      foreach (var name in NoticeTarget.Sprites) {
        var sprite = StatusSprite(name);
        if (sprite == null) {
          continue;
        }
        var n = name;
        var shown = notice.Shown ? notice : notice.WithKind(NoticeState.Icon);
        yield return (_text.T("Sprite." + name), Icon(sprite), () => action.State = shown.WithSprite(n).ToString());
      }
      if (notice.Shown) {
        (string, VisualElement, Action) Shown(string label, bool onTop) =>
            ((notice.OnTop == onTop ? SelectedMark.ToString() : "") + label, null, () => {
              action.State = notice.WithOnTop(onTop).ToString();
              Later(() => OpenPicker(SettingName(Settings.Notice), NoticeChoices(action)));
            });
        yield return (_text.T("Picker.NoticeShown"), null, null);
        yield return Shown(_text.T("Picker.NoticeAlongside"), false);
        yield return Shown(_text.T("Picker.NoticeOnTop"), true);
      }
      foreach (var choice in SoundChoices(action)) {
        yield return choice;
      }
      yield return (_text.T("Picker.NoticeText"), null, null);
      yield return (_text.T("Picker.EditText"), null, () => EditNoticeText(action));
      if (notice.Text.Length > 0) {
        yield return (_text.T("Picker.DefaultText"), null, () => action.State = notice.WithText("").ToString());
      }
    }

    /// <summary>
    /// The warning's sound: none, the game's speaker sounds, the player's own; then once / repeat and everywhere /
    /// near the building. The current ones are marked; a pick plays the sound and keeps the picker open.
    /// </summary>
    private IEnumerable<(string, VisualElement, Action)> SoundChoices(RuleAction action) {
      var notice = NoticeState.Parse(action.State);
      var shown = notice.Shown ? notice : notice.WithKind(NoticeState.Icon);
      var sound = notice.Sound;
      (string, VisualElement, Action) Choice(string label, bool selected, NoticeSound next) =>
          ((selected ? SelectedMark.ToString() : "") + label, null, () => {
            action.State = (next.Plays ? shown : notice).WithSound(next).ToString();
            if (next.Plays && next.Id != sound.Id) {
              _sounds.Start(_building.GameObject, next.WithRepeat(false).WithNear(false));
            }
            Later(() => OpenPicker(SettingName(Settings.Notice), NoticeChoices(action)));
          });
      yield return (_text.T("Picker.NoticeSound"), null, null);
      var playing = sound.Plays ? sound : new NoticeSound("", false, false);
      yield return Choice(_text.T("Picker.NoSound"), !sound.Plays, NoticeSound.None);
      foreach (var id in _sounds.BuiltIn) {
        yield return Choice(_sounds.Name(id), sound.Id == id, playing.WithId(id));
      }
      var own = _sounds.Custom.ToList();
      if (own.Count > 0) {
        yield return (_text.T("Picker.OwnSounds"), null, null);
        foreach (var id in own) {
          yield return Choice(_sounds.Name(id), sound.Id == id, playing.WithId(id));
        }
      }
      if (!sound.Plays) {
        yield break;
      }
      yield return (_text.T("Picker.SoundPlays"), null, null);
      yield return Choice(_text.T("Picker.SoundOnce"), !sound.Repeat, sound.WithRepeat(false));
      yield return Choice(_text.T("Picker.SoundRepeat"), sound.Repeat, sound.WithRepeat(true));
      yield return Choice(_text.T("Picker.SoundEverywhere"), !sound.Near, sound.WithNear(false));
      yield return Choice(_text.T("Picker.SoundNear"), sound.Near, sound.WithNear(true));
    }

    /// <summary>A choice label starting with this is drawn selected (the mark is not shown).</summary>
    private const char SelectedMark = '\u0001';

    /// <summary>A shown warning's text, typed on its line (empty or the default text: the default).</summary>
    private void NoticeTextField(VisualElement line, RuleAction action) {
      var notice = NoticeState.Parse(action.State);
      var fallback = _text.T("Status.Notice");
      var field = Layout.Add(line, InputField(notice.Text.Length > 0 ? notice.Text : fallback, text => {
        text = (text ?? "").Trim();
        action.State = NoticeState.Parse(action.State).WithText(text == fallback ? "" : text).ToString();
      }, NoticeTextLimit, 140, false));
      field.style.flexGrow = 1;
      field.style.flexShrink = 1;
      field.tooltip = _text.T("Picker.NoticeTextMessage");
    }

    /// <summary>Runs after the current click is handled (the picker that sent it closed, the editor redrawn).</summary>
    private void Later(Action action) => _root.schedule.Execute(action);

    private VisualElement BadgeIcon(NoticeBadge badge) => Icon(_badges.Sprite(badge, BadgeMaker.Preview));

    /// <summary>
    /// Making a warning icon: shape, ring colour, centre, then the symbol (none, a game status icon's centre, a good),
    /// each shown as the icon it would make. A pick keeps the picker open on the new icon; Accept closes it.
    /// </summary>
    private void OpenBadgePicker(RuleAction action) =>
        OpenPicker(_text.T("Picker.MakeIcon"), BadgeChoices(action), _text.T("Picker.Accept"));

    private IEnumerable<(string, VisualElement, Action)> BadgeChoices(RuleAction action) {
      var notice = NoticeState.Parse(action.State);
      var shown = notice.Shown ? notice : notice.WithKind(NoticeState.Icon);
      var badge = NoticeBadge.TryParse(notice.Sprite, out var b) ? b : NoticeBadge.Default;
      (string, VisualElement, Action) Choice(string label, NoticeBadge next) => (label, BadgeIcon(next), () => {
        action.State = shown.WithSprite(next.ToString()).ToString();
        Later(() => OpenBadgePicker(action));
      });
      yield return (_text.T("Badge.Shape"), null, null);
      foreach (var shape in NoticeBadge.Shapes) {
        yield return Choice(_text.T("Badge." + shape), badge.WithShape(shape));
      }
      yield return (_text.T("Badge.Ring"), null, null);
      foreach (var ring in NoticeBadge.Rings) {
        yield return Choice(_text.T("Badge." + ring), badge.WithRing(ring));
      }
      yield return (_text.T("Badge.Centre"), null, null);
      foreach (var centre in NoticeBadge.Centres) {
        yield return Choice(_text.T("Badge." + centre), badge.WithCentre(centre));
      }
      yield return (_text.T("Badge.Symbol"), null, null);
      yield return Choice(_text.T("Badge.NoSymbol"), badge.WithSymbol(""));
      foreach (var name in NoticeTarget.Sprites) {
        if (StatusSprite(name) != null) {
          yield return Choice(_text.T("Sprite." + name), badge.WithSymbol(NoticeBadge.StatusSymbol + name));
        }
      }
      var listed = new HashSet<string>();
      foreach (var group in _goodGroups.GoodGroupSpecs) {
        var goods = _goods.GetGoodsForGroup(group.Id).Select(id => _goods.GetGood(id)).OrderBy(g => g.GoodOrder).ToList();
        if (goods.Count == 0) {
          continue;
        }
        yield return (group.DisplayName.Value, null, null);
        foreach (var good in goods) {
          listed.Add(good.Id);
          yield return Choice(good.PluralDisplayName.Value, badge.WithSymbol(NoticeBadge.GoodSymbol + good.Id));
        }
      }
      var rest = _goods.Goods.Where(id => !listed.Contains(id)).ToList();
      if (rest.Count > 0) {
        yield return (_text.T("Picker.OtherGoods"), null, null);
      }
      foreach (var id in rest) {
        yield return Choice(_goods.GetGood(id).PluralDisplayName.Value, badge.WithSymbol(NoticeBadge.GoodSymbol + id));
      }
    }

    /// <summary>The game's text box, over the editor; Enter keeps the text, Escape drops it.</summary>
    private void EditNoticeText(RuleAction action) {
      var notice = NoticeState.Parse(action.State);
      var builder = _inputBox.Create()
          .SetLocalizedMessage(BlockText.Prefix + "Picker.NoticeTextMessage")
          .SetDefaultValue(notice.Text.Length > 0 ? notice.Text : _text.T("Status.Notice"))
          .SetConfirmButton(text => {
            text = (text ?? "").Trim();
            var changed = notice.Shown ? notice : notice.WithKind(NoticeState.Icon);
            action.State = changed.WithText(text == _text.T("Status.Notice") ? "" : text).ToString();
            Render();
          });
      builder.Show();
      // The game's box stops at 24 characters (it is made for names): allow a sentence.
      if (typeof(InputBoxShower.Builder).GetField("_input",
              System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
          ?.GetValue(builder) is TextField field) {
        field.maxLength = NoticeTextLimit;
      }
    }

    private Sprite StatusSprite(string name) {
      if (!_statusSpriteCache.TryGetValue(name, out var sprite)) {
        try {
          sprite = _statusSprites.LoadSprite(name);
        } catch (Exception) {
          sprite = null;
        }
        _statusSpriteCache[name] = sprite;
      }
      return sprite;
    }

    private IEnumerable<(string, VisualElement, Action)> StateOptionChoices(RuleAction action) {
      foreach (var option in _building.Options(action.Setting)) {
        var id = option.Id;
        yield return (option.Label, ActionIcon(new RuleAction(action.Setting, id), 24), () => action.State = id);
      }
      if (action.Setting == Settings.Color) {
        yield return (_text.T("Color.Custom"), ColorSwatch(action.State, 24), () => Later(() => EditCustomColor(action)));
      }
    }

    private void EditCustomColor(RuleAction action, Action accepted = null) {
      _inputBox.Create()
          .SetLocalizedMessage(BlockText.Prefix + "Color.EnterHex")
          .SetDefaultValue(ColorTarget.TryParse(action.State, out var color) ? "#" + ColorTarget.HexOf(color).ToUpperInvariant() : "#FFFFFF")
          .SetConfirmButton(text => {
            if (BeaverLogic.Core.HexColor.TryNormalize(text, out var hex)) {
              action.State = ColorTarget.CustomPrefix + hex;
              accepted?.Invoke();
            } else {
              _messageText = _text.T("Color.InvalidHex");
            }
            Render();
          }).Show();
    }

    /// <summary>
    /// The game's picture for an action: the recipe's icon, the work / pause / gate / workers / hauling / emptying
    /// icons, beaver / bot, the plant (faded icons for "not prioritized", "keep" and "no priority"), bars for a priority; null for floodgate heights.
    /// </summary>
    /// <summary>The icon of a setting's state for the building panel (the editor is closed: borrow its helpers).</summary>
    internal VisualElement PanelIcon(LogicBuilding building, RuleAction action, float size) {
      var previous = _building;
      _building = building;
      try {
        return ActionIcon(action, size);
      } finally {
        _building = previous;
      }
    }

    /// <summary>A square of the light's colour (the default one: a grey outline).</summary>
    private static VisualElement ColorSwatch(string state, float size) {
      var swatch = new VisualElement();
      swatch.style.width = swatch.style.height = size - 2;
      swatch.style.flexShrink = 0;
      Skin.Rimmed(swatch, Skin.Rim, 1, 3);
      if (ColorTarget.TryParse(state ?? "", out var color)) {
        swatch.style.backgroundColor = color;
      }
      return swatch;
    }

    /// <summary>A variable's icon: an italic x in a small rimmed box.</summary>
    private static VisualElement VariableIcon(float size) {
      var box = new VisualElement();
      box.style.width = box.style.height = size - 2;
      box.style.flexShrink = 0;
      box.style.justifyContent = Justify.Center;
      box.style.alignItems = Align.Center;
      Skin.Rimmed(box, Skin.Rim, 1, 3);
      var x = Skin.Text("x", Skin.Small, Skin.Bold);
      x.style.unityFontStyleAndWeight = FontStyle.BoldAndItalic;
      x.style.color = Skin.Highlight;
      x.style.top = -2;  // a lowercase x sits on the baseline: lift it into the middle of the box
      x.style.position = Position.Relative;
      box.Add(x);
      return box;
    }

    private VisualElement ActionIcon(RuleAction action, float size) {
      if (action.Setting == Settings.Lever) {
        return _skin.Light(action.State == "on", size);
      }
      if (action.Setting == Settings.Color) {
        return ColorSwatch(action.State, size);
      }
      if (Settings.IsVariable(action.Setting)) {
        return VariableIcon(size);  // its name isn't a good, even when it reads like one
      }
      if (action.Setting == Settings.Recipe) {
        var manufactory = _building.GetComponent<Manufactory>();
        var sprite = manufactory ? manufactory.ProductionRecipes.FirstOrDefault(r => r.Id == action.State)?.UIIcon?.Value : null;
        if (sprite == null) {
          return null;
        }
        var recipe = new Image { sprite = sprite };
        recipe.style.width = recipe.style.height = size;
        return recipe;
      }
      if (action.Setting == Settings.Priority) {
        return PriorityBars(Array.IndexOf(PriorityTarget.Ids, action.State) + 1, size);
      }
      if (action.Setting == Settings.Notice) {
        var notice = NoticeState.Parse(action.State);
        var sprite = NoticeBadge.TryParse(notice.Sprite, out var badge)
            ? _badges.Sprite(badge, BadgeMaker.Preview)
            : StatusSprite(NoticeTarget.SpriteOf(notice));
        if (sprite == null) {
          return null;
        }
        var sign = new Image { sprite = sprite };
        sign.style.width = sign.style.height = size;
        if (!notice.Shown) {
          sign.tintColor = new Color(1f, 1f, 1f, 0.3f);
        }
        return sign;
      }
      if (Settings.GoodOf(action.Setting) is { } settingGood) {
        return GoodIcon(settingGood, size);
      }
      if (action.Setting == Settings.StoredGood) {
        return GoodIcon(action.State, size);
      }
      if (action.Setting is Settings.Planting or Settings.Gathering) {
        var good = _building.Target(action.Setting) switch {
          PlantingTarget p => p.GoodOf(action.State),
          GatheringTarget g => g.GoodOf(action.State),
          _ => null,
        };
        var plantSprite = !string.IsNullOrEmpty(good) && _goods.HasGood(good)
            ? _goodDescriber.GetIcon(good)
            : (_building.Target(action.Setting) as PlantingTarget)?.IconOf(action.State);
        if (plantSprite != null) {
          var plant = new Image { sprite = plantSprite };
          plant.style.width = plant.style.height = size;
          return plant;
        }
        // "No priority": the game's planting / gathering icon, faded.
        var none = _skin.Image("UI/Images/Game/" + (action.Setting == Settings.Planting ? "ico-planting" : "ico-harvesting"));
        if (none == null) {
          return null;
        }
        var noneImage = new Image { image = none, tintColor = new Color(1f, 1f, 1f, 0.3f) };
        noneImage.style.width = noneImage.style.height = size;
        return noneImage;
      }
      var (path, faded) = action.Setting switch {
        Settings.Works => ("pause-button-unpaused-bare", false),
        Settings.Gate or Settings.Regulator =>
            (action.State == GateTarget.Open ? "ico-gate-open" : "ico-gate-closed", false),
        Settings.FarmWork => (action.State == FarmWorkTarget.Planting ? "ico-planting" : "ico-harvesting", false),
        Settings.DistrictWorkerType => (action.State == WorkerTypeTarget.Bot ? "ico-bot" : "ico-beavers", false),
        Settings.Workers => ("ico-workers", false),
        Settings.WorkerType => (action.State == WorkerTypeTarget.Bot ? "ico-bot" : "ico-beavers", false),
        Settings.Haulers => ("prioritize-hauling", action.State != HaulersTarget.On),
        // The storage's own mode icons; a building that can only be marked for emptying: the empty icon, faded for "keep".
        Settings.Emptying when _building.Target(Settings.Emptying) is EmptyingTarget { HasModes: true } => (action.State switch {
            EmptyingTarget.Empty => "empty-icon",
            EmptyingTarget.Obtain => "obtain-icon",
            EmptyingTarget.Supply => "supply-icon",
            _ => "accept-icon",
        }, false),
        Settings.Emptying => ("empty-icon", action.State != EmptyingTarget.Empty),
        _ => (null, false),
      };
      var texture = path == null ? null : _skin.Image("UI/Images/Game/" + path);
      if (texture == null) {
        return null;
      }
      var image = new Image { image = texture };
      image.style.width = image.style.height = size;
      if (path == "pause-button-unpaused-bare") {
        // The game's pause toggle shows "‖ ▷": its left half (the bars) for Pause, its right half (play) for Work.
        image.uv = new Rect(action.State == Settings.Work ? 0.5f : 0f, 0f, 0.5f, 1f);
        image.style.width = size / 2f;
      }
      if (faded) {
        image.tintColor = new Color(1f, 1f, 1f, 0.3f);
      }
      return image;
    }

    /// <summary>Five rising bars, <paramref name="level"/> of them lit: a work priority.</summary>
    private static VisualElement PriorityBars(int level, float size) {
      var bars = new VisualElement();
      bars.style.flexDirection = FlexDirection.Row;
      bars.style.alignItems = Align.FlexEnd;
      bars.style.width = bars.style.height = size;
      bars.style.justifyContent = Justify.SpaceBetween;
      for (var i = 1; i <= 5; i++) {
        var bar = new VisualElement();
        bar.style.width = size / 6.5f;
        bar.style.height = size * (0.2f + 0.16f * i);
        bar.style.backgroundColor = i <= level ? Skin.Highlight : new Color(0, 0, 0, 0.45f);
        bars.Add(bar);
      }
      return bars;
    }

    /// <summary>"+ condition" (opens the conditions picker) and "+ logic" (adds "All of these" at once).</summary>
    private VisualElement NodeSlots(Action<Node> put) {
      var row = Layout.Row(6);
      Layout.Add(row, Slot(_text.T("Slot.Condition"), () => OpenPicker(_text.T("Picker.Condition"), ConditionChoices(put))));
      Layout.Add(row, Slot(_text.T("Slot.Logic"), () => {
        put(new Group(GroupKind.All));
        Render();
      }));
      return row;
    }

    /// <summary>The conditions this building has.</summary>
    private IEnumerable<(string, VisualElement, Action)> ConditionChoices(Action<Node> put) {
      foreach (var (name, factory) in ConditionFactories()) {
        var f = factory;
        yield return (name, null, f == null ? null : () => put(f()));
      }
    }

    /// <summary>Every action this building has, a caption per setting, for a click on an empty "+ action".</summary>
    private IEnumerable<(string, VisualElement, Action)> ActionChoices(Action<RuleAction> put) {
      string group = null;
      foreach (var setting in _building.Offered) {
        // A setting per good (the district's import / export): one caption, then a button per good.
        if (Settings.GoodOf(setting) is { } good) {
          var kind = Settings.Base(setting);
          if (kind != group) {
            group = kind;
            yield return (_text.T("Setting." + kind + ".Group"), null, null);
          }
          var perGood = new RuleAction(setting, _building.Current(setting));
          yield return (_text.GoodName(good), GoodIcon(good, 24), () => put(perGood));
          continue;
        }
        yield return (SettingName(setting), null, null);
        foreach (var option in _building.Options(setting)) {
          // The caption names the setting: the button shows only the state.
          var action = new RuleAction(setting, option.Id);
          yield return (option.Label, ActionIcon(action, 24), () => put(action));
        }
        if (setting == Settings.Color) {
          var custom = new RuleAction(setting, "ffffff");
          yield return (_text.T("Color.Custom"), ColorSwatch(custom.State, 24),
              () => Later(() => EditCustomColor(custom, () => put(custom))));
        }
      }
      foreach (var global in new[] { false, true }) {
        var g = global;
        yield return (_text.T(g ? "Picker.GlobalVariables" : "Picker.Variables"), null, null);
        foreach (var name in KnownVariables(g)) {
          var setting = Settings.VariableOf(name, g);
          yield return (name, null, () => put(new RuleAction(setting, "0")));
        }
        yield return (_text.T(g ? "Picker.NewGlobal" : "Picker.NewVariable"), null,
            () => Later(() => AskVariableName(g, put)));
      }
    }

    /// <summary>The game's text box for a new variable's name; its action starts at 0.</summary>
    private void AskVariableName(bool global, Action<RuleAction> put) {
      _inputBox.Create()
          .SetLocalizedMessage(BlockText.Prefix + (global ? "Picker.GlobalNameMessage" : "Picker.VariableNameMessage"))
          .SetDefaultValue("")
          .SetConfirmButton(text => {
            var name = VariableNames.Clean(text);
            if (name.Length == 0) {
              return;
            }
            put(new RuleAction(Settings.VariableOf(name, global), "0"));
            Render();
          })
          .Show();
    }

    // ---------------------------------------------------------------- variable values

    /// <summary>The value being edited for a variable action (parsed once, then changed in place); null for "keep".</summary>
    private ValueExpr ValueOf(RuleAction action) {
      if (_values.TryGetValue(action, out var expr)) {
        return expr;
      }
      if (!ValueExpr.TryParse(action.State, out expr)) {
        return null;
      }
      _values[action] = expr;
      return expr;
    }

    /// <summary>Puts a new state on a variable action ("keep", or a value), dropping the one being edited.</summary>
    private void SetValueState(RuleAction action, string state) {
      _values.Remove(action);
      action.State = state;
    }

    /// <summary>Writes the values being edited back into their actions' states.</summary>
    private void FlushValues() {
      foreach (var pair in _values) {
        pair.Key.State = pair.Value.ToString();
      }
    }

    /// <summary>"= [A ▾] [+ ▾] [B ▾]", or "= keep its value ▾".</summary>
    private void VariableAction(VisualElement line, RuleAction action) {
      Layout.Add(line, Skin.Text("=", Skin.Normal, Skin.Bold, Skin.Yellow));
      var expr = ValueOf(action);
      if (expr == null) {
        Layout.Add(line, Choice(_text.T("Var.Keep"), SettingName(action.Setting), () => new (string, VisualElement, Action)[] {
            (_text.T("Var.Keep"), null, () => SetValueState(action, ValueExpr.Keep)),
            (_text.T("Var.SetValue"), null, () => SetValueState(action, "0")),
        }, amber: true));
        return;
      }
      OperandField(line, expr.A, o => expr.A = o);
      Layout.Add(line, Choice(expr.Op == ValueOp.None ? _text.T("Op.Pick") : _text.T("Op." + expr.Op), _text.T("Picker.Op"),
          () => OpChoices(action, expr)));
      if (expr.Op != ValueOp.None) {
        OperandField(line, expr.B, o => expr.B = o);
      }
    }

    private IEnumerable<(string, VisualElement, Action)> OpChoices(RuleAction action, ValueExpr expr) {
      foreach (ValueOp op in Enum.GetValues(typeof(ValueOp))) {
        var o = op;
        yield return (_text.T("Op." + op + ".Choice"), null, () => {
          expr.Op = o;
          expr.B = o == ValueOp.None ? null : expr.B ?? Operand.Of(o is ValueOp.Multiply or ValueOp.Divide ? 1 : 0);
        });
      }
      yield return ("", null, null);
      yield return (_text.T("Var.Keep"), null, () => SetValueState(action, ValueExpr.Keep));
    }

    /// <summary>
    /// One side of a value: a typed number with a ▾ to read something instead, or a reading's chips (what it reads,
    /// its good, district, days; a variable's name and how a global one combines).
    /// </summary>
    private void OperandField(VisualElement line, Operand operand, Action<Operand> replace) {
      if (operand.IsNumber) {
        Layout.Add(line, NumberField(BlockText.VariableNumber(operand.Number), typed => {
          if (NumberInput.TryParse(typed, false, out var v)) {
            operand.Number = v;
          }
        }));
        Layout.Add(line, Choice("", _text.T("Picker.Operand"), () => OperandChoices(replace)));
        return;
      }
      var m = operand.Reading;
      Layout.Add(line, Choice(VariableMeasures.IsVariable(m.Measure) ? _text.MeasureName(m.Measure)
          : _text.MeasureName(m.Measure, _building.Readings.WaterNaming), _text.T("Picker.Operand"), () => OperandChoices(replace),
          amber: true));
      ReadingChips(line, m);
    }

    /// <summary>A number, then everything a condition can read here, under the same captions.</summary>
    private IEnumerable<(string, VisualElement, Action)> OperandChoices(Action<Operand> replace) {
      yield return (_text.T("Picker.Number"), null, null);
      yield return (_text.T("Picker.ANumber"), null, () => replace(Operand.Of(0)));
      string caption = null;
      foreach (var (label, make) in ConditionFactories()) {
        if (make == null) {
          caption = label;
          continue;
        }
        if (make() is not MeasureCondition) {
          continue;
        }
        if (caption != null) {
          yield return (caption, null, null);
          caption = null;
        }
        var f = make;
        yield return (label, null, () => replace(Operand.Of((MeasureCondition) f())));
      }
    }

    /// <summary>The chips after a reading's name: its good or need, district and days; a variable's name and combine.</summary>
    private void ReadingChips(VisualElement tile, MeasureCondition m) {
      if (VariableMeasures.IsVariable(m.Measure)) {
        if (m.Measure == Measure.GlobalVariable) {
          Layout.Add(tile, Choice(_text.CombineName(m.Combine), _text.T("Picker.Combine"), () => CombineChoices(m)));
        }
        Layout.Add(tile, Choice(m.Good, _text.T("Picker.VariableName"), () => VariableNameChoices(m)));
        return;
      }
      if (BlockText.HasGood(m.Measure)) {
        Layout.Add(tile, GoodChip(m));
      }
      if (m.Measure == Measure.DistrictNeed) {
        Layout.Add(tile, Choice(_text.NeedName(m.Good), _text.T("Picker.Need"), () => NeedChoices(m)));
      }
      if (DistrictMeasures.IsDistrict(m.Measure)) {
        Layout.Add(tile, Skin.Text(_text.T("Field.In"), Skin.Normal, Skin.Bold));
        Layout.Add(tile, Choice(_text.DistrictName(m.District), null, () => DistrictChoices(m)));
      }
      if (DistrictMeasures.IsDaily(m.Measure)) {
        Layout.Add(tile, Skin.Text(_text.T("Field.AverageOf"), Skin.Normal, Skin.Bold));
        Layout.Add(tile, DaysStepper(m));
      }
    }

    private IEnumerable<(string, VisualElement, Action)> CombineChoices(MeasureCondition m) {
      foreach (Combine combine in Enum.GetValues(typeof(Combine))) {
        var c = combine;
        yield return (_text.CombineName(c), null, () => m.Combine = c);
      }
    }

    /// <summary>The variables of the same kind, to read another one.</summary>
    private IEnumerable<(string, VisualElement, Action)> VariableNameChoices(MeasureCondition m) {
      foreach (var name in KnownVariables(m.Measure == Measure.GlobalVariable)) {
        var n = name;
        yield return (n, null, () => m.Good = n);
      }
    }

    private VisualElement RenderNode(Node node) =>
        node is Group g ? RenderGroup(g) : RenderCondition((Condition) node);

    /// <summary>
    /// A container: a coloured edge down its side (ALL green, ANY blue, NONE red), its kind as a small tag with a
    /// light and "1 of 2", the blocks inside it, and the "+" slots. A rule's own one (<paramref name="root"/>) can't
    /// be removed, only change kind.
    /// </summary>
    private VisualElement RenderGroup(Group group, bool root = false, Action<VisualElement> headEnd = null) {
      var box = Layout.Column();
      box.userData = 0f;
      var color = KindColor(group.Kind);
      box.style.borderLeftWidth = 4;
      box.style.borderLeftColor = color;

      var head = Band(Layout.Row(6));
      head.style.flexWrap = Wrap.NoWrap;
      Layout.Add(box, head);
      Layout.Add(head, KindTitle(group));
      if (group.Kind is GroupKind.AtLeast or GroupKind.AtMost) {
        Layout.Add(head, StepperOf(group.Count.ToString(), delta => {
          group.Count = Mathf.Clamp(group.Count + delta, 0, 99);
          Render();
        }, typed => {
          if (NumberInput.TryParse(typed, true, out var count)) {
            group.Count = Mathf.Clamp(Mathf.RoundToInt(count), 0, 99);
          }
        }));
        Layout.Add(head, Skin.Text(_text.T("Group.OfN", group.Children.Count(c => !Evaluator.IsEmpty(c))), Skin.Small));
      }
      if (_evaluation.Values.TryGetValue(group, out var value)) {
        var filled = group.Children.Where(c => !Evaluator.IsEmpty(c)).ToList();
        var trues = filled.Count(c => _evaluation.Values.TryGetValue(c, out var v) && v);
        Layout.Add(head, _skin.Light(value, 12));
        Layout.Add(head, Skin.Text(_text.T(value ? "Value.True" : "Value.False", trues, filled.Count), Skin.Small));
      } else {
        Layout.Add(head, Skin.Text(_text.T("Group.Empty"), Skin.Small, Skin.Yellow));
      }
      // "+ condition" / "+ logic" at the right of the title's band, so a container takes no line of its own for them.
      var push = Layout.Add(head, Spacer());
      var slots = Layout.Add(head, NodeSlots(n => group.Children.Add(n)));
      slots.style.flexWrap = Wrap.NoWrap;
      foreach (var slot in slots.Children()) {
        slot.style.alignSelf = Align.Center;
      }
      foreach (var part in head.Children()) {
        part.style.flexShrink = 0;
      }
      push.style.flexShrink = 1;
      if (!root) {
        Layout.Add(head, _skin.Cross(16, () => Remove(group)));
      }
      headEnd?.Invoke(head);

      foreach (var child in group.Children) {
        var line = Layout.Add(box, Lined(RenderNode(child), box));
        if (child is Group) {
          // A group inside a group: inset, so its own edge and band stand apart.
          line.style.marginLeft = line.style.marginRight = 10;
          line.style.marginTop = line.style.marginBottom = 6;
        }
      }
      return box;
    }

    /// <summary>One box at <see cref="BoxHeight"/>.</summary>
    private static void Even(VisualElement box) {
      box.style.height = box.style.minHeight = BoxHeight;
      box.style.paddingTop = box.style.paddingBottom = 0;
    }

    /// <summary>Every button in a block at the same height (the − + icons and number fields keep theirs).</summary>
    private static void EvenAll(VisualElement block) {
      block.Query<GameButton>().ForEach(Even);
    }

    /// <summary>A faint line between the rows of a group or a Then.</summary>
    private static readonly Color RowLine = new(0.95f, 0.9f, 0.8f, 0.09f);

    /// <summary>A group's or a Then's header: a darker band across it.</summary>
    private static VisualElement Band(VisualElement row) {
      row.style.backgroundColor = new Color(0f, 0f, 0f, 0.2f);
      Skin.Padding(row, 4, 10);
      return row;
    }

    /// <summary>Grows to push what follows to the right end of a row.</summary>
    private static VisualElement Spacer() {
      var spacer = new VisualElement();
      spacer.style.flexGrow = 1;
      spacer.style.flexShrink = 1;
      return spacer;
    }

    /// <summary>A row of <paramref name="parent"/>: a faint line above it, but under the header band.</summary>
    private static VisualElement Lined(VisualElement row, VisualElement parent) {
      if (parent.childCount > 1) {
        row.style.borderTopWidth = 1;
        row.style.borderTopColor = RowLine;
      }
      return row;
    }

    private static Color KindColor(GroupKind kind) => kind switch {
      GroupKind.All => new Color(0.5f, 0.68f, 0.35f),
      GroupKind.Any or GroupKind.AtLeast => new Color(0.36f, 0.56f, 0.69f),
      _ => new Color(0.75f, 0.38f, 0.31f),
    };

    /// <summary>"All of these ▾": the container's title; a click picks another kind.</summary>
    private VisualElement KindTitle(Group group) {
      var title = Choice(_text.GroupTitle(group.Kind), _text.T("Picker.Kind"), () => KindChoices(group));
      title.Tint = KindColor(group.Kind) * 0.75f;
      title.HoverTint = KindColor(group.Kind);
      title.Label.RemoveFromClassList(Skin.Normal);
      title.Label.AddToClassList(Skin.Small);
      Skin.Padding(title, 0, 8);
      Even(title);
      title.tooltip = _text.T("Group.Cycle");
      return title;
    }

    private IEnumerable<(string, VisualElement, Action)> KindChoices(Group group) {
      foreach (var kind in new[] { GroupKind.All, GroupKind.Any, GroupKind.None, GroupKind.AtLeast, GroupKind.AtMost }) {
        var k = kind;
        var counted = k is GroupKind.AtLeast or GroupKind.AtMost;
        yield return (_text.GroupTitle(kind) + (counted ? " …" : ""), null, () => group.Kind = k);
      }
    }

    private VisualElement RenderCondition(Condition condition) {
      // [light] [handle] [fields, wrapping onto more lines] [✕]: only the fields wrap; nothing shrinks or overlaps.
      var tile = Layout.Row(6);
      tile.style.flexWrap = Wrap.NoWrap;
      tile.style.alignSelf = Align.Stretch;
      Skin.Padding(tile, 5, 10);

      tile.Add(_skin.Light(_evaluation.Values.TryGetValue(condition, out var value) ? value : null, 12));

      var fields = Layout.Add(tile, Layout.Row(5));
      fields.style.flexShrink = 1;
      fields.style.flexGrow = 1;
      Fields(fields, condition);
      _evaluation.Readings.TryGetValue(condition, out var reading);
      foreach (var field in fields.Children()) {
        field.style.flexShrink = 0;
        field.style.marginTop = field.style.marginBottom = 1;
      }
      // The reading and ✕ at the right end, in a column down the group.
      var readingText = _text.Reading(condition, reading, _building.Readings, _building.StateLabel);
      if (readingText != null) {
        Layout.Add(tile, Skin.Text(readingText, Skin.Small, Skin.Yellow)).style.flexShrink = 0;
      }

      Layout.Add(tile, _skin.Cross(StepIcon, () => Remove(condition)));
      EvenAll(tile);
      return tile;
    }

    private void Fields(VisualElement tile, Condition condition) {
      switch (condition) {
        case MeasureCondition m:
          Layout.Add(tile, Choice(_text.MeasureName(m.Measure, _building.Readings.WaterNaming), null, () => MeasureChoices(m)));
          ReadingChips(tile, m);
          Layout.Add(tile, Choice(_text.T("Field." + m.Direction), null, () => DirectionChoices(m), columns: 2));
          Layout.Add(tile, Stepper(m.Measure, () => m.Threshold, v => m.Threshold = v));
          if (MeasureCondition.Ranged(m.Direction)) {
            Layout.Add(tile, Skin.Text(_text.T("Field.And"), Skin.Normal, Skin.Bold));
            Layout.Add(tile, Stepper(m.Measure, () => m.Upper, v => m.Upper = v));
          } else if (!MeasureCondition.Ordered(m.Direction)) {
            // No side to restart from.
          } else if (m.Restart.HasValue) {
            Layout.Add(tile, Skin.Text(_text.T("Field.Again"), Skin.Normal, Skin.Bold));
            Layout.Add(tile, Stepper(m.Measure, () => m.Restart.Value, v => m.Restart = v));
            Layout.Add(tile, _skin.Cross(14, () => {
              m.Restart = null;
              Render();
            }));
          } else {
            Layout.Add(tile, _skin.Button(_text.T("Field.AddAgain"), () => {
              m.Restart = DefaultRestart(m);
              m.Latched = true;
              Render();
            }));
          }
          break;
        case InputsCondition:
          Layout.Add(tile, Skin.Text(_text.T("Leaf.Inputs"), Skin.Normal, Skin.Bold));
          break;
        case SeasonCondition s:
          Layout.Add(tile, Skin.Text(_text.T("Field.SeasonIs"), Skin.Normal, Skin.Bold));
          foreach (var season in new[] { Season.Temperate, Season.Drought, Season.Badtide }) {
            var se = season;
            Layout.Add(tile, _skin.Button(_text.T("Season." + season), () => {
              s.Seasons ^= se;
              Render();
            }, (s.Seasons & season) != 0));
          }
          break;
        case HoursCondition h:
          Layout.Add(tile, Skin.Text(_text.T("Field.From"), Skin.Normal, Skin.Bold));
          Layout.Add(tile, HourStepper(() => h.From, v => h.From = v));
          Layout.Add(tile, Skin.Text(_text.T("Field.To"), Skin.Normal, Skin.Bold));
          Layout.Add(tile, HourStepper(() => h.To, v => h.To = v));
          break;
        case WorkingHoursCondition w:
          Layout.Add(tile, Choice(_text.T(w.Working ? "Leaf.WorkingHours" : "Leaf.NonWorkingHours"), null,
              () => new (string, VisualElement, Action)[] {
                (_text.T("Leaf.WorkingHours"), null, () => w.Working = true),
                (_text.T("Leaf.NonWorkingHours"), null, () => w.Working = false),
              }));
          break;
        case ConstantCondition c:
          Layout.Add(tile, Choice(_text.T(c.Value ? "Leaf.True" : "Leaf.False"), null,
              () => new (string, VisualElement, Action)[] {
                (_text.T("Leaf.True"), null, () => c.Value = true),
                (_text.T("Leaf.False"), null, () => c.Value = false),
              }));
          break;
        case BuildingStateCondition b:
          Layout.Add(tile, Skin.Text(_text.T("Field.ThisBuilding"), Skin.Normal, Skin.Bold));
          Layout.Add(tile, Choice(_text.T("State." + b.State), _text.T("Picker.BuildingState"), () => BuildingStateChoices(b)));
          break;
        case SettingCondition t when _building.Target(t.Setting) is INumberTarget number
                                     && (t.IsRange || number.ValueOf(t.State).HasValue):
          if (!t.IsRange) {
            // An exact value from before ranges: the range of that one value. ("No limit" stays as it was.)
            t.From = t.To = number.ValueOf(t.State);
            t.State = "";
          }
          Layout.Add(tile, Skin.Text(_text.T("Field.SettingBetween", SettingName(t.Setting)), Skin.Normal, Skin.Bold));
          Layout.Add(tile, SettingStepper(number, () => t.From.Value, v => {
            t.From = v;
            t.To = Mathf.Max(t.To.Value, v);
          }));
          Layout.Add(tile, Skin.Text(_text.T("Field.And"), Skin.Normal, Skin.Bold));
          Layout.Add(tile, SettingStepper(number, () => t.To.Value, v => {
            t.To = v;
            t.From = Mathf.Min(t.From.Value, v);
          }));
          break;
        case SettingCondition t:
          Layout.Add(tile, Skin.Text(_text.T("Field.SettingIs", SettingName(t.Setting)), Skin.Normal, Skin.Bold));
          Layout.Add(tile, Choice(_building.StateLabel(t.Setting, t.State), SettingName(t.Setting), () => SettingStateChoices(t)));
          break;
        case SignalCondition g:
          Layout.Add(tile, Skin.Text(_text.T("Field.Signal"), Skin.Normal, Skin.Bold));
          Layout.Add(tile, Choice(_text.SignalName(g), _text.T("Picker.Signal"), () => SignalChoices(g)));
          Layout.Add(tile, Choice(_text.T(g.On ? "Field.SignalOn" : "Field.SignalOff"), null,
              () => new (string, VisualElement, Action)[] {
                (_text.T("Field.SignalOn"), null, () => g.On = true),
                (_text.T("Field.SignalOff"), null, () => g.On = false),
              }));
          break;
        case WireCondition x:
          Layout.Add(tile, Skin.Text(_text.T("Field.Wire"), Skin.Normal, Skin.Bold));
          Layout.Add(tile, Choice(_text.T(x.NotWired ? "Wire.Disconnected" : x.On ? "Wire.On" : "Wire.Off"), null, () => new (string, VisualElement, Action)[] {
            (_text.T("Wire.On"), null, () => { x.On = true; x.NotWired = false; }),
            (_text.T("Wire.Off"), null, () => { x.On = false; x.NotWired = false; }),
            (_text.T("Wire.Disconnected"), null, () => x.NotWired = true),
          }));
          break;
      }
    }

    /// <summary>
    /// The measures of the condition's picker section ("District": stock, fill rate, made per day…), to switch it in
    /// place. A district good stays when the new measure is about a district good too; the rest is the new one's default.
    /// </summary>
    private IEnumerable<(string, VisualElement, Action)> MeasureChoices(MeasureCondition m) {
      var sections = new List<List<(string Label, MeasureCondition Made)>>();
      List<(string, MeasureCondition)> section = null;
      foreach (var (label, make) in ConditionFactories()) {
        if (make == null) {
          section = new List<(string, MeasureCondition)>();
          sections.Add(section);
        } else if (section != null && make() is MeasureCondition made) {
          section.Add((label, made));
        }
      }
      var mine = sections.FirstOrDefault(list => list.Any(c => c.Made.Measure == m.Measure));
      if (mine == null) {
        yield return (_text.MeasureName(m.Measure, _building.Readings.WaterNaming), null, () => { });
        yield break;
      }
      foreach (var (label, made) in mine) {
        var n = made;
        yield return (label, null, () => SwitchMeasure(m, n));
      }
    }

    /// <summary>This district (with a doorway), all districts, then each district by name (and a chosen one that's gone).</summary>
    private IEnumerable<(string, VisualElement, Action)> DistrictChoices(MeasureCondition m) {
      if (_building.Readings.HasDistrict) {
        yield return (_text.DistrictName(DistrictScope.Own), null, () => m.District = DistrictScope.Own);
      }
      yield return (_text.DistrictName(DistrictScope.All), null, () => m.District = DistrictScope.All);
      var found = false;
      foreach (var district in _districtFinder.Districts) {
        var scope = DistrictFinder.ScopeOf(district);
        found |= m.District.IsNamed && _districtFinder.Find(m.District) == district;
        yield return (_text.DistrictName(scope), null, () => m.District = scope);
      }
      if (m.District.IsNamed && !found) {
        yield return (_text.DistrictName(m.District), null, () => { });
      }
    }

    private static void SwitchMeasure(MeasureCondition m, MeasureCondition n) {
      if (m.Measure == n.Measure && (!VariableMeasures.IsVariable(m.Measure) || m.Good == n.Good)) {
        return;
      }
      m.Combine = n.Combine;
      static bool DistrictGood(Measure x) => DistrictMeasures.IsDistrict(x) && BlockText.HasGood(x);
      var keepGood = DistrictGood(m.Measure) && DistrictGood(n.Measure) && m.Good.Length > 0;
      m.Measure = n.Measure;
      m.Good = keepGood ? m.Good : n.Good;
      m.Direction = n.Direction;
      m.Threshold = n.Threshold;
      m.Restart = n.Restart;
      m.Latched = true;
      m.Days = n.Days;
      if (!DistrictMeasures.IsDistrict(n.Measure)) {
        m.District = DistrictScope.Own;
      }
    }

    /// <summary>"3 days": the days a daily measure averages, 1 to <see cref="DistrictMeasures.MaxDays"/>.</summary>
    private VisualElement DaysStepper(MeasureCondition m) =>
        StepperOf(_text.T(m.Days == 1 ? "Field.Day" : "Field.Days", m.Days), delta => {
          m.Days = Mathf.Clamp(m.Days + delta, 1, DistrictMeasures.MaxDays);
          Render();
        }, typed => {
          if (NumberInput.TryParse(typed, true, out var days)) {
            m.Days = Mathf.Clamp(Mathf.RoundToInt(days), 1, DistrictMeasures.MaxDays);
          }
        });

    /// <summary>The comparisons, two to a row; a restart value moves to the new side, or goes with the sides.</summary>
    private IEnumerable<(string, VisualElement, Action)> DirectionChoices(MeasureCondition m) {
      foreach (var (direction, symbol) in new[] {
          (Direction.Below, "<"), (Direction.Above, ">"), (Direction.AtMost, "\u2264"), (Direction.AtLeast, "\u2265"),
          (Direction.Exactly, "="), (Direction.Different, "\u2260"),
          (Direction.Between, "[ ]"), (Direction.Outside, "] [") }) {
        var d = direction;
        // The symbol in a slot of its own, so the words line up whatever its width.
        var mark = Skin.Text(symbol, Skin.Normal, Skin.Bold);
        mark.style.width = 20;
        mark.style.unityTextAlign = TextAnchor.MiddleCenter;
        yield return (_text.T("Field." + d), mark, () => {
          if (m.Direction == d) {
            return;
          }
          var turned = MeasureCondition.Downward(m.Direction) != MeasureCondition.Downward(d);
          if (MeasureCondition.Ranged(d) && !MeasureCondition.Ranged(m.Direction)) {
            m.Upper = m.Threshold + Step(m.Measure) * 5f;
          }
          m.Direction = d;
          if (!MeasureCondition.Ordered(d)) {
            m.Restart = null;
          } else if (turned && m.Restart.HasValue) {
            m.Restart = DefaultRestart(m);
          }
          m.Latched = true;
        });
      }
    }

    /// <summary>The states a setting can be in, for a "this building's … is …" block.</summary>
    private IEnumerable<(string, VisualElement, Action)> SettingStateChoices(SettingCondition t) {
      foreach (var option in _building.Options(t.Setting)) {
        var id = option.Id;
        yield return (option.Label, ActionIcon(new RuleAction(t.Setting, id), 24), () => t.State = id);
      }
    }

    /// <summary>The states this building has, to switch a "this building" block to another.</summary>
    private IEnumerable<(string, VisualElement, Action)> BuildingStateChoices(BuildingStateCondition b) {
      var readings = _building.Readings;
      foreach (BuildingState state in Enum.GetValues(typeof(BuildingState))) {
        var applies = state == BuildingState.NoPower ? readings.UsesPower : readings.HasRecipes;
        if (applies || state == b.State) {
          var st = state;
          yield return (_text.T("State." + state), null, () => b.State = st);
        }
      }
    }

    private static float DefaultRestart(MeasureCondition m) {
      var step = Step(m.Measure) * 5f;
      return MeasureCondition.Downward(m.Direction) ? Mathf.Max(Min(m.Measure), m.Threshold - step) : m.Threshold + step;
    }

    private static float Step(Measure measure) => WaterMeasures.Base(measure) switch {
      Measure.DistrictStock => 10f,
      Measure.DistrictProduced or Measure.DistrictConsumed or Measure.DistrictNet => 1f,
      Measure.OutputStock or Measure.InputStock or Measure.ReadyToCollect or Measure.FinishedBatches => 1f,
      Measure.DistrictFillRate or Measure.WaterContamination or Measure.DistrictNeed => 5f,
      Measure.WaterDepth or Measure.GreatestWaterDepth => 0.1f,
      Measure.WaterFlow => 0.1f,
      Measure.BatteryCharge or Measure.PowerMet or Measure.Productivity or Measure.ProductionProgress
          or Measure.ConstructionProgress or Measure.BreedingProgress => 5f,
      Measure.PowerSupply or Measure.PowerDemand or Measure.OwnPowerOutput or Measure.PowerSurplus
          or Measure.BatteryStored or Measure.BatteryCapacity or Measure.DistrictCapacity => 10f,
      Measure.HazardDuration => 1f,
      Measure.SciencePoints => 100f,
      Measure.DistrictBeavers or Measure.DistrictBots or Measure.DistrictBeds or Measure.DistrictHomeless
          or Measure.DistrictUnemployed or Measure.Workers or Measure.Visitors or Measure.DistrictWellbeing => 1f,
      Measure.SupplyHours or Measure.Residents or Measure.FreeBedsHere or Measure.SpotsToPlant or Measure.DayNumber
          or Measure.CycleNumber => 1f,
      _ when DistrictMeasures.IsPopulation(measure) => 1f,
      Measure.Variable or Measure.GlobalVariable => 1f,
      _ => 0.5f,
    };

    /// <summary>The lowest value: 0, but a daily surplus can be below 0 (a deficit).</summary>
    private static float Min(Measure measure) =>
        measure is Measure.DistrictNet or Measure.PowerSurplus || VariableMeasures.IsVariable(measure) ? -Max(measure) : 0f;

    private static float Max(Measure measure) => WaterMeasures.Base(measure) switch {
      Measure.DistrictFillRate or Measure.WaterContamination or Measure.BatteryCharge or Measure.DistrictNeed
          or Measure.PowerMet or Measure.Productivity or Measure.ProductionProgress
          or Measure.ConstructionProgress or Measure.BreedingProgress => 100f,
      Measure.Workers => 20f,
      Measure.Visitors => 50f,
      Measure.DistrictWellbeing => 100f,
      Measure.SupplyHours => 240f,
      Measure.WaterDepth or Measure.GreatestWaterDepth => 30f,
      Measure.WaterFlow => 10f,
      Measure.DaysUntilHazard or Measure.DaysUntilTemperate or Measure.HazardDuration => 60f,
      _ => 100000f,
    };

    private VisualElement Stepper(Measure measure, Func<float> get, Action<float> set) {
      var step = Step(measure);
      var min = Min(measure);
      var max = Max(measure);
      var whole = BlockText.Number(measure, 1.5f).IndexOfAny(new[] { '.', ',' }) < 0;
      var decimals = whole ? 0 : 2;
      return StepperOf(BlockText.Number(measure, get()) + _text.Unit(measure), delta => {
        // From a typed 0.25, − / + go 0.15 / 0.35 (no snapping to the step); Tidy drops float noise.
        set(NumberInput.Tidy(get() + delta * step, min, max, decimals));
        Render();
      }, typed => {
        if (NumberInput.TryParse(typed, whole, out var value)) {
          set(NumberInput.Tidy(value, min, max, decimals));
        }
      });
    }

    /// <summary>
    /// − value + for a number setting, kept to its range; whole numbers when its step and minimum are ("4 m", not
    /// "4.0 m").
    /// </summary>
    private VisualElement SettingStepper(INumberTarget number, Func<float> get, Action<float> set) {
      var whole = number.Step % 1f == 0f && number.Min % 1f == 0f;
      var decimals = whole ? 0 : 2;
      var text = get().ToString(whole ? "0" : "0.0#", System.Globalization.CultureInfo.CurrentCulture)
                 + (number.Unit == "°" ? "" : " ") + number.Unit;
      return StepperOf(text, delta => {
        set(NumberInput.Tidy(get() + delta * number.Step, number.Min, number.Max, decimals));
        Render();
      }, typed => {
        if (NumberInput.TryParse(typed, false, out var v)) {
          set(NumberInput.Tidy(v, number.Min, number.Max, decimals));
        }
      });
    }

    private VisualElement HourStepper(Func<float> get, Action<float> set) =>
        StepperOf(BlockText.Hours(get()), delta => {
          set(Mathf.Repeat(get() + delta * 0.5f, 24f));
          Render();
        }, typed => {
          if (NumberInput.TryParseHours(typed, out var hours)) {
            set(Mathf.Round(hours * 60f) / 60f);
          }
        });

    /// <summary>
    /// [−] value [+], the game's buttons and number field; shift-click moves 10 steps. The value can be typed:
    /// Enter or clicking elsewhere keeps it (<paramref name="typed"/>; a value it can't read is dropped).
    /// </summary>
    private VisualElement StepperOf(string value, Action<int> change, Action<string> typed) {
      var row = Layout.Row(3);
      row.style.flexWrap = Wrap.NoWrap;
      Layout.Add(row, _skin.Minus(StepIcon, shift => change(shift ? -10 : -1)));
      Layout.Add(row, NumberField(value, typed));
      Layout.Add(row, _skin.Plus(StepIcon, shift => change(shift ? 10 : 1)));
      return row;
    }

    private TextField NumberField(string value, Action<string> typed) => InputField(value, typed, 16, 56, true);

    /// <summary>A typed value in the game's input box: applied on Enter or when it loses focus, then redrawn.</summary>
    private TextField InputField(string value, Action<string> typed, int maxLength, float minWidth, bool centred) {
      var field = new TextField { value = value, isDelayed = true, maxLength = maxLength };
      field.AddToClassList(Skin.Normal);
      field.AddToClassList(Skin.Bold);
      field.style.marginLeft = field.style.marginRight = field.style.marginTop = field.style.marginBottom = 0;
      field.style.minWidth = minWidth;
      _skin.Input(field);
      Skin.Padding(field, 2, 6);
      var input = field.Q(className: TextField.inputUssClassName);
      if (input != null) {
        // The game's input background is on the field; the inner box is see-through, with white centred text.
        input.style.backgroundColor = Color.clear;
        input.style.borderLeftWidth = input.style.borderRightWidth = 0;
        input.style.borderTopWidth = input.style.borderBottomWidth = 0;
        input.style.color = Color.white;
        input.style.unityTextAlign = centred ? TextAnchor.MiddleCenter : TextAnchor.MiddleLeft;
        input.style.paddingLeft = input.style.paddingRight = 0;
        input.style.paddingTop = input.style.paddingBottom = 0;
        input.style.marginLeft = input.style.marginRight = input.style.marginTop = input.style.marginBottom = 0;
      }
      field.RegisterCallback<FocusInEvent>(_ => {
        if (!_typing) {
          _typing = true;
          _inputBlocker.Block();
        }
        // Select it all: typing replaces the value.
        field.schedule.Execute(() => field.SelectAll());
      });
      field.RegisterCallback<FocusOutEvent>(_ => StopTyping());
      field.RegisterValueChangedCallback(evt => {
        if (evt.newValue == value) {
          return;
        }
        typed(evt.newValue);
        // Redraw after the event: the field that sent it is still being handled.
        field.schedule.Execute(Render);
      });
      return field;
    }

    private void StopTyping() {
      if (_typing) {
        _typing = false;
        _inputBlocker.Unblock();
      }
    }

    /// <summary>A good's icon, or null when there's no such good.</summary>
    private VisualElement GoodIcon(string good, float size) {
      if (string.IsNullOrEmpty(good) || !_goods.HasGood(good)) {
        return null;
      }
      var image = new Image { sprite = _goodDescriber.GetIcon(good) };
      image.style.width = image.style.height = size;
      return image;
    }

    /// <summary>The beavers' needs under their groups, as the wellbeing window lists them.</summary>
    private IEnumerable<(string, VisualElement, Action)> NeedChoices(MeasureCondition m) {
      foreach (var (title, needs) in _text.NeedGroups) {
        yield return (title, null, null);
        foreach (var need in needs) {
          var id = need.Id;
          yield return (need.DisplayName.Value, null, () => m.Good = id);
        }
      }
    }

    private VisualElement GoodChip(MeasureCondition m) {
      var chip = _skin.Button(_text.GoodName(m.Good, m.Measure), () => OpenPicker(_text.T("Picker.Good"), GoodChoices(m)));
      if (!string.IsNullOrEmpty(m.Good) && _goods.HasGood(m.Good)) {
        chip.SetIcon(_goodDescriber.GetIcon(m.Good), 18);
      }
      return chip;
    }

    /// <summary>
    /// The goods to pick from: this building's own goods first (its recipes' ingredients and products, the ones
    /// that matter for its input and output conditions), then every other good. A null action is a caption.
    /// </summary>
    private IEnumerable<(string, VisualElement, Action)> GoodChoices(MeasureCondition m) {
      if (m.Measure == Measure.ReadyToCollect && _building.Readings.Yields is { } yields) {
        // Only what this building collects: everything together, then each good.
        yield return (_text.T("Picker.ThisBuilding"), null, null);
        yield return (_text.T("Good.AllReady"), null, () => m.Good = "");
        foreach (var id in yields.Goods.Where(g => _goods.HasGood(g))) {
          var good = id;
          yield return (_goods.GetGood(id).PluralDisplayName.Value, Icon(_goodDescriber.GetIcon(id)), () => m.Good = good);
        }
        yield break;
      }
      var holder = _building.Readings;
      if (m.Measure is Measure.InputStock or Measure.OutputStock && !holder.HasRecipes) {
        // Only what it holds: a pod's nutrients, an engine's fuel, what a flag gathered.
        var output = m.Measure == Measure.OutputStock;
        yield return (_text.T("Picker.ThisBuilding"), null, null);
        if (output) {
          yield return (_text.T("Good.Products"), null, () => m.Good = "");
        }
        foreach (var id in holder.HeldGoods(!output)) {
          var good = id;
          yield return (_text.GoodName(id), GoodIcon(id, 24), () => {
            // A wonder's full amount follows the good, unless another number was typed.
            if (WonderNeeds(m.Good) is { } before && m.Threshold == before && WonderNeeds(good) is { } after) {
              m.Threshold = after;
            }
            m.Good = good;
          });
        }
        yield break;
      }
      var own = new List<string>();
      var manufactory = _building.GetComponent<Timberborn.Workshops.Manufactory>();
      if (manufactory) {
        foreach (var recipe in manufactory.ProductionRecipes) {
          var goods = m.Measure == Measure.InputStock ? recipe.Ingredients
              : m.Measure == Measure.OutputStock ? recipe.Products
              : recipe.Ingredients.Concat(recipe.Products);
          foreach (var good in goods) {
            if (_goods.HasGood(good.Id) && !own.Contains(good.Id)) {
              own.Add(good.Id);
            }
          }
        }
      }
      if (m.Measure == Measure.OutputStock || own.Count > 0) {
        yield return (_text.T("Picker.ThisBuilding"), null, null);
      }
      if (m.Measure == Measure.OutputStock) {
        yield return (_text.T("Good.Products"), null, () => m.Good = "");
      }
      foreach (var id in own) {
        var good = id;
        yield return (_goods.GetGood(id).PluralDisplayName.Value, Icon(_goodDescriber.GetIcon(id)), () => m.Good = good);
      }
      // Every other good under the game's good groups (as its stock windows list them); goods of a group the
      // game doesn't list (a mod's) last, under "Other goods".
      var listed = new HashSet<string>(own);
      foreach (var group in _goodGroups.GoodGroupSpecs) {
        var goods = _goods.GetGoodsForGroup(group.Id)
            .Where(id => !listed.Contains(id))
            .Select(id => _goods.GetGood(id))
            .OrderBy(g => g.GoodOrder).ToList();
        if (goods.Count == 0) {
          continue;
        }
        yield return (group.DisplayName.Value, null, null);
        foreach (var good in goods) {
          var id = good.Id;
          listed.Add(id);
          yield return (good.PluralDisplayName.Value, Icon(_goodDescriber.GetIcon(id)), () => m.Good = id);
        }
      }
      var rest = _goods.Goods.Where(id => !listed.Contains(id)).Select(id => _goods.GetGood(id))
          .OrderBy(g => g.GoodGroupId).ThenBy(g => g.GoodOrder).ToList();
      if (rest.Count > 0) {
        yield return (_text.T("Picker.OtherGoods"), null, null);
      }
      foreach (var good in rest) {
        var id = good.Id;
        yield return (good.PluralDisplayName.Value, Icon(_goodDescriber.GetIcon(id)), () => m.Good = id);
      }
    }

    // ---------------------------------------------------------------- adding and removing

    /// <summary>A "+" slot: a click opens <paramref name="pick"/> (a picker that puts the choice there).</summary>
    private VisualElement Slot(string text, Action pick) {
      var slot = new VisualElement();
      slot.style.alignSelf = Align.FlexStart;
      _skin.Frame(slot);
      Skin.Padding(slot, 0, 10);
      Even(slot);
      slot.style.justifyContent = Justify.Center;
      slot.Add(Skin.Text(text, Skin.Small, Skin.Yellow, Skin.Bold));
      slot.style.opacity = 0.8f;
      slot.RegisterCallback<PointerEnterEvent>(_ => slot.style.opacity = 1f);
      slot.RegisterCallback<PointerLeaveEvent>(_ => slot.style.opacity = 0.8f);
      slot.RegisterCallback<ClickEvent>(_ => {
        _skin.ClickSound();
        pick();
      });
      return slot;
    }

    private void Remove(Node node) {
      foreach (var entry in _edit.Walk()) {
        if (entry.Rule.Condition == node) {
          entry.Rule.Condition = null;
          Render();
          return;
        }
      }
      foreach (var group in _edit.AllNodes().OfType<Group>()) {
        if (group.Children.Remove(node)) {
          Render();
          return;
        }
      }
    }
  }
}
