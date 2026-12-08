using BeaverCurrents.Settings;
using Timberborn.BaseComponentSystem;
using Timberborn.BlockSystem;
using Timberborn.CoreUI;
using Timberborn.DropdownSystem;
using Timberborn.EntityPanelSystem;
using Timberborn.Localization;
using UnityEngine;
using UnityEngine.UIElements;

namespace BeaverCurrents.Water {
  /// <summary>
  /// Water wheel panel: a slider for the wheel's own "Minimum torque" (<see cref="WheelMinTorque"/>), greyed out
  /// with "Follow demand" off. Built on the game's Power Meter fragment (its reading, dropdowns and number field
  /// hidden, its percent slider reused), as Beaver Breeze's fan panel.
  /// </summary>
  internal class WheelMinTorqueFragment : IEntityPanelFragment {

    private const string LocKey = "BeaverCurrents.WheelPanel.";

    private readonly VisualElementLoader _visualElementLoader;
    private readonly ILoc _loc;
    private readonly CurrentsSettings _settings;
    private VisualElement _root;
    private Label _sliderLabel;
    private PreciseSlider _slider;
    private WheelMinTorque _minTorque;
    private BlockObject _blockObject;

    public WheelMinTorqueFragment(VisualElementLoader visualElementLoader, ILoc loc, CurrentsSettings settings) {
      _visualElementLoader = visualElementLoader;
      _loc = loc;
      _settings = settings;
    }

    public VisualElement InitializeFragment() {
      _root = _visualElementLoader.LoadVisualElement("Game/EntityPanel/PowerMeterFragment");
      _root.Q<Dropdown>("Mode")?.ToggleDisplayStyle(false);
      _root.Q<Dropdown>("ComparisonMode")?.ToggleDisplayStyle(false);
      _root.Q<IntegerField>("IntThreshold")?.ToggleDisplayStyle(false);
      _root.Q<Label>("Measurement")?.ToggleDisplayStyle(false);
      _sliderLabel = _root.Q<Label>("PercentThresholdLabel");
      _slider = _root.Q<PreciseSlider>("PercentThresholdSlider");
      _slider.SetValueChangedCallback(value => _minTorque?.SetPercent(Mathf.RoundToInt(value)));
      _slider.SetStepWithoutNotify(WheelMinTorque.StepPercent);
      _slider.ClearMarker();
      _root.ToggleDisplayStyle(false);
      return _root;
    }

    public void ShowFragment(BaseComponent entity) {
      _minTorque = entity.GetComponent<WheelMinTorque>();
      _blockObject = _minTorque ? entity.GetComponent<BlockObject>() : null;
    }

    public void ClearFragment() {
      _minTorque = null;
      _blockObject = null;
      _root.ToggleDisplayStyle(false);
    }

    public void UpdateFragment() {
      // The global "Minimum output" is the floor: at 100% there is nothing left to choose.
      var global = Mathf.Clamp(_settings.WheelMinOutputPercent, 0, WheelMinTorque.MaxPercent);
      if (!_minTorque || !_blockObject || !_blockObject.IsFinished || global >= WheelMinTorque.MaxPercent) {
        _root.ToggleDisplayStyle(false);
        return;
      }
      _root.ToggleDisplayStyle(true);
      _slider.SetEnabled(_settings.WheelFollowDemandOn);
      var shown = Mathf.Max(_minTorque.Percent, global);
      _slider.UpdateValuesWithoutNotify(shown, global, WheelMinTorque.MaxPercent);
      _sliderLabel.text = _loc.T(LocKey + "MinTorque", shown);
    }
  }
}
