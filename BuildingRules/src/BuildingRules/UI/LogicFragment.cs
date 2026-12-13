using System;
using System.Collections.Generic;
using System.Linq;
using BuildingRules.Core.Blocks;
using BuildingRules.Logic;
using Timberborn.BaseComponentSystem;
using Timberborn.CoreUI;
using Timberborn.EntityPanelSystem;
using UnityEngine;
using UnityEngine.UIElements;
using TimberProfiler.Metrics;

namespace BuildingRules.UI {

  /// <summary>
  /// The building panel's Building Rules section: whether the logic runs, what each control set and why, the
  /// rules with their lights, and the Edit button that opens <see cref="LogicEditor"/>.
  /// </summary>
  internal class LogicFragment : IEntityPanelFragment {

    // Settings shown before "… n more"; the rules list is folded away until asked for.
    private const int MaxSettingLines = 6;

    private readonly VisualElementLoader _visualElementLoader;
    private readonly Skin _skin;
    private readonly BlockText _text;
    private readonly LogicEditor _editor;
    private readonly LogicOverview _overview;
    private readonly CopyRulesTool _copyTool;
    private GameButton _copyToArea;

    private VisualElement _root;
    private VisualElement _gameAutomation;
    private bool _gameAutomationHidden;
    private VisualElement _content;
    private Label _title;
    private Label _chip;
    private VisualElement _switch;
    private VisualElement _knob;
    private GameButton _edit;
    private Label _reason;
    private VisualElement _notice;
    private VisualElement _tree;
    private VisualElement _overrides;
    private string _shownOverrides;
    private GameButton _copyOriginal;
    private LogicBuilding _building;
    private string _shownTree;
    private bool _showAllSettings;
    private bool _showRules;

    public LogicFragment(VisualElementLoader visualElementLoader, Skin skin, BlockText text, LogicEditor editor,
                         LogicOverview overview, CopyRulesTool copyTool) {
      _visualElementLoader = visualElementLoader;
      _skin = skin;
      _text = text;
      _editor = editor;
      _overview = overview;
      _copyTool = copyTool;
    }

