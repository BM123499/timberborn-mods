using System;
using System.Collections.Generic;
using System.Linq;
using BeaverLogic.Core.Blocks;
using BeaverLogic.Logic;
using Timberborn.CoreUI;
using Timberborn.Goods;
using Timberborn.GoodsUI;
using Timberborn.SingletonSystem;
using UnityEngine;
using UnityEngine.UIElements;

namespace BeaverLogic.UI {

  /// <summary>
  /// The block editor window, in the game's dialog frame: a palette of blocks on the left, the building's program
  /// on the right (one root block; ALL / ANY / NONE containers that nest; atomic conditions). Blocks are placed by
  /// clicking a palette item then a "+" slot, or by dragging; ✕ removes. It edits a copy: Done (or Enter) applies
  /// it, Cancel / Escape drops it. Drawn with the game's images and text classes (<see cref="Skin"/>).
  /// </summary>
  public class LogicEditor : IPanelController, ILoadableSingleton {

    private const float DragThreshold = 6f;
    private const float StepIcon = 20f;

    private readonly PanelStack _panelStack;
    private readonly VisualElementLoader _loader;
    private readonly Skin _skin;
    private readonly BlockText _text;
    private readonly IGoodService _goods;
    private readonly GoodDescriber _goodDescriber;

    private VisualElement _root;
    private VisualElement _palette;
    private ScrollView _program;
    private Label _hint;
    private GameButton _enabledButton;
    private VisualElement _modeRow;
    private VisualElement _picker;
    private GameButton _ghost;

    private LogicBuilding _building;
    private BlockProgram _edit;
    private bool _enabled;
    private Evaluation _evaluation;
    private Func<Node> _armed;
    private string _armedName;

    private Vector2 _pressPosition;
    private Func<Node> _pressFactory;
    private string _pressName;
    private bool _dragging;
    private int _pointerId = -1;

    public LogicEditor(PanelStack panelStack, VisualElementLoader loader, Skin skin, BlockText text,
                       IGoodService goods, GoodDescriber goodDescriber) {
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
      var frame = _root.Q(className: "sliced-border");
      frame.style.width = 1140;
      frame.style.height = 740;
      frame.style.alignItems = Align.Stretch;
      var content = _root.Q("Content");
      // The dialog keeps its content in a narrow centred column: stretch everything from the frame down.
      for (var e = content; e != null && e != frame; e = e.parent) {
        e.style.width = StyleKeyword.Auto;
        e.style.maxWidth = StyleKeyword.None;
        e.style.alignSelf = Align.Stretch;
        e.style.alignItems = Align.Stretch;
        e.style.flexGrow = 1;
        e.style.minHeight = 0;
      }
      _root.Q("Message")?.ToggleDisplayStyle(false);
      _root.Q("InfoButton")?.ToggleDisplayStyle(false);
      var cancel = _root.Q<Button>("CancelButton");
      cancel.text = _text.T("Editor.Cancel");
      cancel.clicked += OnUICancelled;
      var confirm = _root.Q<Button>("ConfirmButton");
      confirm.text = _text.T("Editor.Done");
      confirm.clicked += () => OnUIConfirmed();

      var window = Layout.Column();
      window.style.flexGrow = 1;
      window.style.minHeight = 0;
      content.Add(window);

      var header = Layout.Row(14);
      header.style.flexWrap = Wrap.NoWrap;
      header.style.paddingBottom = 8;
      window.Add(header);
      Layout.Add(header, Skin.Text(_text.T("Editor.Title"), Skin.Title));
      _enabledButton = Layout.Add(header, _skin.Button("", () => {
        _enabled = !_enabled;
        Render();
      }));
      _modeRow = Layout.Add(header, Layout.Row(4));
      _modeRow.style.flexWrap = Wrap.NoWrap;
      // The dialog's own Cancel / Done buttons, moved from its bottom to the top right.
      var spacer = Layout.Add(header, new VisualElement());
      spacer.style.flexGrow = 1;
      var dialogButtons = cancel.parent;
      dialogButtons.RemoveFromHierarchy();
      dialogButtons.style.flexDirection = FlexDirection.Row;
      dialogButtons.style.flexShrink = 0;
      dialogButtons.style.marginTop = dialogButtons.style.marginBottom = 0;
      Layout.Add(header, dialogButtons);

      var body = new VisualElement();
      body.style.flexDirection = FlexDirection.Row;
      body.style.flexGrow = 1;
      body.style.minHeight = 0;
      window.Add(body);

      var paletteScroll = new ScrollView(ScrollViewMode.Vertical);
      paletteScroll.AddToClassList("game-scroll-view");
      paletteScroll.style.width = 250;
      paletteScroll.style.flexShrink = 0;
      paletteScroll.style.marginRight = 10;
      _skin.BrownBox(paletteScroll);
      body.Add(paletteScroll);
      _palette = Layout.Column();
      Skin.Padding(_palette, 10, 10);
      _palette.userData = 6f;
      paletteScroll.Add(_palette);

      _program = new ScrollView(ScrollViewMode.Vertical);
      _program.AddToClassList("game-scroll-view");
      _program.style.flexGrow = 1;
      body.Add(_program);

      _hint = Skin.Text("", Skin.Small, Skin.Yellow);
      _hint.style.marginTop = 8;
      window.Add(_hint);

      _ghost = _skin.Button("", null);
      _ghost.style.position = Position.Absolute;
      _ghost.pickingMode = PickingMode.Ignore;
      _ghost.Label.pickingMode = PickingMode.Ignore;
      _ghost.style.display = DisplayStyle.None;
      _root.Add(_ghost);

      _root.RegisterCallback<PointerMoveEvent>(OnPointerMove);
      _root.RegisterCallback<PointerUpEvent>(OnPointerUp);
    }

