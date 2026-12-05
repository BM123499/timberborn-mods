using Math = System.Math;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using BeaverBreeze.Core;
using BeaverBreeze.Core.AirFlow;
using BeaverBreeze.Diagnostics;
using BeaverBreeze.Settings;
using BeaverBreeze.Wind;
using Timberborn.LevelVisibilitySystem;
using Timberborn.Localization;
using Timberborn.QuickNotificationSystem;
using Timberborn.SingletonSystem;
using Timberborn.TerrainSystem;
using Timberborn.WindSystem;
using UnityEngine;
using UnityEngine.InputSystem;

namespace BeaverBreeze.Overlay {
  /// <summary>
  /// Air overlay: 3D arrows / puffs, or a flat map at one height level (a single quad over the whole map with
  /// one texture pixel per grid cell, blended between cells). Wind, the actual air (live air flow, else the sweep
  /// times the weather; one source for the map and the arrows, WindCells): calm = dark blue, 6 m/s (the average
  /// weather) = teal, ~10 m/s = yellow, ~20 m/s = magenta; solid cells are transparent. Arrows are adaptive
  /// (Core/AirFlow/ArrowRefinement): one per coarse block where the air is uniform, smaller ones where it turns,
  /// changes speed or changes pressure.
  /// Dev mode only (setting and keys). Alt+O toggles, Alt+G / Alt+T move the level down / up, Alt+N flat / 3D,
  /// Alt+H wind / pressure / smog, Alt+C spacing. (Not W/A/S/D/Q/E/V: the game still reads those with Alt held.)
  /// </summary>
  public class WindOverlay : IPostLoadableSingleton, IUpdatableSingleton, IUnloadableSingleton {

    private static readonly string[] ShaderCandidates = {
        "Sprites/Default", "Universal Render Pipeline/Unlit", "Unlit/Transparent", "UI/Default",
    };

    private enum OverlayView { Wind, Pressure, Smog }

    private const float Alpha = 0.6f;
    private static readonly Color Calm = new(0.05f, 0.10f, 0.45f);
    private static readonly Color Medium = new(0.00f, 0.65f, 0.65f);
    private static readonly Color Strong = new(1.00f, 0.90f, 0.10f);
    private static readonly Color Extreme = new(0.85f, 0.15f, 0.55f);

    /// <summary>Speed (average-wind units) drawn as the top colour and full arrow length: about a 100% wind.</summary>
    private const float MaxRelative = 3.4f;

    /// <summary>Arrow length / width factor: square root, so average-wind arrows stay about half length.</summary>
    private static float ArrowScale(float relative) => Mathf.Clamp(Mathf.Sqrt(Mathf.Max(0f, relative) / MaxRelative), 0.25f, 1f);

    // Pressure (relative to the open sky and map edges, average-wind units). At the average wind on BreezeLab
    // |p| is ~0.01-0.04 typically, 0.1-0.5 near terrain (p90), 1-2 at windward walls (p99), max ~3
    // (PressureScaleReport). Square-root scale so the common range shows.
    private const float PressureFullScale = 2f;
    private static readonly Color PressureNeutral = new(0.85f, 0.85f, 0.85f);
    private static readonly Color PressureHigh = new(0.90f, 0.25f, 0.15f);
    private static readonly Color PressureLow = new(0.20f, 0.45f, 0.95f);

    private static Color32 PressureColor(float pressure, float maxAlpha) {
      var t = Mathf.Sqrt(Mathf.Clamp01(Mathf.Abs(pressure) / PressureFullScale));
      if (!(t >= 0.1f)) {  // |p| < 0.02, or NaN
        return new Color32(0, 0, 0, 0);
      }
      var c = Color.Lerp(PressureNeutral, pressure > 0f ? PressureHigh : PressureLow, Mathf.Clamp01(t * 1.5f));
      c.a = Mathf.Lerp(0.3f, 1f, t) * maxAlpha;
      return c;
    }

    private readonly BeaverBreezeSettings _settings;
    private readonly WindFieldService _windFieldService;
    private readonly LocalWindService _localWindService;
    private readonly WindService _windService;
    private readonly ITerrainService _terrainService;
    private readonly QuickNotificationService _quickNotificationService;

    private GameObject _gameObject;
    private Material _material;
    private Texture2D _texture;
    private Color32[] _pixels;
    private int _level = -1;
    private int _drawnGeneration = -1;
    private int _drawnFanVersion = -1;

    /// <summary>Weather strength of the last drawing: redrawn when it changes while the sweep stands in.</summary>
    private float _drawnStrength = -1f;

    private int _drawnLevel = -1;
    private float _drawnAngle = float.NaN;
    private WindField _drawnField;
    private int _drawnAirVersion = -1;
    private float _lastRedrawTime = -10f;

    /// <summary>Live air flow changes every tick; redraw it at most this often (seconds).</summary>
    private const float LiveRedrawInterval = 1f;

    private readonly AirFlowService _airFlowService;

    public WindOverlay(BeaverBreezeSettings settings, WindFieldService windFieldService,
                       LocalWindService localWindService, WindService windService,
                       ITerrainService terrainService, QuickNotificationService quickNotificationService,
                       AirFlowService airFlowService, SmogService smogService,
                       ILevelVisibilityService levelVisibilityService, ILoc loc) {
      _levelVisibilityService = levelVisibilityService;
      _loc = loc;
      _settings = settings;
      _windFieldService = windFieldService;
      _localWindService = localWindService;
      _windService = windService;
      _terrainService = terrainService;
      _quickNotificationService = quickNotificationService;
      _airFlowService = airFlowService;
      _smogService = smogService;
    }

    private readonly SmogService _smogService;
    private readonly ILoc _loc;

