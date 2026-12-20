using System.Collections.Generic;
using BeaverCurrents.Core;
using BeaverCurrents.Settings;
using BeaverCurrents.Water;
using Timberborn.CameraSystem;
using Timberborn.Coordinates;
using Timberborn.LevelVisibilitySystem;
using Timberborn.MapIndexSystem;
using Timberborn.SingletonSystem;
using Timberborn.WaterSystem;
using UnityEngine;
using Random = System.Random; // not UnityEngine's: the game's random numbers come from it

namespace BeaverCurrents.Effects {
  /// <summary>
  /// Spray and mist at the foot of every waterfall (visual only). Every <see cref="ScanInterval"/> the water columns
  /// are searched for falls: water flowing off a ledge or over a dam or floodgate into water at least
  /// <see cref="WaterfallSpray.MinDrop"/> lower (<see cref="WaterfallSpray.Drop"/>). Each frame the falls in view
  /// emit droplets and mist along their edge, more the more water and the higher the drop
  /// (<see cref="WaterfallSpray"/>). Paused, the particles stand still with the rest of the game.
  /// </summary>
  public class WaterfallEffects : ILoadableSingleton, IUpdatableSingleton, IUnloadableSingleton {

    private const float ScanInterval = 0.5f;
    private const int MaxSpray = 6000, MaxMist = 1000;

    /// <summary>Mean lifetimes (s), for the particle budget.</summary>
    private const float SprayLife = 0.5f, MistLife = 1.7f;

    private const float SprayGravity = 0.8f;

    /// <summary>
    /// How far out from the edge (tiles) the game's falling water meets the pool: its surface mesh bends down over
    /// the lower tile, and spray nearer the edge is hidden behind it. Lined up in game.
    /// </summary>
    private const float SheetReach = 0.7f;

    private static readonly Color CleanSpray = new(0.92f, 0.97f, 1f), BadSpray = new(0.55f, 0.22f, 0.16f);

    private struct Fall {
      /// <summary>Where the sheet lands, at the pool's surface, and the unit directions out of it and along it.</summary>
      public Vector3 Foot, Out, Along;
      public float Strength, Drop, Contamination;
      public int Level;
    }

    private readonly IThreadSafeWaterMap _waterMap;
    private readonly MapIndexService _mapIndexService;
    private readonly ILevelVisibilityService _levelVisibilityService;
    private readonly CameraService _cameraService;
    private readonly CurrentsSettings _settings;

    private readonly List<Fall> _falls = new();
    private readonly List<int> _visible = new();
    private readonly Plane[] _frustum = new Plane[6];
    private readonly Random _random = new();

    private Material _material;
    private ParticleSystem _spray, _mist;
    private Camera _camera;
    private float _sinceScan = ScanInterval;
    private bool _failed, _active;

    public WaterfallEffects(IThreadSafeWaterMap waterMap, MapIndexService mapIndexService,
                            ILevelVisibilityService levelVisibilityService, CameraService cameraService,
                            CurrentsSettings settings) {
      _waterMap = waterMap;
      _mapIndexService = mapIndexService;
      _levelVisibilityService = levelVisibilityService;
      _cameraService = cameraService;
      _settings = settings;
    }

    public void Load() {
      _sinceScan = ScanInterval;
    }

    public void UpdateSingleton() {
      if (!_settings.WaterfallSprayOn) {
        // Clear particles once when disabled, avoiding native particle queries on every hidden frame.
        if (_active) {
          Clear();
          _active = false;
        }
        return;
      }
      if (!EnsureObjects()) {
        return;
      }
      _active = true;
      var dt = Mathf.Min(Time.deltaTime, 0.25f);
      if (dt <= 0f) {
        return;
      }
      _sinceScan += Time.unscaledDeltaTime;
      if (_sinceScan >= ScanInterval) {
        _sinceScan = 0f;
        Scan();
      }
      Emit(dt);
    }

    public void Unload() {
      if (_spray != null) {
        Object.Destroy(_spray.gameObject);
      }
      if (_mist != null) {
        Object.Destroy(_mist.gameObject);
      }
      if (_material != null) {
        Object.Destroy(_material.mainTexture);
        Object.Destroy(_material);
      }
    }

    private void Clear() {
      if (_spray != null && _spray.particleCount > 0) {
        _spray.Clear();
      }
      if (_mist != null && _mist.particleCount > 0) {
        _mist.Clear();
      }
      _falls.Clear();
      _sinceScan = ScanInterval;
    }

