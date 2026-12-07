using System.Linq;
using BeaverLogic.Core.Blocks;
using BeaverLogic.Logic;
using Timberborn.BaseComponentSystem;
using Timberborn.CoreUI;
using Timberborn.EntityPanelSystem;
using UnityEngine;
using UnityEngine.UIElements;

namespace BeaverLogic.UI {

  /// <summary>
  /// The building panel's Beaver Logic section: whether the program runs, what it decided and why, a small
  /// read-only view of the blocks, and the Edit button that opens <see cref="LogicEditor"/>.
  /// </summary>
  internal class LogicFragment : IEntityPanelFragment {

    private const int MaxTreeLines = 8;

    private readonly VisualElementLoader _visualElementLoader;
    private readonly BlockText _text;
    private readonly LogicEditor _editor;

    private VisualElement _root;
    private VisualElement _content;
    private Label _title;
    private Label _chip;
    private Label _reason;
    private VisualElement _tree;
    private Button _toggle;
    private LogicBuilding _building;
    private string _shownTree;

    public LogicFragment(VisualElementLoader visualElementLoader, BlockText text, LogicEditor editor) {
      _visualElementLoader = visualElementLoader;
      _text = text;
      _editor = editor;
    }

    public VisualElement InitializeFragment() {
      // The game's sub-panel frame (from its power meter section), emptied and filled with ours.
      _root = _visualElementLoader.LoadVisualElement("Game/EntityPanel/PowerMeterFragment");
      foreach (var child in _root.Children().ToList()) {
        child.ToggleDisplayStyle(false);
      }
      _content = Wood.Column();
      _content.userData = 6f;
      _root.Add(_content);

      var head = Wood.Add(_content, Wood.Row(8));
      head.style.flexWrap = Wrap.NoWrap;
      _title = Wood.Add(head, Wood.Text(_text.T("Panel.Title"), Wood.Cream, 15, true));
      _chip = Wood.Add(head, Wood.Text("", Wood.Cream, 12, true));
      Wood.Padding(_chip, 2, 10);
      Wood.Border(_chip, 2, Wood.Edge, 10);

      _reason = Wood.Add(_content, Wood.Text("", Wood.Muted, 13));

      _tree = Wood.Add(_content, Wood.Column());
      _tree.style.backgroundColor = new Color(0, 0, 0, 0.25f);
      Wood.Padding(_tree, 6, 8);
      Wood.Radius(_tree, 6);
      _tree.userData = 2f;

      var buttons = Wood.Add(_content, Wood.Row(8));
      buttons.style.flexWrap = Wrap.NoWrap;
      var edit = Wood.Add(buttons, Wood.Button(_text.T("Panel.Edit"), () => {
        if (_building) {
          _editor.Open(_building);
        }
      }, Wood.Gold, Wood.Ink, 14));
      edit.style.flexGrow = 1;
      Wood.Padding(edit, 7, 10);
      _toggle = Wood.Add(buttons, Wood.Button("", () => {
        if (_building) {
          _building.SetEnabled(!_building.LogicOn);
          _shownTree = null;
        }
      }, Wood.Panel, Wood.Cream, 14));
      Wood.Padding(_toggle, 7, 12);

      _root.ToggleDisplayStyle(false);
      return _root;
    }

    public void ShowFragment(BaseComponent entity) {
      _building = entity.GetComponent<LogicBuilding>();
      _shownTree = null;
    }

    public void ClearFragment() {
      _building = null;
      _root.ToggleDisplayStyle(false);
    }

