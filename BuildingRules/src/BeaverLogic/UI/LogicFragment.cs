using System.Collections.Generic;
using System.Linq;
using BeaverLogic.Core.Blocks;
using BeaverLogic.Logic;
using Timberborn.BaseComponentSystem;
using Timberborn.CoreUI;
using Timberborn.EntityPanelSystem;
using UnityEngine;
using UnityEngine.UIElements;
using TimberProfiler.Metrics;

namespace BeaverLogic.UI {

  /// <summary>
  /// The building panel's Beaver Logic section: whether the logic runs, what each control set and why, the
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

    private VisualElement _root;
    private VisualElement _content;
    private Label _title;
    private Label _chip;
    private bool? _chipState;
    private Label _reason;
    private VisualElement _tree;
    private VisualElement _overrides;
    private string _shownOverrides;
    private GameButton _copyOriginal;
    private GameButton _storagePreset;
    private GameButton _pumpPreset;
    private GameButton _gathererPreset;
    private LogicBuilding _building;
    private string _shownTree;
    private bool _showAllSettings;
    private bool _showRules;

    public LogicFragment(VisualElementLoader visualElementLoader, Skin skin, BlockText text, LogicEditor editor,
                         LogicOverview overview) {
      _visualElementLoader = visualElementLoader;
      _skin = skin;
      _text = text;
      _editor = editor;
      _overview = overview;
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
      // The chip is the on / off switch (design D): a click turns the logic on or off.
      _chip.tooltip = _text.T("Panel.SwitchHint");
      _chip.RegisterCallback<ClickEvent>(_ => {
        if (_building && _building.UnreadableProgram == null && !_building.Rules.IsEmpty) {
          _skin.ClickSound();
          _building.SetEnabled(!_building.LogicOn);
          _shownTree = null;
        }
      });

      _reason = Layout.Add(_content, Skin.Text("", "entity-panel__text", Skin.Normal));

      _overrides = Layout.Add(_content, Layout.Column());

      _tree = Layout.Add(_content, Layout.Column());
      _skin.BrownBox(_tree);
      Skin.Padding(_tree, 6, 8);
      _tree.userData = 2f;

      // Edit, Settlement logic and Turn off on one row (they wrap on a narrow panel).
      var buttons = Layout.Add(_content, Layout.Row(6));
      var edit = Layout.Add(buttons, _skin.Button(_text.T("Panel.Edit"), () => {
        if (_building) {
          _editor.Open(_building);
        }
      }));
      edit.style.flexGrow = 1;
      edit.style.minHeight = 30;
      var settlement = Layout.Add(buttons, _skin.Button(_text.T("Overview.Open"), _overview.Open));
      settlement.style.minHeight = 30;
      _storagePreset = Layout.Add(_content, _skin.Button(_text.T("Panel.StoragePreset"), () => {
        if (_building) _editor.OpenStoragePreset(_building);
      }));
      _storagePreset.ToggleDisplayStyle(false);
      _pumpPreset = Layout.Add(_content, _skin.Button(_text.T("Panel.PumpPreset"), () => {
        if (_building) _editor.OpenPumpPreset(_building);
      }));
      _pumpPreset.ToggleDisplayStyle(false);
      _gathererPreset = Layout.Add(_content, _skin.Button(_text.T("Panel.GathererPreset"), () => {
        if (_building) _editor.OpenGathererPreset(_building);
      }));
      _gathererPreset.ToggleDisplayStyle(false);
      _copyOriginal = Layout.Add(_content, _skin.Button(_text.T("Panel.CopyOriginal"), () => {
        if (_building?.UnreadableProgram != null) {
          GUIUtility.systemCopyBuffer = _building.UnreadableProgram;
        }
      }));
      _copyOriginal.ToggleDisplayStyle(false);

      foreach (var preset in new[] { _storagePreset, _pumpPreset, _gathererPreset, _copyOriginal }) {
        preset.Label.style.whiteSpace = WhiteSpace.Normal;
        preset.Label.style.flexShrink = 1;
      }
      _root.ToggleDisplayStyle(false);
      return _root;
    }

    public void ShowFragment(BaseComponent entity) {
      _building = entity.GetComponent<LogicBuilding>();
      _shownTree = null;
      _shownOverrides = null;
      _showAllSettings = false;
      _showRules = false;
    }

    public void ClearFragment() {
      _building = null;
      _root.ToggleDisplayStyle(false);
    }

