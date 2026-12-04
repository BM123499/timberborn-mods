using System;
using UnityEngine;
using Object = UnityEngine.Object;
using Random = UnityEngine.Random;

namespace BeaverBreeze.Visuals {
  /// <summary>
  /// Slow puffs of smoke where there is smog: few and pale below the harmful level, many, bigger and darker
  /// above it (Density), grey-brown, drifting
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

    /// <summary>Removes every puff (the smog toggle); Update spawns them again.</summary>
    public void Hide() {
      if (_puffs != null) {
        _puffs.Clear();
      }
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
        var t = Density(c, _air.Smog.HarmfulLevel);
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

    private const float Faintest = 0.005f;   // thinner smog is not drawn
    private const float FaintTop = 0.22f;    // density just below the harmful level: a light veil
    private const float HarmfulDensity = 0.5f;
    private const float RampStart = 0.75f;   // the step up to HarmfulDensity starts at this share of the level

    /// <summary>
    /// Concentration to 0..1 for the haze and puffs, around the harmful level h (smog harms beavers and soil
    /// from h): a faint log ramp from 0.005 to 0.75 h (up to 0.22), a quick rise to 0.5 at h so the harmful
    /// area stands out, then a log ramp to 1 at full smog.
    /// </summary>
    public static float Density(float concentration, float harmful) {
      if (concentration <= Faintest) {
        return 0f;
      }
      var h = Mathf.Max(harmful, Faintest * 2f);
      if (concentration >= h) {
        return h >= 1f ? 1f
            : Mathf.Clamp01(HarmfulDensity + (1f - HarmfulDensity) * Mathf.Log(concentration / h) / Mathf.Log(1f / h));
      }
      var rampStart = Mathf.Max(RampStart * h, Faintest * 1.5f);
      if (concentration >= rampStart) {
        return FaintTop + (HarmfulDensity - FaintTop) * (concentration - rampStart) / (h - rampStart);
      }
      return FaintTop * Mathf.Log(concentration / Faintest) / Mathf.Log(rampStart / Faintest);
    }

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
