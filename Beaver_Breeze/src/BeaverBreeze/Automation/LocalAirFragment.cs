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

    private readonly Phrase _measurementPhrase = Phrase.New("Automation.Measurement").FormatPercentRounded();
    private readonly Phrase _thresholdPhrase = Phrase.New("Automation.Threshold").FormatPercentRounded();

    private VisualElement _root;
    private Dropdown _sourceDropdown;
    private Dropdown _comparisonDropdown;
    private Label _measurementLabel;
    private Label _thresholdLabel;
    private PreciseSlider _thresholdSlider;
    private EnumDropdownProvider<StationSource> _sourceProvider;
    private EnumDropdownProvider<NumericComparisonMode> _comparisonProvider;
    private string[] _compass;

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
      _thresholdSlider.SetStepWithoutNotify(LocalAirStation.Precision);

      _compass = _loc.T(LocKey + "Compass").Split(',');
      if (_compass.Length != 8) {
        _compass = new[] { "N", "NE", "E", "SE", "S", "SW", "W", "NW" };
      }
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

      var wind = _station.ReadWind();
      var smog = _station.ReadSmog();
      if (!local) {
        _measurementLabel.text = _loc.T(LocKey + "Readings", WindText(wind), SmogText(smog));
        return;
      }
      var isWind = _station.Signal == LocalAirSignal.Wind;
      var live = isWind ? wind : smog;
      _measurementLabel.text = !live.HasValue ? "-"
          : isWind ? _loc.T(LocKey + "MeasurementToward", _loc.T(_measurementPhrase, live.Value),
                                                      Direction())
          : _loc.T(_measurementPhrase, live.Value);
      _thresholdSlider.UpdateValuesWithoutNotify(_station.Threshold, 0f, _station.MaxThreshold);
      _thresholdLabel.text = _loc.T(_thresholdPhrase, _station.Threshold);
      if (live.HasValue) {
        _thresholdSlider.SetMarker(Mathf.Min(live.Value, _station.MaxThreshold));
      } else {
        _thresholdSlider.ClearMarker();
      }
    }

    private string WindText(float? strength) {
      if (!strength.HasValue) {
        return "-";
      }
      if (strength.Value < LocalAirStation.Precision) {
        return _loc.T(LocKey + "Calm");
      }
      var percent = (strength.Value * 100f).ToString("0") + "%";
      var direction = Direction();
      return direction == null ? percent : _loc.T(LocKey + "PercentToward", percent, direction);
    }

    private string SmogText(float? smog) =>
        smog.HasValue ? (smog.Value * 100f).ToString("0") + "%" : _loc.T(LocKey + "Off");

    /// <summary>Compass point the local wind blows toward, on the map grid (+y = north, +x = east).</summary>
    private string Direction() {
      var direction = _station.ReadDirection();
      if (!direction.HasValue) {
        return null;
      }
      var degrees = Mathf.Atan2(direction.Value.x, direction.Value.y) * Mathf.Rad2Deg;  // 0 = north, clockwise
      return _compass[Mathf.RoundToInt(Mathf.Repeat(degrees, 360f) / 45f) % 8];
    }

  }
}
