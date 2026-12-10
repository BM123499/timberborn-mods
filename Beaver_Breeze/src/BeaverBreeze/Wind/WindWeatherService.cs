using System;
using BeaverBreeze.Core;
using BeaverBreeze.Settings;
using Timberborn.Persistence;
using Timberborn.SingletonSystem;
using Timberborn.TickSystem;
using Timberborn.TimeSystem;
using Timberborn.WindSystem;
using Timberborn.WorldPersistence;
using UnityEngine;

namespace BeaverBreeze.Wind {
  /// <summary>
  /// Livelier weather on top of the game's wind (WindGusts):
  ///   - when the game rolls a new weather, the wind moves to it over TransitionHours instead of jumping;
  ///   - the strength rises and falls around the weather's (gusts), the direction wobbles a little;
  ///   - each weather lasts "Weather lasts" % of the game's time.
  /// Works by writing the game's WindService every tick, so everything reading it (windmills, the air flow,
  /// vanilla visuals) follows. A change the game made is detected because WindService no longer holds what
  /// was written last. The underlying weather and transition are saved with the game. Older saves recover
  /// them from the game's saved wind. Does nothing while the wind is forced (manual wind).
  /// </summary>
  public class WindWeatherService : ILoadableSingleton, ISaveableSingleton, ITickableSingleton, IUnloadableSingleton {

    private static readonly SingletonKey WeatherKey = new("BeaverBreeze.Weather");
    private static readonly PropertyKey<float> FromStrengthKey = new("FromStrength");
    private static readonly PropertyKey<float> ToStrengthKey = new("ToStrength");
    private static readonly PropertyKey<float> FromAngleKey = new("FromAngle");
    private static readonly PropertyKey<float> ToAngleKey = new("ToAngle");
    private static readonly PropertyKey<float> TransitionElapsedKey = new("TransitionElapsedHours");
    private static readonly PropertyKey<float> WrittenStrengthKey = new("WrittenStrength");
    private static readonly PropertyKey<Vector2> WrittenDirectionKey = new("WrittenDirection");

    public const float TransitionHours = 1f;
    private const float WobbleDegreesPerGust = 0.5f;   // degrees of wobble per % of gusts (30% -> 15 degrees)
    private const float EventEveryHours = 0.5f;        // WindChangedEvent while the wind moves (vanilla particles)
    private const int Seed = 7331;

    private readonly WindService _windService;
    private readonly IDayNightCycle _dayNightCycle;
    private readonly BeaverBreezeSettings _settings;
    private readonly EventBus _eventBus;
    private readonly ISingletonLoader _singletonLoader;

    private bool _started;
    private float _writtenStrength = float.NaN;
    private Vector2 _writtenDirection;
    // The weather: from (previous) to (current), the transition starting at _changedAt (hours).
    private float _fromStrength, _toStrength, _fromAngle, _toAngle;
    private double _changedAt = double.NegativeInfinity;
    private double _lastEvent;
    private bool _restorePending;
    private float _savedTransitionElapsed;
    private float _savedWrittenStrength;
    private Vector2 _savedWrittenDirection;

    public WindWeatherService(WindService windService, IDayNightCycle dayNightCycle, BeaverBreezeSettings settings,
                              EventBus eventBus, ISingletonLoader singletonLoader) {
      _windService = windService;
      _dayNightCycle = dayNightCycle;
      _settings = settings;
      _eventBus = eventBus;
      _singletonLoader = singletonLoader;
      Current = this;
    }

    /// <summary>The running instance (for diagnostics), null outside a game.</summary>
    public static WindWeatherService Current { get; private set; }

    public void Load() {
      if (!_singletonLoader.TryGetSingleton(WeatherKey, out var saved)
          || !saved.Has(FromStrengthKey) || !saved.Has(ToStrengthKey)
          || !saved.Has(FromAngleKey) || !saved.Has(ToAngleKey)
          || !saved.Has(TransitionElapsedKey) || !saved.Has(WrittenStrengthKey)
          || !saved.Has(WrittenDirectionKey)) {
        return;
      }
      _fromStrength = saved.Get(FromStrengthKey);
      _toStrength = saved.Get(ToStrengthKey);
      _fromAngle = saved.Get(FromAngleKey);
      _toAngle = saved.Get(ToAngleKey);
      _savedTransitionElapsed = saved.Get(TransitionElapsedKey);
      _savedWrittenStrength = saved.Get(WrittenStrengthKey);
      _savedWrittenDirection = saved.Get(WrittenDirectionKey);
      _restorePending = float.IsFinite(_fromStrength) && float.IsFinite(_toStrength)
          && float.IsFinite(_fromAngle) && float.IsFinite(_toAngle)
          && float.IsFinite(_savedTransitionElapsed) && float.IsFinite(_savedWrittenStrength)
          && float.IsFinite(_savedWrittenDirection.x) && float.IsFinite(_savedWrittenDirection.y);
    }

