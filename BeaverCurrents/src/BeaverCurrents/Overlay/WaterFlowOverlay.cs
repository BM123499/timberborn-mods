using System.Collections.Generic;
using BeaverCurrents.Core;
using BeaverCurrents.Settings;
using BeaverCurrents.Water;
using Timberborn.Coordinates;
using Timberborn.LevelVisibilitySystem;
using Timberborn.MapIndexSystem;
using Timberborn.SingletonSystem;
using Timberborn.WaterSystem;
using Timberborn.WaterSystemRendering;
using UnityEngine;
using UnityEngine.Rendering;

namespace BeaverCurrents.Overlay {
  /// <summary>What the water overlay shows.</summary>
  public enum WaterOverlayMode { Off, Flow, Depth, Contamination, Momentum, Power }

  /// <summary>
  /// The water overlay, a coloured tile on every water surface, in one of two modes:
  /// - Flow: by the strength of its current (the game's flow at the top of the column, in m³/s like the stream
  ///   gauge): still = dark blue, slow = teal, strong = yellow, at or past the "Flow: top colour at" setting =
  ///   magenta; white arrows show the direction where the water moves.
  /// - Depth: by the water's depth, in <see cref="DepthScale.Bands"/> bands up to the "Depth: top colour at" setting:
  ///   sand (shallowest), pale blue, blue, navy, violet (deepest).
  /// - Contamination: by the water's contamination, clean below 1%, then bands of 10% (<see cref="ContaminationScale"/>):
  ///   pale yellow, ochre, brown, dark plum (badwater); white arrows along the current show where it goes. Still
  ///   water (<see cref="StillWater"/>, from the accepted flows each edge carries) gets a white dot instead where the
  ///   game spreads contamination without a current, and a white ring where nothing leaves at all.
  /// - Power: by the power the moving water carries through the tile (<see cref="WaterPower"/>, ½ ρ v³ h per metre of
  ///   width, kW), up to the "Water power: top colour at" setting: dark violet, magenta, red, orange, yellow; flow
  ///   arrows on top. The water's power, not a wheel's: a wheel takes part of it and slows the water as it does.
  /// - Momentum: what momentum changed this step (<see cref="MomentumProbe"/>), per tile the sum
  ///   of its outflows' changes: orange where it carries the current on (more flow along it), blue where it holds it
  ///   back, faint where it changes little, grey where the faces are left to the game (falls, gates, pressure, shallow
  ///   or above the base level); arrows show the push, cyan frames the foot of a fall carrying its momentum on.
  /// In all, water wheels' footprints get an orange frame, brighter the more they hold the water back.
  /// One mesh, rebuilt while shown as often as the "Refresh" overlay setting says (default 0.3 s); water above the
  /// game's layer cut is left out. While the game is paused nothing moves: it is rebuilt only when the layer cut,
  /// the mode or a drawn setting changes.
  /// Shown, hidden and cycled by <see cref="OverlayModeButton"/> (one mode at a time). While
  /// shown, the game's water is transparent (our own WaterOpacityToggle, like the game's water button: the water
  /// stays transparent while any toggle asks for it, so the player's button keeps working).
  /// </summary>
  public class WaterFlowOverlay : IUpdatableSingleton, IUnloadableSingleton {

    // After the game's water (transparent queue): drawn before it, the water blends over the overlay, more the
    // deeper it is, and hides it entirely where the water is ~0.7 m or deeper.
    private const int RenderQueue = 3900;

    /// <summary>Shallower water gets no tile (m): a wet film would cover the whole map.</summary>
    internal const float MinDepth = 0.02f;

    /// <summary>Heights above the water's surface (m) for tiles, and for arrows and frames over them: no flicker.</summary>
    private const float SurfaceLift = 0.03f, ArrowLift = 0.05f;

    /// <summary>A wheel frame's width (tiles).</summary>
    private const float FrameWidth = 0.08f;

    /// <summary>Head loss per face (m) drawn as a solid frame: 0.4 m over a wheel's 4 faces.</summary>
    private const float FullFrameLossPerFace = 0.1f;

    /// <summary>Still water's opacity, as a share of the setting's.</summary>
    private const float StillAlphaShare = 0.35f;

