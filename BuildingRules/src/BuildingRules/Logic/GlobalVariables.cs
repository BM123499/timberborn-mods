using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using BuildingRules.Core.Blocks;
using Timberborn.Persistence;
using Timberborn.SingletonSystem;
using Timberborn.WorldPersistence;

namespace BuildingRules.Logic {

  /// <summary>
  /// The global variables: per name, the value each building that sets it holds. Not saved here: each building saves
  /// its own values and puts them back when it loads, so a deleted building's values go with it.
  /// </summary>
  public class GlobalVariables : ILoadableSingleton, ISaveableSingleton {
    private static readonly SingletonKey Key = new("BuildingRules.ManualValues");
    private static readonly PropertyKey<string> ValuesKey = new("Values");
    private readonly Dictionary<string, Dictionary<object, float>> _values = new();
    private readonly Dictionary<string, float> _manual = new();
    private readonly ISingletonLoader _loader;

    public GlobalVariables(ISingletonLoader loader) => _loader = loader;

    public bool TryGetManual(string name, out float value) => _manual.TryGetValue(name, out value);

    public void SetManual(string name, float value) {
      if (string.IsNullOrWhiteSpace(name) || float.IsNaN(value) || float.IsInfinity(value)) return;
      _manual[name.Trim()] = value;
    }

    public void RemoveManual(string name) => _manual.Remove(name);

    public void Save(ISingletonSaver saver) {
      var lines = _manual.Select(p => Uri.EscapeDataString(p.Key) + "|"
          + p.Value.ToString("R", CultureInfo.InvariantCulture));
      saver.GetSingleton(Key).Set(ValuesKey, string.Join("\n", lines));
    }

    public void Load() {
      _manual.Clear();
      if (!_loader.TryGetSingleton(Key, out var saved) || !saved.Has(ValuesKey)) return;
      foreach (var line in saved.Get(ValuesKey).Split('\n')) {
        var parts = line.Split('|');
        if (parts.Length == 2 && float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture,
                out var value)) SetManual(Uri.UnescapeDataString(parts[0]), value);
      }
    }

    public void Set(string name, object owner, float value) {
      if (!_values.TryGetValue(name, out var byOwner)) {
        _values[name] = byOwner = new Dictionary<object, float>();
      }
      byOwner[owner] = value;
    }

    public bool TryGet(string name, object owner, out float value) {
      value = 0f;
      return _values.TryGetValue(name, out var byOwner) && byOwner.TryGetValue(owner, out value);
    }

    public void Remove(string name, object owner) {
      if (_values.TryGetValue(name, out var byOwner) && byOwner.Remove(owner) && byOwner.Count == 0) {
        _values.Remove(name);
      }
    }

    /// <summary>Drops every value <paramref name="owner"/> holds.</summary>
    public void RemoveAll(object owner) {
      foreach (var name in _values.Keys.ToList()) {
        Remove(name, owner);
      }
    }

    /// <summary>The names <paramref name="owner"/> holds a value for.</summary>
    public List<string> NamesOf(object owner) => _values.Where(p => p.Value.ContainsKey(owner)).Select(p => p.Key).ToList();

    public float? Read(string name, Combine combine) {
      _values.TryGetValue(name, out var byOwner);
      var hasManual = _manual.TryGetValue(name, out var manual);
      var count = (byOwner?.Count ?? 0) + (hasManual ? 1 : 0);
      if (count == 0) {
        return combine is Combine.Total or Combine.Count ? 0f : null;
      }
      if (combine == Combine.Count) {
        return count;
      }
      var total = hasManual ? manual : 0f;
      var lowest = hasManual ? manual : float.PositiveInfinity;
      var highest = hasManual ? manual : float.NegativeInfinity;
      if (byOwner != null) {
        foreach (var value in byOwner.Values) {
          total += value;
          if (value < lowest) lowest = value;
          if (value > highest) highest = value;
        }
      }
      return combine switch {
        Combine.Total => total,
        Combine.Lowest => lowest,
        Combine.Highest => highest,
        _ => total / count,
      };
    }

    /// <summary>How many buildings set it.</summary>
    public int Writers(string name) => (_values.TryGetValue(name, out var byOwner) ? byOwner.Count : 0)
        + (_manual.ContainsKey(name) ? 1 : 0);

    public IEnumerable<(object Owner, float Value)> Contributors(string name) =>
        _values.TryGetValue(name, out var byOwner)
            ? byOwner.Select(p => (p.Key, p.Value)).ToList()
            : Enumerable.Empty<(object Owner, float Value)>();

    /// <summary>Every name some building sets, sorted.</summary>
    public IEnumerable<string> Names => _values.Keys.Concat(_manual.Keys).Distinct()
        .OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase);
  }
}