    public VisualElement InitializeFragment() {
      // The game's sub-panel frame (from its power meter section), emptied and filled with ours.
      _root = _visualElementLoader.LoadVisualElement("Game/EntityPanel/PowerMeterFragment");
      foreach (var child in _root.Children().ToList()) {
        child.ToggleDisplayStyle(false);
      }
      _content = Layout.Column();
      _content.userData = 6f;
      // The game's frame may centre its children, which sized the box by its rows: stretch to the frame instead.
      _root.style.alignItems = Align.Stretch;
      _content.style.alignSelf = Align.Stretch;
      _content.style.width = Length.Percent(100);
      _root.Add(_content);

      var head = Layout.Add(_content, Layout.Row(8));
      head.style.flexWrap = Wrap.NoWrap;
      _title = Layout.Add(head, Skin.Text(_text.T("Panel.Title"), Skin.Heading, Skin.Bold));
      // The power button: green while the logic runs, red when it is off; a click flips it, and with it
      // who controls the building.
      // The on / off switch: its knob's side says it too, for those who can't tell green from red.
      _switch = Layout.Add(head, new VisualElement());
      _switch.style.width = 38;
      _switch.style.height = 20;
      _switch.style.flexShrink = 0;
      Skin.Rimmed(_switch, Skin.Rim, 2, 10);
      _knob = new VisualElement();
      _knob.style.position = Position.Absolute;
      _knob.style.top = 1;
      _knob.style.width = _knob.style.height = 14;
      _knob.style.borderTopLeftRadius = _knob.style.borderTopRightRadius = 7;
      _knob.style.borderBottomLeftRadius = _knob.style.borderBottomRightRadius = 7;
      _knob.style.backgroundColor = new Color(0.92f, 0.87f, 0.76f);
      _knob.pickingMode = PickingMode.Ignore;
      _switch.Add(_knob);
      _skin.Tip(_switch, _text.T("Panel.SwitchHint"));
      _switch.RegisterCallback<ClickEvent>(_ => {
        if (_building && _building.UnreadableProgram == null && (_building.IsSignalProducer || !_building.Rules.IsEmpty)) {
          _skin.ClickSound();
          _building.SetEnabled(!(_building.IsSignalProducer ? _building.UsesModOutput : _building.LogicOn));
          _shownTree = null;
        }
      });
      // No "LOGIC ON / OFF" text: the knob and colour say it, and the tooltip names it.
      _chip = Skin.Text("", Skin.Small, Skin.Bold);
      var spacer = Layout.Add(head, new VisualElement());
      spacer.style.flexGrow = 1;
      Layout.Add(head, IconButton(true, _text.T("Panel.Edit"), () => {
        if (_building) {
          _editor.Open(_building);
        }
      }));
      _copyToArea = Layout.Add(head, AreaButton(_text.T("CopyTool.Title"), () => _copyTool.Start(_building)));
      Layout.Add(head, IconButton(false, _text.T("Overview.Open"), _overview.Open));

      // The message and its "Resume logic" buttons: an amber box of their own while a hand has taken a setting over.
      _notice = Layout.Add(_content, Layout.Column());
      _reason = Layout.Add(_notice, Skin.Text("", "entity-panel__text", Skin.Normal));

      _overrides = Layout.Add(_notice, Layout.Column());

      _tree = Layout.Add(_content, Layout.Column());
      _skin.BrownBox(_tree);
      Skin.Padding(_tree, 6, 8);
      _tree.userData = 2f;
      // Always almost the panel's full width, whatever the rows hold.
      _tree.style.alignSelf = Align.Stretch;
      _tree.style.marginLeft = _tree.style.marginRight = 6;

      // A labelled button for the first time only; afterwards the icon in the header does it.
      _edit = Layout.Add(_content, _skin.Button(_text.T("Panel.Edit"), () => {
        if (_building) {
          _editor.Open(_building);
        }
      }));
      _edit.style.minHeight = 30;
      _copyOriginal = Layout.Add(_content, _skin.Button(_text.T("Panel.CopyOriginal"), () => {
        if (_building?.UnreadableProgram != null) {
          GUIUtility.systemCopyBuffer = _building.UnreadableProgram;
        }
      }));
      _copyOriginal.ToggleDisplayStyle(false);

      foreach (var preset in new[] { _copyOriginal }) {
        preset.Label.style.whiteSpace = WhiteSpace.Normal;
        preset.Label.style.flexShrink = 1;
      }
      _root.ToggleDisplayStyle(false);
      return _root;
    }

    public void ShowFragment(BaseComponent entity) {
      _building = entity.GetComponent<LogicBuilding>();
      ShowGameAutomation();
      _shownTree = null;
      _shownOverrides = null;
      _showAllSettings = false;
      _showRules = false;
    }

    /// <summary>Gives the game's selector back (it is shared by every building).</summary>
    private void ShowGameAutomation() {
      if (_gameAutomation != null) {
        _gameAutomation.style.position = StyleKeyword.Null;
        _gameAutomation.style.visibility = StyleKeyword.Null;
        _gameAutomation.style.left = StyleKeyword.Null;
        _gameAutomation = null;
        _gameAutomationHidden = false;
      }
    }

    public void ClearFragment() {
      ShowGameAutomation();
      _building = null;
      _root.ToggleDisplayStyle(false);
    }