    private static readonly Color Still = new(0.05f, 0.10f, 0.45f);
    private static readonly Color Slow = new(0.00f, 0.65f, 0.65f);
    private static readonly Color Strong = new(1.00f, 0.90f, 0.10f);
    private static readonly Color Extreme = new(0.85f, 0.15f, 0.55f);
    private static readonly Color[] DepthRamp = {
        new(0.95f, 0.88f, 0.55f), new(0.55f, 0.85f, 0.95f), new(0.15f, 0.50f, 0.90f), new(0.08f, 0.15f, 0.55f),
        new(0.50f, 0.12f, 0.60f),
    };
    private static readonly Color[] ContaminationRamp = {
        new(0.98f, 0.93f, 0.55f), new(0.85f, 0.62f, 0.18f), new(0.55f, 0.32f, 0.10f), new(0.30f, 0.10f, 0.22f),
    };
    private static readonly Color CleanWater = new(0.55f, 0.85f, 0.95f);
    private static readonly Color32 ArrowColor = new(255, 255, 255, 220);
    private static readonly Color WheelFrame = new(1.00f, 0.50f, 0.05f);
    private static readonly Color MomentumNeutral = new(0.85f, 0.85f, 0.85f);
    private static readonly Color MomentumCarries = new(0.95f, 0.45f, 0.05f);
    private static readonly Color MomentumBrakes = new(0.15f, 0.40f, 0.95f);
    private static readonly Color32 MomentumLeftToGame = new(70, 70, 70, 200);
    private static readonly Color32 FallFrame = new(40, 230, 255, 255);
    private static readonly Color[] PowerRamp = {
        new(0.12f, 0.05f, 0.30f), new(0.55f, 0.10f, 0.55f), new(0.90f, 0.25f, 0.20f), new(0.98f, 0.60f, 0.10f),
        new(1.00f, 0.92f, 0.25f),
    };

    /// <summary>The momentum overlay's top colour, as a share of the flow overlay's full scale (0.2 m³/s at 2).</summary>
    private const float MomentumScaleShare = 0.1f;

    private readonly IThreadSafeWaterMap _waterMap;
    private readonly MapIndexService _mapIndexService;
    private readonly ILevelVisibilityService _levelVisibilityService;
    private readonly WheelDragMap _wheelDragMap;
    private readonly CurrentsSettings _settings;
    private readonly WaterOpacityToggle _waterOpacityToggle;
    private readonly IFlowLimiterService _flowLimiterService;

    private readonly List<Vector3> _vertices = new();
    private readonly List<Color32> _colors = new();
    private readonly List<int> _triangles = new();

    private GameObject _object;
    private Mesh _mesh;
    private Material _material;
    private WaterOverlayMode _mode;

    // What the mesh shows: when it was drawn, and what with. _dirty: the mode changed since.
    private bool _dirty = true;
    private float _lastRedraw;
    private bool _drawnPaused;
    private int _drawnLevel = int.MinValue;
    private float _drawnFlowScale, _drawnDepthScale, _drawnPowerScale, _drawnOpacity;

    public WaterFlowOverlay(IThreadSafeWaterMap waterMap, MapIndexService mapIndexService,
                            ILevelVisibilityService levelVisibilityService, WheelDragMap wheelDragMap,
                            CurrentsSettings settings, WaterOpacityService waterOpacityService,
                            IFlowLimiterService flowLimiterService) {
      _waterMap = waterMap;
      _mapIndexService = mapIndexService;
      _levelVisibilityService = levelVisibilityService;
      _wheelDragMap = wheelDragMap;
      _settings = settings;
      _waterOpacityToggle = waterOpacityService.GetWaterOpacityToggle();
      _flowLimiterService = flowLimiterService;
    }

    /// <summary>For the diagnostic dump: what the last rebuild drew, and the Unity objects' state.</summary>
    public int LastWaterTiles { get; private set; }
    public int LastVertices { get; private set; }
    public string ShaderName => _material != null ? _material.shader.name : "(none yet)";
    public bool ObjectActive => _object != null && _object.activeSelf;
    public Bounds MeshBounds => _mesh != null ? _mesh.bounds : default;

    public WaterOverlayMode Mode {
      get => _mode;
      set {
        if (_mode == value) {
          return;
        }
        _mode = value;
        _dirty = true;
        if (value == WaterOverlayMode.Momentum) {
          MomentumProbe.Ensure(_mapIndexService.MaxIndex * 4);
        }
        MomentumProbe.On = value == WaterOverlayMode.Momentum;
        WaterMomentumState.RecordForOverlay = value == WaterOverlayMode.Contamination;
        if (value == WaterOverlayMode.Off && _object != null) {
          _object.SetActive(false);
        }
        if (value == WaterOverlayMode.Off) {
          _waterOpacityToggle.ShowWater();
        } else if (!_waterOpacityToggle.Hidden) {
          _waterOpacityToggle.HideWater();
        }
        ModeChanged?.Invoke();
      }
    }

