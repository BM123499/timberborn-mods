using System;
using System.Collections.Generic;
using System.Linq;
using BuildingRules.Core;
using BuildingRules.Core.Blocks;
using BuildingRules.Logic;
using Timberborn.CoreUI;
using Timberborn.SingletonSystem;
using UnityEngine;
using UnityEngine.UIElements;

namespace BuildingRules.UI {

  /// <summary>Configured buildings and editable shared values.</summary>
  internal sealed class LogicOverview : IPanelController, ILoadableSingleton {
    private readonly PanelStack _panels;
    private readonly LogicService _logic;
    private readonly GlobalVariables _globals;
    private readonly LogicEditor _editor;
    private readonly Skin _skin;
    private readonly BlockText _text;
    private VisualElement _root;
    private VisualElement _rows;
    private VisualElement _shared;
    private VisualElement _buildingsTab;
    private VisualElement _sharedTab;
    private readonly List<GameButton> _filterButtons = new();
    private readonly List<GameButton> _tabButtons = new();
    private TextField _search;
    private TextField _manualName;
    private TextField _manualValue;
    private Label _manualMessage;
    private readonly List<(string Name, Label Label)> _sharedLabels = new();
    private string _query = "";
    private int _filter;
    private int _tab;

    private static readonly string[] FilterKeys = { "Overview.All", "Overview.Active", "Overview.Disabled", "Overview.Overrides" };
    private const float DistrictWidth = 110f;
    private const float StatusWidth = 120f;
    private const float NowWidth = 190f;
    private const float ActionWidth = 110f;
    private const float SharedNameWidth = 150f;
    private const float SharedValueWidth = 70f;
    private const float SharedManualWidth = 200f;

    public LogicOverview(PanelStack panels, LogicService logic, GlobalVariables globals, LogicEditor editor,
                         Skin skin, BlockText text) {
      _panels = panels;
      _logic = logic;
      _globals = globals;
      _editor = editor;
      _skin = skin;
      _text = text;
    }