    public void Open(LogicBuilding building) {
      _building = building;
      _edit = ProgramText.Copy(building.Program);
      if (_edit.Mode == ProgramMode.WorksWhen && _edit.Root == null) {
        _edit.Root = new Group(GroupKind.All);
      }
      // A building without a program yet starts on: opening the editor is asking for one.
      _enabled = building.LogicOn || !building.Program.AllNodes().Any();
      _armed = null;
      ClosePicker();
      Render();
      _panelStack.PushOverlay(this);
    }

    public VisualElement GetPanel() => _root;

    public bool OnUIConfirmed() {
      if (_building == null) {
        return false;
      }
      var building = _building;
      Close();
      building.SetProgram(_edit);
      building.SetEnabled(_enabled);
      return true;
    }

    public void OnUICancelled() {
      if (_picker != null) {
        ClosePicker();
        return;
      }
      if (_armed != null) {
        Disarm();
        return;
      }
      Close();
    }

    private void Close() {
      if (_building == null) {
        return;
      }
      _building = null;
      EndDrag();
      _panelStack.Pop(this);
    }

    // ---------------------------------------------------------------- rendering

    private void Render() {
      if (_building == null) {
        return;
      }
      _evaluation = EvaluateInPlace();
      _enabledButton.Text = _text.T(_enabled ? "Editor.On" : "Editor.Off");
      _enabledButton.Selected = _enabled;
      RenderModes();
      RenderPalette();
      RenderProgram();
      _hint.text = _armed != null ? _text.T("Editor.HintArmed", _armedName) : _text.T("Editor.Hint");
    }

    /// <summary>Lights for the edited copy. Its latches move as if it ran now; the copy is what gets applied.</summary>
    private Evaluation EvaluateInPlace() => Evaluator.Evaluate(_edit, _building.Readings);

    private void RenderModes() {
      _modeRow.Clear();
      if (!(_building.CanPause && _building.CanUseStates)) {
        return;
      }
      foreach (var mode in new[] { ProgramMode.WorksWhen, ProgramMode.States }) {
        var m = mode;
        var label = mode == ProgramMode.WorksWhen ? _text.T("Root.WorksWhen") : StatesTitle();
        Layout.Add(_modeRow, _skin.Button(label, () => SwitchMode(m), _edit.Mode == mode));
      }
    }

    private string StatesTitle() =>
        _text.T(_building.StateTarget?.TitleLocKey.Substring(BlockText.Prefix.Length) ?? "Root.Recipe");

    private void SwitchMode(ProgramMode mode) {
      if (_edit.Mode == mode) {
        return;
      }
      if (mode == ProgramMode.WorksWhen) {
        _edit = BlockProgram.WorksWhen(new Group(GroupKind.All));
      } else {
        var current = _building.StateTarget.Current ?? _building.StateOptions[0].Id;
        _edit = BlockProgram.States(current);
      }
      Render();
    }