    /// <summary>The game's layer cut (top-right level control): nothing above it is drawn in the 3D view.</summary>
    private readonly ILevelVisibilityService _levelVisibilityService;
    private int _drawnMaxVisibleLevel = int.MinValue;

    /// <summary>What is drawn (Alt+H cycles): wind speed, air pressure or smog.</summary>
    private OverlayView _view = OverlayView.Wind;
    private OverlayView _drawnView;
    private bool SmogView => _view == OverlayView.Smog;
    private bool PressureView => _view == OverlayView.Pressure;

    /// <summary>
    /// Pressure with the largest magnitude (signed) in the block of _spacing tiles starting at (x0, y0, z0), up
    /// to level zTop, so a thin layer against a wall face is not missed.
    /// </summary>
    private float BlockPressure(AirFlowSimulation sim, int x0, int y0, int z0, int zTop) {
      var g = sim.Grid;
      int x1 = Mathf.Min(x0 + _spacing, g.MapX) - 1, y1 = Mathf.Min(y0 + _spacing, g.MapY) - 1;
      var z1 = Mathf.Min(z0 + _spacing - 1, zTop);
      int cx0 = g.CellX(Mathf.Max(x0, 0)), cx1 = g.CellX(x1), cy0 = g.CellY(Mathf.Max(y0, 0)), cy1 = g.CellY(y1);
      int cz0 = g.CellZ(z0), cz1 = g.CellZ(z1);
      var best = 0f;
      for (var cz = cz0; cz <= cz1; cz++) {
        for (var cy = cy0; cy <= cy1; cy++) {
          for (var cx = cx0; cx <= cx1; cx++) {
            var i = g.Index(cx, cy, cz);
            if (sim.IsSolid(i)) {
              continue;
            }
            var p = sim.Pressure(cx, cy, cz);
            if (Mathf.Abs(p) > Mathf.Abs(best)) {
              best = p;
            }
          }
        }
      }
      return best;
    }
    // Smog colour ramp on a log scale (smog spans orders of magnitude: a thin factory plume is ~0.01-0.05,
    // over badwater it is ~0.5-1): pale yellow = thin, orange = medium, deep purple = dense.
    private const float SmogVisibleMin = 0.005f;
    private static readonly Color SmogThin = new(1.00f, 0.92f, 0.45f);
    private static readonly Color SmogMedium = new(0.95f, 0.45f, 0.10f);
    private static readonly Color SmogDense = new(0.50f, 0.05f, 0.40f);
    private static readonly float SmogLogRange = Mathf.Log(1f / SmogVisibleMin);

    /// <summary>Densest smog cell in the block of _spacing tiles starting at (x0, y0, z0), up to level zTop.</summary>
    private float BlockMax(SmogSimulation smog, int x0, int y0, int z0, int zTop) {
      var g = smog.Grid;
      int x1 = Mathf.Min(x0 + _spacing, g.MapX) - 1, y1 = Mathf.Min(y0 + _spacing, g.MapY) - 1;
      var z1 = Mathf.Min(z0 + _spacing - 1, zTop);
      int cx0 = g.CellX(Mathf.Max(x0, 0)), cx1 = g.CellX(x1), cy0 = g.CellY(Mathf.Max(y0, 0)), cy1 = g.CellY(y1);
      int cz0 = g.CellZ(z0), cz1 = g.CellZ(z1);
      var max = 0f;
      for (var cz = cz0; cz <= cz1; cz++) {
        for (var cy = cy0; cy <= cy1; cy++) {
          for (var cx = cx0; cx <= cx1; cx++) {
            var c = smog.Concentration(cx, cy, cz);
            if (c > max) {
              max = c;
            }
          }
        }
      }
      return max;
    }

    private static Color32 SmogColor(float concentration, float maxAlpha) {
      if (concentration < SmogVisibleMin) {
        return new Color32(0, 0, 0, 0);
      }
      var t = Mathf.Clamp01(Mathf.Log(concentration / SmogVisibleMin) / SmogLogRange);  // 0.005 -> 0, 0.07 -> 0.5, 1 -> 1
      var c = t < 0.5f ? Color.Lerp(SmogThin, SmogMedium, t * 2f) : Color.Lerp(SmogMedium, SmogDense, (t - 0.5f) * 2f);
      c.a = Mathf.Lerp(0.35f, 1f, t) * maxAlpha;
      return c;
    }

    /// <summary>Shown: the debug setting is on and the game is in dev mode.</summary>
    public bool Visible => _settings.Debug(_settings.ShowOverlay);

    public int Level => _level;

    public void PostLoad() {
      _settings.ShowOverlay.ValueChanged += OnShowOverlayChanged;
    }

    public void Unload() {
      _settings.ShowOverlay.ValueChanged -= OnShowOverlayChanged;
      if (_gameObject != null) {
        Object.Destroy(_gameObject);
      }
      if (_texture != null) {
        Object.Destroy(_texture);
      }
      if (_material != null) {
        Object.Destroy(_material);
      }
      if (_arrowMaterial != null) {
        Object.Destroy(_arrowMaterial);
      }
      if (_arrowMesh != null) {
        Object.Destroy(_arrowMesh);
      }
    }

    public void Toggle() => _settings.ShowOverlay.SetValue(!Visible);

    public void MoveLevel(int delta) {
      if (_view3D) {
        if (_topLevel < 0) {
          _topLevel = _skyZ;
        }
        _topLevel = Mathf.Clamp(_topLevel + delta, 0, Mathf.Max(_skyZ, 0));
        if (!Visible) {
          _settings.ShowOverlay.SetValue(true);
        }
        Notify();
        return;
      }
      if (_level < 0) {
        _level = DefaultLevel();
      }
      var maxZ = _terrainService.Size.z - 1;
      _level = Mathf.Clamp(_level + delta, 0, maxZ);
      if (!Visible) {
        _settings.ShowOverlay.SetValue(true);
      }
      Notify();
    }

