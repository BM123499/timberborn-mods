using System;
using System.Reflection;
using Timberborn.SingletonSystem;
using Timberborn.WindSystem;
using UnityEngine;

namespace BeaverBreeze.Wind {
  /// <summary>
  /// Writes to the game's WindService, whose setters, next-change time and WindChangedEvent are not public
  /// (found once by reflection, the setters bound to delegates so per-tick writes don't allocate).
  /// Used by WindWeatherService and ManualWindService. <see cref="Available"/> is false if the game changed them.
  /// </summary>
  internal static class WindServiceAccess {

    private const BindingFlags AnyInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    private static readonly Action<WindService, float> StrengthSetter =
        Setter<float>(nameof(WindService.WindStrength));
    private static readonly Action<WindService, Vector2> DirectionSetter =
        Setter<Vector2>(nameof(WindService.WindDirection));
    private static readonly Action<WindService, bool> ForcedSetter = Setter<bool>(nameof(WindService.IsForcedWind));
    private static readonly FieldInfo NextChange = typeof(WindService).GetField("_nextWindChangeTime", AnyInstance);
    private static readonly Type ChangedEventType =
        typeof(WindService).Assembly.GetType("Timberborn.WindSystem.WindChangedEvent");

    /// <summary>True if the strength, direction and forced-wind setters were found.</summary>
    public static bool Available => StrengthSetter != null && DirectionSetter != null && ForcedSetter != null;

    public static void Set(WindService windService, float strength, Vector2 direction) {
      StrengthSetter(windService, strength);
      DirectionSetter(windService, direction);
    }

    public static void SetForced(WindService windService, bool forced) => ForcedSetter(windService, forced);

    /// <summary>The game's next weather change (day number), or null if not found.</summary>
    public static float? NextChangeTime(WindService windService) => (float?) NextChange?.GetValue(windService);

    public static void SetNextChangeTime(WindService windService, float day) => NextChange?.SetValue(windService, day);

    /// <summary>Posts the game's (internal) WindChangedEvent, as a change of weather would.</summary>
    public static void PostChanged(EventBus eventBus) {
      if (ChangedEventType != null) {
        eventBus.Post(Activator.CreateInstance(ChangedEventType, true));
      }
    }

    /// <summary>WindServiceSpec.MaxWindStrength (the spec is internal), or null if not found.</summary>
    public static float? MaxStrength(WindService windService) =>
        SpecValue(windService, "MaxWindStrength") is { } max && max > 0f ? max : null;

    /// <summary>WindServiceSpec.MinWindStrength (the spec is internal), or null if not found.</summary>
    public static float? MinStrength(WindService windService) =>
        SpecValue(windService, "MinWindStrength") is { } min && min >= 0f ? min : null;

    private static float? SpecValue(WindService windService, string property) {
      var spec = typeof(WindService).GetField("_windServiceSpec", AnyInstance)?.GetValue(windService);
      return spec?.GetType().GetProperty(property, AnyInstance)?.GetValue(spec) is float value
             && float.IsFinite(value)
          ? value
          : null;
    }

    private static Action<WindService, T> Setter<T>(string property) {
      var setter = typeof(WindService).GetProperty(property, AnyInstance)?.GetSetMethod(true);
      return setter == null
          ? null
          : (Action<WindService, T>) Delegate.CreateDelegate(typeof(Action<WindService, T>), setter, false);
    }
  }
}