    private void RenderPalette() {
      _palette.Clear();
      Layout.Add(_palette, Caption(_text.T("Palette.Logic")));
      foreach (var kind in new[] { GroupKind.All, GroupKind.Any, GroupKind.None }) {
        var k = kind;
        var name = _text.GroupTitle(kind);
        var item = new VisualElement();
        _skin.Group(item, kind);
        Skin.Padding(item, 6, 10);
        item.Add(Skin.Text(name, Skin.Normal, Skin.Bold));
        Armed(item, name);
        item.RegisterCallback<PointerDownEvent>(e => Press(e, () => new Group(k), name));
        Layout.Add(_palette, item);
      }
      Layout.Add(_palette, Caption(_text.T("Palette.Conditions")));
      foreach (var (name, factory) in ConditionFactories()) {
        var item = _skin.Button(name, null);
        item.style.justifyContent = Justify.FlexStart;
        item.Label.style.whiteSpace = WhiteSpace.Normal;
        item.Label.style.unityTextAlign = TextAnchor.MiddleLeft;
        Armed(item, name);
        item.RegisterCallback<PointerDownEvent>(e => Press(e, factory, name));
        Layout.Add(_palette, item);
      }
    }

    /// <summary>Outlines the palette item that is waiting for a slot.</summary>
    private void Armed(VisualElement item, string name) {
      if (_armed != null && _armedName == name) {
        Skin.Rimmed(item, Skin.Highlight, 2, 4);
      }
    }

    private IEnumerable<(string, Func<Node>)> ConditionFactories() {
      var readings = _building.Readings;
      var good = DefaultGood();
      if (readings.HasRecipes) {
        yield return (_text.T("Leaf.Inputs"), () => new InputsCondition());
        yield return (_text.MeasureName(Measure.OutputStock), () => new MeasureCondition(Measure.OutputStock, "", Direction.Below, 20));
        yield return (_text.MeasureName(Measure.InputStock), () => new MeasureCondition(Measure.InputStock, good, Direction.Above, 0));
      }
      if (readings.HasDistrict) {
        yield return (_text.MeasureName(Measure.DistrictStock), () => new MeasureCondition(Measure.DistrictStock, good, Direction.Below, 200, 150));
        yield return (_text.MeasureName(Measure.DistrictFillRate), () => new MeasureCondition(Measure.DistrictFillRate, good, Direction.Below, 90, 70));
      }
      yield return (_text.T("Palette.Season"), () => new SeasonCondition(Season.Temperate));
      yield return (_text.MeasureName(Measure.DaysUntilHazard), () => new MeasureCondition(Measure.DaysUntilHazard, "", Direction.Below, 2));
      yield return (_text.MeasureName(Measure.DaysUntilTemperate), () => new MeasureCondition(Measure.DaysUntilTemperate, "", Direction.Below, 1));
      yield return (_text.T("Palette.Hours"), () => new HoursCondition(6, 18));
      yield return (_text.T("Leaf.WorkingHours"), () => new WorkingHoursCondition(true));
      yield return (_text.MeasureName(Measure.WaterDepth), () => new MeasureCondition(Measure.WaterDepth, "", Direction.Above, 1));
      yield return (_text.MeasureName(Measure.WaterFlow), () => new MeasureCondition(Measure.WaterFlow, "", Direction.Above, 0.5f));
      yield return (_text.MeasureName(Measure.WaterContamination), () => new MeasureCondition(Measure.WaterContamination, "", Direction.Below, 10));
      yield return (_text.T("Leaf.WireOn"), () => new WireCondition(true));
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
      var offset = _program.scrollOffset;
      _program.Clear();
      var content = Layout.Column();
      Skin.Padding(content, 4, 6);
      _program.Add(content);

      var root = Layout.Column();
      _skin.BrownBox(root);
      content.Add(root);

      var title = Layout.Row(12);
      title.style.flexWrap = Wrap.NoWrap;
      title.style.minHeight = 40;
      Skin.Padding(title, 6, 22);
      _skin.Ribbon(title);
      root.Add(title);

      var slotArea = Layout.Column();
      Skin.Padding(slotArea, 12, 12);
      slotArea.userData = 10f;
      root.Add(slotArea);

      if (_edit.Mode == ProgramMode.WorksWhen) {
        Layout.Add(title, Skin.Text(_text.T("Root.WorksWhen"), Skin.Heading, Skin.Dark, Skin.Bold));
        AddChip(title, _evaluation.Works);
        Layout.Add(slotArea, NodeOrSlot(_edit.Root, n => _edit.Root = n));
      } else {
        Layout.Add(title, Skin.Text(StatesTitle(), Skin.Heading, Skin.Dark, Skin.Bold));
        Layout.Add(title, Skin.Text(_text.T("Root.FirstMatch"), Skin.Small, Skin.Dark));
        RenderRows(slotArea);
      }
      _program.schedule.Execute(() => _program.scrollOffset = offset);
    }