    public void UpdateSingleton() {
      HandleKeys();
      PollArrows();
      // The pressure also decides where the wind arrows get denser (ArrowRefinement).
      _airFlowService.WantPressure = Visible;
      if (!Visible) {
        if (_gameObject != null && _gameObject.activeSelf) {
          _gameObject.SetActive(false);
        }
        return;
      }
      var field = _windFieldService.Current;
      if (field == null) {
        return;
      }
      if (_level < 0) {
        _level = DefaultLevel();
      }
      EnsureObjects(field);
      if (_gameObject == null) {
        return;
      }
      if (!_gameObject.activeSelf) {
        _gameObject.SetActive(true);
      }
      _skyZ = field.SkyZ;
      var angle = _windFieldService.CurrentFlowAngle();
      var interval = _view3D ? Live3DRedrawInterval : LiveRedrawInterval;
      var liveChanged = _airFlowService.IsReady && _airFlowService.Version != _drawnAirVersion
                        && Time.unscaledTime - _lastRedrawTime >= interval;
      if (field != _drawnField || _windFieldService.Generation != _drawnGeneration || _level != _drawnLevel
          || (!_airFlowService.IsReady
              && !(Mathf.Abs(Mathf.DeltaAngle(angle * Mathf.Rad2Deg, _drawnAngle * Mathf.Rad2Deg)) < 0.5f))
          || liveChanged || _view3D != _drawnView3D || _topLevel != _drawnTopLevel || _spacing != _drawnSpacing
          || _view != _drawnView || FanVersion() != _drawnFanVersion
          || (!_airFlowService.IsReady && Mathf.Abs(_windService.WindStrength - _drawnStrength) > 0.005f)
          || (_view3D && _levelVisibilityService.MaxVisibleLevel != _drawnMaxVisibleLevel)) {
        using var perf = BreezePerf.OverlayRedraw.Measure();
        if (_view3D) {
          Redraw3D(field, angle);
        } else {
          Redraw(field, angle);
        }
      }
    }

    // ---- 3D arrow view (experimental) -------------------------------------------------------------------

    /// <summary>
    /// Alt+C (2 / 4 / 8 tiles). 3D puffs: one per block of _spacing tiles in x, y and z. Arrows (both views): from
    /// 2 x _spacing where the air is uniform down to _spacing / 2.
    /// </summary>
    private bool _view3D = true;
    private int _spacing = 4;
    private int _topLevel = -1;
    private int _skyZ;
    private bool _drawnView3D;
    private int _drawnTopLevel = -2;
    private int _drawnSpacing = -1;
    private const float Live3DRedrawInterval = 2f;

    private void Redraw3D(WindField field, float angle) {
      if (_topLevel < 0) {
        _topLevel = field.SkyZ;
      }
      // Hide the coloured slice; arrows live in world space.
      _gameObject.GetComponent<MeshRenderer>().enabled = false;
      _gameObject.transform.position = Vector3.zero;
      EnsureArrowObject();
      if (_arrowObject != null) {
        var changed = _drawnView3D != _view3D || _drawnSpacing != _spacing || _drawnTopLevel != _topLevel
                      || _drawnView != _view;
        if (_view == OverlayView.Wind) {
          _logArrows |= changed;
          RequestWindArrows3D(field, angle);
        } else {
          var watch = System.Diagnostics.Stopwatch.StartNew();
          var count = BuildPuffs3D(field);
          if (changed) {
            Debug.Log($"[BeaverBreeze] 3D {(SmogView ? "smog" : "pressure")} puffs: {count} items, "
                      + $"{_arrowVertices.Count} vertices, built in {watch.Elapsed.TotalMilliseconds:F0} ms");
          }
        }
      }
      _drawnField = field;
      _drawnAirVersion = _airFlowService.Version;
      _lastRedrawTime = Time.unscaledTime;
      _drawnGeneration = _windFieldService.Generation;
      _drawnFanVersion = FanVersion();
      _drawnStrength = _windService.WindStrength;
      _drawnLevel = _level;
      _drawnAngle = angle;
      _drawnView3D = true;
      _drawnView = _view;
      _drawnTopLevel = _topLevel;
      _drawnSpacing = _spacing;
    }

    /// <summary>The smog or pressure puffs, built at once (the wind arrows come from the arrow job).</summary>
    private int BuildPuffs3D(WindField field) {
      _arrowVertices.Clear();
      _arrowColors.Clear();
      _arrowTriangles.Clear();
      var count = AddPuffs3D(field.Grid, Top3D(field));
      SetArrowMesh();
      return count;
    }

    /// <summary>Highest level drawn in 3D: the overlay's top, the sky and the game's layer cut.</summary>
    private int Top3D(WindField field) {
      // Respect the game's layer cut: tiles at z <= MaxVisibleLevel are shown.
      _drawnMaxVisibleLevel = _levelVisibilityService.MaxVisibleLevel;
      return Mathf.Min(Mathf.Min(_topLevel, field.SkyZ), _drawnMaxVisibleLevel);
    }

    private void SetArrowMesh() {
      _arrowMesh.Clear();
      _arrowMesh.SetVertices(_arrowVertices);
      _arrowMesh.SetColors(_arrowColors);
      _arrowMesh.SetTriangles(_arrowTriangles, 0);
      _arrowMesh.RecalculateBounds();
    }

