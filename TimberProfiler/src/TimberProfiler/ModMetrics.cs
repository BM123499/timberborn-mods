using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Timberborn.Modding;
using UnityEngine;

namespace TimberProfiler {
  internal sealed class ModMetric {
    public string Source, Name, Kind, Unit;
    public double Total, Latest, Maximum;
    public long Calls;
    public int LastFrame;
  }

  internal sealed class ModMetrics {
    private readonly object _gate = new object();
    private readonly List<Action> _disconnect = new List<Action>();
    private readonly Dictionary<string, ModMetric> _metrics = new Dictionary<string, ModMetric>();
    private long _session;
    private int _frame;
    private readonly Dictionary<string, double> _frameValues = new Dictionary<string, double>();

    public ModMetric[] Snapshot() {
      lock (_gate) return _metrics.Values.Select(m => new ModMetric {
        Source = m.Source, Name = m.Name, Kind = m.Kind, Unit = m.Unit,
        Total = m.Total, Latest = m.Latest, Maximum = m.Maximum, Calls = m.Calls,
        LastFrame = m.LastFrame
      }).OrderBy(m => m.Source).ThenBy(m => m.Name).ToArray();
    }

    public void Start(ModRepository mods) {
      Stop();
      var sources = new SourceMap(mods);
      lock (_gate) {
        _metrics.Clear();
        _session = DateTime.UtcNow.Ticks;
        _frame = 0;
      }
      foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies().Where(sources.IsModAssembly)) {
        try {
          var kit = assembly.GetType("TimberProfiler.Metrics.PerfKit", false);
          if (kit == null) continue;
          var version = kit.GetField("ContractVersion")?.GetRawConstantValue();
          if (!(version is int) || (int)version != 1) {
            Debug.LogWarning("[TimberProfiler] Unsupported metrics contract in " + assembly.GetName().Name);
            continue;
          }
          var connect = kit.GetMethod("Connect", BindingFlags.Public | BindingFlags.Static);
          var disconnect = kit.GetMethod("Disconnect", BindingFlags.Public | BindingFlags.Static);
          if (connect == null || disconnect == null) continue;
          var source = sources.Of(assembly);
          Action<string, string, string, double, long> publish =
              (name, kind, unit, value, session) => Receive(source, name, kind, unit, value, session);
          connect.Invoke(null, new object[] { publish, _session });
          _disconnect.Add(() => disconnect.Invoke(null, null));
        } catch (Exception e) {
          Debug.LogWarning("[TimberProfiler] Metrics provider failed in " + assembly.GetName().Name + ": " + e.Message);
        }
      }
    }

    private void Receive(string source, string name, string kind, string unit, double value, long session) {
      if (string.IsNullOrWhiteSpace(name) || double.IsNaN(value) || double.IsInfinity(value)) return;
      lock (_gate) {
        if (session != _session || _session == 0) return;
        var key = source + "\n" + kind + "\n" + name;
        if (!_metrics.TryGetValue(key, out var metric)) {
          metric = new ModMetric { Source = source, Name = name, Kind = kind, Unit = unit };
          _metrics.Add(key, metric);
        }
        if (kind == "value") metric.Latest = value;
        else {
          metric.Total += value;
          metric.Maximum = Math.Max(metric.Maximum, value);
          metric.Calls++;
          metric.LastFrame = _frame;
          if (_frame > 0) {
            _frameValues.TryGetValue(key, out var previous);
            _frameValues[key] = previous + value;
          }
        }
      }
    }

    public void NextFrame() { lock (_gate) { _frame++; _frameValues.Clear(); } }
    public ModMetric[] FrameValues() {
      lock (_gate) return _frameValues.Select(pair => new ModMetric {
        Source = _metrics[pair.Key].Source, Name = _metrics[pair.Key].Name,
        Kind = _metrics[pair.Key].Kind, Unit = _metrics[pair.Key].Unit, Total = pair.Value
      }).ToArray();
    }
    public void Stop() {
      lock (_gate) _session = 0;
      foreach (var disconnect in _disconnect) {
        try { disconnect(); } catch (Exception e) { Debug.LogWarning("[TimberProfiler] Metrics disconnect failed: " + e.Message); }
      }
      _disconnect.Clear();
    }
  }
}