    private void AddChip(VisualElement title, bool works) {
      var spacer = Layout.Add(title, new VisualElement());
      spacer.style.flexGrow = 1;
      var chip = Skin.Text(_text.T(!_enabled ? "Chip.Disabled" : works ? "Chip.On" : "Chip.Off"), Skin.Normal, Skin.Bold);
      _skin.Chip(chip, _enabled ? works : null);
      Skin.Padding(chip, 4, 14);
      Layout.Add(title, chip);
    }

    private void RenderRows(VisualElement area) {
      var options = _building.StateOptions;
      for (var i = 0; i < _edit.Rows.Count; i++) {
        var index = i;
        var row = _edit.Rows[i];
        var line = Layout.Row(10);
        line.style.flexWrap = Wrap.NoWrap;
        line.style.alignItems = Align.FlexStart;
        _skin.GreenBox(line);
        Skin.Padding(line, 8, 10);
        if (_evaluation.Row == i) {
          Skin.Rimmed(line, Skin.Highlight, 2, 5);
        }
        Layout.Add(area, line);
        Layout.Add(line, StateChip(options, row.State, id => row.State = id));
        Layout.Add(line, Skin.Text(_text.T("Root.When"), Skin.Normal, Skin.Yellow)).style.marginTop = 4;
        var slot = Layout.Add(line, Layout.Column());
        slot.style.flexGrow = 1;
        slot.style.flexShrink = 1;
        slot.Add(NodeOrSlot(row.Condition, n => row.Condition = n));
        var tools = Layout.Add(line, Layout.Row(4));
        tools.style.flexWrap = Wrap.NoWrap;
        tools.style.flexShrink = 0;
        if (i > 0) {
          Layout.Add(tools, _skin.Up(StepIcon, () => SwapRows(index, index - 1)));
        }
        if (i < _edit.Rows.Count - 1) {
          Layout.Add(tools, _skin.Down(StepIcon, () => SwapRows(index, index + 1)));
        }
        Layout.Add(tools, _skin.Cross(StepIcon, () => {
          _edit.Rows.RemoveAt(index);
          Render();
        }));
      }
      Layout.Add(area, _skin.Button(_text.T("Root.AddRow"), () => {
        _edit.Rows.Add(new StateRow(options.Count > 0 ? options[0].Id : "", null));
        Render();
      })).style.alignSelf = Align.FlexStart;

      var otherwise = Layout.Row(10);
      otherwise.style.flexWrap = Wrap.NoWrap;
      _skin.GreenBox(otherwise);
      Skin.Padding(otherwise, 8, 10);
      if (_evaluation.Row < 0) {
        Skin.Rimmed(otherwise, Skin.Highlight, 2, 5);
      }
      Layout.Add(area, otherwise);
      Layout.Add(otherwise, StateChip(options, _edit.Otherwise, id => _edit.Otherwise = id));
      Layout.Add(otherwise, Skin.Text(_text.T("Root.Otherwise"), Skin.Normal, Skin.Yellow));
    }

    private void SwapRows(int a, int b) {
      (_edit.Rows[a], _edit.Rows[b]) = (_edit.Rows[b], _edit.Rows[a]);
      Render();
    }

    private VisualElement StateChip(IReadOnlyList<StateOption> options, string id, Action<string> set) {
      var label = options.FirstOrDefault(o => o.Id == id).Label ?? id;
      var chip = _skin.Button(label, () => OpenPicker(_text.T("Picker.State"),
          options.Select(o => (o.Label, (Sprite) null, (Action) (() => set(o.Id))))));
      chip.style.minWidth = 120;
      chip.style.minHeight = 30;
      return chip;
    }

    private VisualElement NodeOrSlot(Node node, Action<Node> put) =>
        node == null ? Slot(put, _text.T("Slot.Empty")) : RenderNode(node);

