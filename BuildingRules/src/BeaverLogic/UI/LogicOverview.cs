using System;
using System.Linq;
using BeaverLogic.Core;
using BeaverLogic.Core.Blocks;
using BeaverLogic.Logic;
using Timberborn.CoreUI;
using Timberborn.SingletonSystem;
using UnityEngine;
using UnityEngine.UIElements;

namespace BeaverLogic.UI {

  /// <summary>A read-only list of configured buildings and shared values.</summary>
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
    private TextField _search;
    private TextField _manualName;
    private TextField _manualValue;
    private Label _manualMessage;
    private string _query = "";
    private int _filter;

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
      frame.style.width = 800;
      frame.style.maxHeight = 690;
      _skin.Dialog(frame);
      Skin.Padding(frame, 20, 24);
      _root.Add(frame);

      var header = Layout.Add(frame, Layout.Row(12));
      Layout.Add(header, Skin.Text(_text.T("Overview.Title"), Skin.Title));
      Layout.Add(header, _skin.Button(_text.T("Editor.Cancel"), Close));

      _search = new TextField(_text.T("Overview.Search"));
      _search.RegisterValueChangedCallback(e => {
        _query = e.newValue ?? "";
        Render();
      });
      frame.Add(_search);

      var filters = Layout.Add(frame, Layout.Row(8));
      var names = new[] { "Overview.All", "Overview.Active", "Overview.Disabled", "Overview.Overrides" };
      for (var i = 0; i < names.Length; i++) {
        var selected = i;
        Layout.Add(filters, _skin.Button(_text.T(names[i]), () => {
          _filter = selected;
          Render();
        }));
      }

      var scroll = new ScrollView(ScrollViewMode.Vertical);
      scroll.style.flexGrow = 1;
      scroll.style.minHeight = 0;
      scroll.style.height = 390;
      frame.Add(scroll);
      _rows = Layout.Add(scroll, Layout.Column());
      Layout.Add(frame, Skin.Text(_text.T("Overview.Shared"), Skin.Heading, Skin.Bold));
      var manualRow = Layout.Add(frame, Layout.Row(8));
      _manualName = new TextField(_text.T("Overview.Name"));
      _manualValue = new TextField(_text.T("Overview.Value"));
      Layout.Add(manualRow, _manualName);
      Layout.Add(manualRow, _manualValue);
      Layout.Add(manualRow, _skin.Button(_text.T("Overview.Set"), SetManual));
      _manualMessage = Layout.Add(frame, Skin.Text("", Skin.Small, Skin.Yellow));
      var sharedScroll = new ScrollView(ScrollViewMode.Vertical);
      sharedScroll.style.height = 130;
      frame.Add(sharedScroll);
      _shared = Layout.Add(sharedScroll, Layout.Column());
    }

    public void Open() {
      _filter = 0;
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

    private void Render() {
      _rows.Clear();
      var buildings = _logic.Finished.Where(b => b && !b.Rules.IsEmpty)
          .OrderBy(b => b.DistrictName).ThenBy(b => b.DisplayName).ToList();
      foreach (var building in buildings) {
        if (_filter == 1 && !building.LogicOn || _filter == 2 && building.LogicOn
            || _filter == 3 && !building.AnyStopped) continue;
        var label = building.DisplayName + " · " + building.DistrictName;
        if (_query.Length > 0 && label.IndexOf(_query, StringComparison.CurrentCultureIgnoreCase) < 0) continue;
        var row = Layout.Add(_rows, Layout.Row(8));
        Layout.Add(row, Skin.Text(label, Skin.Normal)).style.flexGrow = 1;
        Layout.Add(row, Skin.Text(_text.T(building.LogicOn ? "Chip.Running" : "Chip.Disabled"), Skin.Small));
        if (building.AnyStopped) Layout.Add(row, Skin.Text(_text.T("Overview.Overridden"), Skin.Small, Skin.Yellow));
        Layout.Add(row, _skin.Button(_text.T("Panel.Edit"), () => {
          Close();
          _editor.Open(building);
        }));
      }
      _shared.Clear();
      foreach (var name in _globals.Names) {
        var value = _globals.Read(name, Combine.Total) ?? 0f;
        Layout.Add(_shared, Skin.Text(name + " = " + BlockText.VariableNumber(value)
            + " · " + _globals.Writers(name) + " " + _text.T("Overview.Contributors"), Skin.Small));
        if (_globals.TryGetManual(name, out var manual)) {
          var row = Layout.Add(_shared, Layout.Row(8));
          Layout.Add(row, Skin.Text(_text.T("Overview.Manual") + " · " + BlockText.VariableNumber(manual), Skin.Small));
          Layout.Add(row, _skin.Button(_text.T("Overview.Edit"), () => {
            _manualName.SetValueWithoutNotify(name);
            _manualValue.SetValueWithoutNotify(BlockText.VariableNumber(manual));
          }));
          Layout.Add(row, _skin.Button(_text.T("Overview.Remove"), () => {
            _globals.RemoveManual(name);
            Render();
          }));
        }
        foreach (var (owner, contribution) in _globals.Contributors(name)) {
          if (owner is LogicBuilding building && building) {
            Layout.Add(_shared, _skin.Button(building.DisplayName + " · " + BlockText.VariableNumber(contribution), () => {
              Close();
              _editor.Open(building);
            }));
          }
        }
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
