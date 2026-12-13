using System;
using System.Text;
using BeaverCurrents.Core;
using BeaverCurrents.Water;
using Timberborn.CameraSystem;
using Timberborn.CoreUI;
using Timberborn.InputSystem;
using Timberborn.LevelVisibilitySystem;
using Timberborn.Localization;
using Timberborn.MapIndexSystem;
using Timberborn.RootProviders;
using Timberborn.SingletonSystem;
using Timberborn.TerrainQueryingSystem;
using Timberborn.WaterSystem;
using UnityEngine;
using UnityEngine.UIElements;

namespace BeaverCurrents.Overlay {
  /// <summary>
  /// While the water overlay is shown: a tooltip at the mouse with the water it points at (the first water the ray from
  /// the camera meets, under the layer cut): depth, flow and speed, contamination, and what the shown mode reads
  /// (bold: the line the tiles are coloured by), plus a wheel's head loss on its footprint. Built from the game's own
  /// tooltip (Core/TooltipContainer + Core/Tooltip), placed like its mouse tooltips; hidden over the UI, when the UI is
  /// hidden, and away from water.
  /// </summary>
  public class WaterReadout : ILoadableSingleton, IUpdatableSingleton, IUnloadableSingleton {

    /// <summary>The text is refreshed at most this often (s) on the same tile; at once on another.</summary>
    private const float RefreshInterval = 0.25f;

    private readonly WaterFlowOverlay _overlay;
    private readonly IThreadSafeWaterMap _waterMap;
    private readonly MapIndexService _mapIndexService;
    private readonly ILevelVisibilityService _levelVisibilityService;
    private readonly TerrainPicker _terrainPicker;
    private readonly CameraService _cameraService;
    private readonly InputService _inputService;
    private readonly CursorService _cursorService;
    private readonly RootVisualElementProvider _rootVisualElementProvider;
    private readonly VisualElementLoader _visualElementLoader;
    private readonly WheelDragMap _wheelDragMap;
    private readonly ILoc _loc;
    private readonly EventBus _eventBus;
    private readonly StringBuilder _text = new();

    private VisualElement _root;
    private VisualElement _wrapper;
    private Label _label;
    private bool _uiVisible = true;
    private bool _shown;
    private int _shownColumn = -1;
    private float _lastText;

    public WaterReadout(WaterFlowOverlay overlay, IThreadSafeWaterMap waterMap, MapIndexService mapIndexService,
                        ILevelVisibilityService levelVisibilityService, TerrainPicker terrainPicker,
                        CameraService cameraService, InputService inputService, CursorService cursorService,
                        RootVisualElementProvider rootVisualElementProvider, VisualElementLoader visualElementLoader,
                        WheelDragMap wheelDragMap, ILoc loc, EventBus eventBus) {
      _overlay = overlay;
      _waterMap = waterMap;
      _mapIndexService = mapIndexService;
      _levelVisibilityService = levelVisibilityService;
      _terrainPicker = terrainPicker;
      _cameraService = cameraService;
      _inputService = inputService;
      _cursorService = cursorService;
      _rootVisualElementProvider = rootVisualElementProvider;
      _visualElementLoader = visualElementLoader;
      _wheelDragMap = wheelDragMap;
      _loc = loc;
      _eventBus = eventBus;
    }

    public void Load() {
      _root = _rootVisualElementProvider.Create("BeaverCurrentsWaterReadout", "Core/TooltipContainer", 3);
      _root.pickingMode = PickingMode.Ignore;
      _wrapper = _root.Q<VisualElement>("TooltipWrapper");
      var tooltip = _visualElementLoader.LoadVisualElement("Core/Tooltip");
      _label = tooltip.Q<Label>("Description");
      tooltip.Q<VisualElement>("KeyBindingRoot")?.ToggleDisplayStyle(false);
      IgnorePicking(tooltip);
      _wrapper.Add(tooltip);
      _wrapper.pickingMode = PickingMode.Ignore;
      Hide();
      _eventBus.Register(this);
    }

    public void Unload() {
      _eventBus.Unregister(this);
    }

    [OnEvent]
    public void OnUIVisibilityChanged(UIVisibilityChangedEvent uiVisibilityChangedEvent) {
      _uiVisible = uiVisibilityChangedEvent.UIVisible;
      _root?.ToggleDisplayStyle(_uiVisible);
    }