    private VisualElement RenderNode(Node node) =>
        node is Group g ? RenderGroup(g) : RenderCondition((Condition) node);

    private VisualElement RenderGroup(Group group) {
      var box = new VisualElement();
      box.style.flexDirection = FlexDirection.Row;
      _skin.Group(box, group.Kind);
      if (_enabled && _evaluation.Reason == group) {
        Skin.Rimmed(box, Skin.Highlight, 2, 4);
      }

      var spine = new VisualElement();
      spine.style.width = 26;
      spine.style.flexShrink = 0;
      spine.style.alignItems = Align.Center;
      spine.style.justifyContent = Justify.Center;
      spine.style.backgroundColor = new Color(0, 0, 0, 0.28f);
      var spineText = Skin.Text(_text.T("Spine." + group.Kind), Skin.Small, Skin.Yellow, Skin.Bold);
      spineText.style.rotate = new Rotate(new Angle(-90, AngleUnit.Degree));
      spineText.style.whiteSpace = WhiteSpace.NoWrap;
      spine.Add(spineText);
      box.Add(spine);

      var inner = Layout.Column();
      inner.style.flexGrow = 1;
      inner.style.flexShrink = 1;
      Skin.Padding(inner, 8, 10);
      inner.userData = 8f;
      box.Add(inner);

      var head = Layout.Row(8);
      head.style.flexWrap = Wrap.NoWrap;
      Layout.Add(inner, head);
      head.Add(Handle(group));
      Layout.Add(head, Skin.Text(_text.GroupTitle(group.Kind), Skin.Heading, Skin.Bold));
      Layout.Add(head, KindSwitch(group));
      if (_evaluation.Values.TryGetValue(group, out var value)) {
        var trues = group.Children.Count(c => _evaluation.Values.TryGetValue(c, out var v) && v);
        Layout.Add(head, _skin.Light(value, 14));
        Layout.Add(head, Skin.Text(_text.T(value ? "Value.True" : "Value.False", trues, group.Children.Count), Skin.Small));
      }
      foreach (var part in head.Children()) {
        part.style.flexShrink = 0;
      }
      var spacer = Layout.Add(head, new VisualElement());
      spacer.style.flexGrow = 1;
      Layout.Add(head, _skin.Cross(StepIcon, () => Remove(group)));

      foreach (var child in group.Children) {
        Layout.Add(inner, RenderNode(child));
      }
      Layout.Add(inner, Slot(n => group.Children.Add(n), _text.T("Slot.Add"), group));
      return box;
    }

    /// <summary>ALL OF · ANY OF · NONE OF: the container's kind, one click to pick another.</summary>
    private VisualElement KindSwitch(Group group) {
      var row = Layout.Row(2);
      row.style.flexWrap = Wrap.NoWrap;
      row.tooltip = _text.T("Group.Cycle");
      foreach (var kind in new[] { GroupKind.All, GroupKind.Any, GroupKind.None }) {
        var k = kind;
        var button = _skin.Button(_text.T("Spine." + kind), () => {
          group.Kind = k;
          Render();
        }, group.Kind == kind);
        button.Label.RemoveFromClassList(Skin.Normal);
        button.Label.AddToClassList(Skin.Small);
        button.style.minHeight = 20;
        Skin.Padding(button, 1, 6);
        Layout.Add(row, button);
      }
      return row;
    }

    private VisualElement RenderCondition(Condition condition) {
      // [light] [handle] [fields, wrapping onto more lines] [✕]: only the fields wrap; nothing shrinks or overlaps.
      var tile = Layout.Row(8);
      tile.style.flexWrap = Wrap.NoWrap;
      tile.style.alignSelf = Align.FlexStart;
      tile.style.maxWidth = Length.Percent(100);
      _skin.GreenBox(tile);
      Skin.Padding(tile, 6, 10);
      if (_enabled && _evaluation.Reason == condition) {
        Skin.Rimmed(tile, Skin.Highlight, 2, 5);
      }

      tile.Add(_skin.Light(_evaluation.Values.TryGetValue(condition, out var value) ? value : null));
      Layout.Add(tile, Handle(condition)).style.flexShrink = 0;

      var fields = Layout.Add(tile, Layout.Row(8));
      fields.style.flexShrink = 1;
      fields.style.flexGrow = 1;
      Fields(fields, condition);
      _evaluation.Readings.TryGetValue(condition, out var reading);
      var readingText = _text.Reading(condition, reading, _building.Readings);
      if (readingText != null) {
        Layout.Add(fields, Skin.Text(readingText, Skin.Small, Skin.Yellow));
      }
      foreach (var field in fields.Children()) {
        field.style.flexShrink = 0;
        field.style.marginTop = field.style.marginBottom = 2;
      }

      var remove = Layout.Add(tile, _skin.Cross(StepIcon, () => Remove(condition)));
      remove.style.alignSelf = Align.FlexStart;
      return tile;
    }

