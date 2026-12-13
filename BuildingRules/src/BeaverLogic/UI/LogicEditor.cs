using System.Collections.Generic;
using System.Linq;
using BeaverLogic.Core.Blocks;
using BeaverLogic.Logic;
using TimberProfiler.Metrics;
using Timberborn.CoreUI;
using Timberborn.Goods;
using Timberborn.GoodsUI;
using Timberborn.InputSystem;
using Timberborn.SingletonSystem;
using Timberborn.StatusSystem;
using UnityEngine;
using UnityEngine.UIElements;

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
  }

}