    public bool Visible => _mode != WaterOverlayMode.Off;

    /// <summary>Raised when the mode changes (the buttons refresh their state).</summary>
    public event System.Action ModeChanged;

    /// <summary>Shows <paramref name="mode"/>, or hides the overlay if <paramref name="show"/> is false and it shows it.</summary>
    public void Toggle(WaterOverlayMode mode, bool show) {
      if (show) {
        Mode = mode;
      } else if (_mode == mode) {
        Mode = WaterOverlayMode.Off;
      }
    }

    public void UpdateSingleton() {
      if (!Visible) {
        return;
      }
      var level = _levelVisibilityService.MaxVisibleLevel;
      var paused = Time.timeScale == 0f;
      if (!_dirty && level == _drawnLevel && !RedrawDue(paused)) {
        return;
      }
      _dirty = false;
      _lastRedraw = Time.unscaledTime;
      _drawnPaused = paused;
      _drawnLevel = level;
      _drawnFlowScale = _settings.OverlayFullScale;
      _drawnDepthScale = _settings.DepthFullScale;
      _drawnPowerScale = _settings.PowerFullScale;
      _drawnOpacity = _settings.OverlayOpacity;
      if (!EnsureObjects()) {
        return;
      }
      Rebuild(level);
      _object.SetActive(true);
    }

    /// <summary>
    /// Running: once per "Refresh" interval. Paused, the water and the wheels stand still: once more for the last
    /// tick before the pause, then only when a setting the mesh shows changes.
    /// </summary>
    private bool RedrawDue(bool paused) {
      if (!paused) {
        return Time.unscaledTime - _lastRedraw >= _settings.OverlayRefreshInterval;
      }
      return !_drawnPaused || _drawnFlowScale != _settings.OverlayFullScale
             || _drawnDepthScale != _settings.DepthFullScale || _drawnPowerScale != _settings.PowerFullScale
             || _drawnOpacity != _settings.OverlayOpacity;
    }

    public void Unload() {
      MomentumProbe.Release();
      WaterMomentumState.RecordForOverlay = false;
      if (_object != null) {
        Object.Destroy(_object);
      }
      if (_mesh != null) {
        Object.Destroy(_mesh);
      }
      if (_material != null) {
        Object.Destroy(_material);
      }
    }

