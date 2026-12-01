using System;
using BeaverBreeze.Diagnostics;
using BeaverBreeze.Settings;
using Timberborn.MapIndexSystem;
using Timberborn.SingletonSystem;
using Timberborn.TickSystem;
using Timberborn.WaterSystem;
using UnityEngine;

namespace BeaverBreeze.Wind {
  /// <summary>
  /// Per water column evaporation multiplier from the local wind at the water surface:
  /// m = clamp(1 + k * (s / mean - 1), 1 - k, 1 + k), where the mean is over all water columns
  /// (so the map average stays close to vanilla) and k = the evaporation setting.
  /// Indexed like the game's water columns (index2D + column * VerticalStride). Applied by
  /// WaterEvaporationPatch to the game's evaporation modifiers every tick; rebuilt every few ticks.
  /// </summary>
  public class WindEvaporationService : ILoadableSingleton, IUnloadableSingleton, ITickableSingleton {

    private const int RebuildInterval = 10;
    private const int LogEveryRebuilds = 50;

    public static WindEvaporationService Instance { get; private set; }

    private readonly IThreadSafeWaterMap _waterMap;
    private readonly MapIndexService _mapIndexService;
    private readonly LocalWindService _localWindService;
    private readonly BeaverBreezeSettings _settings;

    private float[] _multipliers;
    private float[] _spare;
    private float[] _speeds;
    private int _ticks;
    private int _rebuilds;

    public WindEvaporationService(IThreadSafeWaterMap waterMap, MapIndexService mapIndexService,
                                  LocalWindService localWindService, BeaverBreezeSettings settings) {
      _waterMap = waterMap;
      _mapIndexService = mapIndexService;
      _localWindService = localWindService;
      _settings = settings;
    }

    /// <summary>Current multipliers, or null when the effect is off or not built yet.</summary>
    public float[] Multipliers => _settings.EvaporationWindEffectPercent.Value > 0 ? _multipliers : null;

    public void Load() => Instance = this;

    public void Unload() {
      if (Instance == this) {
        Instance = null;
      }
    }

    public void Tick() {
      if (_settings.EvaporationWindEffectPercent.Value <= 0 || _ticks++ % RebuildInterval != 0) {
        return;
      }
      using var perf = BreezePerf.EvaporationRebuild.Measure();
      Rebuild(_settings.EvaporationWindEffectPercent.Value / 100f);
    }

    private void Rebuild(float k) {
      var verticalStride = _mapIndexService.VerticalStride;
      var stride = _mapIndexService.Stride;
      var size = verticalStride * Mathf.Max(1, _waterMap.MaxColumnCount);
      if (_speeds == null || _speeds.Length != size) {
        _speeds = new float[size];
      }
      var speeds = _speeds;
      Array.Fill(speeds, -1f);

      var counts = _waterMap.ColumnCounts;
      var columns = _waterMap.WaterColumns;
      double sum = 0;
      var n = 0;
      var enumerator = _mapIndexService.Indices2D.GetEnumerator();
      while (enumerator.MoveNext()) {
        var index2D = enumerator.Current;
        int count = counts[index2D];
        for (var c = 0; c < count; c++) {
          var index3D = index2D + c * verticalStride;
          if (index3D >= size) {
            break;
          }
          var column = columns[index3D];
          if (column.WaterDepth <= 0f) {
            continue;
          }
          var point = new Vector3(index2D % stride - 1 + 0.5f, index2D / stride - 1 + 0.5f,
                                  column.Floor + column.WaterDepth + 0.5f);
          var s = _localWindService.SampleRelative(point);
          if (!s.HasValue) {
            return;  // wind not ready yet: keep the previous multipliers
          }
          speeds[index3D] = s.Value;
          sum += s.Value;
          n++;
        }
      }

      var mean = n > 0 ? (float) (sum / n) : 0f;
      // Two alternating buffers (no per-rebuild garbage); everything runs on the main thread.
      var multipliers = _spare != null && _spare.Length == size ? _spare : new float[size];
      _spare = _multipliers;
      float lo = Mathf.Max(0f, 1f - k), hi = 1f + k;
      float min = float.MaxValue, max = 0f;
      double total = 0;
      for (var i = 0; i < size; i++) {
        var s = speeds[i];
        if (s < 0f || mean <= 0f) {
          multipliers[i] = 1f;
          continue;
        }
        var m = Mathf.Clamp(1f + k * (s / mean - 1f), lo, hi);
        multipliers[i] = m;
        min = Mathf.Min(min, m);
        max = Mathf.Max(max, m);
        total += m;
      }
      _multipliers = multipliers;

      if (_rebuilds++ % LogEveryRebuilds == 0 && n > 0) {
        Debug.Log($"[BeaverBreeze] Wind evaporation: {n} water columns, multiplier "
                  + $"min {min:F2} / mean {total / n:F2} / max {max:F2} (k {k:F2})");
      }
    }

  }
}
