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
    private readonly Skin _skin;
    private readonly BlockText _text;
    private readonly LogicEditor _editor;

    private VisualElement _root;
    private VisualElement _content;
    private Label _title;
    private Label _chip;
    private bool? _chipState;
    private Label _reason;
    private VisualElement _tree;
    private GameButton _toggle;
    private LogicBuilding _building;
    private string _shownTree;

    public LogicFragment(VisualElementLoader visualElementLoader, Skin skin, BlockText text, LogicEditor editor) {
      _visualElementLoader = visualElementLoader;
      _skin = skin;
      _text = text;
      _editor = editor;
    }

    public VisualElement InitializeFragment() {
      // The game's sub-panel frame (from its power meter section), emptied and filled with ours.
      _root = _visualElementLoader.LoadVisualElement("Game/EntityPanel/PowerMeterFragment");
      foreach (var child in _root.Children().ToList()) {
        child.ToggleDisplayStyle(false);
      }
      _content = Layout.Column();
      _content.userData = 6f;
      _root.Add(_content);

      var head = Layout.Add(_content, Layout.Row(8));
      head.style.flexWrap = Wrap.NoWrap;
      _title = Layout.Add(head, Skin.Text(_text.T("Panel.Title"), Skin.Heading, Skin.Bold));
      _chip = Layout.Add(head, Skin.Text("", Skin.Small, Skin.Bold));
      Skin.Padding(_chip, 2, 10);

      _reason = Layout.Add(_content, Skin.Text("", "entity-panel__text", Skin.Normal));

      _tree = Layout.Add(_content, Layout.Column());
      _skin.BrownBox(_tree);
      Skin.Padding(_tree, 6, 8);
      _tree.userData = 2f;

      var buttons = Layout.Add(_content, Layout.Row(8));
      buttons.style.flexWrap = Wrap.NoWrap;
      var edit = Layout.Add(buttons, _skin.Button(_text.T("Panel.Edit"), () => {
        if (_building) {
          _editor.Open(_building);
        }
      }));
      edit.style.flexGrow = 1;
      edit.style.minHeight = 30;
      _toggle = Layout.Add(buttons, _skin.Button("", () => {
        if (_building) {
          _building.SetEnabled(!_building.LogicOn);
          _shownTree = null;
        }
      }));
      _toggle.style.minHeight = 30;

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

      _toggle.Text = _text.T(_building.LogicOn ? "Panel.TurnOff" : "Panel.TurnOn");
      _toggle.SetEnabled(hasBlocks);
      if (!_building.LogicOn) {
        SetChip(_text.T("Chip.Disabled"), null);
        _reason.text = _text.T(_building.StoppedByPlayer ? "Panel.StoppedByPlayer" : hasBlocks ? "Panel.Off" : "Panel.Empty");
      } else if (last == null) {
        SetChip("…", null);
        _reason.text = "";
      } else if (program.Mode == ProgramMode.WorksWhen) {
        SetChip(_text.T(last.Works ? "Chip.On" : "Chip.Off"), last.Works);
        _reason.text = last.Works ? "" : _text.T("Panel.Because", _text.Describe(last.Reason));
      } else {
        var label = _building.StateOptions.FirstOrDefault(o => o.Id == last.State).Label ?? last.State;
        SetChip(label, last.State != LogicBuilding.PausedState);
        _reason.text = last.Row < 0 ? _text.T("Panel.Otherwise") : _text.T("Panel.Because", _text.Describe(last.Reason));
      }
      _reason.ToggleDisplayStyle(_reason.text.Length > 0);
      RenderTree(program, last);
    }

    private void SetChip(string text, bool? on) {
      _chip.text = text;
      if (_chipState != on || _chip.style.backgroundImage.keyword == StyleKeyword.Undefined) {
        _chipState = on;
        _skin.Chip(_chip, on);
      }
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
        var line = Layout.Add(_tree, Layout.Row(6));
        line.style.flexWrap = Wrap.NoWrap;
        line.style.paddingLeft = depth * 14;
        if (value.HasValue) {
          line.Add(_skin.Light(value, 11));
        }
        Layout.Add(line, Skin.Text(text, Skin.Small));
      }
      if (lines.Count > MaxTreeLines) {
        Layout.Add(_tree, Skin.Text(_text.T("Panel.More", lines.Count - MaxTreeLines), Skin.Small, Skin.Yellow));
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