    public void UpdateSingleton() {
      if (_wrapper == null) {
        return;
      }
      if (!_overlay.Visible || !_uiVisible || _inputService.MouseOverUI || !TryPick(out var x, out var y, out var slot)) {
        Hide();
        return;
      }
      var index2D = _mapIndexService.CellToIndex(new Vector2Int(x, y));
      var index3D = index2D + slot * _mapIndexService.VerticalStride;
      if (!_shown || index3D != _shownColumn || Time.unscaledTime - _lastText >= RefreshInterval) {
        _label.text = Describe(index2D, index3D);
        _shownColumn = index3D;
        _lastText = Time.unscaledTime;
      }
      if (!_shown) {
        _wrapper.ToggleDisplayStyle(true);
        // Measured first, placed from the next frame on (the game's tooltips do the same).
        _wrapper.style.visibility = Visibility.Hidden;
        _shown = true;
        return;
      }
      Place();
      _wrapper.style.visibility = Visibility.Visible;
    }

    private void Hide() {
      _wrapper.ToggleDisplayStyle(false);
      _shown = false;
      _shownColumn = -1;
    }

    // ---- Picking ---------------------------------------------------------------------------------------------------

    /// <summary>
    /// The water column under the mouse: the first cell along the camera's ray that holds water (or the terrain, which
    /// ends the search: no water there). Then the ray's crossing of that column's surface, which can fall on the next
    /// tile when the ray enters the cell above the surface.
    /// </summary>
    private bool TryPick(out int x, out int y, out int slot) {
      x = y = slot = 0;
      var ray = _cameraService.ScreenPointToRayInGridSpace(_inputService.MousePosition);
      var maxLevel = _levelVisibilityService.MaxVisibleLevel;
      var hit = _terrainPicker.PickTerrainCoordinates(ray, cell => WaterSlot(cell.x, cell.y, cell.z, maxLevel) >= 0);
      if (!hit.HasValue) {
        return false;
      }
      var cell = hit.Value.Coordinates;
      var found = WaterSlot(cell.x, cell.y, cell.z, maxLevel);
      if (found < 0) {
        return false;  // the terrain
      }
      x = cell.x;
      y = cell.y;
      slot = found;
      var index3D = _mapIndexService.CellToIndex(new Vector2Int(x, y)) + slot * _mapIndexService.VerticalStride;
      var surface = Mathf.Min(_waterMap.ColumnFloor(index3D) + _waterMap.WaterDepth(index3D), maxLevel + 1f);
      if (Math.Abs(ray.direction.z) > 1e-4f) {
        var along = (surface - ray.origin.z) / ray.direction.z;
        var onSurface = ray.origin + ray.direction * along;
        int sx = Mathf.FloorToInt(onSurface.x), sy = Mathf.FloorToInt(onSurface.y);
        if ((sx != x || sy != y) && Math.Abs(sx - x) <= 1 && Math.Abs(sy - y) <= 1) {
          var other = WaterSlot(sx, sy, cell.z, maxLevel);
          if (other >= 0) {
            x = sx;
            y = sy;
            slot = other;
          }
        }
      }
      return true;
    }

    /// <summary>The column slot of (x, y) whose water fills part of the cell at height z (as the overlay draws it), or -1.</summary>
    private int WaterSlot(int x, int y, int z, int maxLevel) {
      var size = _mapIndexService.TerrainSize;
      if (x < 0 || y < 0 || x >= size.x || y >= size.y || z > maxLevel) {
        return -1;
      }
      var index2D = _mapIndexService.CellToIndex(new Vector2Int(x, y));
      var stride = _mapIndexService.VerticalStride;
      var count = _waterMap.ColumnCount(index2D);
      for (var slot = 0; slot < count; slot++) {
        var index3D = index2D + slot * stride;
        var depth = _waterMap.WaterDepth(index3D);
        var floor = _waterMap.ColumnFloor(index3D);
        if (depth >= WaterFlowOverlay.MinDepth && floor <= z && z < floor + depth) {
          return slot;
        }
      }
      return -1;
    }

    // ---- Text ------------------------------------------------------------------------------------------------------