    /// <summary>
    /// The game's own "Automate" selector sits in a sibling fragment that shows itself every update, so it is hidden
    /// with properties it doesn't touch (taken out of the layout, invisible) while the logic controls the building.
    /// </summary>
    private void HideGameAutomation(bool hide) {
      if (_gameAutomation == null && _root.panel != null) {
        // Every fragment of the entity panel lives in one tree; the game's selector is named "Input".
        // Relays, timers and memories have one too: take the one that is on screen for this building.
        var selector = _root.panel.visualTree.Query<VisualElement>("Input").Build()
            .FirstOrDefault(e => e.GetType().Name == "TransmitterSelector"
                && e.parent != null && e.parent.resolvedStyle.display == DisplayStyle.Flex);
        _gameAutomation = selector?.parent;
        if (_gameAutomation != null) {
          Debug.Log("[BuildingRules] Found the game's automation selector to hide while the logic runs.");
        }
      }
      if (_gameAutomation == null || hide == _gameAutomationHidden) {
        return;
      }
      _gameAutomationHidden = hide;
      _gameAutomation.style.position = hide ? Position.Absolute : StyleKeyword.Null;
      _gameAutomation.style.visibility = hide ? Visibility.Hidden : StyleKeyword.Null;
      // Off screen too: a child that sets itself visible (the signal's light) would otherwise float over the panel.
      _gameAutomation.style.left = hide ? -10000f : StyleKeyword.Null;
    }

    public void UpdateFragment() {
      HideGameAutomation(_building && !_building.IsSignalProducer && _building.LogicControls);
      if (!_building || !_building.Shown) {
        _root.ToggleDisplayStyle(false);
        return;
      }
      _root.ToggleDisplayStyle(true);
      var rules = _building.Rules;
      BoxNotice(_building.LogicOn && !rules.IsEmpty && _building.UnreadableProgram == null && _building.AnyStopped
          && !(_building.IsSignalProducer && !_building.UsesModOutput));
      _copyOriginal.ToggleDisplayStyle(_building.UnreadableProgram != null);
      _copyToArea.ToggleDisplayStyle(CopyRulesTool.CanCopy(_building));
      _edit.ToggleDisplayStyle(rules.IsEmpty && _building.UnreadableProgram == null);
      if (_building.IsSignalProducer && !_building.UsesModOutput) {
        SetChip(_text.T("Controller.Native"), null);
        _reason.text = _text.T("Controller.NativeHint");
        _reason.ToggleDisplayStyle(true);
        _tree.ToggleDisplayStyle(false);
        _shownTree = null;
        _overrides.Clear();
        _shownOverrides = null;
        return;
      }
      if (_building.UnreadableProgram != null) {
        _overrides.Clear();
        _shownOverrides = null;
        SetChip(_text.T("Chip.Disabled"), null);
        _reason.text = _text.T("Panel.Unreadable");
        _reason.ToggleDisplayStyle(true);
        _tree.Clear();
        _tree.ToggleDisplayStyle(false);
        return;
      }
      var hasRules = !rules.IsEmpty;
      if (!_building.LogicOn) {
        SetChip(_text.T("Chip.Disabled"), null);
        if (hasRules) {
          // Off: nothing below the header (the rules are in the editor).
          _reason.ToggleDisplayStyle(false);
          _overrides.Clear();
          _shownOverrides = null;
          _tree.Clear();
          _tree.ToggleDisplayStyle(false);
          _shownTree = null;
          return;
        }
        _reason.text = _text.T("Panel.Empty");
      } else {
        SetChip(_text.T("Chip.Running"), _building.AnyStopped ? null : true);
        _reason.text = _building.AnyStopped
            ? _text.T(_building.UsedSettings.Count(s => _building.Run(s)?.Stopped == true) > 1
                ? "Panel.StoppedByPlayerMany" : "Panel.StoppedByPlayer")
            : _building.Last == null ? _text.T("Panel.Waiting")
            : _building.IsSite ? _text.T("Panel.Construction") : "";
      }
      _reason.ToggleDisplayStyle(_reason.text.Length > 0);
      RenderOverrides(rules);
      RenderTree(rules, _building.Last);
    }

