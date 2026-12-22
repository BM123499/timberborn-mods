using System;
using System.Collections.Generic;
using System.Linq;
using BuildingRules.Core;
using BuildingRules.Core.Blocks;
using BuildingRules.Logic;
using Timberborn.CoreUI;
using Timberborn.EntitySystem;
using Timberborn.InputSystem;
using Timberborn.SelectionSystem;
using Timberborn.SingletonSystem;
using UnityEngine;
using UnityEngine.UIElements;

namespace BuildingRules.UI {

  /// <summary>Configured buildings and editable shared values. It reopens as it was left.
  /// Its key (N unless rebound) opens and closes it.</summary>
  internal sealed class LogicOverview : IPanelController, ILoadableSingleton, IInputProcessor {
    private const string OpenKey = "OpenSettlementRules";  // its binding: Data/KeyBindings
    private readonly PanelStack _panels;
    private readonly LogicService _logic;
    private readonly GlobalVariables _globals;
    private readonly LogicEditor _editor;
    private readonly Skin _skin;
    private readonly BlockText _text;
    private readonly EntitySelectionService _selection;
    private readonly InputService _input;
    private readonly InputBlocker _inputBlocker;
    private bool _typing;
    private VisualElement _root;
    private VisualElement _rows;
    private VisualElement _shared;
    private GameButton _districtButton;
    private readonly List<(string District, string Label)> _districtOptions = new();
    private VisualElement _dropdown;
    private ScrollView _scroll;
    private ScrollView _sharedScroll;
    private VisualElement _buildingsTab;
    private VisualElement _sharedTab;
    private GameButton _filterButton;
    private readonly int[] _filterCounts = new int[FilterKeys.Length];
    private readonly List<GameButton> _tabButtons = new();
    private TextField _search;
    private TextField _manualName;
    private TextField _manualValue;
    private Label _manualMessage;
    private readonly List<(string Name, Label Label)> _sharedLabels = new();
    private string _query = "";
    private int _filter;
    private int _tab;
    private string _district;  // null: all of them; "": buildings in none
    private Vector2 _scrolled;
    private Vector2 _sharedScrolled;

    private static readonly string[] FilterKeys = { "Overview.All", "Overview.Active", "Overview.Disabled", "Overview.Overrides" };
    private const float DistrictWidth = 110f;
    private const float StatusWidth = 120f;
    private const float NowWidth = 190f;
    private const float ActionWidth = 110f;
    private const float SharedNameWidth = 150f;
    private const float SharedValueWidth = 70f;
    private const float SharedManualWidth = 200f;
    private const float BuildingIcon = 28f;
    private static readonly Color Hint = new(0.62f, 0.6f, 0.52f);