    private void Fields(VisualElement tile, Condition condition) {
      switch (condition) {
        case MeasureCondition m:
          Layout.Add(tile, Skin.Text(_text.MeasureName(m.Measure), Skin.Normal, Skin.Bold));
          if (BlockText.HasGood(m.Measure)) {
            Layout.Add(tile, GoodChip(m));
          }
          Layout.Add(tile, _skin.Button(_text.T(m.Direction == Direction.Below ? "Field.Below" : "Field.Above"), () => {
            m.Direction = m.Direction == Direction.Below ? Direction.Above : Direction.Below;
            if (m.Restart.HasValue) {
              m.Restart = DefaultRestart(m);
            }
            Render();
          }));
          Layout.Add(tile, Stepper(m.Measure, () => m.Threshold, v => m.Threshold = v));
          if (m.Restart.HasValue) {
            Layout.Add(tile, _skin.Button(_text.T(m.Direction == Direction.Below ? "Field.AgainUnder" : "Field.AgainOver"), () => {
              m.Restart = null;
              Render();
            }));
            Layout.Add(tile, Stepper(m.Measure, () => m.Restart.Value, v => m.Restart = v));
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
          Layout.Add(tile, _skin.Button(_text.T(w.Working ? "Leaf.WorkingHours" : "Leaf.NonWorkingHours"), () => {
            w.Working = !w.Working;
            Render();
          }));
          break;
        case WireCondition x:
          Layout.Add(tile, Skin.Text(_text.T("Field.Wire"), Skin.Normal, Skin.Bold));
          Layout.Add(tile, _skin.Button(_text.T(x.On ? "Wire.On" : "Wire.Off"), () => {
            x.On = !x.On;
            Render();
          }));
          break;
      }
    }

    private static float DefaultRestart(MeasureCondition m) {
      var step = Step(m.Measure) * 5f;
      return m.Direction == Direction.Below ? Mathf.Max(0f, m.Threshold - step) : m.Threshold + step;
    }

    private static float Step(Measure measure) => measure switch {
      Measure.DistrictStock => 10f,
      Measure.OutputStock or Measure.InputStock => 1f,
      Measure.DistrictFillRate or Measure.WaterContamination => 5f,
      Measure.WaterDepth => 0.1f,
      Measure.WaterFlow => 0.1f,
      _ => 0.5f,
    };

    private static float Max(Measure measure) => measure switch {
      Measure.DistrictFillRate or Measure.WaterContamination => 100f,
      Measure.WaterDepth => 30f,
      Measure.WaterFlow => 10f,
      Measure.DaysUntilHazard or Measure.DaysUntilTemperate => 60f,
      _ => 100000f,
    };

    private VisualElement Stepper(Measure measure, Func<float> get, Action<float> set) {
      var step = Step(measure);
      var max = Max(measure);
      return StepperOf(BlockText.Number(measure, get()) + _text.Unit(measure), delta => {
        set(Mathf.Clamp(Mathf.Round((get() + delta * step) / step) * step, 0f, max));
        Render();
      });
    }

    private VisualElement HourStepper(Func<float> get, Action<float> set) =>
        StepperOf(BlockText.Hours(get()), delta => {
          set(Mathf.Repeat(get() + delta * 0.5f, 24f));
          Render();
        });

    /// <summary>[−] value [+], the game's buttons and number field; shift-click moves 10 steps.</summary>
    private VisualElement StepperOf(string value, Action<int> change) {
      var row = Layout.Row(3);
      row.style.flexWrap = Wrap.NoWrap;
      Layout.Add(row, _skin.Minus(StepIcon, shift => change(shift ? -10 : -1)));
      var label = Layout.Add(row, Skin.Text(value, Skin.Normal, Skin.Bold));
      _skin.Input(label);
      label.style.minWidth = 48;
      label.style.unityTextAlign = TextAnchor.MiddleCenter;
      Skin.Padding(label, 2, 6);
      Layout.Add(row, _skin.Plus(StepIcon, shift => change(shift ? 10 : 1)));
      return row;
    }

    private VisualElement GoodChip(MeasureCondition m) {
      var chip = _skin.Button(_text.GoodName(m.Good), () => OpenPicker(_text.T("Picker.Good"), GoodChoices(m)));
      if (!string.IsNullOrEmpty(m.Good) && _goods.HasGood(m.Good)) {
        chip.SetIcon(_goodDescriber.GetIcon(m.Good), 18);
      }
      return chip;
    }

    /// <summary>
    /// The goods to pick from: this building's own goods first (its recipes' ingredients and products, the ones
    /// that matter for its input and output conditions), then every other good. A null action is a caption.
    /// </summary>
    private IEnumerable<(string, Sprite, Action)> GoodChoices(MeasureCondition m) {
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
        yield return (_goods.GetGood(id).PluralDisplayName.Value, _goodDescriber.GetIcon(id), () => m.Good = good);
      }
      if (own.Count > 0 || m.Measure == Measure.OutputStock) {
        yield return (_text.T("Picker.AllGoods"), null, null);
      }
      var all = _goods.Goods
          .Where(id => !own.Contains(id))
          .Select(id => _goods.GetGood(id))
          .OrderBy(g => g.GoodGroupId).ThenBy(g => g.GoodOrder);
      foreach (var good in all) {
        var id = good.Id;
        yield return (good.PluralDisplayName.Value, _goodDescriber.GetIcon(id), () => m.Good = id);
      }
    }