    private void Rebuild(int maxVisibleLevel) {
      _vertices.Clear();
      _colors.Clear();
      _triangles.Clear();
      var size = _mapIndexService.TerrainSize;
      var stride = _mapIndexService.VerticalStride;
      var flows = _waterMap.FlowDirections;
      var fullScale = _settings.OverlayFullScale;
      var depthScale = _settings.DepthFullScale;
      var depthMode = _mode == WaterOverlayMode.Depth;
      var momentumMode = _mode == WaterOverlayMode.Momentum;
      var powerScale = _settings.PowerFullScale;
      var momentumScale = fullScale * MomentumScaleShare;
      var columns = _waterMap.WaterColumns;
      var opacity = _settings.OverlayOpacity;
      var heightLimits = _flowLimiterService.HeightLimits;
      var tiles = 0;
      var contaminationMode = _mode == WaterOverlayMode.Contamination;
      var record = WaterMomentumState.LastFlows.Capture(_mapIndexService.Stride);
      for (var y = 0; y < size.y; y++) {
        for (var x = 0; x < size.x; x++) {
          var index2D = _mapIndexService.CellToIndex(new Vector2Int(x, y));
          var count = _waterMap.ColumnCount(index2D);
          for (var slot = 0; slot < count; slot++) {
            var index3D = index2D + slot * stride;
            var depth = _waterMap.WaterDepth(index3D);
            if (depth < MinDepth) {
              continue;
            }
            int floor = _waterMap.ColumnFloor(index3D);
            if (floor > maxVisibleLevel) {
              continue;
            }
            tiles++;
            var surface = Mathf.Min(Mathf.Max(floor + depth, GateCrest(heightLimits, index2D, floor, stride)),
                                    maxVisibleLevel + 1f);
            var flow = flows[index3D];
            var strength = flow.magnitude;
            if (momentumMode) {
              AddMomentum(x, y, surface, index2D, index3D, flow, momentumScale, opacity);
              continue;
            }
            Color32 color;
            switch (_mode) {
              case WaterOverlayMode.Depth:
                color = DepthColor(depth, depthScale, opacity);
                break;
              case WaterOverlayMode.Contamination:
                color = ContaminationColor(columns[index3D].Contamination, opacity);
                break;
              case WaterOverlayMode.Power:
                color = PowerColor(WaterPower.Kilowatts(strength, depth), powerScale, opacity);
                break;
              default:
                color = TileColor(strength, fullScale, opacity);
                break;
            }
            AddTile(x, y, surface + SurfaceLift, color);
            var loss = _wheelDragMap.LossAt(index2D);
            if (loss > 0f) {
              AddFrame(x, y, surface + ArrowLift, FrameColor(loss));
            }
            if (contaminationMode && index3D == index2D) {
              var still = Stillness(record, index2D, floor + depth);
              if (still != StillWater.Kind.Current) {
                AddStillMark(x + 0.5f, y + 0.5f, surface + ArrowLift, still == StillWater.Kind.Stuck);
                continue;
              }
            }
            if (!depthMode && strength >= FlowScale.StillBelow) {
              AddArrow(x + 0.5f, y + 0.5f, surface + ArrowLift, flow / strength,
                       FlowScale.ArrowLength(strength, fullScale));
            }
          }
        }
      }
      _mesh.Clear();
      _mesh.SetVertices(_vertices);
      _mesh.SetColors(_colors);
      _mesh.SetTriangles(_triangles, 0);
      _mesh.RecalculateBounds();
      LastWaterTiles = tiles;
      LastVertices = _vertices.Count;
    }

    /// <summary>
    /// The top of a partly raised gate (floodgate, dam with a fraction) in this column, else 0: the game stores it
    /// as a height limit (the fraction of a block above the gate's solid part) on the column's floor block, like
    /// its water renderer reads it (WaterFlowLimitUpdater). The water behind the gate's boards is hidden by the
    /// model, so the overlay is drawn on the gate's top instead.
    /// </summary>
    private static float GateCrest(Timberborn.Common.ReadOnlyArray<float> heightLimits, int index2D, int floor,
                                   int stride) {
      var limit = heightLimits[index2D + floor * stride];
      return limit > 0f ? floor + limit : 0f;
    }

    /// <summary>
    /// A momentum overlay tile: the sum of what momentum changed on the column's outflows (a push, m³/s per metre per
    /// step), coloured by its part along the current (+ carries it on, - holds it back), with an arrow along the push.
    /// </summary>
    private void AddMomentum(int x, int y, float surface, int index2D, int index3D, Vector2 flow, float scale,
                             float opacity) {
      var push = MomentumPush(index2D, index3D, out var applied, out var left, out var fall);
      if (applied == 0) {
        var none = MomentumNeutral;
        none.a = opacity * 0.15f;
        AddTile(x, y, surface + SurfaceLift, left > 0 ? MomentumLeftToGame : none);
        return;
      }
      var along = MomentumAlong(push, flow);
      var t = scale > 0f ? Mathf.Clamp01(Mathf.Abs(along) / scale) : 0f;
      var c = Color.Lerp(MomentumNeutral, along >= 0f ? MomentumCarries : MomentumBrakes, t);
      c.a = opacity * Mathf.Lerp(0.2f, 1f, t);
      AddTile(x, y, surface + SurfaceLift, c);
      if (fall) {
        AddFrame(x, y, surface + ArrowLift, FallFrame);
      }
      var size = push.magnitude;
      var arrow = scale > 0f ? Mathf.Clamp01(size / scale) : 0f;
      if (arrow >= 0.05f) {
        AddArrow(x + 0.5f, y + 0.5f, surface + ArrowLift, push / size, 0.25f + 0.6f * arrow);
      }
    }