    private bool EnsureObjects() {
      if (_spray != null) {
        return true;
      }
      if (_failed) {
        return false;
      }
      _camera = _cameraService.Transform.GetComponent<Camera>();
      _material = SprayParticles.CreateMaterial();
      if (_material == null || _camera == null) {
        _failed = true;
        Debug.LogWarning("[BeaverCurrents] Waterfall spray off: no particle shader or camera found");
        return false;
      }
      _spray = SprayParticles.Create("BeaverCurrentsSpray", _material, MaxSpray, SprayGravity, 1f, 0.6f, 0.08f, true);
      _mist = SprayParticles.Create("BeaverCurrentsMist", _material, MaxMist, -0.01f, 0.6f, 1.6f, 0.25f);
      Debug.Log("[BeaverCurrents] Waterfall spray shader: " + _material.shader.name);
      return true;
    }

    // ---- Finding the falls -------------------------------------------------------------------------------------

    private void Scan() {
      _falls.Clear();
      var size = _mapIndexService.TerrainSize;
      var verticalStride = _mapIndexService.VerticalStride;
      var stride = _mapIndexService.Stride;
      var columns = _waterMap.WaterColumns;
      var counts = _waterMap.ColumnCounts;
      var flows = _waterMap.FlowDirections;
      for (var y = 0; y < size.y; y++) {
        // A row's tiles are consecutive 2D indices.
        var index2D = _mapIndexService.CellToIndex(new Vector2Int(0, y)) - 1;
        for (var x = 0; x < size.x; x++) {
          index2D++;
          int count = counts[index2D];
          for (var slot = 0; slot < count; slot++) {
            var index3D = index2D + slot * verticalStride;
            ref readonly var column = ref columns[index3D];
            if (column.WaterDepth < Overlay.WaterFlowOverlay.MinDepth || column.Overflow > 0f) {
              continue;
            }
            var flow = flows[index3D];
            if (flow.x >= WaterfallSpray.MinFlow && x + 1 < size.x) {
              AddFall(x, y, 1, 0, flow.x, column, index2D, index2D + 1);
            } else if (flow.x <= -WaterfallSpray.MinFlow && x > 0) {
              AddFall(x, y, -1, 0, -flow.x, column, index2D, index2D - 1);
            }
            if (flow.y >= WaterfallSpray.MinFlow && y + 1 < size.y) {
              AddFall(x, y, 0, 1, flow.y, column, index2D, index2D + stride);
            } else if (flow.y <= -WaterfallSpray.MinFlow && y > 0) {
              AddFall(x, y, 0, -1, -flow.y, column, index2D, index2D - stride);
            }
          }
        }
      }
    }

    /// <summary>A fall from a column over its edge towards (dx, dy), if the water it pours into is low enough.</summary>
    private void AddFall(int x, int y, int dx, int dy, float flow, in ReadOnlyWaterColumn from, int origin,
                         int neighbour) {
      var surface = from.Floor + from.WaterDepth;
      var columns = _waterMap.WaterColumns;
      var verticalStride = _mapIndexService.VerticalStride;
      int count = _waterMap.ColumnCounts[neighbour];
      // The highest open space beside the water that reaches down from below its surface.
      var found = false;
      var floor = 0;
      var depth = 0f;
      var contamination = 0f;
      for (var slot = 0; slot < count; slot++) {
        ref readonly var c = ref columns[neighbour + slot * verticalStride];
        if (c.Floor < surface && c.Ceiling > from.Floor) {
          found = true;
          floor = c.Floor;
          depth = c.WaterDepth;
          contamination = c.Contamination;
        }
      }
      if (!found) {
        return;
      }
      var pool = floor + Mathf.Max(0f, depth);
      var top = Mathf.CeilToInt(surface);
      var gated = WaterMomentumState.HeightLimited(origin, from.Floor, top)
                  || WaterMomentumState.HeightLimited(neighbour, from.Floor, top);
      var drop = WaterfallSpray.Drop(from.Floor, surface, floor, pool, gated);
      var strength = WaterfallSpray.Strength(flow, drop);
      if (strength <= 0f) {
        return;
      }
      var edge = new Vector3(x + 0.5f + 0.5f * dx, y + 0.5f + 0.5f * dy, pool);
      var outward = CoordinateSystem.GridToWorld(new Vector3(dx, dy, 0f));
      _falls.Add(new Fall {
          Foot = CoordinateSystem.GridToWorld(edge) + outward * SheetReach,
          Out = outward,
          Along = CoordinateSystem.GridToWorld(new Vector3(-dy, dx, 0f)),
          Strength = strength,
          Drop = drop,
          Contamination = Mathf.Max(from.Contamination, contamination),
          Level = floor,
      });
    }