    /// <summary>Adaptive 3D wind arrows up to the top level, refined on a worker (PollArrows draws them).</summary>
    private void RequestWindArrows3D(WindField field, float angle) {
      var g = field.Grid;
      var top = Top3D(field);
      var half = Mathf.Max(1, _spacing / 2);
      RequestArrows(new ArrowRequest {
          Cells = WindCells(field, angle), Grid = g, Cz0 = 0, Cz1 = top < g.BaseZ ? -1 : g.CellZ(top),
          FineXy = Mathf.Max(1, half / g.CellSize), FineZ = Mathf.Max(1, half / g.LayerHeight), Flat = false, Top = top,
      });
    }

    // ---- Arrow job: the refinement reads every cell (~1.4 M in 3D), so it runs off the main thread ---------

    private struct ArrowRequest {
      public IAirCells Cells;
      public WindGrid Grid;
      public int Cz0, Cz1, FineXy, FineZ, Top;
      public bool Flat;
    }

    private Task<(List<ArrowBlock> Blocks, double Ms)> _arrowJob;
    private ArrowRequest _arrowJobRequest;
    private ArrowRequest? _queuedArrows;
    private bool _logArrows;

    /// <summary>Starts the refinement, or queues it (latest wins) while one runs.</summary>
    private void RequestArrows(ArrowRequest request) {
      if (_arrowJob != null) {
        _queuedArrows = request;
        return;
      }
      _arrowJobRequest = request;
      _arrowJob = Task.Run(() => {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var blocks = new List<ArrowBlock>();
        if (request.Cz1 >= request.Cz0) {
          ArrowRefinement.Build(request.Cells, request.Grid, request.Cz0, request.Cz1, request.FineXy, request.FineZ,
                                ArrowLevels, request.Flat, blocks);
        }
        return (blocks, watch.Elapsed.TotalMilliseconds);
      });
    }

    /// <summary>Main thread, every frame: draws a finished refinement if it still fits the view, starts the next.</summary>
    private void PollArrows() {
      if (_arrowJob == null || !_arrowJob.IsCompleted) {
        return;
      }
      var job = _arrowJob;
      var request = _arrowJobRequest;
      _arrowJob = null;
      if (job.IsFaulted) {
        Debug.LogError("[BeaverBreeze] Wind overlay arrows failed: " + job.Exception);
      } else if (Visible && _arrowMesh != null && request.Flat == !_view3D
                 && (request.Flat || _view == OverlayView.Wind)) {
        using var perf = BreezePerf.OverlayRedraw.Measure();
        var (blocks, ms) = job.Result;
        DrawArrows(blocks, request);
        if (_logArrows && !request.Flat) {
          _logArrows = false;
          Debug.Log($"[BeaverBreeze] 3D wind arrows: {blocks.Count} items, {_arrowVertices.Count} vertices, "
                    + $"refined in {ms:F0} ms on a worker");
        }
      }
      if (_queuedArrows.HasValue) {
        var next = _queuedArrows.Value;
        _queuedArrows = null;
        RequestArrows(next);
      }
    }

    private void DrawArrows(List<ArrowBlock> blocks, ArrowRequest request) {
      _arrowVertices.Clear();
      _arrowColors.Clear();
      _arrowTriangles.Clear();
      foreach (var a in blocks) {
        if (request.Flat) {
          var flow = new Vector2(a.Vx, a.Vy);
          var speed = flow.magnitude;
          // Wind view: tinted by speed (outlined, so they read on a slice of the same colours); other views white.
          var tint = ArrowColor;
          if (_view == OverlayView.Wind) {
            tint = Ramp(speed);
            tint.a = 255;
          }
          AddOutlinedArrow(new Vector2(a.X, a.Y), flow.normalized, a.Size * 0.9f * ArrowScale(speed), tint,
                           0.12f * Mathf.Sqrt(a.Size / 4f));
          continue;
        }
        var relative = a.Speed;
        var t = ArrowScale(relative);
        var color = Ramp(relative);
        color.a = 235;
        // Grid (x, y, z-up) -> world (x, z-up, y).
        AddArrow3D(new Vector3(a.X, a.Z, a.Y), new Vector3(a.Vx, a.Vz, a.Vy).normalized,
                   a.Size * 0.4f * t, (0.025f + 0.05f * t) * Mathf.Sqrt(a.Size / 4f), color);
      }
      if (request.Flat) {
        AddFanArrows2D();
      } else {
        AddFanArrows3D(request.Top);
      }
      SetArrowMesh();
    }

    /// <summary>Smog or pressure puffs, one per block of _spacing tiles in x, y and z, up to level top.</summary>
    private int AddPuffs3D(WindGrid g, int top) {
      var count = 0;
      var smog = SmogView ? _smogService.Simulation : null;
      var air = PressureView ? _airFlowService.Simulation : null;
      // Same spacing vertically as horizontally (blocks start at the lowest level).
      for (var z0 = g.BaseZ; z0 <= top; z0 += _spacing) {
        var blockMidZ = Mathf.Min(z0 + _spacing * 0.5f, top + 0.5f);
        for (var y = _spacing / 2; y < g.MapY; y += _spacing) {
          for (var x = _spacing / 2; x < g.MapX; x += _spacing) {
            if (SmogView) {
              // A puff stands for the block of tiles [x - d/2, x + d/2) x [y - d/2, y + d/2) x [z0, z0 + d),
              // centred on the block. It shows the block's densest cell, so plumes thinner than the
              // spacing (a factory's) never fall between samples.
              var c = smog == null ? 0f : BlockMax(smog, x - _spacing / 2, y - _spacing / 2, z0, top);
              if (c >= SmogVisibleMin) {
                // One puff per block spanning the whole spacing, so neighbours merge into a continuous
                // haze; concentration shows as colour (yellow -> orange -> purple) and opacity.
                AddPuff(new Vector3(x, blockMidZ, y), _spacing * 1.05f, SmogColor(c, 0.6f));
                count++;
              }
              continue;
            }
            // Same blocks as the smog puffs: red = air pushed together, blue = suction.
            var pressure = air == null ? 0f : BlockPressure(air, x - _spacing / 2, y - _spacing / 2, z0, top);
            var color32 = PressureColor(pressure, 0.6f);
            if (color32.a > 0) {
              AddPuff(new Vector3(x, blockMidZ, y), _spacing * 1.05f, color32);
              count++;
            }
          }
        }
      }
      return count;
    }

