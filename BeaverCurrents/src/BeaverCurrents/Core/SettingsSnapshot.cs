using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace BeaverCurrents.Core {
  /// <summary>
  /// Setting values by key, as text (invariant culture), stored in a save as "key=value" entries. Keys hold no '='.
  /// </summary>
  public sealed class SettingsSnapshot {

    private readonly Dictionary<string, string> _values = new(StringComparer.Ordinal);

    public int Count => _values.Count;

    public bool Has(string key) => _values.ContainsKey(key);

    public void Remove(string key) => _values.Remove(key);

    public bool TryGetString(string key, out string value) => _values.TryGetValue(key, out value);

    public bool TryGetInt(string key, out int value) {
      value = 0;
      return _values.TryGetValue(key, out var s)
             && int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
    }

    public bool TryGetBool(string key, out bool value) {
      value = false;
      return _values.TryGetValue(key, out var s) && bool.TryParse(s, out value);
    }

    public bool TryGetFloat(string key, out float value) {
      value = 0f;
      return _values.TryGetValue(key, out var s)
             && float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    }

    public void SetString(string key, string value) => _values[key] = value ?? "";

    public void SetInt(string key, int value) => _values[key] = value.ToString(CultureInfo.InvariantCulture);

    public void SetBool(string key, bool value) => _values[key] = value ? "True" : "False";

    public void SetFloat(string key, float value) => _values[key] = value.ToString("R", CultureInfo.InvariantCulture);

    /// <summary>"key=value" per setting, sorted by key.</summary>
    public List<string> ToEntries() =>
        _values.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => p.Key + "=" + p.Value).ToList();

    /// <summary>Reads "key=value" entries (split at the first '='); entries without a key are skipped.</summary>
    public static SettingsSnapshot FromEntries(IEnumerable<string> entries) {
      var snapshot = new SettingsSnapshot();
      if (entries == null) {
        return snapshot;
      }
      foreach (var entry in entries) {
        var split = entry?.IndexOf('=') ?? -1;
        if (split > 0) {
          snapshot._values[entry.Substring(0, split)] = entry.Substring(split + 1);
        }
      }
      return snapshot;
    }
  }
}
