using System;
using System.Collections.Generic;
using System.Linq;
using BuildingRules.Core.Blocks;
using Timberborn.CoreUI;
using UnityEngine;
using UnityEngine.UIElements;

namespace BuildingRules.UI {

  // The rule cards, "otherwise" and the "now" tiles.
  public partial class LogicEditor {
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
        _skin.Tip(mark, _text.T("Rule.Decides"));
      } else if (value && !active && entry.Parent >= 0) {
        _skin.Tip(mark, _text.T("Rule.OuterFalse", entries[entry.Parent].Number));
      }
      var defaultName = _text.T("Rule.DefaultName", entry.Number);
      var nameField = Layout.Add(nameRow, InputField(rule.Name.Length > 0 ? rule.Name : defaultName, text => {
        text = (text ?? "").Trim();
        rule.Name = text == defaultName ? "" : text;
      }, RuleNameLimit, 120, false));
      nameField.style.flexGrow = 1;
      nameField.style.flexShrink = 1;
      _skin.Tip(nameField, _text.T("Rule.NameHint"));
      RuleCommands(nameRow, rule, siblings, position);
      var row = Layout.Add(box, Layout.Row(RuleGap));
      row.style.flexWrap = Wrap.NoWrap;
      row.style.alignItems = Align.FlexStart;
      row.style.marginTop = 6;
      if (!rule.Enabled) {
        row.style.opacity = 0.5f;
      }

      // The body: the condition (with the rule's ↑ ↓ ✕ at its top right), and under it the actions.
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
      _skin.Tip(button, _text.T(rule.Enabled ? "Rule.Disable" : "Rule.Enable"));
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
      _skin.Tip(button, tooltip);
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
      _skin.Tip(title, _text.T("Rule.OtherwiseHint"));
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
  }

}