    public void UpdateFragment() {
      if (!_building || !_building.IsFinished || !_building.Shown) {
        _root.ToggleDisplayStyle(false);
        return;
      }
      _root.ToggleDisplayStyle(true);
      var rules = _building.Rules;
      _storagePreset.ToggleDisplayStyle(rules.IsEmpty && _building.Readings.HasStockpile
          && _building.Has(Settings.Emptying) && _building.UnreadableProgram == null);
      _pumpPreset.ToggleDisplayStyle(rules.IsEmpty && _building.Readings.HasIntakeWater
          && _building.Has(Settings.PumpDepth) && _building.CanPause);
      _gathererPreset.ToggleDisplayStyle(rules.IsEmpty && _building.Readings.Yields != null
          && _building.Has(Settings.Gathering) && _building.CanPause);
      _copyOriginal.ToggleDisplayStyle(_building.UnreadableProgram != null);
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
        _reason.text = _text.T(hasRules ? "Panel.Off" : "Panel.Empty");
      } else {
        SetChip(_text.T("Chip.Running"), _building.AnyStopped ? null : true);
        _reason.text = _building.AnyStopped ? _text.T("Panel.StoppedByPlayer")
            : _building.Last == null ? _text.T("Panel.Waiting") : "";
      }
      _reason.ToggleDisplayStyle(_reason.text.Length > 0);
      RenderOverrides(rules);
      RenderTree(rules, _building.Last);
    }

    private void RenderOverrides(RuleSet rules) {
      var stopped = rules.UsedSettings().Where(s => _building.Run(s)?.Stopped == true).ToArray();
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
      if (_chipState != on || _chip.style.backgroundImage.keyword == StyleKeyword.Undefined) {
        _chipState = on;
        _skin.Chip(_chip, on);
      }
    }

    /// <summary>
    /// A line per setting (what it is, which rule set it), then the rules with their lights; rebuilt only when what
    /// it shows changed.
    /// </summary>
    private void RenderTree(RuleSet rules, RuleEvaluation last) {
      using var timing = PerfKit.Measure("Beaver Logic building panel");
      // The game's automation input, when something is wired to the building: the rules can read it too.
      var wire = _building.Readings.Wire;
      var settings = new List<(string Setting, string Name, string Value, string Why, bool Stopped, string State)>();
      foreach (var setting in rules.UsedSettings()) {
        var name = _text.SettingName(setting);
        if (_building.Run(setting)?.Stopped == true) {
          settings.Add((setting, name, _text.T("Panel.ByHand"), "", true, null));
        } else if (last != null && last.Results.TryGetValue(setting, out var result)) {
          // A variable: its value now (its formula is in the rules).
          var state = Settings.IsVariable(setting)
              ? (_building.VariableValue(setting) is { } value ? BlockText.VariableNumber(value) : _text.T("Reading.None"))
              : _text.StateLabel(_building, setting, result.State);
          var why = result.Rule < 0 ? _text.T("Rule.ByDefault")
              : _text.T("Panel.Why", result.Number, _text.Describe(result.Reason, _building.StateLabel, _building.Readings.WaterNaming));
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
        ruleLines.Add((entry.Depth, _text.T("Panel.Rule", entry.Number, when, actions.Length > 0 ? actions : "…"), value, false));
      }
      var key = wire + "|" + string.Join("\n", settings.Select(x => $"{x.Setting}|{x.Value}|{x.Why}|{x.Stopped}"))
          + "\n" + string.Join("\n", ruleLines.Select(l => $"{l.Depth}|{l.Text}|{l.Value}"))
          + $"#{_showAllSettings}{_showRules}";
      if (key == _shownTree) {
        return;
      }
      _shownTree = key;
      _tree.Clear();
      _tree.ToggleDisplayStyle(settings.Count + ruleLines.Count > 0 || wire != WireState.Disconnected);
      if (wire != WireState.Disconnected) {
        var row = Layout.Add(_tree, Layout.Row(6));
        row.style.flexWrap = Wrap.NoWrap;
        row.Add(_skin.Light(wire == WireState.On, 16));
        Layout.Add(row, Skin.Text(_text.T("Panel.Wired", _text.T("Wire." + wire)), Skin.Small, Skin.Bold));
      }
      var shown = _showAllSettings ? settings.Count : System.Math.Min(settings.Count, MaxSettingLines);
      foreach (var setting in settings.Take(shown)) {
        AddSettingRow(setting.Setting, setting.Name, setting.Value, setting.Why, setting.Stopped, setting.State);
      }
      if (settings.Count > shown) {
        AddToggle(_text.T("Panel.More", settings.Count - shown), () => _showAllSettings = true);
      } else if (_showAllSettings && settings.Count > MaxSettingLines) {
        AddToggle(_text.T("Panel.Fewer"), () => _showAllSettings = false);
      }
      if (ruleLines.Count > 0) {
        AddToggle(_text.T(_showRules ? "Panel.HideRules" : "Panel.ShowRules", ruleLines.Count), () => _showRules = !_showRules);
        if (_showRules) {
          foreach (var (depth, text, value, bold) in ruleLines) {
            AddTreeLine(depth, text, value, bold);
          }
        }
      }
    }

    /// <summary>A setting: its icon, what it is now (bold) with its name, and on the right which rule set it.</summary>
    private void AddSettingRow(string setting, string name, string value, string why, bool stopped, string state) {
      var row = Layout.Add(_tree, Layout.Row(6));
      row.style.flexWrap = Wrap.NoWrap;
      row.style.minHeight = 20;
      var icon = state == null ? null : _editor.PanelIcon(_building, new RuleAction(setting, state), 18);
      if (icon != null) {
        icon.style.flexShrink = 0;
        row.Add(icon);
      } else if (stopped) {
        row.Add(_skin.Light(null, 14));
      }
      var text = Layout.Add(row, Skin.Text(value.Length == 0 ? name : value, Skin.Small, Skin.Bold));
      text.style.flexShrink = 1;
      if (value.Length > 0) {
        Layout.Add(row, Skin.Text(name, Skin.Small)).style.flexShrink = 0;
      }
      if (why.Length > 0) {
        var by = Layout.Add(row, Skin.Text(why, Skin.Small, Skin.Yellow));
        by.style.flexGrow = 1;
        by.style.unityTextAlign = TextAnchor.MiddleRight;
        by.style.flexShrink = 1;
      }
    }

    private void AddTreeLine(int depth, string text, bool? value, bool bold) {
      var line = Layout.Add(_tree, Layout.Row(6));
      line.style.flexWrap = Wrap.NoWrap;
      line.style.paddingLeft = depth * 14;
      if (value.HasValue) {
        line.Add(_skin.Light(value, 11));
      }
      Layout.Add(line, bold ? Skin.Text(text, Skin.Small, Skin.Bold) : Skin.Text(text, Skin.Small));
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
