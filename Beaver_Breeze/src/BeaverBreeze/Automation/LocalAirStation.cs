using System;
using System.Reflection;
using BeaverBreeze.Core;
using BeaverBreeze.Wind;
using Timberborn.AutomationBuildings;
using Timberborn.BaseComponentSystem;
using Timberborn.BlockSystem;
using Timberborn.DuplicationSystem;
using Timberborn.Persistence;
using Timberborn.WorldPersistence;
using UnityEngine;

namespace BeaverBreeze.Automation {
  /// <summary>What a weather station's signal follows when it uses the local air.</summary>
  public enum LocalAirSignal {
    Wind,
    Smog,
  }

  /// <summary>What a weather station signals on, as picked in its panel's first dropdown.</summary>
  public enum StationSource {
    Weather,
    LocalWind,
    LocalSmog,
  }

  /// <summary>
  /// Added to every Weather Station: reads the local wind (strength and direction at the vane) and the
  /// smog at beaver height, and can drive the station's signal from them instead of the weather
  /// (WeatherStationPatch routes the output here when UseLocalAir is on).
  /// </summary>
  public class LocalAirStation : BaseComponent, IAwakableComponent, IPersistentEntity,
                                 IDuplicable<LocalAirStation> {

    public const float Precision = 0.01f;
    /// <summary>Wind readings and threshold steps: 0.1 m/s (WindUnits), on the game's strength scale.</summary>
    public const float WindPrecision = 0.1f / WindUnits.MetersPerSecondAtFullStrength;
    public const float MaxWindThreshold = 1.5f;  // 18 m/s
    public const float MaxSmogThreshold = 1f;

    private static readonly ComponentKey LocalAirKey = new("BeaverBreeze.LocalAirStation");
    private static readonly PropertyKey<bool> UseLocalAirKey = new("UseLocalAir");
    private static readonly PropertyKey<int> SignalKey = new("Signal");
    private static readonly PropertyKey<int> ModeKey = new("Mode");
    private static readonly PropertyKey<float> WindThresholdKey = new("WindThreshold");
    private static readonly PropertyKey<float> SmogThresholdKey = new("SmogThreshold");

    /// <summary>WeatherStation.UpdateOutputState (private): recomputes the output after a change.</summary>
    private static readonly Action<WeatherStation> UpdateStationOutput = CreateUpdateOutput();

    private WeatherStation _station;
    private BlockObject _blockObject;

    /// <summary>On: the station signals on the local wind or smog instead of the weather.</summary>
    public bool UseLocalAir { get; private set; }
    public LocalAirSignal Signal { get; private set; } = LocalAirSignal.Smog;
    public NumericComparisonMode Mode { get; private set; } = NumericComparisonMode.Greater;
    public float WindThreshold { get; private set; } = 0.5f;
    public float SmogThreshold { get; private set; } = 0.2f;

    /// <summary>Value of the selected signal at the last automation sample (null when off / not ready).</summary>
    public float? SampledValue { get; private set; }

    public float Threshold => Signal == LocalAirSignal.Smog ? SmogThreshold : WindThreshold;
    public float MaxThreshold => Signal == LocalAirSignal.Smog ? MaxSmogThreshold : MaxWindThreshold;

    /// <summary>Threshold step of the selected signal.</summary>
    public float Step => Signal == LocalAirSignal.Smog ? Precision : WindPrecision;

    public void Awake() {
      _station = GetComponent<WeatherStation>();
      _blockObject = GetComponent<BlockObject>();
    }

    public StationSource Source => !UseLocalAir ? StationSource.Weather
        : Signal == LocalAirSignal.Wind ? StationSource.LocalWind : StationSource.LocalSmog;

    /// <summary>Weather = the vanilla signal; Local wind / Local smog = the local air (keeps the thresholds).</summary>
    public void SetSource(StationSource value) {
      if (Source == value) {
        return;
      }
      UseLocalAir = value != StationSource.Weather;
      if (UseLocalAir) {
        Signal = value == StationSource.LocalWind ? LocalAirSignal.Wind : LocalAirSignal.Smog;
      }
      SampledValue = null;
      Refresh();
    }

    public void SetUseLocalAir(bool value) {
      if (UseLocalAir != value) {
        UseLocalAir = value;
        SampledValue = null;
        Refresh();
      }
    }

    public void SetSignal(LocalAirSignal value) {
      if (Signal != value) {
        Signal = value;
        SampledValue = null;
        Refresh();
      }
    }

    public void SetMode(NumericComparisonMode value) {
      if (Mode != value) {
        Mode = value;
        Refresh();
      }
    }

    public void SetThreshold(float value) {
      value = Round(Mathf.Clamp(value, 0f, MaxThreshold), Step);
      if (Signal == LocalAirSignal.Smog) {
        if (SmogThreshold.Equals(value)) {
          return;
        }
        SmogThreshold = value;
      } else {
        if (WindThreshold.Equals(value)) {
          return;
        }
        WindThreshold = value;
      }
      Refresh();
    }

    /// <summary>
    /// The station's output when it follows the local air; false when it follows the weather.
    /// Samples the selected value (main thread, during the automation sample or a setting change).
    /// </summary>
    public bool TryEvaluate(out bool state) {
      if (!UseLocalAir || !_blockObject || !_blockObject.IsFinished) {
        SampledValue = null;
        state = false;
        return UseLocalAir;
      }
      SampledValue = Signal == LocalAirSignal.Wind ? ReadWind() : ReadSmog();
      state = SampledValue.HasValue && Mode.Evaluate(SampledValue.Value, Threshold);
      return true;
    }

    /// <summary>Local wind strength at the vane, on the game's 0..1 wind strength scale (can exceed 1).</summary>
    public float? ReadWind() {
      var wind = LocalWindService.Instance;
      return wind == null || !_blockObject || !_blockObject.Positioned ? null : Round(wind.GetStrength(this), WindPrecision);
    }

    /// <summary>
    /// Direction the local wind blows to, in the game's WindDirection convention (WindText shows where it comes from).
    /// </summary>
    public Vector2? ReadDirection() {
      var wind = LocalWindService.Instance;
      return wind == null || !_blockObject || !_blockObject.Positioned ? null : (Vector2?) wind.GetWindDirection(this);
    }

    /// <summary>Smog (0..1) at beaver height in the middle of the station; null when smog is off.</summary>
    public float? ReadSmog() {
      var smog = SmogService.Instance;
      if (smog?.Simulation == null || !_blockObject || !_blockObject.Positioned) {
        return null;
      }
      return Round(smog.SampleAt(GroundPoint()), Precision);
    }

    public void Save(IEntitySaver entitySaver) {
      var saver = entitySaver.GetComponent(LocalAirKey);
      saver.Set(UseLocalAirKey, UseLocalAir);
      saver.Set(SignalKey, (int) Signal);
      saver.Set(ModeKey, (int) Mode);
      saver.Set(WindThresholdKey, WindThreshold);
      saver.Set(SmogThresholdKey, SmogThreshold);
    }

    public void Load(IEntityLoader entityLoader) {
      if (!entityLoader.TryGetComponent(LocalAirKey, out var loader)) {
        return;
      }
      UseLocalAir = loader.Has(UseLocalAirKey) && loader.Get(UseLocalAirKey);
      if (loader.Has(SignalKey) && Enum.IsDefined(typeof(LocalAirSignal), loader.Get(SignalKey))) {
        Signal = (LocalAirSignal) loader.Get(SignalKey);
      }
      if (loader.Has(ModeKey) && Enum.IsDefined(typeof(NumericComparisonMode), loader.Get(ModeKey))) {
        Mode = (NumericComparisonMode) loader.Get(ModeKey);
      }
      if (loader.Has(WindThresholdKey)) {
        WindThreshold = Mathf.Clamp(loader.Get(WindThresholdKey), 0f, MaxWindThreshold);
      }
      if (loader.Has(SmogThresholdKey)) {
        SmogThreshold = Mathf.Clamp(loader.Get(SmogThresholdKey), 0f, MaxSmogThreshold);
      }
    }

    public void DuplicateFrom(LocalAirStation source) {
      UseLocalAir = source.UseLocalAir;
      Signal = source.Signal;
      Mode = source.Mode;
      WindThreshold = source.WindThreshold;
      SmogThreshold = source.SmogThreshold;
      Refresh();
    }

    /// <summary>Grid point in the middle of the footprint, in the lowest block (where beavers breathe).</summary>
    private Vector3 GroundPoint() {
      int minX = int.MaxValue, minY = int.MaxValue, maxX = int.MinValue, maxY = int.MinValue, minZ = int.MaxValue;
      foreach (var c in _blockObject.PositionedBlocks.GetAllCoordinates()) {
        minX = Mathf.Min(minX, c.x);
        minY = Mathf.Min(minY, c.y);
        maxX = Mathf.Max(maxX, c.x);
        maxY = Mathf.Max(maxY, c.y);
        minZ = Mathf.Min(minZ, c.z);
      }
      return new Vector3((minX + maxX + 1) * 0.5f, (minY + maxY + 1) * 0.5f, minZ + 0.5f);
    }

    private void Refresh() {
      if (_station && UpdateStationOutput != null) {
        UpdateStationOutput(_station);
      }
    }

    private static float Round(float value, float step) => Mathf.Round(value / step) * step;

    private static Action<WeatherStation> CreateUpdateOutput() {
      var method = typeof(WeatherStation).GetMethod("UpdateOutputState", BindingFlags.Instance | BindingFlags.NonPublic);
      if (method == null) {
        Debug.LogWarning("[BeaverBreeze] WeatherStation.UpdateOutputState not found: "
                         + "weather station settings apply at the next sample");
        return null;
      }
      return (Action<WeatherStation>) Delegate.CreateDelegate(typeof(Action<WeatherStation>), method);
    }

  }
}