    public void Load() {
      _root = new VisualElement();
      _root.style.position = Position.Absolute;
      _root.style.left = _root.style.right = _root.style.top = _root.style.bottom = 0;
      _root.style.backgroundColor = new Color(0, 0, 0, 0.6f);
      _root.style.alignItems = Align.Center;
      _root.style.justifyContent = Justify.Center;
      _skin.AddStyles(_root);

      var frame = Layout.Column();
      frame.userData = 8f;
      frame.style.width = 900;
      frame.style.height = Length.Percent(92);
      frame.style.maxHeight = 860;
      _skin.Dialog(frame);
      Skin.Padding(frame, 24, 28);
      _root.Add(frame);

      // The title on the ribbon, ✕ on the corner; the two tabs below, clear of both.
      _skin.TitleRibbon(frame, _text.T("Overview.Title"));
      _skin.CloseCorner(frame, Close);
      var header = Layout.Add(frame, Layout.Row(12));
      header.style.flexWrap = Wrap.NoWrap;
      header.style.marginTop = 26;
      var tabNames = new[] { "Overview.Buildings", "Overview.Shared" };
      for (var i = 0; i < tabNames.Length; i++) {
        var index = i;
        _tabButtons.Add(Layout.Add(header, _skin.Button(_text.T(tabNames[i]), () => {
          _tab = index;
          Render();
        })));
      }

      // Buildings: search and filters (with counts) in a bar of their own, then the table.
      _buildingsTab = Layout.Add(frame, Layout.Column());
      _buildingsTab.userData = 8f;
      _buildingsTab.style.flexGrow = 1;
      _buildingsTab.style.minHeight = 0;
      Layout.Add(_buildingsTab, Skin.Text(_text.T("Overview.Search"), Skin.Small, Skin.Yellow));
      var bar = Layout.Add(_buildingsTab, Layout.Row(8));
      bar.style.flexWrap = Wrap.NoWrap;
      _search = Input(250);
      _search.style.flexGrow = 1;
      _skin.Tip(_search, _text.T("Overview.Search"));
      _search.RegisterValueChangedCallback(e => {
        _query = e.newValue ?? "";
        Render();
      });
      Layout.Add(bar, _search);
      for (var i = 0; i < FilterKeys.Length; i++) {
        var selected = i;
        var filter = Layout.Add(bar, _skin.Button(_text.T(FilterKeys[i]), () => {
          _filter = selected;
          Render();
        }));
        if (FilterKeys[i] == "Overview.Overrides") _skin.Tip(filter, _text.T("Overview.OverridesHint"));
        _filterButtons.Add(filter);
      }
      var tableHead = Layout.Add(_buildingsTab, TableHeader());
      tableHead.style.marginRight = 10;  // the list's scroller: keep the titles over their columns
      var scroll = new ScrollView(ScrollViewMode.Vertical);
      scroll.AddToClassList("game-scroll-view");
      scroll.style.flexGrow = 1;
      scroll.style.minHeight = 100;
      Skin.ThinScroller(scroll, 10);
      scroll.verticalScrollerVisibility = ScrollerVisibility.AlwaysVisible;  // the header leaves room for it
      _buildingsTab.Add(scroll);
      _rows = Layout.Add(scroll, Layout.Column());

      // Shared values: its own tab, with the manual value form at the top.
      _sharedTab = Layout.Add(frame, Layout.Column());
      _sharedTab.userData = 8f;
      _sharedTab.style.flexGrow = 1;
      _sharedTab.style.minHeight = 0;
      var manualRow = Card(_sharedTab, true);
      Layout.Add(manualRow, Skin.Text(_text.T("Overview.Name"), Skin.Normal));
      _manualName = Input(170);
      Layout.Add(manualRow, _manualName);
      Layout.Add(manualRow, Skin.Text(_text.T("Overview.Value"), Skin.Normal));
      _manualValue = Input(90);
      Layout.Add(manualRow, _manualValue);
      Layout.Add(manualRow, _skin.Button(_text.T("Overview.Set"), SetManual));
      _manualMessage = Layout.Add(_sharedTab, Skin.Text("", Skin.Small, Skin.Yellow));
      var sharedHead = Layout.Add(_sharedTab, SharedHeader());
      sharedHead.style.marginRight = 10;
      var sharedScroll = new ScrollView(ScrollViewMode.Vertical);
      sharedScroll.AddToClassList("game-scroll-view");
      sharedScroll.style.flexGrow = 1;
      sharedScroll.style.minHeight = 100;
      Skin.ThinScroller(sharedScroll, 10);
      sharedScroll.verticalScrollerVisibility = ScrollerVisibility.AlwaysVisible;
      _sharedTab.Add(sharedScroll);
      _shared = Layout.Add(sharedScroll, Layout.Column());
      _shared.userData = 0f;
      _root.schedule.Execute(RefreshValues).Every(1000);
    }

    /// <summary>The table's column titles: the same widths as a row's cells.</summary>
    private VisualElement TableHeader() {
      var head = Layout.Row(8);
      head.style.flexWrap = Wrap.NoWrap;
      Skin.Padding(head, 4, 8);
      head.style.borderBottomWidth = 2;
      head.style.borderBottomColor = Skin.Rim;
      Cell(head, _text.T("Overview.ColBuilding"), 0, Skin.Yellow);
      Cell(head, _text.T("Overview.ColDistrict"), DistrictWidth, Skin.Yellow);
      Cell(head, _text.T("Overview.ColStatus"), StatusWidth, Skin.Yellow);
      Cell(head, _text.T("Overview.ColNow"), NowWidth, Skin.Yellow);
      var end = new VisualElement();
      end.style.width = ActionWidth;
      end.style.flexShrink = 0;
      Layout.Add(head, end);
      return head;
    }