    private string Describe(int index2D, int index3D) {
      var mode = _overlay.Mode;
      var depth = _waterMap.WaterDepth(index3D);
      var flowVector = _waterMap.FlowDirections[index3D];
      var flow = flowVector.magnitude;
      var contamination = _waterMap.WaterColumns[index3D].Contamination;
      _text.Clear();
      Line(mode == WaterOverlayMode.Depth, "BeaverCurrents.Readout.Depth", Number(depth));
      // A full column under a ceiling: how much higher its water would stand with nothing over it.
      var overflow = _waterMap.WaterColumns[index3D].Overflow;
      if (overflow > 0f) {
        Line(false, "BeaverCurrents.Readout.Pressure", Number(overflow * FrictionState.PressureFactor));
      }
      Line(mode == WaterOverlayMode.Flow, "BeaverCurrents.Readout.Flow", Number(flow));
      Line(false, "BeaverCurrents.Readout.Speed", Number(WheelBetz.Speed(flow, depth)));
      Line(mode == WaterOverlayMode.Power, "BeaverCurrents.Readout.Power", Number(WaterPower.Kilowatts(flow, depth)));
      Line(mode == WaterOverlayMode.Contamination, "BeaverCurrents.Readout.Contamination",
           Percent(contamination));
      switch (mode) {
        case WaterOverlayMode.Contamination:
          if (index3D == index2D) {
            var still = _overlay.StillnessAt(index2D, _waterMap.ColumnFloor(index3D) + depth);
            if (still == StillWater.Kind.Mixing) {
              Line(false, "BeaverCurrents.Readout.StillMixing");
            } else if (still == StillWater.Kind.Stuck) {
              Line(false, "BeaverCurrents.Readout.StillStuck");
            }
          }
          break;
        case WaterOverlayMode.Momentum:
          DescribeMomentum(index2D, index3D, flowVector);
          break;
      }
      var loss = index3D == index2D ? _wheelDragMap.LossAt(index2D) : 0f;
      if (loss > 0f) {
        Line(false, "BeaverCurrents.Readout.Wheel", Number(loss));
      }
      return _text.ToString();
    }

    private void DescribeMomentum(int index2D, int index3D, Vector2 flow) {
      var push = WaterFlowOverlay.MomentumPush(index2D, index3D, out var applied, out var left, out var fall);
      if (applied == 0) {
        Line(true, left > 0 ? "BeaverCurrents.Readout.MomentumLeft" : "BeaverCurrents.Readout.MomentumNone");
        return;
      }
      var along = WaterFlowOverlay.MomentumAlong(push, flow);
      Line(true, along >= 0f ? "BeaverCurrents.Readout.MomentumCarries" : "BeaverCurrents.Readout.MomentumBrakes",
           Number(Math.Abs(along)));
      if (fall) {
        Line(false, "BeaverCurrents.Readout.MomentumFall");
      }
    }

    private void Line(bool bold, string key, params object[] values) {
      if (_text.Length > 0) {
        _text.Append('\n');
      }
      var text = values.Length == 0 ? _loc.T(key) : string.Format(_loc.T(key), values);
      if (bold) {
        _text.Append("<b>").Append(text).Append("</b>");
      } else {
        _text.Append(text);
      }
    }

    /// <summary>Two decimals, three below 0.1 (slow currents and small pushes are what the readout is for).</summary>
    private static string Number(float value) {
      var size = Math.Abs(value);
      return value.ToString(size == 0f ? "0" : size < 0.1f ? "0.000" : "0.00");
    }

    private static string Percent(float share) {
      var percent = share * 100f;
      return percent.ToString(percent < 10f && percent > 0f ? "0.0" : "0");
    }

    // ---- Placement (as the game's MouseTooltipPositioner) ------------------------------------------------------

    private void Place() {
      var parent = _wrapper.parent;
      if (parent == null) {
        return;
      }
      var ndc = _inputService.MousePositionNdc;
      var current = Screen.currentResolution;
      var offset = _cursorService.CursorOffset;
      offset.x /= (float) Screen.width / current.width;
      offset.y /= (float) Screen.height / current.height;
      float parentWidth = parent.resolvedStyle.width, parentHeight = parent.resolvedStyle.height;
      float width = _wrapper.resolvedStyle.width, height = _wrapper.resolvedStyle.height;
      var left = ndc.x * parentWidth + offset.x;
      _wrapper.style.left = left + width + offset.x > parentWidth ? parentWidth - width : left;
      _wrapper.style.top = Math.Min((1f - ndc.y) * parentHeight + offset.y, parentHeight - height);
    }

    private static void IgnorePicking(VisualElement element) {
      element.pickingMode = PickingMode.Ignore;
      foreach (var child in element.Children()) {
        IgnorePicking(child);
      }
    }
  }
}