    // ---------------------------------------------------------------- picker

    private void OpenPicker(string title, IEnumerable<(string Label, Sprite Icon, Action Pick)> choices) {
      ClosePicker();
      _picker = new VisualElement();
      _picker.style.position = Position.Absolute;
      _picker.style.left = _picker.style.right = _picker.style.top = _picker.style.bottom = 0;
      _picker.style.backgroundColor = new Color(0, 0, 0, 0.45f);
      _picker.style.alignItems = Align.Center;
      _picker.style.justifyContent = Justify.Center;
      _picker.RegisterCallback<PointerDownEvent>(e => {
        if (e.target == _picker) {
          ClosePicker();
        }
      });

      var box = Layout.Column();
      // 4 columns of 176 + 6 margin, the frame's padding, and the scroll bar.
      box.style.width = 4 * 182 + 2 * 26 + 24;
      box.style.maxHeight = 620;
      _skin.Dialog(box);
      Skin.Padding(box, 22, 26);
      _picker.Add(box);
      Layout.Add(box, Skin.Text(title, Skin.Title));
      var scroll = new ScrollView(ScrollViewMode.Vertical);
      scroll.AddToClassList("game-scroll-view");
      scroll.style.marginTop = 10;
      box.Add(scroll);
      var grid = new VisualElement();
      grid.style.flexDirection = FlexDirection.Row;
      grid.style.flexWrap = Wrap.Wrap;
      scroll.Add(grid);
      foreach (var (label, icon, pick) in choices) {
        if (pick == null) {
          var caption = Caption(label);
          caption.style.width = Length.Percent(100);
          caption.style.marginBottom = 6;
          grid.Add(caption);
          continue;
        }
        var p = pick;
        var item = _skin.Button(label, () => {
          p();
          ClosePicker();
          Render();
        });
        item.style.width = 176;
        item.style.minHeight = 34;
        item.style.justifyContent = Justify.FlexStart;
        item.style.marginRight = item.style.marginBottom = 6;
        item.Label.style.whiteSpace = WhiteSpace.Normal;
        item.Label.style.flexShrink = 1;
        item.Label.style.unityTextAlign = TextAnchor.MiddleLeft;
        if (icon != null) {
          item.SetIcon(icon, 24);
        }
        grid.Add(item);
      }
      _root.Add(_picker);
    }

    private void ClosePicker() {
      _picker?.RemoveFromHierarchy();
      _picker = null;
    }

    // ---------------------------------------------------------------- placing and moving blocks

