using System;
using UnityEngine;
using Object = UnityEngine.Object;
using Random = UnityEngine.Random;

namespace BeaverBreeze.Visuals {
  /// <summary>
  /// Slow puffs of smoke where the smog is thick: grey-brown, bigger and darker in denser smog, drifting
  /// with the local air (standing still in calm air), steered every SteerInterval like the wind particles.
  /// </summary>
  internal sealed class SmogPuffs : IDisposable {

    private const float SteerInterval = 0.5f;
    private const float MinConcentration = 0.01f;
    private const float PuffDrift = 0.7f;     // puffs move a bit slower than the air (they are big and soft)
    private const int ColumnLevels = 4;       // puffs from the ground up to this many levels above

    private static readonly Color Thin = new(0.80f, 0.78f, 0.72f);
    private static readonly Color Dense = new(0.42f, 0.38f, 0.32f);

    private readonly AirVisualsService _air;
    private readonly ParticleSystem _puffs;
    private readonly Texture2D _texture;
    private ParticleSystem.Particle[] _buffer = new ParticleSystem.Particle[128];
    private float _budget;
    private float _steerTimer;

    public SmogPuffs(AirVisualsService air, Transform parent) {
      _air = air;
      _texture = AirParticles.Puff();
      _puffs = AirParticles.Create("BeaverBreezeSmogPuffs", parent, _texture, 500, false, new Vector2(0.7f, 1.4f),
                                   0.3f, 0.4f);
    }

    public void Update() {
      if (_puffs == null) {
        return;
      }
      var smog = _air.Smog.Simulation;
      var dt = Time.deltaTime;
      if (smog == null) {
        _puffs.Clear();
        return;
      }
      if (dt <= 0f) {
        return;
      }
      var cap = _air.Cap(125, 38);
      _budget += cap / 12f * dt;
      var want = Mathf.FloorToInt(_budget);
      _budget -= want;
      var tries = Mathf.Min(want * 4, 60);
      var top = _air.MaxVisibleLevel + 1f;
      for (var i = 0; i < tries && want > 0 && _puffs.particleCount < cap; i++) {
        var p = _air.RandomViewPoint();
        var ground = _air.GroundLevel((int) p.x, (int) p.y);
        if (ground < 0) {
          continue;
        }
        var z = ground + 0.4f + Random.value * ColumnLevels;
        if (z >= top) {
          continue;
        }
        var c = smog.Sample(p.x, p.y, z);
        if (c < MinConcentration) {
          continue;
        }
        var t = Density(c);
        if (Random.value > t * 1.3f) {
          continue;
        }
        var grid = new Vector3(p.x, p.y, z);
        _air.TryAir(grid, out var velocity, out _);
        var color = Color.Lerp(Thin, Dense, t);
        color.a = Mathf.Clamp01(Mathf.Lerp(0.35f, 0.7f, t) * _air.ParticleOpacity);
        _puffs.Emit(new ParticleSystem.EmitParams {
            position = new Vector3(grid.x, grid.z, grid.y),
            velocity = velocity * PuffDrift + Random.insideUnitSphere * 0.15f, applyShapeToPosition = false,
            startSize = Random.Range(2f, 3.5f) * (0.7f + 0.6f * t), startLifetime = Random.Range(8f, 16f),
            startColor = color, rotation = Random.Range(0f, 360f), angularVelocity = Random.Range(-8f, 8f),
        }, 1);
        want--;
      }
      _steerTimer -= dt;
      if (_steerTimer <= 0f) {
        _steerTimer = SteerInterval;
        Steer(top);
      }
    }

    /// <summary>Concentration to 0..1 on the overlay's log scale (0.005 -> 0, about 0.07 -> 0.5, 1 -> 1).</summary>
    public static float Density(float concentration) =>
        concentration <= 0.005f ? 0f : Mathf.Clamp01(Mathf.Log(concentration / 0.005f) / Mathf.Log(200f));

    private void Steer(float top) {
      var count = _puffs.particleCount;
      if (count == 0) {
        return;
      }
      if (_buffer.Length < count) {
        _buffer = new ParticleSystem.Particle[Mathf.NextPowerOfTwo(count)];
      }
      count = _puffs.GetParticles(_buffer, count);
      for (var i = 0; i < count; i++) {
        var p = _buffer[i].position;
        var grid = new Vector3(p.x, p.z, p.y);
        if (p.y >= top || !_air.IsOpen(grid)) {
          _buffer[i].remainingLifetime = Mathf.Min(_buffer[i].remainingLifetime, 0.3f);
          continue;
        }
        if (_air.TryAir(grid, out var velocity, out _)) {
          _buffer[i].velocity = Vector3.Lerp(_buffer[i].velocity, velocity * PuffDrift, 0.5f);
        }
      }
      _puffs.SetParticles(_buffer, count);
    }


    public void Dispose() {
      Object.Destroy(_texture);
    }

  }
}