    /// <summary>
    /// What momentum did to a column's outflows this step (<see cref="MomentumProbe"/>, recorded only while the momentum
    /// overlay shows): the sum of the changes as a push (m³/s per metre per step), how many faces it changed and how
    /// many it left to the game, and whether one carried a fall on. Columns above the base level count as left.
    /// </summary>
    internal static Vector2 MomentumPush(int index2D, int index3D, out int applied, out int left, out bool fall) {
      var push = Vector2.zero;
      applied = 0;
      left = 0;
      fall = false;
      if (index3D != index2D) {
        left = 1;  // above the base level (bridges, overhangs): the game's flows
        return push;
      }
      for (var direction = 0; direction < 4; direction++) {
        var kind = MomentumProbe.Read(index2D, direction, out var change);
        if (kind == MomentumProbe.None) {
          continue;
        }
        if (kind == MomentumProbe.LeftToGame) {
          left++;
          continue;
        }
        applied++;
        fall |= kind == MomentumProbe.Fall;
        push += change * (direction == WaterMomentumState.Right ? Vector2.right
            : direction == WaterMomentumState.Left ? Vector2.left
            : direction == WaterMomentumState.Top ? Vector2.up : Vector2.down);
      }
      return push;
    }

    /// <summary>The push's part along the current (+ carries it on, - holds it back); its size where it is still.</summary>
    internal static float MomentumAlong(Vector2 push, Vector2 flow) {
      var strength = flow.magnitude;
      return strength >= FlowScale.StillBelow ? Vector2.Dot(push, flow / strength) : push.magnitude;
    }

    /// <summary>How contamination leaves a base-level column now (the contamination overlay's dot / ring).</summary>
    internal StillWater.Kind StillnessAt(int index2D, float level) =>
        Stillness(WaterMomentumState.LastFlows.Capture(_mapIndexService.Stride), index2D, level);

    private static Color Ramp(Color[] ramp, float position) {
      var t = Mathf.Clamp01(position) * (ramp.Length - 1);
      var i = Mathf.Min(ramp.Length - 2, (int) t);
      return Color.Lerp(ramp[i], ramp[i + 1], t - i);
    }

    /// <summary>Water power: faint where nearly none (under 1% of the top colour's), then dark violet to yellow.</summary>
    private static Color32 PowerColor(float kilowatts, float fullScale, float opacity) {
      var t = WaterPower.Position(kilowatts, fullScale);
      var c = Ramp(PowerRamp, t);
      c.a = opacity * (t < 0.1f ? StillAlphaShare : 1f);
      return c;
    }

    private static Color32 DepthColor(float depth, float fullScale, float opacity) {
      var t = DepthScale.Position(depth, fullScale) * (DepthRamp.Length - 1);
      var i = Mathf.Min(DepthRamp.Length - 2, (int) t);
      var c = Color.Lerp(DepthRamp[i], DepthRamp[i + 1], t - i);
      c.a = opacity;
      return c;
    }

    /// <summary>Clean water faint blue; contaminated water in 10% bands from pale yellow to dark plum.</summary>
    private static Color32 ContaminationColor(float contamination, float opacity) {
      if (ContaminationScale.Band(contamination) < 0) {
        var clean = CleanWater;
        clean.a = opacity * StillAlphaShare;
        return clean;
      }
      var t = ContaminationScale.Position(contamination) * (ContaminationRamp.Length - 1);
      var i = Mathf.Min(ContaminationRamp.Length - 2, (int) t);
      var c = Color.Lerp(ContaminationRamp[i], ContaminationRamp[i + 1], t - i);
      c.a = opacity;
      return c;
    }

    private static Color32 TileColor(float strength, float fullScale, float opacity) {
      var t = FlowScale.Position(strength, fullScale);
      var c = t < 0.4f ? Color.Lerp(Still, Slow, t / 0.4f)
          : t < 0.75f ? Color.Lerp(Slow, Strong, (t - 0.4f) / 0.35f)
          : Color.Lerp(Strong, Extreme, (t - 0.75f) / 0.25f);
      c.a = opacity * (strength < FlowScale.StillBelow ? StillAlphaShare : 1f);
      return c;
    }

    /// <summary>Orange, from faint (a wheel in slow water) to solid (a head loss of 0.4 m or more).</summary>
    private static Color32 FrameColor(float lossPerFace) {
      var c = WheelFrame;
      c.a = Mathf.Lerp(0.35f, 1f, Mathf.Clamp01(lossPerFace / FullFrameLossPerFace));
      return c;
    }

    // ---- Geometry (grid x, y on the map, height z; CoordinateSystem turns them into world positions) ----------

    private void AddTile(int x, int y, float z, Color32 color) {
      AddQuad(new Vector3(x, y, z), new Vector3(x, y + 1, z), new Vector3(x + 1, y + 1, z), new Vector3(x + 1, y, z),
              color);
    }