    private VisualElement SharedHeader() {
      var head = Layout.Row(8);
      head.style.flexWrap = Wrap.NoWrap;
      Skin.Padding(head, 4, 8);
      head.style.borderBottomWidth = 2;
      head.style.borderBottomColor = Skin.Rim;
      Cell(head, _text.T("Overview.Name"), SharedNameWidth, Skin.Yellow);
      Cell(head, _text.T("Overview.Value"), SharedValueWidth, Skin.Yellow);
      Cell(head, _text.T("Overview.ColSetBy"), 0, Skin.Yellow);
      Cell(head, _text.T("Overview.Manual"), SharedManualWidth, Skin.Yellow);
      return head;
    }

    /// <summary>A table cell: fixed width (flexible when 0, the first column), one line, cut with "…".</summary>
    private static Label Cell(VisualElement row, string text, float width, params string[] classes) {
      var label = Layout.Add(row, Skin.Text(text, classes.Length == 0 ? new[] { Skin.Normal } : new[] { Skin.Small, classes[0] }));
      if (width > 0) {
        label.style.width = width;
        label.style.flexShrink = 0;
      } else {
        label.style.flexGrow = 1;
        label.style.flexShrink = 1;
        label.style.minWidth = 0;
      }
      label.style.whiteSpace = WhiteSpace.NoWrap;
      label.style.overflow = Overflow.Hidden;
      label.style.textOverflow = TextOverflow.Ellipsis;
      return label;
    }

    private enum PillKind { On, Off, Changed }

    /// <summary>A small rounded status tag: green running, grey off, amber changed by hand.</summary>
    private static VisualElement Pill(string text, PillKind kind) {
      var holder = new VisualElement();
      holder.style.flexDirection = FlexDirection.Row;
      var label = Skin.Text(text, Skin.Small, Skin.Bold);
      label.style.backgroundColor = kind switch {
        PillKind.On => new Color(0.09f, 0.45f, 0.35f),
        PillKind.Changed => new Color(0.54f, 0.35f, 0.07f),
        _ => new Color(0.23f, 0.23f, 0.23f)
      };
      label.style.color = kind switch {
        PillKind.On => new Color(0.79f, 1f, 0.91f),
        PillKind.Changed => new Color(1f, 0.89f, 0.66f),
        _ => new Color(0.73f, 0.73f, 0.73f)
      };
      label.style.borderTopLeftRadius = label.style.borderTopRightRadius = 9;
      label.style.borderBottomLeftRadius = label.style.borderBottomRightRadius = 9;
      Skin.Padding(label, 1, 9);
      label.style.whiteSpace = WhiteSpace.NoWrap;
      label.style.overflow = Overflow.Hidden;
      label.style.textOverflow = TextOverflow.Ellipsis;
      label.style.flexShrink = 1;
      holder.Add(label);
      return holder;
    }

    /// <summary>A dark wood card for one shared value, like the game's list entries.</summary>
    private VisualElement Card(VisualElement parent, bool dashed = false) {
      var card = Layout.Add(parent, Layout.Row(10));
      card.style.flexWrap = Wrap.NoWrap;
      card.style.alignItems = Align.Center;
      Skin.Padding(card, 6, 10);
      card.style.backgroundColor = new Color(0.2f, 0.14f, 0.11f);
      Skin.Rimmed(card, dashed ? new Color(0.5f, 0.42f, 0.22f) : new Color(0.36f, 0.25f, 0.17f), 2, 3);
      return card;
    }

    private TextField Input(float minWidth) {
      var field = new TextField();
      field.AddToClassList(Skin.Normal);
      field.style.minWidth = minWidth;
      _skin.Input(field);
      Skin.Padding(field, 2, 6);
      var input = field.Q(className: TextField.inputUssClassName);
      if (input != null) {
        input.style.backgroundColor = Color.clear;
        input.style.color = Color.white;
        input.style.borderLeftWidth = input.style.borderRightWidth = 0;
        input.style.borderTopWidth = input.style.borderBottomWidth = 0;
      }
      return field;
    }