    // ---- Emission ----------------------------------------------------------------------------------------------

    private void Emit(float dt) {
      var maxLevel = _levelVisibilityService.MaxVisibleLevel;
      GeometryUtility.CalculateFrustumPlanes(_camera, _frustum);
      _visible.Clear();
      var amount = _settings.WaterfallSprayAmount;
      float sprayAlive = 0f, mistAlive = 0f;
      for (var i = 0; i < _falls.Count; i++) {
        var fall = _falls[i];
        if (fall.Level > maxLevel || !InView(fall.Foot)) {
          continue;
        }
        _visible.Add(i);
        sprayAlive += amount * WaterfallSpray.SprayRate(fall.Strength) * SprayLife;
        mistAlive += amount * WaterfallSpray.MistRate(fall.Strength, fall.Drop) * MistLife;
      }
      var sprayShare = amount * WaterfallSpray.BudgetShare(sprayAlive, MaxSpray) * dt;
      var mistShare = amount * WaterfallSpray.BudgetShare(mistAlive, MaxMist) * dt;
      var light = Daylight();
      foreach (var i in _visible) {
        var fall = _falls[i];
        var color = Color.Lerp(CleanSpray, BadSpray, fall.Contamination);
        color.r *= light.r;
        color.g *= light.g;
        color.b *= light.b;
        for (var n = Count(sprayShare * WaterfallSpray.SprayRate(fall.Strength)); n > 0; n--) {
          EmitDroplet(in fall, color);
        }
        for (var n = Count(mistShare * WaterfallSpray.MistRate(fall.Strength, fall.Drop)); n > 0; n--) {
          EmitMist(in fall, color);
        }
      }
    }

    private void EmitDroplet(in Fall fall, Color color) {
      var up = Mathf.Sqrt(Mathf.Min(fall.Drop, 3f)) * Range(1f, 2.4f);
      // Gone by the time it is back at the surface: it would go on falling through the pool.
      var airTime = 2f * up / (9.81f * SprayGravity);
      color.a = Range(0.35f, 0.75f);
      _spray.Emit(new ParticleSystem.EmitParams {
          position = fall.Foot + fall.Along * Range(-0.5f, 0.5f) + fall.Out * Range(-0.1f, 0.2f) + Vector3.up * 0.05f,
          velocity = fall.Out * Range(0.1f, 1.1f) + fall.Along * Range(-0.4f, 0.4f)
                     + Vector3.up * up,
          startSize = Range(0.025f, 0.07f),
          startLifetime = Mathf.Min(airTime, SprayLife * Range(0.6f, 1.6f)),
          startColor = color,
      }, 1);
    }

    private void EmitMist(in Fall fall, Color color) {
      color.a = Range(0.12f, 0.28f);
      var size = (0.35f + 0.15f * fall.Strength) * Mathf.Lerp(0.6f, 1f, fall.Drop);
      _mist.Emit(new ParticleSystem.EmitParams {
          position = fall.Foot + fall.Along * Range(-0.45f, 0.45f) + fall.Out * Range(-0.05f, 0.35f)
                     + Vector3.up * Range(0f, 0.25f),
          velocity = fall.Out * Range(0.1f, 0.5f) + fall.Along * Range(-0.15f, 0.15f) + Vector3.up * Range(0.1f, 0.5f),
          startSize = size * Range(0.8f, 1.4f),
          startLifetime = MistLife * Range(0.7f, 1.3f),
          rotation = Range(0f, 360f),
          startColor = color,
      }, 1);
    }

    private bool InView(Vector3 point) {
      for (var i = 0; i < _frustum.Length; i++) {
        if (_frustum[i].GetDistanceToPoint(point) < -1.5f) {
          return false;
        }
      }
      return true;
    }

    /// <summary>The particles are unlit: dimmed by the sky's ambient light so they don't glow at night.</summary>
    private static Color Daylight() {
      var sky = RenderSettings.ambientSkyColor;
      var side = RenderSettings.ambientEquatorColor;
      var light = Color.Lerp(sky, side, 0.5f);
      var brightness = Mathf.Clamp(light.maxColorComponent * 1.2f, 0.35f, 1f);
      var tint = light.maxColorComponent > 0.01f ? light / light.maxColorComponent : Color.white;
      return Color.Lerp(Color.white, tint, 0.4f) * brightness;
    }

    /// <summary>A whole number of particles that averages to <paramref name="expected"/>.</summary>
    private int Count(float expected) => (int) (expected + (float) _random.NextDouble());

    private float Range(float min, float max) => min + (max - min) * (float) _random.NextDouble();
  }
}