    private void AddFrame(int x, int y, float z, Color32 color) {
      const float w = FrameWidth;
      AddQuad(new Vector3(x, y, z), new Vector3(x, y + w, z), new Vector3(x + 1, y + w, z), new Vector3(x + 1, y, z),
              color);
      AddQuad(new Vector3(x, y + 1 - w, z), new Vector3(x, y + 1, z), new Vector3(x + 1, y + 1, z),
              new Vector3(x + 1, y + 1 - w, z), color);
      AddQuad(new Vector3(x, y + w, z), new Vector3(x, y + 1 - w, z), new Vector3(x + w, y + 1 - w, z),
              new Vector3(x + w, y + w, z), color);
      AddQuad(new Vector3(x + 1 - w, y + w, z), new Vector3(x + 1 - w, y + 1 - w, z), new Vector3(x + 1, y + 1 - w, z),
              new Vector3(x + 1, y + w, z), color);
    }

    /// <summary>
    /// How contamination leaves a base-level tile, from last step's accepted flows (the ones the game's contamination
    /// step reads): its four edges' net flows and the surface gaps to wet neighbours. Current when not recorded.
    /// Only base-level flows are recorded: a flow to or from a neighbour's upper water column (under a platform, a
    /// cave) goes through the game's directed flows instead and reads as 0 here, so beside such a neighbour a tile is
    /// never called stuck (it may well move): mixing at most.
    /// </summary>
    private StillWater.Kind Stillness(in WaterMomentumState.LastFlows record, int index, float level) {
      if (record.LastOutflow(index, WaterMomentumState.Right) < 0f) {
        return StillWater.Kind.Current;
      }
      var stride = _mapIndexService.Stride;
      System.Span<float> flows = stackalloc float[4];
      System.Span<float> gaps = stackalloc float[4];
      flows[0] = record.FlowX(index);
      gaps[0] = LevelGap(index + 1, level);
      flows[1] = record.FlowX(index - 1);
      gaps[1] = LevelGap(index - 1, level);
      flows[2] = record.FlowY(index);
      gaps[2] = LevelGap(index + stride, level);
      flows[3] = record.FlowY(index - stride);
      gaps[3] = LevelGap(index - stride, level);
      var kind = StillWater.Classify(flows, gaps);
      if (kind == StillWater.Kind.Stuck
          && (Layered(index + 1) || Layered(index - 1) || Layered(index + stride) || Layered(index - stride))) {
        return StillWater.Kind.Mixing;
      }
      return kind;
    }

    /// <summary>True when a tile holds more than one water column (its upper ones' flows aren't recorded).</summary>
    private bool Layered(int index) =>
        (uint) index < (uint) _mapIndexService.MaxIndex && _waterMap.ColumnCount(index) > 1;

    /// <summary>A neighbour's base-level surface minus <paramref name="level"/>; NaN when it holds no water.</summary>
    private float LevelGap(int neighbour, float level) {
      if ((uint) neighbour >= (uint) _mapIndexService.MaxIndex || _waterMap.ColumnCount(neighbour) == 0) {
        return float.NaN;
      }
      var depth = _waterMap.WaterDepth(neighbour);
      return depth > 0f ? _waterMap.ColumnFloor(neighbour) + depth - level : float.NaN;
    }

    /// <summary>
    /// Still water on the contamination overlay, in place of an arrow: a dot where the game spreads contamination
    /// (it mixes, no current carries it), a ring where nothing leaves at all (stuck).
    /// </summary>
    private void AddStillMark(float cx, float cy, float z, bool stuck) {
      const int sides = 8;
      const float outer = 0.16f, inner = 0.09f;
      for (var i = 0; i < sides; i++) {
        var a0 = i * Mathf.PI * 2f / sides;
        var a1 = (i + 1) * Mathf.PI * 2f / sides;
        var d0 = new Vector2(Mathf.Cos(a0), Mathf.Sin(a0));
        var d1 = new Vector2(Mathf.Cos(a1), Mathf.Sin(a1));
        var c = new Vector2(cx, cy);
        // Wound as the tiles (clockwise on the grid).
        if (stuck) {
          AddQuad(At(c + d1 * inner, z), At(c + d1 * outer, z), At(c + d0 * outer, z), At(c + d0 * inner, z),
                  ArrowColor);
        } else {
          var first = _vertices.Count;
          _vertices.Add(Grid(At(c, z)));
          _vertices.Add(Grid(At(c + d1 * inner, z)));
          _vertices.Add(Grid(At(c + d0 * inner, z)));
          for (var k = 0; k < 3; k++) {
            _colors.Add(ArrowColor);
          }
          _triangles.Add(first);
          _triangles.Add(first + 1);
          _triangles.Add(first + 2);
        }
      }
    }