    // ---- The wind, one source for the map and the arrows ------------------------------------------------

    /// <summary>Arrow blocks split twice at most: 2 x _spacing down to _spacing / 2.</summary>
    private const int ArrowLevels = 2;


    /// <summary>
    /// The actual air per cell, in average-wind units (1 = 6 m/s): the live air flow (weather and fans), or while it
    /// isn't running the sweep's pattern x the balance gain x the weather, along the weather's direction.
    /// </summary>
    private IAirCells WindCells(WindField field, float angle) {
      var live = _airFlowService.Simulation;
      var g = field.Grid;
      if (live != null && live.Grid.Nx == g.Nx && live.Grid.Ny == g.Ny && live.Grid.Nz == g.Nz) {
        return live;
      }
      return new SweepCells {
          Field = field, Angle = angle, Direction = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)),
          Scale = _windFieldService.Gain * _windService.WindStrength / FanService.AverageWindStrength,
          Threshold = field.Params.SolidThreshold / 255f,
      };
    }

    /// <summary>The sweep's wind as cells: the weather's direction everywhere, no pressure.</summary>
    private sealed class SweepCells : IAirCells {
      public WindField Field;
      public float Angle, Scale, Threshold;
      public Vector2 Direction;

      public bool IsOpen(int cx, int cy, int cz) => !Field.Grid.IsSolid(cx, cy, cz, Threshold);

      public void Velocity(int cx, int cy, int cz, out float vx, out float vy, out float vz) {
        var g = Field.Grid;
        var s = Field.Sample((cx + 0.5f) * g.CellSize, (cy + 0.5f) * g.CellSize, g.BaseZ + (cz + 0.5f) * g.LayerHeight,
                             Angle) * Scale;
        vx = Direction.x * s;
        vy = Direction.y * s;
        vz = 0f;
      }

      public float Pressure(int cx, int cy, int cz) => 0f;
    }

    /// <summary>Smog puff: three crossed squares (two upright, one flat) so it reads from any angle.</summary>
    private void AddPuff(Vector3 center, float size, Color32 color) {
      var h = size * 0.5f;
      AddQuad(center, new Vector3(h, 0f, 0f), new Vector3(0f, h, 0f), color);
      AddQuad(center, new Vector3(0f, 0f, h), new Vector3(0f, h, 0f), color);
      AddQuad(center, new Vector3(h, 0f, 0f), new Vector3(0f, 0f, h), color);
    }

    private void AddQuad(Vector3 center, Vector3 a, Vector3 b, Color32 color) {
      var start = _arrowVertices.Count;
      _arrowVertices.Add(center - a - b);
      _arrowVertices.Add(center + a - b);
      _arrowVertices.Add(center + a + b);
      _arrowVertices.Add(center - a + b);
      for (var i = 0; i < 4; i++) {
        _arrowColors.Add(color);
      }
      _arrowTriangles.Add(start);
      _arrowTriangles.Add(start + 1);
      _arrowTriangles.Add(start + 2);
      _arrowTriangles.Add(start);
      _arrowTriangles.Add(start + 2);
      _arrowTriangles.Add(start + 3);
    }

    /// <summary>Arrow made of two crossed flat arrows (horizontal + vertical plane) so it reads from any angle.</summary>
    private void AddArrow3D(Vector3 center, Vector3 direction, float length, float halfWidth, Color32 color) {
      var side = Vector3.Cross(direction, Vector3.up);
      side = side.sqrMagnitude < 1e-4f ? Vector3.right : side.normalized;
      var up = Vector3.Cross(side, direction).normalized;
      var headLength = Mathf.Min(length * 0.35f, Mathf.Max(0.5f, length * 0.2f));
      var tail = center - direction * (length * 0.5f);
      var tip = center + direction * (length * 0.5f);
      var neck = tip - direction * headLength;
      AddFlatArrow(tail, neck, tip, side * halfWidth, color);
      AddFlatArrow(tail, neck, tip, up * halfWidth, color);
    }

    private void AddFlatArrow(Vector3 tail, Vector3 neck, Vector3 tip, Vector3 half, Color32 color) {
      var start = _arrowVertices.Count;
      _arrowVertices.Add(tail + half);
      _arrowVertices.Add(tail - half);
      _arrowVertices.Add(neck - half);
      _arrowVertices.Add(neck + half);
      _arrowVertices.Add(neck + half * 3f);
      _arrowVertices.Add(neck - half * 3f);
      _arrowVertices.Add(tip);
      for (var i = 0; i < 7; i++) {
        _arrowColors.Add(color);
      }
      _arrowTriangles.Add(start);
      _arrowTriangles.Add(start + 1);
      _arrowTriangles.Add(start + 2);
      _arrowTriangles.Add(start);
      _arrowTriangles.Add(start + 2);
      _arrowTriangles.Add(start + 3);
      _arrowTriangles.Add(start + 4);
      _arrowTriangles.Add(start + 5);
      _arrowTriangles.Add(start + 6);
    }

    private void HandleKeys() {
      var keyboard = Keyboard.current;
      if (keyboard == null || !_settings.DevMode
          || !(keyboard.leftAltKey.isPressed || keyboard.rightAltKey.isPressed)) {
        return;
      }
      if (keyboard.oKey.wasPressedThisFrame) {
        Toggle();
        if (Visible) {
          Notify();
        }
      } else if (keyboard.nKey.wasPressedThisFrame) {
        _view3D = !_view3D;
        if (!Visible) {
          _settings.ShowOverlay.SetValue(true);
        }
        Notify();
      } else if (keyboard.hKey.wasPressedThisFrame) {
        _view = _view switch {
            OverlayView.Wind => OverlayView.Pressure, OverlayView.Pressure => OverlayView.Smog, _ => OverlayView.Wind,
        };
        if (!Visible) {
          _settings.ShowOverlay.SetValue(true);
        }
        Notify();
      } else if (keyboard.cKey.wasPressedThisFrame) {
        _spacing = _spacing == 2 ? 4 : _spacing == 4 ? 8 : 2;
        Notify();
      } else if (keyboard.tKey.wasPressedThisFrame) {
        MoveLevel(+1);
      } else if (keyboard.gKey.wasPressedThisFrame) {
        MoveLevel(-1);
      }
    }

    private void OnShowOverlayChanged(object sender, bool visible) {
      if (!visible && _gameObject != null) {
        _gameObject.SetActive(false);
      }
    }

    private void Notify() {
      var levels = _view3D
          ? (_topLevel < 0 ? "All levels" : $"Levels up to {_topLevel}") + " (Alt+G / Alt+T), Alt+N = flat view."
          : $"Level {_level} (Alt+G / Alt+T), Alt+N = 3D view.";
      var puffs = _view3D ? $"One puff per {_spacing} tiles (Alt+C). " : "";
      if (SmogView) {
        var state = _smogService.Simulation == null
            ? "not running (needs the Smog setting and live air flow)"
            : $"{_smogService.ActiveEmitters} working industry building(s) emitting";
        _quickNotificationService.SendNotification(
            $"Smog view (Alt+H = wind): {state}. Yellow = thin, orange ~0.1, purple = dense (1 = over badwater). "
            + puffs + levels);
        return;
      }
      if (PressureView) {
        var state = _airFlowService.IsReady ? "" : "Needs the live air flow (not running). ";
        _quickNotificationService.SendNotification(
            "Pressure view (Alt+H = smog): red = air pushed together (windward faces, in front of fans), "
            + "blue = suction (lee, behind fans), clear = near the open sky's; full colour at 2. "
            + state + puffs + levels);
        return;
      }
      var weather = WindText.SpeedFrom(_loc, _windService.WindStrength, _windService.WindDirection);
      _quickNotificationService.SendNotification(
          "Wind view (Alt+H = pressure): blue = calm, teal = 6 m/s (the average weather), yellow = 10 m/s, "
          + $"magenta = 20 m/s and more. Arrows every {2 * _spacing} tiles, down to {Mathf.Max(1, _spacing / 2)} "
          + $"where the air turns or the pressure changes (Alt+C). {levels} Weather: {weather}.");
    }

    /// <summary>Start at the highest windmill rotor seen so far, else mid terrain height.</summary>
    private int DefaultLevel() {
      var rotors = _localWindService.TrackedBuildings().Select(b => _localWindService.RotorPointOf(b).z).ToList();
      if (rotors.Count > 0) {
        return Mathf.FloorToInt(rotors.Max());
      }
      return (_terrainService.MinTerrainHeight + _terrainService.MaxTerrainHeight) / 2 + 1;
    }

    private void EnsureObjects(WindField field) {
      var g = field.Grid;
      if (_material == null) {
        var shader = ShaderCandidates.Select(Shader.Find).FirstOrDefault(s => s != null);
        if (shader == null) {
          Debug.LogError("[BeaverBreeze] Wind overlay: no usable shader found");
          _settings.ShowOverlay.SetValue(false);
          return;
        }
        Debug.Log("[BeaverBreeze] Wind overlay shader: " + shader.name);
        _material = new Material(shader) { renderQueue = 3000 };
        ConfigureTransparency(_material);
      }
      if (_texture == null || _texture.width != g.Nx || _texture.height != g.Ny) {
        if (_texture != null) {
          Object.Destroy(_texture);
        }
        _texture = new Texture2D(g.Nx, g.Ny, TextureFormat.RGBA32, false) {
            filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, name = "BeaverBreezeWindOverlay",
        };
        _pixels = new Color32[g.Nx * g.Ny];
        _material.mainTexture = _texture;
        if (_material.HasProperty("_BaseMap")) {
          _material.SetTexture("_BaseMap", _texture);
        }
      }
      if (_gameObject == null) {
        _gameObject = new GameObject("BeaverBreezeWindOverlay");
        _gameObject.AddComponent<MeshFilter>();
        var renderer = _gameObject.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = _material;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
      }
      var meshFilter = _gameObject.GetComponent<MeshFilter>();
      if (meshFilter.sharedMesh == null || _drawnField == null || _drawnField.Grid.MapX != g.MapX
          || _drawnField.Grid.MapY != g.MapY) {
        meshFilter.sharedMesh = CreateQuad(g.Nx * g.CellSize, g.Ny * g.CellSize);
      }
    }

    private static void ConfigureTransparency(Material material) {
      // Only needed for URP/Unlit; harmless for the legacy shaders.
      if (material.HasProperty("_Surface")) {
        material.SetFloat("_Surface", 1f);
        material.SetFloat("_Blend", 0f);
        material.SetFloat("_SrcBlend", (float) UnityEngine.Rendering.BlendMode.SrcAlpha);
        material.SetFloat("_DstBlend", (float) UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
        material.SetFloat("_ZWrite", 0f);
        material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
      }
      if (material.HasProperty("_Cull")) {
        material.SetFloat("_Cull", 0f);
      }
    }

    /// <summary>Quad in the world XZ plane (grid x -> world x, grid y -> world z), facing up.</summary>
    private static Mesh CreateQuad(float sizeX, float sizeY) {
      var mesh = new Mesh { name = "BeaverBreezeWindOverlayQuad" };
      mesh.vertices = new[] {
          new Vector3(0, 0, 0), new Vector3(0, 0, sizeY), new Vector3(sizeX, 0, sizeY), new Vector3(sizeX, 0, 0),
      };
      mesh.uv = new[] { new Vector2(0, 0), new Vector2(0, 1), new Vector2(1, 1), new Vector2(1, 0) };
      mesh.colors = new[] { Color.white, Color.white, Color.white, Color.white };
      mesh.triangles = new[] { 0, 1, 2, 0, 2, 3 };
      mesh.RecalculateNormals();
      mesh.RecalculateBounds();
      return mesh;
    }

    private void Redraw(WindField field, float angle) {
      var g = field.Grid;
      var z = _level + 0.5f;
      var cz = g.CellZ(_level);
      var smog = SmogView ? _smogService.Simulation : null;
      var wind = WindCells(field, angle);
      for (var cy = 0; cy < g.Ny; cy++) {
        for (var cx = 0; cx < g.Nx; cx++) {
          Color32 pixel;
          if (g.IsSolid(cx, cy, cz, field.Params.SolidThreshold / 255f)) {
            pixel = new Color32(0, 0, 0, 0);
          } else {
            var point = new Vector3((cx + 0.5f) * g.CellSize, (cy + 0.5f) * g.CellSize, z);
            if (SmogView) {
              pixel = SmogColor(smog?.Sample(point.x, point.y, point.z) ?? 0f, 0.85f);
            } else if (PressureView) {
              pixel = PressureColor(_airFlowService.SamplePressure(point) ?? 0f, 0.85f);
            } else {
              wind.Velocity(cx, cy, cz, out var vx, out var vy, out var vz);
              pixel = Ramp(Mathf.Sqrt(vx * vx + vy * vy + vz * vz));
            }
          }
          _pixels[cy * g.Nx + cx] = pixel;
        }
      }
      BleedIntoClear(_pixels, g.Nx, g.Ny);
      _texture.SetPixels32(_pixels);
      _texture.Apply(false);
      _gameObject.GetComponent<MeshRenderer>().enabled = true;
      _drawnView3D = false;
      _drawnView = _view;
      // Grid level z spans world y [z, z+1); draw on its floor so it lies on terrain of height z.
      _gameObject.transform.position = new Vector3(0f, _level + 0.03f, 0f);
      RedrawArrows(field, angle);
      _drawnField = field;
      _drawnAirVersion = _airFlowService.Version;
      _lastRedrawTime = Time.unscaledTime;
      _drawnGeneration = _windFieldService.Generation;
      _drawnFanVersion = FanVersion();
      _drawnStrength = _windService.WindStrength;
      _drawnLevel = _level;
      _drawnAngle = angle;
    }

    /// <summary>
    /// The slice is drawn with bilinear filtering; a clear pixel (solid cell, or nothing to show) takes the colour
    /// of an open neighbour, alpha kept 0, so the blend fades out at walls instead of darkening toward black.
    /// </summary>
    private static void BleedIntoClear(Color32[] pixels, int nx, int ny) {
      for (var cy = 0; cy < ny; cy++) {
        for (var cx = 0; cx < nx; cx++) {
          var i = cy * nx + cx;
          if (pixels[i].a != 0) {
            continue;
          }
          Color32 source;
          if (cx > 0 && pixels[i - 1].a != 0) {
            source = pixels[i - 1];
          } else if (cx + 1 < nx && pixels[i + 1].a != 0) {
            source = pixels[i + 1];
          } else if (cy > 0 && pixels[i - nx].a != 0) {
            source = pixels[i - nx];
          } else if (cy + 1 < ny && pixels[i + nx].a != 0) {
            source = pixels[i + nx];
          } else {
            continue;
          }
          pixels[i] = new Color32(source.r, source.g, source.b, 0);
        }
      }
    }

    // ---- Flow arrows ------------------------------------------------------------------------------------

    private static readonly Color32 ArrowColor = new(255, 255, 255, 230);

    private GameObject _arrowObject;
    private Mesh _arrowMesh;
    private Material _arrowMaterial;
    private readonly List<Vector3> _arrowVertices = new();
    private readonly List<Color32> _arrowColors = new();
    private readonly List<int> _arrowTriangles = new();

    /// <summary>
    /// Flat arrows on the slice showing where the air flows (horizontally), adaptive like the 3D ones: one per
    /// 2 x _spacing tiles where the air is uniform, down to _spacing / 2 where it turns or the pressure changes.
    /// Length grows with speed, and with the block they stand for.
    /// </summary>
    private void RedrawArrows(WindField field, float angle) {
      EnsureArrowObject();
      if (_arrowObject == null) {
        return;
      }
      var g = field.Grid;
      var cz = g.CellZ(_level);
      RequestArrows(new ArrowRequest {
          Cells = WindCells(field, angle), Grid = g, Cz0 = cz, Cz1 = cz,
          FineXy = Mathf.Max(1, Mathf.Max(1, _spacing / 2) / g.CellSize), FineZ = 1, Flat = true,
      });
    }

    // ---- Fan jets ----------------------------------------------------------------------------------------

    /// <summary>Fixed jets (live air flow off) are drawn apart from the wind: orange, one arrow per cell, since
    /// they are not part of the wind pattern. With the live air flow the fans are in the air itself, so the
    /// normal arrows show them and nothing extra is drawn.</summary>
    private static readonly Color32 FanColor = new(255, 140, 30, 240);

    private int FanVersion() {
      var fans = _airFlowService.IsReady ? null : FanService.Instance?.Field;
      return fans == null ? -1 : fans.Version * 4 + (fans.Active ? 1 : 0);
    }

    /// <summary>
    /// Cells of the fixed jets (cell coordinates, horizontal direction, speed in average-wind units), on one
    /// cell level or all (level &lt; 0); none while the live air flow runs.
    /// </summary>
    private IEnumerable<(int cx, int cy, int cz, Vector2 dir, float speed)> FanCells(int level) {
      var service = FanService.Instance;
      if (service == null || _airFlowService.IsReady) {
        yield break;
      }
      var fans = service.Field;
      if (fans == null || !fans.Active) {
        yield break;
      }
      var fg = fans.Grid;
      foreach (var i in fans.Cells) {
        var cz = i / (fg.Nx * fg.Ny);
        if (level >= 0 && cz != level) {
          continue;
        }
        fans.Velocity(i, out var vx, out var vy, out _);
        var speed = Mathf.Sqrt(vx * vx + vy * vy);
        if (speed >= 0.05f) {
          yield return (i % fg.Nx, i / fg.Nx % fg.Ny, cz, new Vector2(vx / speed, vy / speed), speed);
        }
      }
    }

    private int AddFanArrows3D(int top) {
      var g = _windFieldService.Current?.Grid;
      if (g == null) {
        return 0;
      }
      var count = 0;
      foreach (var (cx, cy, cz, dir, speed) in FanCells(-1)) {
        var z = g.BaseZ + cz * g.LayerHeight;
        if (z > top) {
          continue;
        }
        var t = Mathf.Sqrt(Mathf.Clamp01(speed / MaxRelative));
        AddArrow3D(new Vector3((cx + 0.5f) * g.CellSize, z + 0.5f, (cy + 0.5f) * g.CellSize),
                   new Vector3(dir.x, 0f, dir.y), g.CellSize * 0.85f * Mathf.Max(0.4f, t), 0.03f + 0.04f * t,
                   FanColor);
        count++;
      }
      return count;
    }

    private void AddFanArrows2D() {
      var g = _windFieldService.Current?.Grid;
      if (g == null) {
        return;
      }
      foreach (var (cx, cy, _, dir, speed) in FanCells(g.CellZ(_level))) {
        AddOutlinedArrow(new Vector2((cx + 0.5f) * g.CellSize, (cy + 0.5f) * g.CellSize), dir,
                         g.CellSize * 0.85f * Mathf.Max(0.4f, Mathf.Sqrt(Mathf.Clamp01(speed / MaxRelative))),
                         FanColor, 0.08f);
      }
    }

    private static readonly Color32 OutlineColor = new(0, 0, 0, 200);

    /// <summary>A dark, slightly larger arrow under the arrow, so it stands out on any slice colour.</summary>
    private void AddOutlinedArrow(Vector2 center, Vector2 direction, float length, Color32 color, float halfWidth) {
      AddArrow(center, direction, length + 0.25f, OutlineColor, halfWidth + 0.06f);
      AddArrow(center, direction, length, color, halfWidth);
    }

    private void AddArrow(Vector2 center, Vector2 direction, float length, Color32 color, float halfWidth) {
      var normal = new Vector2(-direction.y, direction.x);
      var headLength = Mathf.Min(length * 0.4f, Mathf.Max(1.2f, length * 0.25f));
      var tail = center - direction * (length * 0.5f);
      var tip = center + direction * (length * 0.5f);
      var neck = tip - direction * headLength;
      var start = _arrowVertices.Count;
      void Vertex(Vector2 p) {
        _arrowVertices.Add(new Vector3(p.x, 0f, p.y));
        _arrowColors.Add(color);
      }
      Vertex(tail + normal * halfWidth);
      Vertex(tail - normal * halfWidth);
      Vertex(neck - normal * halfWidth);
      Vertex(neck + normal * halfWidth);
      Vertex(neck + normal * halfWidth * 3.5f);
      Vertex(neck - normal * halfWidth * 3.5f);
      Vertex(tip);
      _arrowTriangles.AddRange(new[] { start, start + 1, start + 2, start, start + 2, start + 3,
                                       start + 4, start + 5, start + 6 });
    }

    private void EnsureArrowObject() {
      if (_arrowObject != null || _gameObject == null || _material == null) {
        return;
      }
      _arrowMaterial = new Material(_material.shader) { renderQueue = 3001 };
      ConfigureTransparency(_arrowMaterial);
      _arrowMesh = new Mesh { name = "BeaverBreezeWindArrows", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
      _arrowObject = new GameObject("BeaverBreezeWindArrows");
      _arrowObject.transform.SetParent(_gameObject.transform, false);
      _arrowObject.transform.localPosition = new Vector3(0f, 0.02f, 0f);
      _arrowObject.AddComponent<MeshFilter>().sharedMesh = _arrowMesh;
      var renderer = _arrowObject.AddComponent<MeshRenderer>();
      renderer.sharedMaterial = _arrowMaterial;
      renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
      renderer.receiveShadows = false;
    }

    /// <summary>
    /// Wind as a multiple of the average wind: 0 = calm (dark blue), 1 = average (teal), 1.6 = strong (yellow),
    /// >= 3.4 = about a 100% wind (magenta).
    /// </summary>
    private static Color32 Ramp(float relative) {
      var c = relative < 1f ? Color.Lerp(Calm, Medium, Mathf.Clamp01(relative))
          : relative < 1.6f ? Color.Lerp(Medium, Strong, (relative - 1f) / 0.6f)
          : Color.Lerp(Strong, Extreme, Mathf.Clamp01((relative - 1.6f) / (MaxRelative - 1.6f)));
      c.a = Alpha;
      return c;
    }

  }
}