    public void Open() {
      _filter = 0;
      _tab = 0;
      _query = "";
      _search.SetValueWithoutNotify("");
      _manualMessage.text = "";
      Render();
      _panels.PushOverlay(this);
    }

    private void SetManual() {
      var name = _manualName.value?.Trim() ?? "";
      if (name.Length == 0 || !NumberInput.TryParse(_manualValue.value, false, out var value)
          || float.IsNaN(value) || float.IsInfinity(value)) {
        _manualMessage.text = _text.T("Overview.InvalidValue");
        return;
      }
      _globals.SetManual(name, value);
      _manualName.SetValueWithoutNotify("");
      _manualValue.SetValueWithoutNotify("");
      _manualMessage.text = "";
      Render();
    }

    private bool Passes(LogicBuilding building, int filter) =>
        !(filter == 1 && !building.Running || filter == 2 && building.Running || filter == 3 && !building.AnyStopped);

    private void Render() {
      _buildingsTab.ToggleDisplayStyle(_tab == 0);
      _sharedTab.ToggleDisplayStyle(_tab == 1);
      for (var i = 0; i < _tabButtons.Count; i++) {
        _tabButtons[i].Selected = i == _tab;
      }
      var buildings = _logic.Finished.Where(b => b && !b.Rules.IsEmpty)
          .OrderBy(b => b.DistrictName).ThenBy(b => b.DisplayName).ToList();
      // The filters show how many buildings each one holds.
      for (var i = 0; i < _filterButtons.Count; i++) {
        _filterButtons[i].Text = _text.T(FilterKeys[i]) + " " + buildings.Count(b => Passes(b, i));
        _filterButtons[i].Selected = i == _filter;
      }
      _rows.Clear();
      foreach (var building in buildings) {
        if (!Passes(building, _filter)) continue;
        var district = building.DistrictName;
        if (_query.Length > 0
            && (building.DisplayName + " " + district).IndexOf(_query, StringComparison.CurrentCultureIgnoreCase) < 0) continue;
        // Two buildings with one name are told apart by where they stand.
        var name = building.DisplayName;
        if (buildings.Count(b => b.DisplayName == name && b.DistrictName == district) > 1) {
          name += " (" + Where(building) + ")";
        }
        var row = Layout.Add(_rows, Layout.Row(8));
        row.style.flexWrap = Wrap.NoWrap;
        Skin.Padding(row, 4, 8);
        row.style.borderBottomWidth = 1;
        row.style.borderBottomColor = new Color(1f, 1f, 1f, 0.08f);
        Cell(row, name, 0);
        Cell(row, district.Length == 0 ? "–" : district, DistrictWidth, Skin.Small);
        var status = building.IsSignalProducer && !building.UsesModOutput ? _text.T("Controller.Native")
            : building.AnyStopped ? _text.T("Overview.Overridden")
            : _text.T(building.LogicOn ? "Chip.Running" : "Chip.Disabled");
        var statusCell = Layout.Add(row, Pill(status, building.AnyStopped ? PillKind.Changed
            : building.IsSignalProducer && !building.UsesModOutput ? PillKind.Off
            : building.LogicOn ? PillKind.On : PillKind.Off));
        statusCell.style.width = StatusWidth;
        statusCell.style.flexShrink = 0;
        Cell(row, RightNow(building), NowWidth, Skin.Small);
        var edit = Layout.Add(row, _skin.Button(_text.T("Panel.Edit"), () => {
          Close();
          _editor.Open(building);
        }).Compact());
        edit.style.width = ActionWidth;
        edit.style.flexShrink = 0;
      }
      if (_rows.childCount == 0) {
        Layout.Add(_rows, Skin.Text(_text.T("Overview.NoMatch"), Skin.Small));
      }
      _shared.Clear();
      _sharedLabels.Clear();
      foreach (var name in _globals.Names) {
        var row = Layout.Add(_shared, Layout.Row(8));
        row.style.flexWrap = Wrap.NoWrap;
        row.style.alignItems = Align.Center;
        Skin.Padding(row, 4, 8);
        row.style.borderBottomWidth = 1;
        row.style.borderBottomColor = new Color(1f, 1f, 1f, 0.08f);
        Cell(row, name, SharedNameWidth);
        _sharedLabels.Add((name, Cell(row, "", SharedValueWidth)));
        var writers = Layout.Add(row, Layout.Row(6));
        writers.style.flexWrap = Wrap.Wrap;
        writers.style.flexGrow = 1;
        writers.style.flexShrink = 1;
        writers.style.flexBasis = 0;
        writers.style.minWidth = 0;
        foreach (var (owner, contribution) in _globals.Contributors(name)) {
          if (owner is LogicBuilding building && building) {
            var writer = _skin.Button(building.DisplayName + " · " + BlockText.VariableNumber(contribution), () => {
              Close();
              _editor.Open(building);
            }).Compact();
            // Same margins on every button, so a wrapped line starts under the first one.
            writer.style.marginRight = 6;
            writer.style.marginTop = writer.style.marginBottom = 2;
            writers.Add(writer);
          }
        }
        var manualCell = Layout.Add(row, Layout.Row(6));
        manualCell.style.flexWrap = Wrap.NoWrap;
        manualCell.style.width = SharedManualWidth;
        manualCell.style.flexShrink = 0;
        if (_globals.TryGetManual(name, out var manual)) {
          Layout.Add(manualCell, Skin.Text(BlockText.VariableNumber(manual), Skin.Small));
          Layout.Add(manualCell, _skin.Button(_text.T("Overview.Edit"), () => {
            _manualName.SetValueWithoutNotify(name);
            _manualValue.SetValueWithoutNotify(BlockText.VariableNumber(manual));
          }).Compact());
          Layout.Add(manualCell, _skin.Button(_text.T("Overview.Remove"), () => {
            _globals.RemoveManual(name);
            Render();
          }).Compact());
        } else {
          Layout.Add(manualCell, _skin.Button(_text.T("Overview.Add"), () => {
            _manualName.SetValueWithoutNotify(name);
            _manualValue.SetValueWithoutNotify("");
            _manualValue.Focus();
          }).Compact());
        }
      }
      if (_globals.Names.Count() == 0) {
        Layout.Add(_shared, Skin.Text(_text.T("Overview.NoShared"), Skin.Small));
      }
      RefreshValues();
    }

