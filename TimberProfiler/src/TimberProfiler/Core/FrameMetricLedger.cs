using System.Collections.Generic;
using System.Linq;

namespace TimberProfiler.Core {
  internal sealed class FrameMetricLedger {
    private readonly Dictionary<string, double> _values = new Dictionary<string, double>();
    public void Add(string key, double value) {
      _values.TryGetValue(key, out var previous);
      _values[key] = previous + value;
    }
    public KeyValuePair<string, double>[] Drain() {
      var result = _values.ToArray();
      _values.Clear();
      return result;
    }
    public void Clear() => _values.Clear();
  }
}
