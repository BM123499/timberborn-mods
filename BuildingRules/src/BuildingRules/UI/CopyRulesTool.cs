using System.Collections.Generic;
using System.Linq;
using BuildingRules.Core.Blocks;
using BuildingRules.Logic;
using Timberborn.AreaSelectionSystem;
using Timberborn.AreaSelectionSystemUI;
using Timberborn.BlockSystem;
using Timberborn.CoreUI;
using Timberborn.InputSystem;
using Timberborn.QuickNotificationSystem;
using Timberborn.SelectionSystem;
using Timberborn.SingletonSystem;
using Timberborn.TemplateSystem;
using Timberborn.ToolSystem;
using Timberborn.ToolSystemUI;
using UnityEngine;

namespace BuildingRules.UI {

  /// <summary>
  /// Copies one building's rules to the buildings of the same type in a dragged area (or a clicked one). Only the
  /// rules and whether they run: the building's other settings stay.
  /// </summary>
  internal class CopyRulesTool : ITool, IToolDescriptor, ILoadableSingleton, IInputProcessor {
    private static readonly Color Highlight = new(0.35f, 0.85f, 0.35f, 1f);
    private static readonly Color Tile = new(0.35f, 0.85f, 0.35f, 0.3f);

    private readonly InputService _inputService;
    private readonly ToolService _toolService;
    private readonly AreaBlockObjectPickerFactory _pickerFactory;
    private readonly BlockObjectSelectionDrawerFactory _drawerFactory;
    private readonly Highlighter _highlighter;
    private readonly DialogBoxShower _dialogBoxShower;
    private readonly QuickNotificationService _notifications;
    private readonly BlockText _text;

    private AreaBlockObjectPicker _picker;
    private BlockObjectSelectionDrawer _drawer;
    private LogicBuilding _source;

    public CopyRulesTool(InputService inputService, ToolService toolService, AreaBlockObjectPickerFactory pickerFactory,
                         BlockObjectSelectionDrawerFactory drawerFactory, Highlighter highlighter,
                         DialogBoxShower dialogBoxShower, QuickNotificationService notifications, BlockText text) {
      _inputService = inputService;
      _toolService = toolService;
      _pickerFactory = pickerFactory;
      _drawerFactory = drawerFactory;
      _highlighter = highlighter;
      _dialogBoxShower = dialogBoxShower;
      _notifications = notifications;
      _text = text;
    }

    public void Load() {
      _picker = _pickerFactory.CreatePickingUpwards();
      _drawer = _drawerFactory.Create(Highlight, Tile, Highlight);
    }

    public static bool CanCopy(LogicBuilding building) =>
        building && building.UnreadableProgram == null && !building.Rules.IsEmpty;

    public void Start(LogicBuilding source) {
      if (!CanCopy(source)) {
        return;
      }
      _toolService.SwitchToDefaultTool();
      _source = source;
      _toolService.SwitchTool(this);
    }

    public ToolDescription DescribeTool() =>
        new ToolDescription.Builder(_text.T("CopyTool.Title")).AddSection(_text.T("CopyTool.Description")).Build();

    public void Enter() {
      _inputService.AddInputProcessor(this);
      _highlighter.HighlightSecondary(_source, Color.white);
    }

    public void Exit() {
      _drawer.StopDrawing();
      _picker.Reset();
      _inputService.RemoveInputProcessor(this);
      if (_source) {
        _highlighter.UnhighlightSecondary(_source);
      }
      _source = null;
    }

    public bool ProcessInput() {
      // Demolished while the tool was out.
      if (!CanCopy(_source)) {
        _toolService.SwitchToDefaultTool();
        return true;
      }
      return _picker.PickBlockObjects<LogicBuilding>(Preview, Apply, _drawer.StopDrawing, Takes);
    }

    private bool Takes(BlockObject block) {
      var target = block.GetComponent<LogicBuilding>();
      // A program this version can't read is kept as it is, never overwritten.
      return target && target != _source && target.UnreadableProgram == null
             && block.GetComponent<TemplateSpec>().TemplateName == _source.GetComponent<TemplateSpec>().TemplateName;
    }

    private void Preview(IEnumerable<BlockObject> blocks, Vector3Int start, Vector3Int end, bool selectionStarted,
                         bool selectingArea) => _drawer.Draw(blocks, start, end, selectingArea);

    private void Apply(IEnumerable<BlockObject> blocks, Vector3Int start, Vector3Int end, bool selectionStarted,
                       bool selectingArea) {
      _drawer.StopDrawing();
      var targets = blocks.Select(b => b.GetComponent<LogicBuilding>()).ToList();
      if (targets.Count == 0) {
        return;
      }
      var source = _source;
      var program = RuleText.Write(source.Rules);
      var replaced = targets.Count(t => !t.Rules.IsEmpty && RuleText.Write(t.Rules) != program);
      if (replaced == 0) {
        Copy(source, targets);
        return;
      }
      // The game has no undo while playing: ask before rules are lost.
      _dialogBoxShower.Create()
          .SetMessage(_text.T("CopyTool.Replace", replaced))
          .SetConfirmButton(() => Copy(source, targets))
          .SetDefaultCancelButton()
          .Show();
    }

    private void Copy(LogicBuilding source, List<LogicBuilding> targets) {
      if (!CanCopy(source)) {
        return;
      }
      var program = RuleText.Write(source.Rules);
      var copied = 0;
      foreach (var target in targets) {
        // One that has them already is left alone: copying would start its variables again.
        if (target && (target.LogicOn != source.LogicOn || RuleText.Write(target.Rules) != program)) {
          target.DuplicateFrom(source);
          copied++;
        }
      }
      _notifications.SendNotification(_text.T("CopyTool.Copied", copied));
    }
  }

}