    /// <summary>The amber box around the hand-set message, or nothing around any other message.</summary>
    private void BoxNotice(bool amber) {
      _notice.style.backgroundColor = amber ? new Color(0.29f, 0.2f, 0.09f) : StyleKeyword.Null;
      Skin.Rimmed(_notice, new Color(0.79f, 0.6f, 0.23f), amber ? 2 : 0, 3);
      Skin.Padding(_notice, amber ? 4 : 0, amber ? 8 : 0);
    }

    private void RenderOverrides(RuleSet rules) {
      var stopped = _building.AnyStopped
          ? _building.UsedSettings.Where(s => _building.Run(s)?.Stopped == true).ToArray()
          : Array.Empty<string>();
      var key = string.Join("|", stopped.Select(s => s + "=" + _building.Observed(s) + ">"
          + (_building.Last != null && _building.Last.Results.TryGetValue(s, out var result) ? result.State : "")));
      if (key == _shownOverrides) return;
      _shownOverrides = key;
      _overrides.Clear();
      foreach (var setting in stopped) {
        var row = Layout.Add(_overrides, Layout.Row(6));
        var observed = _building.Observed(setting);
        var requested = _building.Last != null && _building.Last.Results.TryGetValue(setting, out var result)
            ? result.State : null;
        var detail = _text.SettingName(setting) + " · "
            + (observed == null ? _text.T("Reading.None") : _building.StateLabel(setting, observed))
            + " → " + (requested == null ? _text.T("Reading.None") : _building.StateLabel(setting, requested));
        Layout.Add(row, Skin.Text(detail, Skin.Small));
        Layout.Add(row, _skin.Button(_text.T("Panel.Resume"), () => {
          _building?.Resume(setting);
          _shownTree = null;
          _shownOverrides = null;
        }));
      }
    }

    private void SetChip(string text, bool? on) {
      _chip.text = text;
      _switch.tooltip = _text.T(_building != null && _building.IsSignalProducer
          ? "Controller.ToggleHint" : "Panel.SwitchHint");
      var enabled = _building != null && (_building.IsSignalProducer ? _building.UsesModOutput : _building.LogicOn);
      _switch.style.backgroundColor = on == true ? new Color(0.2f, 0.52f, 0.36f)
          : enabled ? new Color(0.6f, 0.42f, 0.15f) : new Color(0.27f, 0.25f, 0.23f);
      _knob.style.left = enabled ? 19 : 1;
    }

    /// <summary>A small square icon button drawn from shapes (a pencil, or four tiles), with a tooltip.</summary>
    /// <summary>A dragged area: an outline with a building in its corner.</summary>
    private GameButton AreaButton(string tooltip, System.Action onClick) {
      var button = _skin.Button("", onClick);
      _skin.Tip(button, tooltip);
      button.style.minWidth = 30;
      button.style.minHeight = 28;
      Skin.Padding(button, 3, 5);
      var icon = new VisualElement();
      icon.style.width = icon.style.height = 16;
      icon.pickingMode = PickingMode.Ignore;
      var color = new Color(0.96f, 0.78f, 0.31f);
      var outline = new VisualElement();
      outline.style.width = outline.style.height = 14;
      Skin.Rimmed(outline, color, 2, 1);
      icon.Add(outline);
      var tile = new VisualElement();
      tile.style.position = Position.Absolute;
      tile.style.left = tile.style.top = 8;
      tile.style.width = tile.style.height = 8;
      tile.style.backgroundColor = color;
      icon.Add(tile);
      button.SetIcon(icon);
      icon.style.marginRight = 0;
      button.Label.ToggleDisplayStyle(false);
      return button;
    }

