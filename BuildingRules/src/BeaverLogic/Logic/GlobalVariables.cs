using System.Collections.Generic;
using System.Linq;
using BeaverLogic.Core.Blocks;

namespace BeaverLogic.Logic {

  /// <summary>
  /// The global variables: per name, the value each building that sets it holds. Not saved here: each building saves
  /// its own values and puts them back when it loads, so a deleted building's values go with it.
  /// </summary>
  public class GlobalVariables {
    private readonly Dictionary<string, Dictionary<object, float>> _values = new();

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
      if (!_values.TryGetValue(name, out var byOwner) || byOwner.Count == 0) {
        return combine is Combine.Total or Combine.Count ? 0f : null;
      }
      if (combine == Combine.Count) {
        return byOwner.Count;
      }
      var total = 0f;
      var lowest = float.PositiveInfinity;
      var highest = float.NegativeInfinity;
      foreach (var value in byOwner.Values) {
        total += value;
        if (value < lowest) lowest = value;
        if (value > highest) highest = value;
      }
      return combine switch {
        Combine.Total => total,
        Combine.Lowest => lowest,
        Combine.Highest => highest,
        _ => total / byOwner.Count,
      };
    }

    /// <summary>How many buildings set it.</summary>
    public int Writers(string name) => _values.TryGetValue(name, out var byOwner) ? byOwner.Count : 0;

    public IEnumerable<(object Owner, float Value)> Contributors(string name) =>
        _values.TryGetValue(name, out var byOwner)
            ? byOwner.Select(p => (p.Key, p.Value)).ToList()
            : Enumerable.Empty<(object Owner, float Value)>();

    /// <summary>Every name some building sets, sorted.</summary>
    public IEnumerable<string> Names => _values.Keys.OrderBy(n => n, System.StringComparer.CurrentCultureIgnoreCase);
  }
}