    public void Save(ISingletonSaver saver) {
      if ((!_started && !_restorePending) || _windService.IsForcedWind) {
        return;
      }
      var hours = (double) _dayNightCycle.PartialDayNumber * 24.0;
      var saved = saver.GetSingleton(WeatherKey);
      saved.Set(FromStrengthKey, _fromStrength);
      saved.Set(ToStrengthKey, _toStrength);
      saved.Set(FromAngleKey, _fromAngle);
      saved.Set(ToAngleKey, _toAngle);
      var elapsed = _restorePending ? _savedTransitionElapsed
          : (float) Math.Max(0.0, Math.Min(TransitionHours, hours - _changedAt));
      saved.Set(TransitionElapsedKey, elapsed);
      saved.Set(WrittenStrengthKey, _restorePending ? _savedWrittenStrength : _writtenStrength);
      saved.Set(WrittenDirectionKey, _restorePending ? _savedWrittenDirection : _writtenDirection);
    }

    public void Unload() {
      _started = false;
      if (Current == this) {
        Current = null;
      }
    }

    /// <summary>The weather's strength now, before gusts (for displays). NaN until running.</summary>
    public float WeatherStrength { get; private set; } = float.NaN;

    public void Tick() {
      if (!WindServiceAccess.Available) {
        return;
      }
      if (_windService.IsForcedWind) {
        _started = false;  // manual wind: leave it alone; start over afterwards
        _restorePending = false;
        WeatherStrength = float.NaN;
        return;
      }
      var hours = (double) _dayNightCycle.PartialDayNumber * 24.0;
      var gusts = _settings.WindGustsPercent.Value / 100f;
      var wobble = _settings.WindGustsPercent.Value * WobbleDegreesPerGust;
      var strength = _windService.WindStrength;
      var direction = _windService.WindDirection;
      if (!float.IsFinite(strength) || !float.IsFinite(direction.x) || !float.IsFinite(direction.y)) {
        Warn($"the game's wind is broken (strength {strength}, direction {direction}): left alone");
        _started = false;
        return;
      }
      if (_restorePending) {
        _restorePending = false;
        _started = true;
        _writtenStrength = _savedWrittenStrength;
        _writtenDirection = _savedWrittenDirection;
        _changedAt = hours - _savedTransitionElapsed;
      }
      if (!_started) {
        // First tick after a load (or manual wind): the saved wind includes gusts; take them out.
        _started = true;
        var factor = WindGusts.StrengthFactor(hours, gusts, Seed);
        _toStrength = _fromStrength = factor > 0.05f ? Mathf.Clamp01(strength / factor) : strength;
        _toAngle = _fromAngle = AngleOf(direction) - WindGusts.DirectionOffset(hours, wobble, Seed) * Mathf.Deg2Rad;
        _changedAt = double.NegativeInfinity;
      } else if (!Mathf.Approximately(strength, _writtenStrength) || direction != _writtenDirection) {
        // The game rolled a new weather: move from where the wind is now (without gusts) to it.
        var mix = Mix(hours);
        _fromStrength = Mathf.Lerp(_fromStrength, _toStrength, mix);
        _fromAngle = WindGusts.LerpAngle(_fromAngle, _toAngle, mix);
        _toStrength = strength;
        _toAngle = AngleOf(direction);
        _changedAt = hours;
        ScaleWeatherDuration(hours);
      }
      var t = Mix(hours);
      var weather = Mathf.Lerp(_fromStrength, _toStrength, t);
      var angle = WindGusts.LerpAngle(_fromAngle, _toAngle, t) + WindGusts.DirectionOffset(hours, wobble, Seed) * Mathf.Deg2Rad;
      var gusted = WindGusts.Strength(weather, hours, gusts, Seed);
      if (!float.IsFinite(gusted) || !float.IsFinite(angle)) {
        // Never write a broken wind (a NaN would stop all air); start over from the game's wind next tick.
        Warn($"bad weather blend (from {_fromStrength}/{_fromAngle}, to {_toStrength}/{_toAngle}, t {t}, "
             + $"hours {hours}, changed at {_changedAt}): starting over");
        _started = false;
        return;
      }
      WeatherStrength = weather;
      _writtenStrength = gusted;
      _writtenDirection = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
      WindServiceAccess.Set(_windService, _writtenStrength, _writtenDirection);
      if (hours - _lastEvent >= EventEveryHours) {
        _lastEvent = hours;
        WindServiceAccess.PostChanged(_eventBus);
      }
    }

    private float Mix(double hours) =>
        _settings.SmoothWeatherChanges.Value ? WindGusts.Transition(hours - _changedAt, TransitionHours) : 1f;

    /// <summary>"Weather lasts": rescale the time until the game's next change, just rolled.</summary>
    private void ScaleWeatherDuration(double hours) {
      var percent = _settings.WeatherDurationPercent.Value;
      if (percent == 100 || WindServiceAccess.NextChangeTime(_windService) is not { } next) {
        return;
      }
      var now = _dayNightCycle.PartialDayNumber;
      if (next > now) {
        WindServiceAccess.SetNextChangeTime(_windService, now + (next - now) * percent / 100f);
      }
    }

    private static float AngleOf(Vector2 d) => Mathf.Atan2(d.y, d.x);

    private int _warnings;

    private void Warn(string message) {
      if (_warnings++ < 5) {
        Debug.LogWarning("[BeaverBreeze] Weather: " + message);
      }
    }
  }
}