    private GameButton IconButton(bool pencil, string tooltip, System.Action onClick) {
      var button = _skin.Button("", onClick);
      _skin.Tip(button, tooltip);
      button.style.minWidth = 30;
      button.style.minHeight = 28;
      Skin.Padding(button, 3, 5);
      var icon = new VisualElement();
      icon.style.width = icon.style.height = 16;
      icon.pickingMode = PickingMode.Ignore;
      var color = new Color(0.96f, 0.78f, 0.31f);
      if (pencil) {
        var bar = new VisualElement();
        bar.style.position = Position.Absolute;
        bar.style.left = 6;
        bar.style.top = 0;
        bar.style.width = 4;
        bar.style.height = 15;
        bar.style.backgroundColor = color;
        bar.style.rotate = new Rotate(new Angle(45f));
        icon.Add(bar);
      } else {
        for (var i = 0; i < 4; i++) {
          var tile = new VisualElement();
          tile.style.position = Position.Absolute;
          tile.style.left = i % 2 * 9;
          tile.style.top = i / 2 * 9;
          tile.style.width = tile.style.height = 7;
          tile.style.backgroundColor = color;
          icon.Add(tile);
        }
      }
      button.SetIcon(icon);
      icon.style.marginRight = 0;
      button.Label.ToggleDisplayStyle(false);
      return button;
    }

    /// <summary>
    /// A line per setting (what it is, which rule set it), then the rules with their lights; rebuilt only when what
    /// it shows changed.
    /// </summary>
    private void RenderTree(RuleSet rules, RuleEvaluation last) {
      using var timing = PerfKit.Measure("Building Rules building panel");
      var settings = new List<(string Setting, string Name, string Value, string Why, bool Stopped, string State)>();
      foreach (var setting in _building.UsedSettings) {
        var name = _text.SettingName(setting);
        if (_building.Run(setting)?.Stopped == true) {
          settings.Add((setting, name, _text.T("Panel.ByHand"), "", true, null));
        } else if (last != null && last.Results.TryGetValue(setting, out var result)) {
          // A variable: its value now (its formula is in the rules).
          var state = setting == Settings.Notice && !NoticeState.Parse(result.State).Shown ? _text.T("State.NoticeNone")
              : Settings.IsVariable(setting)
              ? name + " (" + (_building.VariableValue(setting) is { } value ? BlockText.VariableNumber(value) : _text.T("Reading.None")) + ")"
              : _text.StateLabel(_building, setting, result.State);
          var why = result.Rule < 0 ? _text.T("Rule.ByDefault") : RuleLabel(rules, result.Rule, result.Number);
          settings.Add((setting, name, state, why, false, result.State));
        } else {
          settings.Add((setting, name, "", "", false, null));
        }
      }
      var ruleLines = new List<(int Depth, string Text, bool? Value, bool Bold)>();
      foreach (var entry in rules.Walk()) {
        var rule = entry.Rule;
        var i = entry.Index;
        bool? value = last != null && i < last.Active.Count && rule.Condition != null ? last.Active[i] : null;
        var actions = string.Join(", ", rule.Actions.Select(a => a.Setting == Settings.Works
            ? _building.StateLabel(a.Setting, a.State) : _text.SettingName(a.Setting)));
        var when = rule.Condition == null ? "…" : _text.Describe(rule.Condition, _building.StateLabel, _building.Readings.WaterNaming);
        ruleLines.Add((entry.Depth, rule.Name.Length > 0 ? rule.Name
            : _text.T("Panel.Rule", entry.Number, when, actions.Length > 0 ? actions : "…"), value, false));
      }
      var key = "" + string.Join("\n", settings.Select(x => $"{x.Setting}|{x.Value}|{x.Why}|{x.Stopped}|{x.State}"))
          + "\n" + string.Join("\n", ruleLines.Select(l => $"{l.Depth}|{l.Text}|{l.Value}"))
          + $"#{_showAllSettings}{_showRules}";
      if (key == _shownTree) {
        return;
      }
      _shownTree = key;
      _tree.Clear();
      _tree.ToggleDisplayStyle(settings.Count + ruleLines.Count > 0);
      var shown = _showAllSettings ? settings.Count : System.Math.Min(settings.Count, MaxSettingLines);
      foreach (var setting in settings.Take(shown)) {
        AddSettingRow(setting.Setting, setting.Name, setting.Value, setting.Why, setting.Stopped, setting.State);
      }
      if (settings.Count > shown) {
        AddToggle(_text.T("Panel.More", settings.Count - shown), () => _showAllSettings = true);
      } else if (_showAllSettings && settings.Count > MaxSettingLines) {
        AddToggle(_text.T("Panel.Fewer"), () => _showAllSettings = false);
      }
    }

