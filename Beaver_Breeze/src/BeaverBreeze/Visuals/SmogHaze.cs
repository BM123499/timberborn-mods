using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using BeaverBreeze.Core;
using BeaverBreeze.Core.AirFlow;
using BeaverBreeze.Gpu;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BeaverBreeze.Visuals {
  /// <summary>
  /// Smog haze: horizontal transparent sheets over the whole map, from the bottom of the grid up to the
  /// highest smoggy level (and the layer cut), drawn with the SmogHaze shader. The shader samples the smog as
  /// a 3D texture (one texel per cell, log-mapped density) and blends the previous and current fields over
  /// the update interval, so the haze moves smoothly. The density map is built on a worker thread.
  /// Needs the SmogHaze shader from the mod's shader bundle; without it the haze is off (puffs still show).
  /// </summary>
  internal sealed class SmogHaze : IDisposable {

    private const float UpdateInterval = 0.5f;
    private const int LutSize = 4096;

    private static readonly int SmogId = Shader.PropertyToID("_Smog");
    private static readonly int SmogPrevId = Shader.PropertyToID("_SmogPrev");
    private static readonly int BlendId = Shader.PropertyToID("_Blend");
    private static readonly int ExtentId = Shader.PropertyToID("_GridExtent");
    private static readonly int WindId = Shader.PropertyToID("_Wind");
    private static readonly int SheetAlphaId = Shader.PropertyToID("_SheetAlpha");
    private static readonly int ThinId = Shader.PropertyToID("_ThinColor");
    private static readonly int DenseId = Shader.PropertyToID("_DenseColor");

    /// <summary>Density byte per sqrt(concentration) step (sqrt spreads the thin end, where it matters).</summary>
    // Concentration (square-root index) to density byte; rebuilt when the harmful level changes.
    private byte[] _lut;
    private float _lutHarmful = -1f;

    private readonly AirVisualsService _air;
    private readonly Material _material;
    private readonly GameObject _object;
    private readonly Mesh _mesh;
    private Texture3D _current, _previous;
    private WindGrid _grid;
    private byte[] _bytes;
    private Task<int> _job;
    private float _timer;
    private float _lastUpload = -10f;
    private int _topCell = -1;
    private int _drawnTop = -2, _drawnCut = int.MinValue, _drawnQuality = -1;

    public SmogHaze(AirVisualsService air, Transform parent) {
      _air = air;
      var shader = GpuShaders.RenderShader("SmogHaze");
      if (shader == null) {
        return;
      }
      _material = new Material(shader) { renderQueue = 3001 };
      _material.SetColor(ThinId, new Color(0.68f, 0.64f, 0.54f));
      _material.SetColor(DenseId, new Color(0.27f, 0.23f, 0.18f));
      _mesh = new Mesh { name = "BeaverBreezeSmogHaze" };
      _object = new GameObject("BeaverBreezeSmogHaze");
      _object.transform.SetParent(parent, false);
      _object.AddComponent<MeshFilter>().sharedMesh = _mesh;
      var renderer = _object.AddComponent<MeshRenderer>();
      renderer.sharedMaterial = _material;
      renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
      renderer.receiveShadows = false;
    }

    /// <summary>Multiplier of the sheets' opacity (setting "Haze strength").</summary>
    public float Strength { get; set; } = 1f;

    /// <summary>Hides the haze until the next Update.</summary>
    public void Hide() {
      if (_object != null) {
        _object.SetActive(false);
      }
    }

    public void Update() {
      if (_material == null) {
        return;
      }
      var smog = _air.Smog.Simulation;
      if (smog == null) {
        _object.SetActive(false);
        return;
      }
      if (_grid != smog.Grid) {
        Reset(smog.Grid);
      }
      if (_job != null && _job.IsCompleted) {
        var top = _job.IsFaulted ? -1 : _job.Result;
        _job = null;
        Upload(top);
      }
      _timer -= Time.unscaledDeltaTime;
      if (_job == null && _timer <= 0f) {
        _timer = UpdateInterval;
        var values = smog.Concentrations;
        var bytes = _bytes;
        var grid = _grid;
        var harmful = _air.Smog.HarmfulLevel;
        if (_lut == null || !Mathf.Approximately(harmful, _lutHarmful)) {
          _lut = BuildLut(harmful);
          _lutHarmful = harmful;
        }
        var lut = _lut;
        _job = Task.Run(() => Convert(values, bytes, grid, lut));
      }
      _object.SetActive(_topCell >= 0);
      if (_topCell < 0) {
        return;
      }
      RebuildSheetsIfNeeded();
      _material.SetFloat(SheetAlphaId, (_air.Quality >= 2 ? 0.16f : 0.26f) * Strength);
      var drift = _air.WeatherDrift();
      _material.SetFloat(BlendId, Mathf.Clamp01((Time.time - _lastUpload) / UpdateInterval));
      _material.SetVector(WindId, new Vector4(drift.x, drift.y, 0f, Time.time));
    }

    private void Reset(WindGrid grid) {
      _grid = grid;
      Object.Destroy(_current);
      Object.Destroy(_previous);
      _current = NewTexture(grid);
      _previous = NewTexture(grid);
      _bytes = new byte[grid.CellCount];
      _topCell = -1;
      _drawnTop = -2;
      _material.SetVector(ExtentId, new Vector4(grid.Nx * grid.CellSize, grid.Ny * grid.CellSize, grid.BaseZ,
                                                grid.Nz * grid.LayerHeight));
    }

    private static Texture3D NewTexture(WindGrid g) =>
        new(g.Nx, g.Ny, g.Nz, TextureFormat.R8, false) {
            wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, name = "BeaverBreezeSmog",
        };

    /// <summary>Concentrations to density bytes; returns the highest cell level holding visible smog.</summary>
    private static int Convert(float[] values, byte[] bytes, WindGrid g, byte[] lut) {
      var top = -1;
      var perLevel = g.Nx * g.Ny;
      var n = Math.Min(values.Length, bytes.Length);
      for (var i = 0; i < n; i++) {
        var c = values[i];
        byte b = 0;
        if (c > 0f) {
          var k = (int) (Math.Sqrt(c < 1f ? c : 1f) * (LutSize - 1));
          b = lut[k];
        }
        bytes[i] = b;
        if (b != 0) {
          var level = i / perLevel;
          if (level > top) {
            top = level;
          }
        }
      }
      return top;
    }

    private void Upload(int top) {
      (_current, _previous) = (_previous, _current);
      _current.SetPixelData(_bytes, 0);
      _current.Apply(false);
      _material.SetTexture(SmogId, _current);
      _material.SetTexture(SmogPrevId, _previous);
      _lastUpload = Time.time;
      _topCell = top;
    }

    /// <summary>Sheets from the bottom of the grid to one level above the smog (and under the layer cut).</summary>
    private void RebuildSheetsIfNeeded() {
      var g = _grid;
      var cut = _air.MaxVisibleLevel;
      var quality = _air.Quality;
      if (_topCell == _drawnTop && cut == _drawnCut && quality == _drawnQuality) {
        return;
      }
      _drawnTop = _topCell;
      _drawnCut = cut;
      _drawnQuality = quality;
      var perLevel = quality >= 2 ? 2 : 1;
      var topHeight = Mathf.Min(g.BaseZ + (_topCell + 1) * g.LayerHeight, cut + 1f);
      var vertices = new List<Vector3>();
      var triangles = new List<int>();
      float sx = g.Nx * g.CellSize, sy = g.Ny * g.CellSize;
      // Lowest first, so sheets blend back to front from the game's top-down camera.
      for (float y = g.BaseZ + 0.5f / perLevel; y < topHeight; y += 1f / perLevel) {
        var start = vertices.Count;
        vertices.Add(new Vector3(0f, y, 0f));
        vertices.Add(new Vector3(sx, y, 0f));
        vertices.Add(new Vector3(sx, y, sy));
        vertices.Add(new Vector3(0f, y, sy));
        triangles.AddRange(new[] { start, start + 2, start + 1, start, start + 3, start + 2 });
      }
      _mesh.Clear();
      _mesh.SetVertices(vertices);
      _mesh.SetTriangles(triangles, 0);
      _mesh.bounds = new Bounds(new Vector3(sx * 0.5f, (g.BaseZ + topHeight) * 0.5f, sy * 0.5f),
                                new Vector3(sx, Mathf.Max(1f, topHeight - g.BaseZ), sy));
    }

    private static byte[] BuildLut(float harmful) {
      var lut = new byte[LutSize];
      for (var k = 0; k < LutSize; k++) {
        var s = k / (float) (LutSize - 1);
        lut[k] = (byte) Mathf.RoundToInt(255f * SmogPuffs.Density(s * s, harmful));
      }
      return lut;
    }

    public void Dispose() {
      Object.Destroy(_current);
      Object.Destroy(_previous);
      Object.Destroy(_material);
      Object.Destroy(_mesh);
    }

  }
}
