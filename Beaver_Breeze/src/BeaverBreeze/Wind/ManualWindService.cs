using System.Reflection;
using BeaverBreeze.Settings;
using Timberborn.QuickNotificationSystem;
using Timberborn.SingletonSystem;
using Timberborn.TickSystem;
using Timberborn.WindSystem;
using UnityEngine;
using UnityEngine.InputSystem;

namespace BeaverBreeze.Wind {
  /// <summary>
  /// Debug: overrides the game's global wind with the manual-wind settings (direction, strength).
  /// Uses the game's forced-wind flag so the wind does not change on its own meanwhile, and posts
  /// WindChangedEvent like a normal change. Hotkeys: Alt+M on/off, Alt+J / Alt+L rotate,
  /// Alt+I / Alt+K strength.
  /// </summary>
  public class ManualWindService : ILoadableSingleton, ITickableSingleton, IUpdatableSingleton {

    private const int DirectionStep = 15;
    private const int StrengthStep = 10;
    private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    private static readonly MethodInfo SetStrength =
        typeof(WindService).GetProperty(nameof(WindService.WindStrength), Instance)?.GetSetMethod(true);
    private static readonly MethodInfo SetDirection =
        typeof(WindService).GetProperty(nameof(WindService.WindDirection), Instance)?.GetSetMethod(true);
    private static readonly MethodInfo SetForced =
        typeof(WindService).GetProperty(nameof(WindService.IsForcedWind), Instance)?.GetSetMethod(true);

    private readonly WindService _windService;
    private readonly BeaverBreezeSettings _settings;
    private readonly EventBus _eventBus;
    private readonly QuickNotificationService _quickNotificationService;

    private float _maxStrength = 1f;
    private bool _active;

    public ManualWindService(WindService windService, BeaverBreezeSettings settings, EventBus eventBus,
                             QuickNotificationService quickNotificationService) {
      _windService = windService;
      _settings = settings;
      _eventBus = eventBus;
      _quickNotificationService = quickNotificationService;
    }

    public void Load() {
      // WindServiceSpec is internal: read MaxWindStrength by reflection.
      var spec = typeof(WindService).GetField("_windServiceSpec", Instance)?.GetValue(_windService);
      var max = spec?.GetType().GetProperty("MaxWindStrength", Instance)?.GetValue(spec);
      if (max is float value && value > 0f) {
        _maxStrength = value;
      }
      if (SetStrength == null || SetDirection == null || SetForced == null) {
        Debug.LogWarning("[BeaverBreeze] WindService setters not found: manual wind disabled");
      }
    }

    public void Tick() {
      if (SetStrength == null || SetDirection == null || SetForced == null) {
        return;
      }
      if (!_settings.ManualWind.Value) {
        if (_active) {
          _active = false;
          // Back to the game's wind: ToggleForcedWind clears the flag and rolls a new random wind.
          if (_windService.IsForcedWind) {
            _windService.ToggleForcedWind();
          }
        }
        return;
      }
      _active = true;
      var angle = _settings.ManualWindDirection.Value * Mathf.Deg2Rad;
      var flow = WindFieldService.DirectionToFlow;
      var direction = new Vector2(Mathf.Cos(angle) / flow.x, Mathf.Sin(angle) / flow.y);
      var strength = _settings.ManualWindStrengthPercent.Value / 100f * _maxStrength;
      if (!_windService.IsForcedWind) {
        SetForced.Invoke(_windService, new object[] { true });
      }
      if (Mathf.Approximately(_windService.WindStrength, strength)
          && (_windService.WindDirection - direction).sqrMagnitude < 1e-8f) {
        return;
      }
      SetStrength.Invoke(_windService, new object[] { strength });
      SetDirection.Invoke(_windService, new object[] { direction });
      if (WindChangedEventType != null) {
        _eventBus.Post(System.Activator.CreateInstance(WindChangedEventType, true));  // internal event
      }
    }

    private static readonly System.Type WindChangedEventType =
        typeof(WindService).Assembly.GetType("Timberborn.WindSystem.WindChangedEvent");

    public void UpdateSingleton() {
      var keyboard = Keyboard.current;
      if (keyboard == null || !(keyboard.leftAltKey.isPressed || keyboard.rightAltKey.isPressed)) {
        return;
      }
      if (keyboard.mKey.wasPressedThisFrame) {
        _settings.ManualWind.SetValue(!_settings.ManualWind.Value);
      } else if (keyboard.jKey.wasPressedThisFrame) {
        Rotate(-DirectionStep);
      } else if (keyboard.lKey.wasPressedThisFrame) {
        Rotate(+DirectionStep);
      } else if (keyboard.iKey.wasPressedThisFrame) {
        Strengthen(+StrengthStep);
      } else if (keyboard.kKey.wasPressedThisFrame) {
        Strengthen(-StrengthStep);
      } else {
        return;
      }
      Notify();
    }

    private void Rotate(int degrees) {
      _settings.ManualWind.SetValue(true);
      var value = ((_settings.ManualWindDirection.Value + degrees) % 360 + 360) % 360;
      _settings.ManualWindDirection.SetValue(value);
    }

    private void Strengthen(int percent) {
      _settings.ManualWind.SetValue(true);
      _settings.ManualWindStrengthPercent.SetValue(
          Mathf.Clamp(_settings.ManualWindStrengthPercent.Value + percent, 0, 100));
    }

    private void Notify() {
      _quickNotificationService.SendNotification(_settings.ManualWind.Value
          ? $"Manual wind: {_settings.ManualWindDirection.Value} deg, {_settings.ManualWindStrengthPercent.Value}% "
            + "(Alt+J / Alt+L direction, Alt+I / Alt+K strength, Alt+M off)"
          : "Manual wind off: back to the game's wind");
    }

  }
}