    /// <summary>A setting: its icon, what it is now (bold) with its name, and on the right which rule set it.</summary>
    private void AddSettingRow(string setting, string name, string value, string why, bool stopped, string state) {
      var row = Layout.Add(_tree, Layout.Row(6));
      row.style.flexWrap = Wrap.NoWrap;
      row.style.minHeight = 20;
      // Every row has the same icon slot, so the values line up.
      var slot = Layout.Add(row, new VisualElement());
      slot.style.width = slot.style.height = 18;
      slot.style.flexShrink = 0;
      slot.style.alignItems = Align.Center;
      slot.style.justifyContent = Justify.Center;
      var icon = state == null ? null : _editor.PanelIcon(_building, new RuleAction(setting, state), 18);
      if (icon != null) {
        icon.style.flexShrink = 0;
        slot.Add(icon);
      } else if (stopped) {
        slot.Add(_skin.Light(null, 14));
      }
      // The icon and the value say it; the setting's name is in the tooltip.
      var text = Layout.Add(row, Skin.Text(value.Length == 0 ? name : value, Skin.Small, Skin.Bold));
      Ellipsis(text);
      text.style.flexShrink = 0;
      text.style.maxWidth = Length.Percent(72);
      _skin.Tip(row, name);
      _skin.Tip(text, value.Length == 0 ? name : value);
      if (why.Length > 0) {
        var by = Layout.Add(row, Skin.Text(why, Skin.Small, Skin.Yellow));
        Ellipsis(by);
        by.style.flexGrow = 1;
        by.style.flexShrink = 1;
        by.style.unityTextAlign = TextAnchor.MiddleRight;
        _skin.Tip(by, why);
      }
    }

    /// <summary>The name of the rule at this place in the walk (or "Rule 3").</summary>
    private string RuleLabel(RuleSet rules, int index, string number) {
      foreach (var entry in rules.Walk()) {
        if (entry.Index == index) {
          return _editor.RuleName(entry.Rule, number);
        }
      }
      return _text.T("Rule.DefaultName", number);
    }

    private void AddTreeLine(int depth, string text, bool? value, bool bold) {
      var line = Layout.Add(_tree, Layout.Row(6));
      line.style.flexWrap = Wrap.NoWrap;
      line.style.paddingLeft = depth * 14;
      if (value.HasValue) {
        line.Add(_skin.Light(value, 11));
      }
      var label = Layout.Add(line, bold ? Skin.Text(text, Skin.Small, Skin.Bold) : Skin.Text(text, Skin.Small));
      Ellipsis(label);
      label.style.flexShrink = 1;
      _skin.Tip(label, text);
    }

    /// <summary>One line that ends in "…" instead of running past the panel.</summary>
    private static void Ellipsis(Label label) {
      label.style.minWidth = 0;
      label.style.whiteSpace = WhiteSpace.NoWrap;
      label.style.overflow = Overflow.Hidden;
      label.style.textOverflow = TextOverflow.Ellipsis;
    }

    /// <summary>A yellow clickable line in the tree ("… 3 more", "Show rules (4)").</summary>
    private void AddToggle(string text, System.Action click) {
      var label = Layout.Add(_tree, Skin.Text(text, Skin.Small, Skin.Yellow));
      label.RegisterCallback<ClickEvent>(_ => {
        click();
        _shownTree = null;
      });
    }
  }
}