    /// <summary>A "+" target. <paramref name="into"/>: the group it adds to (to refuse a group into itself).</summary>
    private VisualElement Slot(Action<Node> put, string text, Group into = null) {
      var armed = _armed != null;
      var slot = new VisualElement();
      slot.style.alignSelf = Align.FlexStart;
      _skin.Frame(slot);
      Skin.Padding(slot, 4, 12);
      slot.Add(Skin.Text(text, Skin.Small, Skin.Yellow, Skin.Bold));
      slot.style.opacity = armed ? 1f : 0.7f;
      if (armed) {
        Skin.Rimmed(slot, Skin.Highlight, 2, 4);
      }
      slot.userData = new SlotTarget(put, into);
      slot.RegisterCallback<ClickEvent>(_ => {
        if (_armed != null) {
          Place(_armed, (SlotTarget) slot.userData);
        }
      });
      return slot;
    }

    private sealed class SlotTarget {
      public readonly Action<Node> Put;
      public readonly Group Into;

      public SlotTarget(Action<Node> put, Group into) {
        Put = put;
        Into = into;
      }
    }

    /// <summary>The drag handle of a placed block: drag it to a slot, or click it then click a slot.</summary>
    private VisualElement Handle(Node node) {
      var handle = Skin.Text("⠿", Skin.Heading, Skin.Yellow);
      handle.tooltip = _text.T("Editor.Move");
      handle.RegisterCallback<PointerDownEvent>(e => Press(e, () => node, _text.Describe(node)));
      return handle;
    }

    private void Press(PointerDownEvent e, Func<Node> factory, string name) {
      if (e.button != 0) {
        return;
      }
      _pressPosition = e.position;
      _pressFactory = factory;
      _pressName = name;
      _dragging = false;
      _pointerId = e.pointerId;
      _root.CapturePointer(e.pointerId);
      e.StopPropagation();
    }

    private void OnPointerMove(PointerMoveEvent e) {
      if (_pressFactory == null || e.pointerId != _pointerId) {
        return;
      }
      var position = (Vector2) e.position;
      if (!_dragging && (position - _pressPosition).magnitude > DragThreshold) {
        _dragging = true;
        _ghost.Text = _pressName;
        _ghost.style.display = DisplayStyle.Flex;
        _ghost.BringToFront();
      }
      if (_dragging) {
        var local = _root.WorldToLocal(position);
        _ghost.style.left = local.x + 12;
        _ghost.style.top = local.y + 8;
      }
    }

    private void OnPointerUp(PointerUpEvent e) {
      if (_pressFactory == null || e.pointerId != _pointerId) {
        return;
      }
      var factory = _pressFactory;
      var name = _pressName;
      var dragged = _dragging;
      EndDrag();
      if (!dragged) {
        if (_armed != null && _armedName == name) {
          Disarm();
        } else {
          _armed = factory;
          _armedName = name;
          Render();
        }
        return;
      }
      var target = _root.panel?.Pick(e.position);
      while (target != null && target.userData is not SlotTarget) {
        target = target.parent;
      }
      if (target?.userData is SlotTarget slot) {
        Place(factory, slot);
      }
    }

    private void EndDrag() {
      if (_pointerId >= 0 && _root.HasPointerCapture(_pointerId)) {
        _root.ReleasePointer(_pointerId);
      }
      _pointerId = -1;
      _pressFactory = null;
      _dragging = false;
      _ghost.style.display = DisplayStyle.None;
    }

    private void Disarm() {
      _armed = null;
      _armedName = null;
      Render();
    }

    /// <summary>Puts a new block (from the palette) or moves a placed one into the slot.</summary>
    private void Place(Func<Node> factory, SlotTarget slot) {
      var node = factory();
      if (slot.Into != null && BlockProgram.Walk(node).Contains(slot.Into)) {
        return;  // a container into itself or into one of its own children
      }
      Detach(node);
      slot.Put(node);
      _armed = null;
      _armedName = null;
      Render();
    }

    private void Remove(Node node) {
      Detach(node);
      if (_edit.Mode == ProgramMode.WorksWhen && _edit.Root == null) {
        _edit.Root = new Group(GroupKind.All);
      }
      Render();
    }

    /// <summary>Takes a placed block out of wherever it is (nothing for a new one).</summary>
    private void Detach(Node node) {
      if (_edit.Root == node) {
        _edit.Root = null;
        return;
      }
      foreach (var row in _edit.Rows) {
        if (row.Condition == node) {
          row.Condition = null;
          return;
        }
      }
      foreach (var group in _edit.AllNodes().OfType<Group>()) {
        if (group.Children.Remove(node)) {
          return;
        }
      }
    }
  }
}
