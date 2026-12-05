using BeaverBreeze.Wind;
using Timberborn.AutomationBuildings;
using Timberborn.AutomationBuildingsUI;
using Timberborn.BaseComponentSystem;
using Timberborn.BlockSystem;
using Timberborn.CoreUI;
using Timberborn.DropdownSystem;
using Timberborn.EntityPanelSystem;
using Timberborn.Localization;
using Timberborn.UIFormatters;
using UnityEngine;
using UnityEngine.UIElements;

namespace BeaverBreeze.Automation {
  /// <summary>
  /// Top of the Weather Station panel, a copy of the Power Meter layout (Game/EntityPanel/PowerMeterFragment).
  /// The first dropdown picks what the station signals on: Weather / Local wind / Local smog.
  /// Weather: the game's section shows below, and the measurement line shows the live local wind and smog.
  /// Wind reads in m/s and where it comes from (WindText), e.g. "7.2 m/s SW".
  /// Local wind / smog: the game's section is hidden (WeatherStationFragmentPatch); the measurement,
  /// comparison dropdown and threshold slider work like the Power Meter's.
  /// </summary>
  internal class LocalAirFragment : IEntityPanelFragment {

    private const string LocKey = "BeaverBreeze.LocalAir.";

    private readonly VisualElementLoader _visualElementLoader;
    private readonly EnumDropdownProviderFactory _enumDropdownProviderFactory;
    private readonly NumericComparisonModeDropdownFactory _comparisonDropdownFactory;
    private readonly DropdownItemsSetter _dropdownItemsSetter;
    private readonly ILoc _loc;

    private const string MeasurementKey = "Automation.Measurement";
    private const string ThresholdKey = "Automation.Threshold";
    private readonly Phrase _measurementPhrase = Phrase.New(MeasurementKey).FormatPercentRounded();
    private readonly Phrase _thresholdPhrase = Phrase.New(ThresholdKey).FormatPercentRounded();

    private VisualElement _root;
    private Dropdown _sourceDropdown;
    private Dropdown _comparisonDropdown;
    private Label _measurementLabel;
    private Label _thresholdLabel;
    private PreciseSlider _thresholdSlider;
    private EnumDropdownProvider<StationSource> _sourceProvider;
    private EnumDropdownProvider<NumericComparisonMode> _comparisonProvider;

    private LocalAirStation _station;
    private BlockObject _blockObject;

    public LocalAirFragment(VisualElementLoader visualElementLoader, EnumDropdownProviderFactory enumDropdownProviderFactory,
                            NumericComparisonModeDropdownFactory comparisonDropdownFactory,
                            DropdownItemsSetter dropdownItemsSetter, ILoc loc) {
      _visualElementLoader = visualElementLoader;
      _enumDropdownProviderFactory = enumDropdownProviderFactory;
      _comparisonDropdownFactory = comparisonDropdownFactory;
      _dropdownItemsSetter = dropdownItemsSetter;
      _loc = loc;
    }

    public VisualElement InitializeFragment() {
      _root = _visualElementLoader.LoadVisualElement("Game/EntityPanel/PowerMeterFragment");
      _root.Q<IntegerField>("IntThreshold").ToggleDisplayStyle(false);  // percent threshold only
      _sourceDropdown = _root.Q<Dropdown>("Mode");
      _sourceProvider = _enumDropdownProviderFactory.CreateLocalized(() => _station.Source,
                                                                     source => _station.SetSource(source),
                                                                     LocKey + "Source.");
      _comparisonDropdown = _root.Q<Dropdown>("ComparisonMode");
      _comparisonProvider = _comparisonDropdownFactory.Create(() => _station.Mode, mode => _station.SetMode(mode));
      _measurementLabel = _root.Q<Label>("Measurement");
      _thresholdLabel = _root.Q<Label>("PercentThresholdLabel");
      _thresholdSlider = _root.Q<PreciseSlider>("PercentThresholdSlider");
      _thresholdSlider.SetValueChangedCallback(value => _station.SetThreshold(value));
      _thresholdSlider.SetStepWithoutNotify(LocalAirStation.SmogPrecision);
      _root.ToggleDisplayStyle(false);
      return _root;
    }

    public void ShowFragment(BaseComponent entity) {
      _station = entity.GetComponent<LocalAirStation>();
      _blockObject = _station ? entity.GetComponent<BlockObject>() : null;
      if (_station) {
        _dropdownItemsSetter.SetItems(_sourceDropdown, _sourceProvider);
        _dropdownItemsSetter.SetItems(_comparisonDropdown, _comparisonProvider);
      }
    }

    public void ClearFragment() {
      _station = null;
      _blockObject = null;
      _root.ToggleDisplayStyle(false);
    }

    public void UpdateFragment() {
      if (!_station || !_blockObject || !_blockObject.IsFinished) {
        _root.ToggleDisplayStyle(false);
        return;
      }
      _root.ToggleDisplayStyle(true);
      var local = _station.UseLocalAir;
      _comparisonDropdown.ToggleDisplayStyle(local);
      _thresholdLabel.ToggleDisplayStyle(local);
      _thresholdSlider.ToggleDisplayStyle(local);

      if (!local) {
        _measurementLabel.text = _loc.T(LocKey + "Readings", WindReading(_station.ReadWind()),
                                        SmogText(_station.ReadSmog()));
        return;
      }
      var isWind = _station.Signal == LocalAirSignal.Wind;
      var live = isWind ? _station.ReadWind() : _station.ReadSmog();
      _measurementLabel.text = !live.HasValue ? "-"
          : isWind ? _loc.T(MeasurementKey, WindReading(live))
          : _loc.T(_measurementPhrase, live.Value);
      _thresholdSlider.SetStepWithoutNotify(_station.Step);
      _thresholdSlider.UpdateValuesWithoutNotify(_station.Threshold, 0f, _station.MaxThreshold);
      _thresholdLabel.text = isWind ? _loc.T(ThresholdKey, WindText.Speed(_loc, _station.Threshold))
          : _loc.T(_thresholdPhrase, _station.Threshold);
      if (live.HasValue) {
        _thresholdSlider.SetMarker(Mathf.Min(live.Value, _station.MaxThreshold));
      } else {
        _thresholdSlider.ClearMarker();
      }
    }

    /// <summary>"7.2 m/s SW" (or calm) at the station.</summary>
    private string WindReading(float? strength) =>
        strength.HasValue ? WindText.SpeedFrom(_loc, strength.Value, _station.ReadDirection()) : "-";

    private string SmogText(float? smog) =>
        smog.HasValue ? (smog.Value * 100f).ToString("0") + "%" : _loc.T(LocKey + "Off");

  }
}
