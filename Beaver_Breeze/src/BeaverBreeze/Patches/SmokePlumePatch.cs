using System.Collections.Generic;
using System.Reflection;
using BeaverBreeze.Wind;
using HarmonyLib;
using Timberborn.BaseComponentSystem;
using Timberborn.Particles;
using Timberborn.WindSystem;
using UnityEngine;

namespace BeaverBreeze.Patches {
  /// <summary>
  /// Vanilla building smoke (smelters, refineries, steam engines ...) follows the local wind instead of the
  /// global one: WindParticleController bends its "Smoke" particles by (direction x strength) of the global
  /// wind on every weather change. With the air visuals on high, the local direction and strength at the
  /// building are used, and AirVisualsService re-applies them every few seconds (the local air changes
  /// without a weather event). Smoke in shelter rises straight up; in a wind tunnel it lies flat.
  /// </summary>
  [HarmonyPatch]
  internal static class SmokePlumePatch {

    /// <summary>Use the local wind (set by AirVisualsService from the quality setting).</summary>
    public static bool Enabled { get; set; }

    private static bool _wasEnabled;
    private static readonly Dictionary<BaseComponent, ParticlesRunner> Runners = new();
    private static readonly List<BaseComponent> Dead = new();

    private static MethodBase TargetMethod() =>
        AccessTools.Method(AccessTools.TypeByName("Timberborn.WindSystem.WindParticleController"), "UpdateParticles");

    private static bool Prefix(BaseComponent __instance, ParticlesRunner ____particlesRunner) {
      if (____particlesRunner == null) {
        return true;
      }
      Runners[__instance] = ____particlesRunner;
      if (!Enabled || LocalWindService.Instance == null) {
        return true;
      }
      Apply(__instance, ____particlesRunner);
      return false;
    }

    /// <summary>Re-applies every known plume (local wind, or vanilla when just turned off).</summary>
    public static void RefreshAll() {
      if (!Enabled && !_wasEnabled) {
        return;
      }
      _wasEnabled = Enabled;
      Dead.Clear();
      foreach (var pair in Runners) {
        if (!pair.Key) {
          Dead.Add(pair.Key);
          continue;
        }
        Apply(pair.Key, pair.Value);
      }
      foreach (var dead in Dead) {
        Runners.Remove(dead);
      }
    }

    /// <summary>Every known plume: the building's WindParticleController and its smoke runner.</summary>
    public static IReadOnlyDictionary<BaseComponent, ParticlesRunner> Plumes => Runners;

    private static readonly FieldInfo ParticleObjectsField =
        AccessTools.Field(typeof(ParticlesRunner), "_particleObjects");
    private static FieldInfo _particleSystemField;

    /// <summary>The smoke particle systems of a plume (vanilla keeps them private).</summary>
    public static IEnumerable<ParticleSystem> ParticleSystemsOf(ParticlesRunner runner) {
      if (ParticleObjectsField?.GetValue(runner) is not System.Collections.IEnumerable objects) {
        yield break;
      }
      foreach (var particlesObject in objects) {
        _particleSystemField ??= AccessTools.Field(particlesObject.GetType(), "_particleSystem");
        if (_particleSystemField?.GetValue(particlesObject) is ParticleSystem system && system) {
          yield return system;
        }
      }
    }

    public static void Reset() {
      Runners.Clear();
      _wasEnabled = false;
    }

    private static void Apply(BaseComponent controller, ParticlesRunner runner) {
      var local = LocalWindService.Instance;
      Vector2 direction;
      float strength;
      if (Enabled && local != null) {
        direction = local.GetWindDirection(controller);
        strength = local.GetStrength(controller);
      } else {
        var wind = local?.WindService;
        if (wind == null) {
          return;
        }
        direction = wind.WindDirection;
        strength = wind.WindStrength;
      }
      // Same vector as WindParticleController.UpdateParticles.
      runner.UpdateForceMultiplier(new Vector3(direction.x * strength, 1f, -direction.y * strength));
    }

  }
}
