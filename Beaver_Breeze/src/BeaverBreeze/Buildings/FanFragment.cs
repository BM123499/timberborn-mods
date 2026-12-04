using BeaverBreeze.Wind;
using Timberborn.BaseComponentSystem;
using Timberborn.BlockSystem;
using Timberborn.CoreUI;
using Timberborn.DropdownSystem;
using Timberborn.EntityPanelSystem;
using Timberborn.Localization;
using UnityEngine.UIElements;

namespace BeaverBreeze.Buildings {
  /// <summary>
  /// Fan panel: whether it blows (and how hard), and a slider for the angle it blows at. Built on the game's
  /// Power Meter fragment (its dropdowns hidden, its percent slider reused for degrees).
  /// </summary>
  internal class FanFragment : IEntityPanelFragment {

    private const string LocKey = "BeaverBreeze.Fan.";

    private readonly VisualElementLoader _visualElementLoader;
    private readonly ILoc _loc;
    private VisualElement _root;
    private Label _status;
    private Label _angleLabel;
    private PreciseSlider _angleSlider;
    private FanAngle _fan;
    private BlockObject _blockObject;

    public FanFragment(VisualElementLoader visualElementLoader, ILoc loc) {
      _visualElementLoader = visualElementLoader;
      _loc = loc;
    }

    public VisualElement InitializeFragment() {
      _root = _visualElementLoader.LoadVisualElement("Game/EntityPanel/PowerMeterFragment");
      _root.Q<Dropdown>("Mode")?.ToggleDisplayStyle(false);
      _root.Q<Dropdown>("ComparisonMode")?.ToggleDisplayStyle(false);
      _root.Q<IntegerField>("IntThreshold")?.ToggleDisplayStyle(false);
      _status = _root.Q<Label>("Measurement");
      _angleLabel = _root.Q<Label>("PercentThresholdLabel");
      _angleSlider = _root.Q<PreciseSlider>("PercentThresholdSlider");
      _angleSlider.SetValueChangedCallback(value => _fan?.SetAngle(value));
      _angleSlider.SetStepWithoutNotify(FanAngle.Step);
      _angleSlider.ClearMarker();
      _root.ToggleDisplayStyle(false);
      return _root;
    }

    public void ShowFragment(BaseComponent entity) {
      _fan = entity.GetComponent<FanAngle>();
      _blockObject = _fan ? entity.GetComponent<BlockObject>() : null;
    }

    public void ClearFragment() {
      _fan = null;
      _blockObject = null;
      _root.ToggleDisplayStyle(false);
    }

    public void UpdateFragment() {
      if (!_fan || !_blockObject || !_blockObject.IsFinished) {
        _root.ToggleDisplayStyle(false);
        return;
      }
      _root.ToggleDisplayStyle(true);
      var blowing = FanService.Instance?.BlowingFraction(_blockObject) ?? 0f;
      _status.text = blowing > 0f
          ? _loc.T(LocKey + "Blowing", (blowing * 100f).ToString("0") + "%")
          : _loc.T(LocKey + "Off");
      _angleSlider.UpdateValuesWithoutNotify(_fan.Angle, -FanAngle.MaxAngle, FanAngle.MaxAngle);
      var angle = _fan.Angle == 0 ? _loc.T(LocKey + "Straight")
          : _loc.T(_fan.Angle > 0 ? LocKey + "Left" : LocKey + "Right", System.Math.Abs(_fan.Angle));
      _angleLabel.text = _loc.T(LocKey + "Angle", angle);
    }

  }
}
