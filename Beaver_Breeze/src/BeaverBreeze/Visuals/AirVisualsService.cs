using BeaverBreeze.Core;
using BeaverBreeze.Diagnostics;
using BeaverBreeze.Overlay;
using BeaverBreeze.Patches;
using BeaverBreeze.Settings;
using BeaverBreeze.Wind;
using Timberborn.LevelVisibilitySystem;
using Timberborn.SingletonSystem;
using Timberborn.TerrainSystem;
using Timberborn.WindSystem;
using UnityEngine;

namespace BeaverBreeze.Visuals {
  /// <summary>
  /// The air in the world: smog haze and puffs, wind streaks, leaves and dust, and vanilla building smoke
  /// bent by the local wind (SmokePlumePatch). Everything follows the live air (pattern x the weather's wind)
  /// and is only spawned in the part of the map the camera sees. Setting "Air visuals": 0 off, 1 low, 2 high.
  /// Hidden while the wind overlay is shown.
  /// </summary>
  public class AirVisualsService : ILoadableSingleton, IUpdatableSingleton, IUnloadableSingleton {

    /// <summary>Visual drift speed (tiles / s) of air at game wind strength 1.</summary>
    public const float TilesPerSecondAtFullStrength = 6f;

    private const float PlumeRefreshSeconds = 2f;

    private readonly BeaverBreezeSettings _settings;
    private readonly AirFlowService _airFlowService;
    private readonly WindFieldService _windFieldService;
    private readonly WindGridService _windGridService;
    private readonly WindService _windService;
    private readonly SmogService _smogService;
    private readonly WindOverlay _windOverlay;
    private readonly ILevelVisibilityService _levelVisibilityService;
    private readonly ITerrainService _terrainService;

    private GameObject _root;
    private WindParticles _wind;
    private SmogPuffs _puffs;
    private SmogHaze _haze;
    private float _plumeTimer;

    public AirVisualsService(BeaverBreezeSettings settings, AirFlowService airFlowService,
                             WindFieldService windFieldService, WindGridService windGridService,
                             WindService windService, SmogService smogService, WindOverlay windOverlay,
                             ILevelVisibilityService levelVisibilityService, ITerrainService terrainService) {
      _settings = settings;
      _airFlowService = airFlowService;
      _windFieldService = windFieldService;
      _windGridService = windGridService;
      _windService = windService;
      _smogService = smogService;
      _windOverlay = windOverlay;
      _levelVisibilityService = levelVisibilityService;
      _terrainService = terrainService;
    }

    /// <summary>0 off, 1 low, 2 high.</summary>
    public int Quality => _settings.AirVisualsLevel;

    /// <summary>Smog haze and puffs hidden by the top-right toggle (SmogToggleButton); not saved.</summary>
    public bool SmogHidden { get; set; }

    /// <summary>Side of the area around the screen centre where particles spawn (tiles).</summary>
    private float ViewSpan => _settings.AirParticleViewSpan.Value;

    /// <summary>Particle cap multiplier from the "amount of particles" setting (0.1 .. 2).</summary>
    public float ParticleAmount => _settings.AirParticlePercent.Value / 100f;

    /// <summary>Particle alpha multiplier from the "particle opacity" setting (0.1 .. 1.5).</summary>
    public float ParticleOpacity => _settings.AirParticleOpacityPercent.Value / 100f;

    /// <summary>A quality cap scaled by the amount setting.</summary>
    public int Cap(int high, int low) => Mathf.RoundToInt((Quality >= 2 ? high : low) * ParticleAmount);

    public WindGrid Grid { get; private set; }

    /// <summary>Highest visible level (the game's layer cut).</summary>
    public int MaxVisibleLevel => _levelVisibilityService.MaxVisibleLevel;

    /// <summary>The part of the map the camera sees (tiles, x / y), refreshed every frame.</summary>
    public Rect View { get; private set; }

    public SmogService Smog => _smogService;

    public void Load() {
      _root = new GameObject("BeaverBreezeAirVisuals");
    }

    public void Unload() {
      SmokePlumePatch.Reset();
      _wind?.Dispose();
      _puffs?.Dispose();
      _haze?.Dispose();
      if (_root != null) {
        Object.Destroy(_root);
      }
    }

    public void UpdateSingleton() {
      using var perf = BreezePerf.AirVisuals.Measure();
      var quality = Quality;
      SmokePlumePatch.Enabled = quality >= 2;
      _plumeTimer -= Time.unscaledDeltaTime;
      if (_plumeTimer <= 0f) {
        _plumeTimer = PlumeRefreshSeconds;
        SmokePlumePatch.RefreshAll();
      }
      Grid = _windGridService.Grid;
      var show = quality > 0 && Grid != null && !_windOverlay.Visible && TryUpdateView();
      _root.SetActive(show);
      if (!show) {
        return;
      }
      _wind ??= new WindParticles(this, _root.transform);
      _puffs ??= new SmogPuffs(this, _root.transform);
      _haze ??= new SmogHaze(this, _root.transform);
      _wind.Update(_settings.WindStreaks.Value, _settings.WindLeaves.Value);
      if (SmogHidden) {
        _puffs.Hide();
        _haze.Hide();
        return;
      }
      _puffs.Update();
      if (_settings.SmogHaze.Value) {
        _haze.Strength = _settings.SmogHazeStrengthPercent.Value / 100f;
        _haze.Update();
      } else {
        _haze.Hide();
      }
    }