    /// <summary>A flat arrow centred at (cx, cy) along the unit direction, `length` tiles long.</summary>
    private void AddArrow(float cx, float cy, float z, Vector2 direction, float length) {
      var side = new Vector2(-direction.y, direction.x);
      var center = new Vector2(cx, cy);
      var tail = center - direction * (0.5f * length);
      var tip = center + direction * (0.5f * length);
      var neck = tip - direction * (0.4f * length);
      var shaft = 0.06f * length + 0.02f;
      var head = 0.22f * length + 0.05f;
      AddQuad(At(tail - side * shaft, z), At(neck - side * shaft, z), At(neck + side * shaft, z),
              At(tail + side * shaft, z), ArrowColor);
      var first = _vertices.Count;
      _vertices.Add(Grid(At(neck - side * head, z)));
      _vertices.Add(Grid(At(tip, z)));
      _vertices.Add(Grid(At(neck + side * head, z)));
      for (var i = 0; i < 3; i++) {
        _colors.Add(ArrowColor);
      }
      _triangles.Add(first);
      _triangles.Add(first + 1);
      _triangles.Add(first + 2);
    }

    private static Vector3 At(Vector2 p, float z) => new(p.x, p.y, z);

    private void AddQuad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color32 color) {
      var first = _vertices.Count;
      _vertices.Add(Grid(a));
      _vertices.Add(Grid(b));
      _vertices.Add(Grid(c));
      _vertices.Add(Grid(d));
      for (var i = 0; i < 4; i++) {
        _colors.Add(color);
      }
      _triangles.Add(first);
      _triangles.Add(first + 1);
      _triangles.Add(first + 2);
      _triangles.Add(first);
      _triangles.Add(first + 2);
      _triangles.Add(first + 3);
    }

    private static Vector3 Grid(Vector3 grid) => CoordinateSystem.GridToWorld(grid);

    // ---- Unity objects ---------------------------------------------------------------------------------------

    private bool EnsureObjects() {
      if (_object != null) {
        return true;
      }
      var shader = FindShader("Sprites/Default", "Universal Render Pipeline/Unlit", "Unlit/Transparent", "UI/Default");
      if (shader == null) {
        Debug.LogError("[BeaverCurrents] Flow overlay: no usable shader found");
        Mode = WaterOverlayMode.Off;
        return false;
      }
      _material = TransparentMaterial(shader, RenderQueue);
      _mesh = new Mesh { name = "BeaverCurrentsFlowOverlay", indexFormat = IndexFormat.UInt32 };
      _mesh.MarkDynamic();
      _object = new GameObject("BeaverCurrentsFlowOverlay");
      _object.AddComponent<MeshFilter>().sharedMesh = _mesh;
      var renderer = _object.AddComponent<MeshRenderer>();
      renderer.sharedMaterial = _material;
      renderer.shadowCastingMode = ShadowCastingMode.Off;
      renderer.receiveShadows = false;
      return true;
    }

    private static Shader FindShader(params string[] names) {
      foreach (var name in names) {
        var shader = Shader.Find(name);
        if (shader != null) {
          return shader;
        }
      }
      return null;
    }

    /// <summary>An alpha-blended, double-sided material (the settings matter for URP/Unlit only).</summary>
    private static Material TransparentMaterial(Shader shader, int renderQueue) {
      var material = new Material(shader) { renderQueue = renderQueue };
      if (material.HasProperty("_Surface")) {
        material.SetFloat("_Surface", 1f);
        material.SetFloat("_Blend", 0f);
        material.SetFloat("_SrcBlend", (float) BlendMode.SrcAlpha);
        material.SetFloat("_DstBlend", (float) BlendMode.OneMinusSrcAlpha);
        material.SetFloat("_ZWrite", 0f);
        material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
      }
      if (material.HasProperty("_Cull")) {
        material.SetFloat("_Cull", 0f);
      }
      return material;
    }
  }
}