    public void UpdateFragment() {
      if (!_building || !_building.IsFinished || !(_building.CanPause || _building.CanUseStates)) {
        _root.ToggleDisplayStyle(false);
        return;
      }
      _root.ToggleDisplayStyle(true);
      if (_building.LogicOn && _building.Last == null) {
        // Not run yet (loaded while the game is paused): run it now rather than show "…" until the next tick.
        _building.Evaluate();
      }
      var program = _building.Program;
      var last = _building.Last;
      var hasBlocks = program.AllNodes().Any() || program.Rows.Count > 0;

      _toggle.text = _text.T(_building.LogicOn ? "Panel.TurnOff" : "Panel.TurnOn");
      _toggle.SetEnabled(hasBlocks);
      if (!_building.LogicOn) {
        SetChip(_text.T("Chip.Disabled"), Wood.Panel);
        _reason.text = _text.T(_building.StoppedByPlayer ? "Panel.StoppedByPlayer" : hasBlocks ? "Panel.Off" : "Panel.Empty");
      } else if (last == null) {
        SetChip("…", Wood.Panel);
        _reason.text = "";
      } else if (program.Mode == ProgramMode.WorksWhen) {
        SetChip(_text.T(last.Works ? "Chip.On" : "Chip.Off"), last.Works ? Wood.On : Wood.Off);
        _reason.text = last.Works ? "" : _text.T("Panel.Because", _text.Describe(last.Reason));
      } else {
        var label = _building.StateOptions.FirstOrDefault(o => o.Id == last.State).Label ?? last.State;
        SetChip(label, last.State == LogicBuilding.PausedState ? Wood.Off : Wood.On);
        _reason.text = last.Row < 0 ? _text.T("Panel.Otherwise") : _text.T("Panel.Because", _text.Describe(last.Reason));
      }
      _reason.ToggleDisplayStyle(_reason.text.Length > 0);
      RenderTree(program, last);
    }

    private void SetChip(string text, Color color) {
      _chip.text = text;
      _chip.style.backgroundColor = color;
    }

    /// <summary>A few indented lines with lights; rebuilt only when what it shows changed.</summary>
    private void RenderTree(BlockProgram program, Evaluation last) {
      var lines = new System.Collections.Generic.List<(int Depth, string Text, bool? Value)>();
      if (program.Mode == ProgramMode.WorksWhen) {
        Collect(program.Root, 0, last, lines);
      } else {
        var options = _building.StateOptions;
        foreach (var row in program.Rows) {
          var label = options.FirstOrDefault(o => o.Id == row.State).Label ?? row.State;
          lines.Add((0, _text.T("Panel.Row", label), null));
          Collect(row.Condition, 1, last, lines);
        }
        var otherwise = options.FirstOrDefault(o => o.Id == program.Otherwise).Label ?? program.Otherwise;
        lines.Add((0, _text.T("Panel.OtherwiseRow", otherwise), null));
      }
      var key = string.Join("\n", lines.Select(l => $"{l.Depth}|{l.Text}|{l.Value}"));
      if (key == _shownTree) {
        return;
      }
      _shownTree = key;
      _tree.Clear();
      _tree.ToggleDisplayStyle(lines.Count > 0);
      foreach (var (depth, text, value) in lines.Take(MaxTreeLines)) {
        var line = Wood.Add(_tree, Wood.Row(6));
        line.style.flexWrap = Wrap.NoWrap;
        line.style.paddingLeft = depth * 14;
        if (value.HasValue) {
          var dot = Wood.Dot(value);
          dot.style.width = dot.style.height = 9;
          line.Add(dot);
        }
        Wood.Add(line, Wood.Text(text, Wood.Cream, 12));
      }
      if (lines.Count > MaxTreeLines) {
        Wood.Add(_tree, Wood.Text(_text.T("Panel.More", lines.Count - MaxTreeLines), Wood.Muted, 12));
      }
    }

    private void Collect(Node node, int depth, Evaluation last,
                         System.Collections.Generic.List<(int, string, bool?)> lines) {
      if (node == null) {
        return;
      }
      bool? value = last != null && last.Values.TryGetValue(node, out var v) ? v : null;
      lines.Add((depth, _text.Describe(node), value));
      if (node is Group group) {
        foreach (var child in group.Children) {
          Collect(child, depth + 1, last, lines);
        }
      }
    }
  }
}
