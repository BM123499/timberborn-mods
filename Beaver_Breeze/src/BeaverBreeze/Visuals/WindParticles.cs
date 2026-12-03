using System;
using UnityEngine;
using Object = UnityEngine.Object;
using Random = UnityEngine.Random;

namespace BeaverBreeze.Visuals {
  /// <summary>
  /// Wind made visible: thin white streaks drifting with the local air (more and brighter where it is
  /// strong, none in calm air or shelter), and leaves and dust carried along the ground where the wind is
  /// strong. Particles start with the air at their spawn point and are steered toward the air at their
  /// current point every SteerInterval, so they bend around hills, walls and gaps.
  /// </summary>
  internal sealed class WindParticles : IDisposable {

    private const float SteerInterval = 0.5f;
    private const float StreakMinStrength = 0.05f;   // game strength below which no streaks
    private const float LeafMinStrength = 0.3f;
    private const float StreakHeightLevels = 5f;     // streaks from the ground up to this many levels above
    private const float LeafFall = 0.35f;            // tiles / s

    private static readonly Color[] LeafColors = {
        new(0.45f, 0.55f, 0.20f), new(0.62f, 0.52f, 0.20f), new(0.55f, 0.35f, 0.15f), new(0.70f, 0.62f, 0.42f),
    };

    private readonly AirVisualsService _air;
    private readonly ParticleSystem _streaks;
    private readonly ParticleSystem _leaves;
    private readonly Texture2D _dot;
    private readonly Texture2D _leafTexture;
    private ParticleSystem.Particle[] _buffer = new ParticleSystem.Particle[256];
    private float _streakBudget;
    private float _leafBudget;
    private float _steerTimer;

    public WindParticles(AirVisualsService air, Transform parent) {
      _air = air;
      _dot = AirParticles.SoftDot();
      _leafTexture = AirParticles.LeafAndDust();
      _streaks = AirParticles.Create("BeaverBreezeWindStreaks", parent, _dot, 800, true, new Vector2(1f, 1f),
                                     0.25f, 0.35f, trail: 0.175f);
      _leaves = AirParticles.Create("BeaverBreezeLeaves", parent, _leafTexture, 300, false, new Vector2(1f, 1f),
                                    0.1f, 0.25f, 2);
    }

    public void Update(bool streaks, bool leaves) {
      if (_streaks == null || _leaves == null) {
        return;
      }
      var dt = Time.deltaTime;
      if (dt <= 0f) {
        return;  // paused
      }
      var streakCap = streaks ? _air.Cap(200, 50) : 0;
      var leafCap = leaves ? _air.Cap(75, 20) : 0;
      _streakBudget = EmitStreaks(_streakBudget + streakCap / 4.5f * dt, streakCap);
      _leafBudget = EmitLeaves(_leafBudget + leafCap / 6f * dt, leafCap);
      if (streakCap == 0) {
        _streaks.Clear();
      }
      if (leafCap == 0) {
        _leaves.Clear();
      }
      _steerTimer -= dt;
      if (_steerTimer <= 0f) {
        _steerTimer = SteerInterval;
        Steer(_streaks, 0f);
        Steer(_leaves, LeafFall);
      }
    }

    private float EmitStreaks(float budget, int cap) {
      // Each try picks a random point in view; it emits with a chance that grows with the local wind, so
      // calm areas get few streaks. Tries are capped so a calm map costs little.
      var tries = Mathf.Min(Mathf.FloorToInt(budget) * 3, 60);
      var emitted = 0;
      var top = _air.MaxVisibleLevel + 1f;
      for (var i = 0; i < tries && emitted < Mathf.FloorToInt(budget) && _streaks.particleCount < cap; i++) {
        var p = _air.RandomViewPoint();
        var ground = _air.GroundLevel((int) p.x, (int) p.y);
        if (ground < 0) {
          continue;
        }
        var z = ground + 0.3f + Random.value * StreakHeightLevels;
        if (z >= top) {
          continue;
        }
        var grid = new Vector3(p.x, p.y, z);
        if (!_air.TryAir(grid, out var velocity, out var strength)) {
          continue;
        }
        if (strength < StreakMinStrength || Random.value > Mathf.Clamp01(strength / 0.6f)) {
          continue;
        }
        var alpha = Mathf.Lerp(0.35f, 0.8f, Mathf.Clamp01(strength / 0.8f));
        _streaks.Emit(new ParticleSystem.EmitParams {
            position = new Vector3(grid.x, grid.z, grid.y), velocity = velocity, applyShapeToPosition = false,
            startSize = Random.Range(0.14f, 0.22f), startLifetime = Random.Range(3f, 6f),
            startColor = new Color(1f, 1f, 1f, Mathf.Clamp01(alpha * _air.ParticleOpacity)),
        }, 1);
        emitted++;
      }
      return budget >= 1f ? budget - Mathf.FloorToInt(budget) : budget;
    }

    private float EmitLeaves(float budget, int cap) {
      var tries = Mathf.Min(Mathf.FloorToInt(budget) * 4, 30);
      var emitted = 0;
      var top = _air.MaxVisibleLevel + 1f;
      for (var i = 0; i < tries && emitted < Mathf.FloorToInt(budget) && _leaves.particleCount < cap; i++) {
        var p = _air.RandomViewPoint();
        var ground = _air.GroundLevel((int) p.x, (int) p.y);
        if (ground < 0) {
          continue;
        }
        var z = ground + 0.1f + Random.value * 1.2f;
        if (z >= top) {
          continue;
        }
        var grid = new Vector3(p.x, p.y, z);
        if (!_air.TryAir(grid, out var velocity, out var strength) || strength < LeafMinStrength) {
          continue;
        }
        var color = LeafColors[Random.Range(0, LeafColors.Length)];
        color.a = Mathf.Clamp01(_air.ParticleOpacity);
        _leaves.Emit(new ParticleSystem.EmitParams {
            position = new Vector3(grid.x, grid.z, grid.y), velocity = velocity + Vector3.up * Random.Range(0f, 0.8f),
            applyShapeToPosition = false, startSize = Random.Range(0.25f, 0.4f),
            startLifetime = Random.Range(4f, 8f), startColor = color, rotation = Random.Range(0f, 360f),
            angularVelocity = Random.Range(-240f, 240f),
        }, 1);
        emitted++;
      }
      return budget >= 1f ? budget - Mathf.FloorToInt(budget) : budget;
    }

    /// <summary>Turns live particles toward the air where they are now; kills ones inside solid cells.</summary>
    private void Steer(ParticleSystem system, float fall) {
      var count = system.particleCount;
      if (count == 0) {
        return;
      }
      if (_buffer.Length < count) {
        _buffer = new ParticleSystem.Particle[Mathf.NextPowerOfTwo(count)];
      }
      count = system.GetParticles(_buffer, count);
      var top = _air.MaxVisibleLevel + 1f;
      for (var i = 0; i < count; i++) {
        var p = _buffer[i].position;
        var grid = new Vector3(p.x, p.z, p.y);
        if (p.y >= top || !_air.IsOpen(grid) || !_air.TryAir(grid, out var velocity, out _)) {
          _buffer[i].remainingLifetime = 0f;
          continue;
        }
        _buffer[i].velocity = Vector3.Lerp(_buffer[i].velocity, velocity + Vector3.down * fall, 0.6f);
      }
      system.SetParticles(_buffer, count);
    }


    public void Dispose() {
      Object.Destroy(_dot);
      Object.Destroy(_leafTexture);
    }

  }
}