    public LogicOverview(PanelStack panels, LogicService logic, GlobalVariables globals, LogicEditor editor,
                         Skin skin, BlockText text, EntitySelectionService selection,
                         InputService input, InputBlocker inputBlocker) {
      _panels = panels;
      _logic = logic;
      _globals = globals;
      _editor = editor;
      _skin = skin;
      _text = text;
      _selection = selection;
      _input = input;
      _inputBlocker = inputBlocker;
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
      // The long lists below would squeeze it, and its buttons would spill onto what follows.
      header.style.flexShrink = 0;
      header.style.marginBottom = 4;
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
      var bar = Layout.Add(_buildingsTab, Layout.Row(8));
      bar.style.flexWrap = Wrap.NoWrap;
      bar.style.flexShrink = 0;
      _search = Input(200);
      _search.style.flexGrow = 1;
      _search.style.flexShrink = 1;
      _search.textEdition.placeholder = _text.T("Overview.Search");
      _search.RegisterValueChangedCallback(e => {
        _query = e.newValue ?? "";
        Render();
      });
      // The hint is drawn in the input's own colour: muted while there is nothing typed.
      var typed = _search.Q(className: TextField.inputUssClassName);
      if (typed != null) {
        typed.style.color = Hint;
        _search.RegisterValueChangedCallback(e => typed.style.color = string.IsNullOrEmpty(e.newValue) ? Hint : Color.white);
      }
      Layout.Add(bar, _search);
      _districtButton = Layout.Add(bar, _skin.Button("", OpenDistricts));
      _filterButton = Layout.Add(bar, _skin.Button("", OpenFilters));
      var tableHead = Layout.Add(_buildingsTab, TableHeader());
      tableHead.style.marginRight = 10;  // the list's scroller: keep the titles over their columns
      var scroll = _scroll = new ScrollView(ScrollViewMode.Vertical);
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
      var sharedScroll = _sharedScroll = new ScrollView(ScrollViewMode.Vertical);
      sharedScroll.AddToClassList("game-scroll-view");
      sharedScroll.style.flexGrow = 1;
      sharedScroll.style.minHeight = 100;
      Skin.ThinScroller(sharedScroll, 10);
      sharedScroll.verticalScrollerVisibility = ScrollerVisibility.AlwaysVisible;
      _sharedTab.Add(sharedScroll);
      _shared = Layout.Add(sharedScroll, Layout.Column());
      _shared.userData = 0f;
      _root.schedule.Execute(RefreshValues).Every(1000);
      _input.AddInputProcessor(this);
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
      // Typed letters are text, not the game's (or this window's) shortcuts.
      field.RegisterCallback<FocusInEvent>(_ => {
        if (!_typing) {
          _typing = true;
          _inputBlocker.Block();
        }
      });
      field.RegisterCallback<FocusOutEvent>(_ => StopTyping());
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
      _manualMessage.text = "";
      Render();
      _panels.PushOverlay(this);
      // The window takes every key from what is under it: added again above it, to close on the same key.
      _input.AddInputProcessor(this);
      // The rows were just rebuilt: the scrollers take their places once those are laid out.
      _root.schedule.Execute(() => {
        _scroll.scrollOffset = _scrolled;
        _sharedScroll.scrollOffset = _sharedScrolled;
      }).StartingIn(50);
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

    /// <summary>A listed building, its labels read once per redraw.</summary>
    private sealed class Entry {
      public LogicBuilding Building;
      public string Name;
      public string District;
      public string Type;
      public Sprite Icon;
    }

    private static Entry EntryOf(LogicBuilding building) {
      var labeled = building.GetComponent<LabeledEntity>();
      return new Entry {
        Building = building,
        Name = building.DisplayName,
        District = building.DistrictName,
        // The kind of building ("Floodgate"), not its own name, which the player can change.
        Type = labeled != null ? labeled.DisplayName : building.DisplayName,
        Icon = labeled != null ? labeled.Image : null,
      };
    }

    private void Render() {
      _buildingsTab.ToggleDisplayStyle(_tab == 0);
      _sharedTab.ToggleDisplayStyle(_tab == 1);
      for (var i = 0; i < _tabButtons.Count; i++) {
        _tabButtons[i].Selected = i == _tab;
      }
      var all = _logic.Finished.Where(b => b && !b.Rules.IsEmpty).Select(EntryOf).ToList();
      var buildings = RenderDistricts(all);
      // The filters show how many buildings each one holds.
      for (var i = 0; i < FilterKeys.Length; i++) {
        _filterCounts[i] = buildings.Count(e => Passes(e.Building, i));
      }
      _filterButton.Text = FilterLabel(_filter) + " ▾";
      RenderRows(buildings);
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
            if (building.GetComponent<LabeledEntity>() is { } labeled) {
              writer.SetIcon(labeled.Image, 20);
            }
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

    /// <summary>
    /// "All districts", then each district with buildings here (and "No district"); returns the chosen one's buildings.
    /// </summary>
    private List<Entry> RenderDistricts(List<Entry> all) {
      var names = all.Select(e => e.District).Distinct().OrderBy(n => n.Length == 0).ThenBy(n => n).ToList();
      if (_district != null && !names.Contains(_district)) {
        _district = null;
      }
      _districtOptions.Clear();
      _districtOptions.Add((null, _text.T("Overview.AllDistricts") + " (" + all.Count + ")"));
      foreach (var name in names) {
        var label = name.Length == 0 ? _text.T("Overview.NoDistrict") : name;
        _districtOptions.Add((name, label + " (" + all.Count(e => e.District == name) + ")"));
      }
      _districtButton.Text = _districtOptions.First(o => o.District == _district).Label + " ▾";
      return _district == null ? all : all.Where(e => e.District == _district).ToList();
    }

    private string FilterLabel(int filter) => _text.T(FilterKeys[filter]) + " (" + _filterCounts[filter] + ")";

    private void OpenDistricts() => OpenDropdown(_districtButton, list => {
      foreach (var (district, label) in _districtOptions) {
        Item(list, label, district == _district, () => _district = district);
      }
    });

    private void OpenFilters() => OpenDropdown(_filterButton, list => {
      for (var i = 0; i < FilterKeys.Length; i++) {
        var filter = i;
        var item = Item(list, FilterLabel(i), i == _filter, () => _filter = filter);
        if (FilterKeys[i] == "Overview.Overrides") {
          _skin.Tip(item, _text.T("Overview.OverridesHint"));
        }
      }
    });

    /// <summary>A list of choices under its button; a click outside or Escape closes it.</summary>
    private void OpenDropdown(VisualElement anchor, Action<VisualElement> fill) {
      CloseDropdown();
      var layer = _dropdown = new VisualElement();
      layer.style.position = Position.Absolute;
      layer.style.left = layer.style.right = layer.style.top = layer.style.bottom = 0;
      layer.RegisterCallback<PointerDownEvent>(e => {
        if (e.target == layer) {
          CloseDropdown();
        }
      });
      var list = Layout.Add(layer, new VisualElement());
      list.style.position = Position.Absolute;
      list.style.visibility = Visibility.Hidden;
      _skin.BrownBox(list);
      Skin.Rimmed(list, Skin.Rim, 1, 4);
      Skin.Padding(list, 3, 3);
      fill(list);
      Skin.PlaceUnder(layer, list, anchor);
      _root.Add(layer);
    }

    private GameButton Item(VisualElement list, string label, bool selected, Action pick) {
      var item = _skin.Button(label, () => {
        pick();
        CloseDropdown();
        Render();
      }).Compact();
      item.style.marginBottom = 2;
      item.Selected = selected;
      list.Add(item);
      return item;
    }

    private void CloseDropdown() {
      _dropdown?.RemoveFromHierarchy();
      _dropdown = null;
    }

    /// <summary>The buildings under their kinds, "Floodgate (2)", as the game's own lists are.</summary>
    private void RenderRows(List<Entry> buildings) {
      _rows.Clear();
      // Two buildings with one name are told apart by where they stand.
      var named = buildings.GroupBy(e => (e.Name, e.District)).ToDictionary(g => g.Key, g => g.Count());
      var shown = buildings.Where(e => Passes(e.Building, _filter)
          && (_query.Length == 0
              || (e.Name + " " + e.Type + " " + e.District).IndexOf(_query, StringComparison.CurrentCultureIgnoreCase) >= 0));
      foreach (var kind in shown.GroupBy(e => e.Type).OrderBy(g => g.Key, StringComparer.CurrentCultureIgnoreCase)) {
        var title = Layout.Add(_rows, Skin.Text(kind.Key + " (" + kind.Count() + ")", Skin.Small, Skin.Yellow, Skin.Bold));
        Skin.Padding(title, 0, 8);
        title.style.marginTop = 10;
        foreach (var entry in kind.OrderBy(e => e.District).ThenBy(e => e.Name)) {
          var name = named[(entry.Name, entry.District)] > 1 ? entry.Name + " (" + Where(entry.Building) + ")" : entry.Name;
          Row(entry, name);
        }
      }
      if (_rows.childCount == 0) {
        Layout.Add(_rows, Skin.Text(_text.T("Overview.NoMatch"), Skin.Small));
      }
    }

    private void Row(Entry entry, string name) {
      var building = entry.Building;
      var row = Layout.Add(_rows, Layout.Row(8));
      row.style.flexWrap = Wrap.NoWrap;
      row.style.alignItems = Align.Center;
      Skin.Padding(row, 3, 8);
      row.style.borderBottomWidth = 1;
      row.style.borderBottomColor = new Color(1f, 1f, 1f, 0.08f);
      Layout.Add(row, GoTo(entry, name));
      Cell(row, entry.District.Length == 0 ? "–" : entry.District, DistrictWidth, Skin.Small);
      // "Rules on" is nearly every row: only what differs gets a tag.
      var native = building.IsSignalProducer && !building.UsesModOutput;
      var statusCell = building.AnyStopped ? Pill(_text.T("Overview.Overridden"), PillKind.Changed)
          : native ? Pill(_text.T("Controller.Native"), PillKind.Off)
          : !building.LogicOn ? Pill(_text.T("Chip.Disabled"), PillKind.Off)
          : new VisualElement();
      Layout.Add(row, statusCell);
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

    /// <summary>The building's picture and name; a click closes the window and takes the camera to it.</summary>
    private VisualElement GoTo(Entry entry, string name) {
      var link = Layout.Row(8);
      link.style.flexWrap = Wrap.NoWrap;
      link.style.alignItems = Align.Center;
      link.style.flexGrow = 1;
      link.style.flexShrink = 1;
      link.style.minWidth = 0;
      var icon = new Image { sprite = entry.Icon };
      icon.style.width = icon.style.height = BuildingIcon;
      icon.style.flexShrink = 0;
      Layout.Add(link, icon);
      Cell(link, name, 0);
      _skin.Tip(link, _text.T("Overview.GoTo"));
      link.RegisterCallback<PointerEnterEvent>(_ => link.style.backgroundColor = new Color(1f, 1f, 1f, 0.08f));
      link.RegisterCallback<PointerLeaveEvent>(_ => link.style.backgroundColor = Color.clear);
      link.RegisterCallback<ClickEvent>(_ => {
        _skin.ClickSound();
        Close();
        _selection.SelectAndFocusOn(entry.Building);
      });
      return link;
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

    private void Close() {
      _scrolled = _scroll.scrollOffset;
      _sharedScrolled = _sharedScroll.scrollOffset;
      StopTyping();
      CloseDropdown();
      _input.RemoveInputProcessor(this);  // the one added by Open
      _panels.Pop(this);
    }

    private void StopTyping() {
      if (_typing) {
        _typing = false;
        _inputBlocker.Unblock();
      }
    }

    public bool ProcessInput() {
      if (!_input.IsKeyDown(OpenKey) || _editor.IsOpen) {
        return false;
      }
      if (_panels.IsPanelOnTop(this)) {
        Close();
      } else {
        Open();
      }
      return true;
    }
    public VisualElement GetPanel() => _root;
    public bool OnUIConfirmed() {
      Close();
      return true;
    }
    public void OnUICancelled() {
      if (_dropdown != null) {
        CloseDropdown();
      } else {
        Close();
      }
    }
  }
}
