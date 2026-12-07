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
  /// The block editor window: a palette of blocks on the left, the building's program on the right (one root
  /// block; ALL / ANY / NONE containers that nest; atomic conditions). Blocks are placed by clicking a palette
  /// item then a "+" slot, or by dragging; ✕ removes, the container title cycles ALL / ANY / NONE. It edits a
  /// copy: Done (or Enter) applies it, ✕ / Escape drops it.
  /// </summary>
  public class LogicEditor : IPanelController, ILoadableSingleton {

    private const float DragThreshold = 6f;

    private readonly PanelStack _panelStack;
    private readonly BlockText _text;
    private readonly IGoodService _goods;
    private readonly GoodDescriber _goodDescriber;

    private VisualElement _root;
    private VisualElement _palette;
    private ScrollView _program;
    private Label _hint;
    private Button _enabledButton;
    private VisualElement _modeRow;
    private VisualElement _picker;
    private Label _ghost;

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

    public LogicEditor(PanelStack panelStack, BlockText text, IGoodService goods, GoodDescriber goodDescriber) {
      _panelStack = panelStack;
      _text = text;
      _goods = goods;
      _goodDescriber = goodDescriber;
    }

    public bool IsOpen => _building != null;

    public void Load() {
      _root = new VisualElement();
      _root.style.flexGrow = 1;
      _root.style.alignItems = Align.Center;
      _root.style.justifyContent = Justify.Center;
      _root.pickingMode = PickingMode.Ignore;

      var window = Wood.Column();
      window.style.width = 1120;
      window.style.height = 720;
      window.style.backgroundColor = Wood.Board;
      Wood.Border(window, 3, Wood.Edge, 8);
      _root.Add(window);

      var header = Wood.Row(12);
      header.style.flexWrap = Wrap.NoWrap;
      header.style.backgroundColor = Wood.Header;
      Wood.Padding(header, 10, 18);
      header.style.borderBottomWidth = 3;
      header.style.borderBottomColor = Wood.Edge;
      window.Add(header);
      Wood.Add(header, Wood.Text(_text.T("Editor.Title"), Wood.Cream, 22, true));
      _enabledButton = Wood.Add(header, Wood.Button("", ToggleEnabled, Wood.On, Wood.Cream));
      _modeRow = Wood.Add(header, Wood.Row(4));
      var spacer = Wood.Add(header, new VisualElement());
      spacer.style.flexGrow = 1;
      Wood.Add(header, Wood.Button(_text.T("Editor.Cancel"), OnUICancelled, Wood.Panel, Wood.Cream, 14));
      Wood.Add(header, Wood.Button(_text.T("Editor.Done"), () => OnUIConfirmed(), Wood.Gold, Wood.Ink, 14));

      var body = new VisualElement();
      body.style.flexDirection = FlexDirection.Row;
      body.style.flexGrow = 1;
      body.style.minHeight = 0;
      window.Add(body);

      var paletteScroll = new ScrollView(ScrollViewMode.Vertical);
      paletteScroll.style.width = 260;
      paletteScroll.style.backgroundColor = Wood.Panel;
      paletteScroll.style.borderRightWidth = 3;
      paletteScroll.style.borderRightColor = Wood.Edge;
      body.Add(paletteScroll);
      _palette = Wood.Column();
      Wood.Padding(_palette, 14, 14);
      _palette.userData = 8f;
      paletteScroll.Add(_palette);

      _program = new ScrollView(ScrollViewMode.Vertical);
      _program.style.flexGrow = 1;
      body.Add(_program);

      _hint = Wood.Text("", Wood.Muted, 13);
      Wood.Padding(_hint, 8, 18);
      _hint.style.backgroundColor = Wood.Header;
      _hint.style.borderTopWidth = 2;
      _hint.style.borderTopColor = Wood.Edge;
      window.Add(_hint);

      _ghost = Wood.Text("", Wood.Ink, 13, true);
      _ghost.style.position = Position.Absolute;
      _ghost.style.backgroundColor = Wood.Tag;
      Wood.Padding(_ghost, 4, 10);
      Wood.Border(_ghost, 2, Wood.Edge, 6);
      _ghost.pickingMode = PickingMode.Ignore;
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

    private void ToggleEnabled() {
      _enabled = !_enabled;
      Render();
    }

    // ---------------------------------------------------------------- rendering

    private void Render() {
      if (_building == null) {
        return;
      }
      _evaluation = EvaluateInPlace();
      _enabledButton.text = _text.T(_enabled ? "Editor.On" : "Editor.Off");
      _enabledButton.style.backgroundColor = _enabled ? Wood.On : Wood.Off;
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
        var selected = _edit.Mode == mode;
        var label = mode == ProgramMode.WorksWhen ? _text.T("Root.WorksWhen") : _text.T(_building.StateTarget.TitleLocKey.Substring(BlockText.Prefix.Length));
        Wood.Add(_modeRow, Wood.Button(label, () => SwitchMode(mode), selected ? Wood.Gold : Wood.Panel,
            selected ? Wood.Ink : Wood.Cream));
      }
    }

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
      Wood.Add(_palette, Caption(_text.T("Palette.Logic")));
      foreach (var kind in new[] { GroupKind.All, GroupKind.Any, GroupKind.None }) {
        var k = kind;
        var item = PaletteItem(_text.GroupTitle(kind), Wood.Of(kind), Wood.Cream, () => new Group(k));
        Wood.Add(_palette, item);
      }
      Wood.Add(_palette, Caption(_text.T("Palette.Conditions")));
      foreach (var (name, factory) in ConditionFactories()) {
        Wood.Add(_palette, PaletteItem(name, Wood.Cream, Wood.Ink, factory));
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

    private VisualElement PaletteItem(string name, Color background, Color color, Func<Node> factory) {
      var item = Wood.Text(name, color, 13, true);
      item.style.backgroundColor = background;
      Wood.Padding(item, 6, 10);
      Wood.Border(item, 2, _armed != null && _armedName == name ? Wood.Reason : Wood.Edge, 6);
      item.RegisterCallback<PointerDownEvent>(e => Press(e, factory, name));
      return item;
    }

    private static Label Caption(string text) {
      var caption = Wood.Text(text.ToUpperInvariant(), Wood.Muted, 11, true);
      caption.style.marginTop = 6;
      return caption;
    }

    private void RenderProgram() {
      var offset = _program.scrollOffset;
      _program.Clear();
      var content = Wood.Column();
      Wood.Padding(content, 20, 24);
      _program.Add(content);

      var root = Wood.Column();
      root.style.backgroundColor = Wood.Root;
      Wood.Border(root, 3, Wood.Edge, 12);
      content.Add(root);

      var title = Wood.Row(12);
      title.style.flexWrap = Wrap.NoWrap;
      Wood.Padding(title, 10, 16);
      title.style.borderBottomWidth = 3;
      title.style.borderBottomColor = Wood.Edge;
      root.Add(title);

      var slotArea = Wood.Column();
      Wood.Padding(slotArea, 12, 12);
      slotArea.userData = 10f;
      root.Add(slotArea);

      if (_edit.Mode == ProgramMode.WorksWhen) {
        Wood.Add(title, Wood.Text(_text.T("Root.WorksWhen"), Wood.Cream, 20, true));
        AddChip(title, _evaluation.Works);
        Wood.Add(slotArea, NodeOrSlot(_edit.Root, n => _edit.Root = n));
      } else {
        Wood.Add(title, Wood.Text(_text.T(_building.StateTarget?.TitleLocKey.Substring(BlockText.Prefix.Length) ?? "Root.Recipe"), Wood.Cream, 20, true));
        Wood.Add(title, Wood.Text(_text.T("Root.FirstMatch"), Wood.Muted, 13));
        RenderRows(slotArea);
      }
      _program.schedule.Execute(() => _program.scrollOffset = offset);
    }

    private void AddChip(VisualElement title, bool works) {
      var spacer = Wood.Add(title, new VisualElement());
      spacer.style.flexGrow = 1;
      var chip = Wood.Text(_text.T(!_enabled ? "Chip.Disabled" : works ? "Chip.On" : "Chip.Off"), Wood.Cream, 13, true);
      chip.style.backgroundColor = !_enabled ? Wood.Panel : works ? Wood.On : Wood.Off;
      Wood.Padding(chip, 3, 12);
      Wood.Border(chip, 2, Wood.Edge, 12);
      Wood.Add(title, chip);
    }

    private void RenderRows(VisualElement area) {
      var options = _building.StateOptions;
      for (var i = 0; i < _edit.Rows.Count; i++) {
        var index = i;
        var row = _edit.Rows[i];
        var line = Wood.Row(10);
        line.style.flexWrap = Wrap.NoWrap;
        line.style.alignItems = Align.FlexStart;
        line.style.backgroundColor = new Color(0, 0, 0, 0.18f);
        Wood.Padding(line, 8, 8);
        Wood.Border(line, _evaluation.Row == i ? 3 : 0, Wood.True, 8);
        Wood.Add(area, line);
        Wood.Add(line, StateChip(options, row.State, id => row.State = id));
        Wood.Add(line, Wood.Text(_text.T("Root.When"), Wood.Muted, 13, true)).style.marginTop = 6;
        var slot = Wood.Add(line, Wood.Column());
        slot.style.flexGrow = 1;
        slot.Add(NodeOrSlot(row.Condition, n => row.Condition = n));
        var tools = Wood.Add(line, Wood.Row(4));
        tools.style.flexWrap = Wrap.NoWrap;
        if (i > 0) {
          Wood.Add(tools, SmallButton("↑", () => SwapRows(index, index - 1)));
        }
        if (i < _edit.Rows.Count - 1) {
          Wood.Add(tools, SmallButton("↓", () => SwapRows(index, index + 1)));
        }
        Wood.Add(tools, SmallButton("✕", () => {
          _edit.Rows.RemoveAt(index);
          Render();
        }));
      }
      Wood.Add(area, Wood.Button(_text.T("Root.AddRow"), () => {
        _edit.Rows.Add(new StateRow(options.Count > 0 ? options[0].Id : "", null));
        Render();
      }, Wood.Panel, Wood.Muted)).style.alignSelf = Align.FlexStart;

      var otherwise = Wood.Row(10);
      otherwise.style.flexWrap = Wrap.NoWrap;
      Wood.Padding(otherwise, 8, 8);
      Wood.Border(otherwise, _evaluation.Row < 0 ? 3 : 2, _evaluation.Row < 0 ? Wood.True : Wood.Muted, 8);
      Wood.Add(area, otherwise);
      Wood.Add(otherwise, StateChip(options, _edit.Otherwise, id => _edit.Otherwise = id));
      Wood.Add(otherwise, Wood.Text(_text.T("Root.Otherwise"), Wood.Muted, 13, true));
    }

    private void SwapRows(int a, int b) {
      (_edit.Rows[a], _edit.Rows[b]) = (_edit.Rows[b], _edit.Rows[a]);
      Render();
    }

    private VisualElement StateChip(IReadOnlyList<StateOption> options, string id, Action<string> set) {
      var label = options.FirstOrDefault(o => o.Id == id).Label ?? id;
      var chip = Wood.Button(label, () => OpenPicker(_text.T("Picker.State"),
          options.Select(o => (o.Label, (Sprite) null, (Action) (() => set(o.Id))))), Wood.Cream, Wood.Ink, 16);
      chip.style.minWidth = 110;
      Wood.Padding(chip, 8, 12);
      return chip;
    }

    private VisualElement NodeOrSlot(Node node, Action<Node> put) =>
        node == null ? Slot(put, _text.T("Slot.Empty")) : RenderNode(node);

    private VisualElement RenderNode(Node node) =>
        node is Group g ? RenderGroup(g) : RenderCondition((Condition) node);

    private VisualElement RenderGroup(Group group) {
      var box = new VisualElement();
      box.style.flexDirection = FlexDirection.Row;
      box.style.backgroundColor = Wood.Of(group.Kind);
      var reason = _enabled && _evaluation.Reason == group;
      Wood.Border(box, reason ? 3 : 2, reason ? Wood.Reason : Wood.Edge, 8);

      var spine = new VisualElement();
      spine.style.width = 30;
      spine.style.alignItems = Align.Center;
      spine.style.justifyContent = Justify.Center;
      spine.style.borderRightWidth = 2;
      spine.style.borderRightColor = Wood.Edge;
      var spineText = Wood.Text(_text.T("Spine." + group.Kind), Wood.Cream, 12, true);
      spineText.style.rotate = new Rotate(new Angle(-90, AngleUnit.Degree));
      spineText.style.whiteSpace = WhiteSpace.NoWrap;
      spine.Add(spineText);
      box.Add(spine);

      var inner = Wood.Column();
      inner.style.flexGrow = 1;
      inner.style.backgroundColor = new Color(0, 0, 0, 0.18f);
      Wood.Padding(inner, 8, 10);
      inner.userData = 8f;
      box.Add(inner);

      var head = Wood.Row(8);
      Wood.Add(inner, head);
      head.Add(Handle(group));
      Wood.Add(head, Wood.Text(_text.GroupTitle(group.Kind), Wood.Cream, 15, true));
      Wood.Add(head, KindSwitch(group));
      if (_evaluation.Values.TryGetValue(group, out var value)) {
        var trues = group.Children.Count(c => _evaluation.Values.TryGetValue(c, out var v) && v);
        Wood.Add(head, Wood.Text(_text.T(value ? "Value.True" : "Value.False", trues, group.Children.Count),
            value ? Wood.Hex(0x9fd69a) : Wood.Hex(0xf0907a), 12, true));
      }
      var spacer = Wood.Add(head, new VisualElement());
      spacer.style.flexGrow = 1;
      Wood.Add(head, SmallButton("✕", () => Remove(group)));

      foreach (var child in group.Children) {
        Wood.Add(inner, RenderNode(child));
      }
      Wood.Add(inner, Slot(n => group.Children.Add(n), _text.T("Slot.Add"), group));
      return box;
    }

    private VisualElement RenderCondition(Condition condition) {
      // [light] [handle] [fields, wrapping onto more lines] [✕]: only the fields wrap; nothing shrinks or overlaps.
      var tile = Wood.Row(8);
      tile.style.flexWrap = Wrap.NoWrap;
      tile.style.alignSelf = Align.FlexStart;
      tile.style.maxWidth = Length.Percent(100);
      tile.style.backgroundColor = Wood.Cream;
      var reason = _enabled && _evaluation.Reason == condition;
      Wood.Border(tile, reason ? 3 : 2, reason ? Wood.Reason : Wood.Edge, 8);
      Wood.Padding(tile, 6, 10);

      tile.Add(Wood.Dot(_evaluation.Values.TryGetValue(condition, out var value) ? value : null));
      Wood.Add(tile, Handle(condition)).style.flexShrink = 0;

      var fields = Wood.Add(tile, Wood.Row(8));
      fields.style.flexShrink = 1;
      fields.style.flexGrow = 1;
      Fields(fields, condition);
      _evaluation.Readings.TryGetValue(condition, out var reading);
      var readingText = _text.Reading(condition, reading, _building.Readings);
      if (readingText != null) {
        Wood.Add(fields, Wood.Text(readingText, Wood.MutedInk, 12));
      }
      foreach (var field in fields.Children()) {
        field.style.flexShrink = 0;
        field.style.marginTop = field.style.marginBottom = 2;
      }

      var remove = Wood.Add(tile, SmallButton("✕", () => Remove(condition), Wood.Tag, Wood.Ink));
      remove.style.flexShrink = 0;
      remove.style.alignSelf = Align.FlexStart;
      return tile;
    }

    /// <summary>ALL OF · ANY OF · NONE OF: the container's kind, one click to pick another.</summary>
    private VisualElement KindSwitch(Group group) {
      var row = Wood.Row(0);
      row.style.flexWrap = Wrap.NoWrap;
      row.tooltip = _text.T("Group.Cycle");
      foreach (var kind in new[] { GroupKind.All, GroupKind.Any, GroupKind.None }) {
        var k = kind;
        var selected = group.Kind == kind;
        var button = Wood.Button(_text.T("Spine." + kind), () => {
          group.Kind = k;
          Render();
        }, selected ? Wood.Of(kind) : new Color(0, 0, 0, 0.2f), selected ? Wood.Cream : Wood.Muted, 11);
        Wood.Padding(button, 2, 7);
        Wood.Border(button, 1, Wood.Edge, 0);
        button.style.borderLeftWidth = kind == GroupKind.All ? 1 : 0;
        if (selected) {
          Wood.Border(button, 2, Wood.Cream, 0);
        }
        button.style.borderTopLeftRadius = button.style.borderBottomLeftRadius = kind == GroupKind.All ? 5 : 0;
        button.style.borderTopRightRadius = button.style.borderBottomRightRadius = kind == GroupKind.None ? 5 : 0;
        row.Add(button);
      }
      return row;
    }

    private void Fields(VisualElement tile, Condition condition) {
      switch (condition) {
        case MeasureCondition m:
          Wood.Add(tile, Wood.Text(_text.MeasureName(m.Measure), Wood.Ink, 14, true));
          if (BlockText.HasGood(m.Measure)) {
            Wood.Add(tile, GoodChip(m));
          }
          Wood.Add(tile, TagButton(_text.T(m.Direction == Direction.Below ? "Field.Below" : "Field.Above"), () => {
            m.Direction = m.Direction == Direction.Below ? Direction.Above : Direction.Below;
            if (m.Restart.HasValue) {
              m.Restart = DefaultRestart(m);
            }
            Render();
          }));
          Wood.Add(tile, Stepper(m.Measure, () => m.Threshold, v => m.Threshold = v));
          if (m.Restart.HasValue) {
            Wood.Add(tile, TagButton(_text.T(m.Direction == Direction.Below ? "Field.AgainUnder" : "Field.AgainOver"), () => {
              m.Restart = null;
              Render();
            }));
            Wood.Add(tile, Stepper(m.Measure, () => m.Restart.Value, v => m.Restart = v));
          } else {
            Wood.Add(tile, TagButton(_text.T("Field.AddAgain"), () => {
              m.Restart = DefaultRestart(m);
              m.Latched = true;
              Render();
            }));
          }
          break;
        case InputsCondition:
          Wood.Add(tile, Wood.Text(_text.T("Leaf.Inputs"), Wood.Ink, 14, true));
          break;
        case SeasonCondition s:
          Wood.Add(tile, Wood.Text(_text.T("Field.SeasonIs"), Wood.Ink, 14, true));
          foreach (var season in new[] { Season.Temperate, Season.Drought, Season.Badtide }) {
            var on = (s.Seasons & season) != 0;
            var chip = Wood.Add(tile, Wood.Button(_text.T("Season." + season), () => {
              s.Seasons ^= season;
              Render();
            }, on ? Wood.Tag : Wood.Hex(0xece1c8), on ? Wood.Ink : Wood.MutedInk));
            chip.style.opacity = on ? 1f : 0.7f;
          }
          break;
        case HoursCondition h:
          Wood.Add(tile, Wood.Text(_text.T("Field.From"), Wood.Ink, 14, true));
          Wood.Add(tile, HourStepper(() => h.From, v => h.From = v));
          Wood.Add(tile, Wood.Text(_text.T("Field.To"), Wood.Ink, 14, true));
          Wood.Add(tile, HourStepper(() => h.To, v => h.To = v));
          break;
        case WorkingHoursCondition w:
          Wood.Add(tile, TagButton(_text.T(w.Working ? "Leaf.WorkingHours" : "Leaf.NonWorkingHours"), () => {
            w.Working = !w.Working;
            Render();
          }));
          break;
        case WireCondition x:
          Wood.Add(tile, Wood.Text(_text.T("Field.Wire"), Wood.Ink, 14, true));
          Wood.Add(tile, TagButton(_text.T(x.On ? "Wire.On" : "Wire.Off"), () => {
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

    /// <summary>[−] value [+]; shift-click moves 10 steps.</summary>
    private static VisualElement StepperOf(string value, Action<int> change) {
      var row = Wood.Row(2);
      row.style.flexWrap = Wrap.NoWrap;
      Wood.Add(row, StepButton("−", -1, change));
      var label = Wood.Add(row, Wood.Text(value, Wood.Ink, 14, true));
      label.style.backgroundColor = Wood.Tag;
      label.style.minWidth = 44;
      label.style.unityTextAlign = TextAnchor.MiddleCenter;
      Wood.Padding(label, 2, 6);
      Wood.Radius(label, 4);
      Wood.Add(row, StepButton("+", 1, change));
      return row;
    }

    private static Button StepButton(string text, int direction, Action<int> change) {
      var button = new Button { text = text };
      button.RegisterCallback<ClickEvent>(e => change(direction * (e.shiftKey ? 10 : 1)));
      button.style.backgroundColor = Wood.Hex(0xece1c8);
      button.style.color = Wood.Ink;
      button.style.fontSize = 14;
      button.style.unityFontStyleAndWeight = FontStyle.Bold;
      button.style.width = 22;
      button.style.marginLeft = button.style.marginRight = button.style.marginTop = button.style.marginBottom = 0;
      Wood.Padding(button, 0, 0);
      Wood.Border(button, 1, Wood.MutedInk, 4);
      return button;
    }

    private static Button TagButton(string text, Action onClick) {
      var button = Wood.Button(text, onClick, Wood.Tag, Wood.Ink);
      Wood.Border(button, 1, Wood.MutedInk, 4);
      Wood.Padding(button, 2, 8);
      return button;
    }

    private static Button SmallButton(string text, Action onClick) =>
        SmallButton(text, onClick, new Color(0, 0, 0, 0.25f), Wood.Cream);

    private static Button SmallButton(string text, Action onClick, Color background, Color color) {
      var button = Wood.Button(text, onClick, background, color, 12);
      Wood.Padding(button, 1, 6);
      Wood.Border(button, 1, Wood.Edge, 4);
      return button;
    }

    private VisualElement GoodChip(MeasureCondition m) {
      var chip = TagButton("", () => OpenPicker(_text.T("Picker.Good"), GoodChoices(m)));
      var icon = !string.IsNullOrEmpty(m.Good) && _goods.HasGood(m.Good) ? _goodDescriber.GetIcon(m.Good) : null;
      IconAndText(chip, icon, 18, _text.GoodName(m.Good), Wood.Ink, 13);
      return chip;
    }

    /// <summary>
    /// Fills a text-less button with [icon] label. (A button's own text is drawn over its whole box, so an icon
    /// inserted next to it overlaps.)
    /// </summary>
    private static void IconAndText(Button button, Sprite icon, float size, string text, Color color, int fontSize) {
      button.text = "";
      button.style.flexDirection = FlexDirection.Row;
      button.style.alignItems = Align.Center;
      if (icon != null) {
        var image = new Image { sprite = icon };
        image.style.width = image.style.height = size;
        image.style.flexShrink = 0;
        image.style.marginRight = 5;
        button.Add(image);
      }
      var label = Wood.Text(text, color, fontSize, true);
      label.style.whiteSpace = WhiteSpace.NoWrap;
      button.Add(label);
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

      var box = Wood.Column();
      // 4 columns of 168 + 6 margin, the box's padding and border, and the scroll bar.
      box.style.width = 4 * 174 + 2 * 14 + 2 * 3 + 20;
      box.style.maxHeight = 600;
      box.style.backgroundColor = Wood.Header;
      Wood.Border(box, 3, Wood.Edge, 10);
      Wood.Padding(box, 12, 14);
      _picker.Add(box);
      Wood.Add(box, Wood.Text(title, Wood.Cream, 16, true));
      var scroll = new ScrollView(ScrollViewMode.Vertical);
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
        var item = Wood.Button("", () => {
          p();
          ClosePicker();
          Render();
        }, Wood.Panel, Wood.Cream, 13);
        item.style.width = 168;
        item.style.marginRight = item.style.marginBottom = 6;
        IconAndText(item, icon, 24, label, Wood.Cream, 13);
        item.Q<Label>().style.whiteSpace = WhiteSpace.Normal;
        item.Q<Label>().style.flexShrink = 1;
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
      var slot = Wood.Text(text, armed ? Wood.Cream : Wood.Muted, 12, true);
      slot.style.alignSelf = Align.FlexStart;
      Wood.Padding(slot, 4, 10);
      Wood.Border(slot, 2, armed ? Wood.Reason : new Color(0.96f, 0.93f, 0.84f, 0.4f), 5);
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
      var handle = Wood.Text("⠿", node is Group ? Wood.Cream : Wood.MutedInk, 16, true);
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
        _ghost.text = _pressName;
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
