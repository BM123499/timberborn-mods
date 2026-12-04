using System.Reflection;
using BeaverBreeze.Core;
using BeaverBreeze.Settings;
using Timberborn.SingletonSystem;
using Timberborn.TickSystem;
using Timberborn.TimeSystem;
using Timberborn.WindSystem;
using UnityEngine;

namespace BeaverBreeze.Wind {
  /// <summary>
  /// Livelier weather on top of the game's wind (WindGusts):
  ///   - when the game rolls a new weather, the wind moves to it over TransitionHours instead of jumping;
  ///   - the strength rises and falls around the weather's (gusts), the direction wobbles a little;
  ///   - each weather lasts "Weather lasts" % of the game's time.
  /// Works by writing the game's WindService every tick, so everything reading it (windmills, the air flow,
  /// vanilla visuals) follows. A change the game made is detected because WindService no longer holds what
  /// was written last. The weather itself is not saved: after a load it is recovered by removing the gusts from
  /// the saved wind (they are a function of time). Does nothing while the wind is forced (manual wind).
  /// </summary>
  public class WindWeatherService : ITickableSingleton, IUnloadableSingleton {

    public const float TransitionHours = 1f;
    private const float WobbleDegreesPerGust = 0.5f;   // degrees of wobble per % of gusts (30% -> 15 degrees)
    private const float EventEveryHours = 0.5f;        // WindChangedEvent while the wind moves (vanilla particles)
    private const int Seed = 7331;
    private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    private static readonly MethodInfo SetStrength =
        typeof(WindService).GetProperty(nameof(WindService.WindStrength), Instance)?.GetSetMethod(true);
    private static readonly MethodInfo SetDirection =
        typeof(WindService).GetProperty(nameof(WindService.WindDirection), Instance)?.GetSetMethod(true);
    private static readonly FieldInfo NextChange = typeof(WindService).GetField("_nextWindChangeTime", Instance);
    private static readonly System.Type WindChangedEventType =
        typeof(WindService).Assembly.GetType("Timberborn.WindSystem.WindChangedEvent");

    private readonly WindService _windService;
    private readonly IDayNightCycle _dayNightCycle;
    private readonly BeaverBreezeSettings _settings;
    private readonly EventBus _eventBus;

    private bool _started;
    private float _writtenStrength = float.NaN;
    private Vector2 _writtenDirection;
    // The weather: from (previous) to (current), the transition starting at _changedAt (hours).
    private float _fromStrength, _toStrength, _fromAngle, _toAngle;
    private double _changedAt = double.NegativeInfinity;
    private double _lastEvent;

    public WindWeatherService(WindService windService, IDayNightCycle dayNightCycle, BeaverBreezeSettings settings,
                              EventBus eventBus) {
      _windService = windService;
      _dayNightCycle = dayNightCycle;
      _settings = settings;
      _eventBus = eventBus;
      Current = this;
    }

    /// <summary>The running instance (for diagnostics), null outside a game.</summary>
    public static WindWeatherService Current { get; private set; }

    public void Unload() {
      _started = false;
      if (Current == this) {
        Current = null;
      }
    }

    /// <summary>The weather's strength now, before gusts (for displays). NaN until running.</summary>
    public float WeatherStrength { get; private set; } = float.NaN;

    public void Tick() {
      if (SetStrength == null || SetDirection == null) {
        return;
      }
      if (_windService.IsForcedWind) {
        _started = false;  // manual wind: leave it alone; start over afterwards
        WeatherStrength = float.NaN;
        return;
      }
      var hours = (double) _dayNightCycle.PartialDayNumber * 24.0;
      var gusts = _settings.WindGustsPercent.Value / 100f;
      var wobble = _settings.WindGustsPercent.Value * WobbleDegreesPerGust;
      var strength = _windService.WindStrength;
      var direction = _windService.WindDirection;
      if (!Finite(strength) || !Finite(direction.x) || !Finite(direction.y)) {
        Warn($"the game's wind is broken (strength {strength}, direction {direction}): left alone");
        _started = false;
        return;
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
      if (!Finite(gusted) || !Finite(angle)) {
        // Never write a broken wind (a NaN would stop all air); start over from the game's wind next tick.
        Warn($"bad weather blend (from {_fromStrength}/{_fromAngle}, to {_toStrength}/{_toAngle}, t {t}, "
             + $"hours {hours}, changed at {_changedAt}): starting over");
        _started = false;
        return;
      }
      WeatherStrength = weather;
      _writtenStrength = gusted;
      _writtenDirection = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
      SetStrength.Invoke(_windService, new object[] { _writtenStrength });
      SetDirection.Invoke(_windService, new object[] { _writtenDirection });
      if (hours - _lastEvent >= EventEveryHours && WindChangedEventType != null) {
        _lastEvent = hours;
        _eventBus.Post(System.Activator.CreateInstance(WindChangedEventType, true));
      }
    }

    private float Mix(double hours) =>
        _settings.SmoothWeatherChanges.Value ? WindGusts.Transition(hours - _changedAt, TransitionHours) : 1f;

    /// <summary>"Weather lasts": rescale the time until the game's next change, just rolled.</summary>
    private void ScaleWeatherDuration(double hours) {
      var percent = _settings.WeatherDurationPercent.Value;
      if (percent == 100 || NextChange == null) {
        return;
      }
      var next = (float) NextChange.GetValue(_windService);
      var now = _dayNightCycle.PartialDayNumber;
      if (next > now) {
        NextChange.SetValue(_windService, now + (next - now) * percent / 100f);
      }
    }

    private static float AngleOf(Vector2 d) => Mathf.Atan2(d.y, d.x);

    private static bool Finite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);
    private static bool Finite(double v) => !double.IsNaN(v) && !double.IsInfinity(v);

    private int _warnings;

    private void Warn(string message) {
      if (_warnings++ < 5) {
        Debug.LogWarning("[BeaverBreeze] Weather: " + message);
      }
    }
  }
}