    /// <summary>
    /// Local air at a grid-space point (x, y horizontal, z up): world velocity (tiles / s, Unity axes) and
    /// the local game wind strength. False inside solid cells or before any wind field exists.
    /// </summary>
    public bool TryAir(Vector3 gridPoint, out Vector3 worldVelocity, out float strength) {
      if (!_airFlowService.TrySampleWind(gridPoint, out var v)) {
        worldVelocity = Vector3.zero;
        strength = 0f;
        return false;
      }
      v *= WindUnits.AverageStrength;  // game strength units
      strength = v.magnitude;
      worldVelocity = new Vector3(v.x, v.z, v.y) * TilesPerSecondAtFullStrength;
      return true;
    }

    /// <summary>The weather's wind as a world-space drift (tiles / s), for the haze's noise.</summary>
    public Vector2 WeatherDrift() {
      var angle = _windFieldService.CurrentFlowAngle();
      var speed = _windService.WindStrength * TilesPerSecondAtFullStrength;
      return new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * speed;
    }

    /// <summary>Lowest open level (world level) of a tile column, or -1 if the column is solid.</summary>
    public int GroundLevel(int x, int y) {
      var g = Grid;
      int cx = g.CellX(x), cy = g.CellY(y);
      for (var cz = 0; cz < g.Nz; cz++) {
        if (!g.IsSolid(cx, cy, cz)) {
          return g.BaseZ + cz * g.LayerHeight;
        }
      }
      return -1;
    }

    /// <summary>True if the grid point (x, y horizontal, z up) is in an open cell.</summary>
    public bool IsOpen(Vector3 gridPoint) {
      var g = Grid;
      if (gridPoint.x < 0f || gridPoint.y < 0f || gridPoint.x >= g.MapX || gridPoint.y >= g.MapY) {
        return false;
      }
      return !g.IsSolid(g.CellX((int) gridPoint.x), g.CellY((int) gridPoint.y), g.CellZ(Mathf.FloorToInt(gridPoint.z)));
    }

    /// <summary>
    /// A random grid point in the camera's view, minAbove to minAbove + range levels over the ground; false over a
    /// solid column or above the layer cut.
    /// </summary>
    public bool TryRandomSpawn(float minAbove, float range, out Vector3 gridPoint) {
      var v = View;
      var p = new Vector2(Random.Range(v.xMin, v.xMax), Random.Range(v.yMin, v.yMax));
      var ground = GroundLevel((int) p.x, (int) p.y);
      var z = ground + minAbove + (ground < 0 ? 0f : Random.value * range);
      gridPoint = new Vector3(p.x, p.y, z);
      return ground >= 0 && z < MaxVisibleLevel + 1f;
    }

    /// <summary>Ground rectangle (tiles) under the camera: the screen corners cast onto mid-terrain height.</summary>
    private bool TryUpdateView() {
      var camera = Camera.main;
      if (camera == null) {
        return false;
      }
      var plane = (_terrainService.MinTerrainHeight + _terrainService.MaxTerrainHeight) * 0.5f;
      float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
      // The four screen corners (a 10% margin outside the screen) and the centre, each cast onto the plane; a ray
      // that misses it (looking at the horizon) reaches ViewSpan tiles out instead.
      for (var i = 0; i < 5; i++) {
        var viewport = i == 4 ? new Vector3(0.5f, 0.5f) : new Vector3(i % 2 == 0 ? -0.1f : 1.1f, i < 2 ? -0.1f : 1.1f);
        var ray = camera.ViewportPointToRay(viewport);
        Vector3 hit;
        if (ray.direction.y < -0.05f) {
          hit = ray.origin + ray.direction * ((plane - ray.origin.y) / ray.direction.y);
        } else {
          var flat = new Vector3(ray.direction.x, 0f, ray.direction.z).normalized;
          hit = ray.origin + flat * ViewSpan;
        }
        minX = Mathf.Min(minX, hit.x);
        maxX = Mathf.Max(maxX, hit.x);
        minY = Mathf.Min(minY, hit.z);
        maxY = Mathf.Max(maxY, hit.z);
      }
      // Keep it around the screen centre and on the map.
      var centre = camera.ViewportPointToRay(new Vector3(0.5f, 0.5f));
      var c = centre.direction.y < -0.05f
          ? centre.origin + centre.direction * ((plane - centre.origin.y) / centre.direction.y)
          : centre.origin;
      var half = ViewSpan * 0.5f;
      minX = Mathf.Max(Mathf.Max(minX, c.x - half), 0f);
      minY = Mathf.Max(Mathf.Max(minY, c.z - half), 0f);
      maxX = Mathf.Min(Mathf.Min(maxX, c.x + half), Grid.MapX - 0.01f);
      maxY = Mathf.Min(Mathf.Min(maxY, c.z + half), Grid.MapY - 0.01f);
      if (maxX <= minX || maxY <= minY) {
        return false;
      }
      View = Rect.MinMaxRect(minX, minY, maxX, maxY);
      return true;
    }

  }
}
