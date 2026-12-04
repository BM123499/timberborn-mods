using System.Collections.Generic;
using BeaverBreeze.Buildings;
using BeaverBreeze.Patches;
using BeaverBreeze.Wind;
using Timberborn.BlockSystem;
using Timberborn.SingletonSystem;
using UnityEngine;

namespace BeaverBreeze.Visuals {
  /// <summary>
  /// Industry venting through a Tall Chimney smokes from the chimney's mouth instead of its own roof: the
  /// building's vanilla smoke emitters (the plumes SmokePlumePatch knows) are moved to the chimney top while
  /// the link lasts, and put back where they were when it ends. Follows SmogService's links, which are
  /// rebuilt with the smog sources, so it reacts to building or demolishing a chimney within a few seconds.
  /// </summary>
  internal class ChimneySmokeService : ILateUpdatableSingleton, IUnloadableSingleton {

    private const float CheckInterval = 1f;

    private readonly SmogService _smogService;
    // Moved emitters: where each one was (local position under its parent) and where it is now.
    private readonly Dictionary<Transform, Vector3> _homes = new();
    private readonly List<Transform> _stale = new();
    private readonly HashSet<Transform> _seen = new();
    private readonly List<ParticleSystem> _systems = new();
    private readonly HashSet<string> _logged = new();
    private int _appliedVersion = -1;
    private int _appliedPlumes = -1;
    private float _nextCheck;

    public ChimneySmokeService(SmogService smogService) {
      _smogService = smogService;
    }

    public void LateUpdateSingleton() {
      if (Time.unscaledTime < _nextCheck) {
        return;
      }
      _nextCheck = Time.unscaledTime + CheckInterval;
      var plumes = SmokePlumePatch.Plumes;
      if (_appliedVersion == _smogService.LinksVersion && _appliedPlumes == plumes.Count) {
        return;
      }
      _appliedVersion = _smogService.LinksVersion;
      _appliedPlumes = plumes.Count;
      _seen.Clear();
      foreach (var plume in plumes) {
        if (!plume.Key) {
          continue;
        }
        var chimney = _smogService.ChimneyOf(plume.Key.GetComponent<BlockObject>());
        var top = chimney ? chimney.GetComponent<ChimneyModel>()?.TopPoint : null;
        if (top is not { } point) {
          continue;
        }
        _systems.Clear();
        _systems.AddRange(SmokePlumePatch.ParticleSystemsOf(plume.Value));
        _systems.Sort((a, b) => Depth(a.transform).CompareTo(Depth(b.transform)));  // parents first
        foreach (var system in _systems) {
          var t = system.transform;
          if (!_homes.ContainsKey(t)) {
            _homes[t] = t.localPosition;
          }
          // Particles start at the emitter's shape offset, not at its transform: put that point on the mouth.
          t.position = point - (EmissionPoint(system) - t.position);
          _seen.Add(t);
          if (_logged.Add(system.name)) {
            Debug.Log($"[BeaverBreeze] Chimney smoke: moved '{system.name}' of {plume.Key.Name} "
                      + $"(shape offset {EmissionPoint(system) - t.position:F2})");
          }
        }
      }
      // Emitters no longer linked go back home; destroyed ones are forgotten.
      _stale.Clear();
      foreach (var home in _homes) {
        if (!home.Key || !_seen.Contains(home.Key)) {
          _stale.Add(home.Key);
        }
      }
      foreach (var t in _stale) {
        if (t) {
          t.localPosition = _homes[t];
        }
        _homes.Remove(t);
      }
    }

    /// <summary>World point where the system's particles are born: its shape's position, if the shape is on.</summary>
    private static Vector3 EmissionPoint(ParticleSystem system) {
      var shape = system.shape;
      return shape.enabled ? system.transform.TransformPoint(shape.position) : system.transform.position;
    }

    private static int Depth(Transform t) {
      var depth = 0;
      for (; t; t = t.parent) {
        depth++;
      }
      return depth;
    }

    public void Unload() {
      _homes.Clear();
    }
  }
}