    /// <summary>Map coordinates of a building, for telling same-named ones apart.</summary>
    private static string Where(LogicBuilding building) {
      var block = building.GetComponent<Timberborn.BlockSystem.BlockObject>();
      return block ? block.Coordinates.x + ", " + block.Coordinates.y : "?";
    }

    /// <summary>What the building's logic is doing: its Works state now (or the first result).</summary>
    private string RightNow(LogicBuilding building) {
      var last = building.Last;
      if (!building.LogicOn || last == null || last.Results.Count == 0) return "–";
      var pair = last.Results.TryGetValue(Settings.Works, out var works)
          ? new KeyValuePair<string, SettingResult>(Settings.Works, works)
          : last.Results.OrderBy(p => Settings.Rank(p.Key)).First();
      return _text.SettingName(pair.Key) + ": " + _text.StateLabel(building, pair.Key, pair.Value.State);
    }

    private void RefreshValues() {
      foreach (var (name, label) in _sharedLabels) {
        var value = _globals.Read(name, Combine.Total) ?? 0f;
        label.text = BlockText.VariableNumber(value);
      }
    }

    private void Close() => _panels.Pop(this);
    public VisualElement GetPanel() => _root;
    public bool OnUIConfirmed() {
      Close();
      return true;
    }
    public void OnUICancelled() => Close();
  }
}
