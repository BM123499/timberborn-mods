using System.Linq;
using BeaverBreeze.Core;
using BeaverBreeze.Core.AirFlow;
using BeaverBreeze.Diagnostics;
using BeaverBreeze.Settings;
using BeaverBreeze.Visuals;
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
  /// Air overlay, two views:
  ///   - 3D: arrows (wind) or puffs (pressure, smog) up to a top level, built on a worker (WindOverlay.Shapes.cs);
  ///   - flat: a map at one height level (a single quad over the whole map with one texture pixel per grid cell,
  ///     blended between cells) under flat arrows.
  /// Wind is the actual air (live air flow, else the sweep times the weather; one source for the map and the
  /// arrows, WindCells): calm = dark blue, 6 m/s (the average weather) = teal, ~10 m/s = yellow, ~20 m/s = magenta;
  /// solid cells are transparent. Arrows are adaptive (Core/AirFlow/ArrowRefinement): one per coarse block where the
  /// air is uniform, smaller ones where it turns, changes speed or changes pressure.
  /// Dev mode only (setting and keys). Alt+O toggles, Alt+G / Alt+T move the level down / up, Alt+N flat / 3D,
  /// Alt+H wind / pressure / smog, Alt+C spacing. (Not W/A/S/D/Q/E/V: the game still reads those with Alt held.)
  /// </summary>
  public partial class WindOverlay : IPostLoadableSingleton, IUpdatableSingleton, IUnloadableSingleton {

    private enum OverlayView { Wind, Pressure, Smog }

    /// <summary>Live air changes every tick: redraw it at most this often (seconds), flat / 3D.</summary>
    private const float LiveRedrawInterval = 1f;
    private const float Live3DRedrawInterval = 2f;

    private readonly BeaverBreezeSettings _settings;
    private readonly WindFieldService _windFieldService;
    private readonly LocalWindService _localWindService;
    private readonly WindService _windService;
    private readonly ITerrainService _terrainService;
    private readonly QuickNotificationService _quickNotificationService;
    private readonly AirFlowService _airFlowService;
    private readonly SmogService _smogService;
    private readonly ILevelVisibilityService _levelVisibilityService;  // the game's layer cut
    private readonly ILoc _loc;

    // What to draw (keys).
    private OverlayView _view = OverlayView.Wind;
    private bool _view3D = true;
    /// <summary>
    /// Alt+C (2 / 4 / 8 tiles). 3D puffs: one per block of _spacing tiles in x, y and z. Arrows (both views): from
    /// 2 x _spacing where the air is uniform down to _spacing / 2.
    /// </summary>
    private int _spacing = 4;
    private int _level = -1;     // flat view's level
    private int _topLevel = -1;  // 3D view's highest level
    private int _skyZ;

    // What was drawn last, and when.
    private DrawState _drawn = DrawState.Nothing;
    private float _lastRedrawTime = -10f;

    // The flat map: a quad textured with one pixel per cell; the parent of the shapes object (WindOverlay.Shapes.cs).
    private GameObject _slice;
    private MeshRenderer _sliceRenderer;
    private Material _sliceMaterial;
    private Texture2D _sliceTexture;
    private Color32[] _pixels;

    public WindOverlay(BeaverBreezeSettings settings, WindFieldService windFieldService,
                       LocalWindService localWindService, WindService windService,
                       ITerrainService terrainService, QuickNotificationService quickNotificationService,
                       AirFlowService airFlowService, SmogService smogService,
                       ILevelVisibilityService levelVisibilityService, ILoc loc) {
      _settings = settings;
      _windFieldService = windFieldService;
      _localWindService = localWindService;
      _windService = windService;
      _terrainService = terrainService;
      _quickNotificationService = quickNotificationService;
      _airFlowService = airFlowService;
      _smogService = smogService;
      _levelVisibilityService = levelVisibilityService;
      _loc = loc;
    }

    /// <summary>Shown: the debug setting is on and the game is in dev mode.</summary>
    public bool Visible => _settings.Debug(_settings.ShowOverlay);

    private bool SmogView => _view == OverlayView.Smog;
    private bool PressureView => _view == OverlayView.Pressure;

    public void PostLoad() {
      _settings.ShowOverlay.ValueChanged += OnShowOverlayChanged;
    }

    public void Unload() {
      _settings.ShowOverlay.ValueChanged -= OnShowOverlayChanged;
      if (_slice != null) {
        Object.Destroy(_slice.GetComponent<MeshFilter>().sharedMesh);
        Object.Destroy(_slice);
      }
      Object.Destroy(_sliceTexture);
      Object.Destroy(_sliceMaterial);
      Object.Destroy(_shapesMaterial);
      Object.Destroy(_shapesMesh);
    }

    public void Toggle() => _settings.ShowOverlay.SetValue(!Visible);

    public void UpdateSingleton() {
      HandleKeys();
      PollShapes();
      // The pressure also decides where the wind arrows get denser (ArrowRefinement).
      _airFlowService.WantPressure = Visible;
      if (!Visible) {
        if (_slice != null && _slice.activeSelf) {
          _slice.SetActive(false);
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
      EnsureSlice(field);
      if (_slice == null) {
        return;
      }
      if (!_slice.activeSelf) {
        _slice.SetActive(true);
      }
      _skyZ = field.SkyZ;
      var angle = _windFieldService.CurrentFlowAngle();
      if (!NeedsRedraw(field, angle)) {
        return;
      }
      using var perf = BreezePerf.OverlayRedraw.Measure();
      if (_view3D) {
        Redraw3D(field, angle);
      } else {
        RedrawSlice(field, angle);
      }
      _drawn = Current(field, angle);
      _lastRedrawTime = Time.unscaledTime;
    }

    // ---- When to redraw ---------------------------------------------------------------------------------

    private struct DrawState {
      public static readonly DrawState Nothing = new() { Generation = -1, AirVersion = -1, FanVersion = -1,
                                                          Level = -1, TopLevel = -2, Angle = float.NaN };
      public WindField Field;
      public OverlayView View;
      public bool View3D;
      public int Generation, AirVersion, FanVersion, Level, TopLevel, Spacing, MaxVisibleLevel;
      public float Angle, Strength;
    }

    private DrawState Current(WindField field, float angle) => new() {
        Field = field, View = _view, View3D = _view3D, Generation = _windFieldService.Generation,
        AirVersion = _airFlowService.Version, FanVersion = FanVersion(), Level = _level, TopLevel = _topLevel,
        Spacing = _spacing, MaxVisibleLevel = _levelVisibilityService.MaxVisibleLevel, Angle = angle,
        Strength = _windService.WindStrength,
    };

    private bool NeedsRedraw(WindField field, float angle) {
      var now = Current(field, angle);
      var d = _drawn;
      if (now.Field != d.Field || now.Generation != d.Generation || now.View != d.View || now.View3D != d.View3D
          || now.Spacing != d.Spacing || now.FanVersion != d.FanVersion) {
        return true;
      }
      if (_view3D ? now.TopLevel != d.TopLevel || now.MaxVisibleLevel != d.MaxVisibleLevel : now.Level != d.Level) {
        return true;
      }
      if (_airFlowService.IsReady) {
        var interval = _view3D ? Live3DRedrawInterval : LiveRedrawInterval;
        return now.AirVersion != d.AirVersion && Time.unscaledTime - _lastRedrawTime >= interval;
      }
      // The sweep stands in: redraw when the weather turns or changes strength. Written so that a NaN angle
      // (nothing drawn yet) counts as turned.
      return !(Mathf.Abs(Mathf.DeltaAngle(angle * Mathf.Rad2Deg, d.Angle * Mathf.Rad2Deg)) < 0.5f)
             || Mathf.Abs(now.Strength - d.Strength) > 0.005f;
    }

    /// <summary>
    /// Changes when the fixed jets change (live air flow off; -1 while it runs): the version, x 4 to leave room
    /// for the on/off bit.
    /// </summary>
    private int FanVersion() {
      var fans = _airFlowService.IsReady ? null : FanService.Instance?.Field;
      return fans == null ? -1 : fans.Version * 4 + (fans.Active ? 1 : 0);
    }

    // ---- Keys and messages ------------------------------------------------------------------------------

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
        ShowAndNotify();
      } else if (keyboard.hKey.wasPressedThisFrame) {
        _view = _view switch {
            OverlayView.Wind => OverlayView.Pressure, OverlayView.Pressure => OverlayView.Smog, _ => OverlayView.Wind,
        };
        ShowAndNotify();
      } else if (keyboard.cKey.wasPressedThisFrame) {
        _spacing = _spacing == 2 ? 4 : _spacing == 4 ? 8 : 2;
        Notify();
      } else if (keyboard.tKey.wasPressedThisFrame) {
        MoveLevel(+1);
      } else if (keyboard.gKey.wasPressedThisFrame) {
        MoveLevel(-1);
      }
    }

    public void MoveLevel(int delta) {
      if (_view3D) {
        if (_topLevel < 0) {
          _topLevel = _skyZ;
        }
        _topLevel = Mathf.Clamp(_topLevel + delta, 0, Mathf.Max(_skyZ, 0));
      } else {
        if (_level < 0) {
          _level = DefaultLevel();
        }
        _level = Mathf.Clamp(_level + delta, 0, _terrainService.Size.z - 1);
      }
      ShowAndNotify();
    }

    private void ShowAndNotify() {
      if (!Visible) {
        _settings.ShowOverlay.SetValue(true);
      }
      Notify();
    }

    private void OnShowOverlayChanged(object sender, bool visible) {
      if (!visible && _slice != null) {
        _slice.SetActive(false);
      }
    }

    private void Notify() {
      var levels = _view3D
          ? (_topLevel < 0 ? "All levels" : $"Levels up to {_topLevel}") + " (Alt+G / Alt+T), Alt+N = flat view."
          : $"Level {_level} (Alt+G / Alt+T), Alt+N = 3D view.";
      var puffs = _view3D ? $"One puff per {_spacing} tiles (Alt+C). " : "";
      _quickNotificationService.SendNotification(_view switch {
          OverlayView.Smog => SmogLegend() + puffs + levels,
          OverlayView.Pressure => PressureLegend() + puffs + levels,
          _ => WindLegend(levels),
      });
    }

    private string SmogLegend() {
      var state = _smogService.Simulation == null
          ? "not running (needs the Smog setting and live air flow)"
          : $"{_smogService.ActiveEmitters} working industry building(s) emitting";
      return $"Smog view (Alt+H = wind): {state}. Yellow = thin, orange ~0.1, purple = dense (1 = over badwater). ";
    }

    private string PressureLegend() =>
        "Pressure view (Alt+H = smog): red = air pushed together (windward faces, in front of fans), "
        + "blue = suction (lee, behind fans), clear = near the open sky's; full colour at 2. "
        + (_airFlowService.IsReady ? "" : "Needs the live air flow (not running). ");

    private string WindLegend(string levels) {
      var weather = WindText.SpeedFrom(_loc, _windService.WindStrength, _windService.WindDirection);
      return "Wind view (Alt+H = pressure): blue = calm, teal = 6 m/s (the average weather), yellow = 10 m/s, "
             + $"magenta = 20 m/s and more. Arrows every {2 * _spacing} tiles, down to {Mathf.Max(1, _spacing / 2)} "
             + $"where the air turns or the pressure changes (Alt+C). {levels} Weather: {weather}.";
    }

    /// <summary>Start at the highest windmill rotor seen so far, else mid terrain height.</summary>
    private int DefaultLevel() {
      var rotors = _localWindService.TrackedBuildings().Select(b => _localWindService.RotorPointOf(b).z).ToList();
      return rotors.Count > 0
          ? Mathf.FloorToInt(rotors.Max())
          : (_terrainService.MinTerrainHeight + _terrainService.MaxTerrainHeight) / 2 + 1;
    }

    // ---- The wind, one source for the map and the arrows ------------------------------------------------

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
          Scale = _windFieldService.Gain * _windService.WindStrength / WindUnits.AverageStrength,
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
        var s = Field.SampleCell(cx, cy, cz, Angle) * Scale;
        vx = Direction.x * s;
        vy = Direction.y * s;
        vz = 0f;
      }

      public float Pressure(int cx, int cy, int cz) => 0f;
    }

    // ---- Flat view: the map slice -----------------------------------------------------------------------

    private void EnsureSlice(WindField field) {
      var g = field.Grid;
      if (_sliceMaterial == null) {
        var shader = RenderObjects.FindShader("Sprites/Default", "Universal Render Pipeline/Unlit", "Unlit/Transparent",
                                              "UI/Default");
        if (shader == null) {
          Debug.LogError("[BeaverBreeze] Wind overlay: no usable shader found");
          _settings.ShowOverlay.SetValue(false);
          return;
        }
        Debug.Log("[BeaverBreeze] Wind overlay shader: " + shader.name);
        _sliceMaterial = TransparentMaterial(shader, 3000);
      }
      if (_sliceTexture == null || _sliceTexture.width != g.Nx || _sliceTexture.height != g.Ny) {
        Object.Destroy(_sliceTexture);
        _sliceTexture = new Texture2D(g.Nx, g.Ny, TextureFormat.RGBA32, false) {
            filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, name = "BeaverBreezeWindOverlay",
        };
        _pixels = new Color32[g.Nx * g.Ny];
        _sliceMaterial.mainTexture = _sliceTexture;
        if (_sliceMaterial.HasProperty("_BaseMap")) {
          _sliceMaterial.SetTexture("_BaseMap", _sliceTexture);
        }
      }
      if (_slice == null) {
        _slice = RenderObjects.CreateMeshObject("BeaverBreezeWindOverlay", null, null, _sliceMaterial);
        _sliceRenderer = _slice.GetComponent<MeshRenderer>();
      }
      var meshFilter = _slice.GetComponent<MeshFilter>();
      if (meshFilter.sharedMesh == null || _drawn.Field == null || _drawn.Field.Grid.MapX != g.MapX
          || _drawn.Field.Grid.MapY != g.MapY) {
        Object.Destroy(meshFilter.sharedMesh);
        meshFilter.sharedMesh = CreateQuad(g.Nx * g.CellSize, g.Ny * g.CellSize);
      }
    }

    /// <summary>An alpha-blended, double-sided material (the settings matter for URP/Unlit only).</summary>
    private static Material TransparentMaterial(Shader shader, int renderQueue) {
      var material = new Material(shader) { renderQueue = renderQueue };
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
      return material;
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

    private void RedrawSlice(WindField field, float angle) {
      var g = field.Grid;
      var z = _level + 0.5f;
      var cz = g.CellZ(_level);
      var smog = SmogView ? _smogService.Simulation : null;
      var wind = WindCells(field, angle);
      var threshold = field.Params.SolidThreshold / 255f;
      for (var cy = 0; cy < g.Ny; cy++) {
        for (var cx = 0; cx < g.Nx; cx++) {
          Color32 pixel;
          if (g.IsSolid(cx, cy, cz, threshold)) {
            pixel = new Color32(0, 0, 0, 0);
          } else {
            var point = new Vector3((cx + 0.5f) * g.CellSize, (cy + 0.5f) * g.CellSize, z);
            if (SmogView) {
              pixel = OverlayColors.Smog(smog?.Sample(point.x, point.y, point.z) ?? 0f, 0.85f);
            } else if (PressureView) {
              pixel = OverlayColors.Pressure(_airFlowService.SamplePressure(point) ?? 0f, 0.85f);
            } else {
              wind.Velocity(cx, cy, cz, out var vx, out var vy, out var vz);
              pixel = OverlayColors.Wind(Mathf.Sqrt(vx * vx + vy * vy + vz * vz));
            }
          }
          _pixels[cy * g.Nx + cx] = pixel;
        }
      }
      BleedIntoClear(_pixels, g.Nx, g.Ny);
      _sliceTexture.SetPixels32(_pixels);
      _sliceTexture.Apply(false);
      _sliceRenderer.enabled = true;
      // Grid level z spans world y [z, z+1); draw on its floor so it lies on terrain of height z.
      _slice.transform.position = new Vector3(0f, _level + 0.03f, 0f);
      RequestFlatArrows(field, angle);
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
  }
}
