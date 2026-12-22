using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;

namespace TimberProfiler.Core {
  /// <summary>Exact-module cache of methods that exceeded the call-rate limit.</summary>
  internal sealed class HotMethodCache {
    private const string Header = "TimberProfiler hot methods v1";
    private readonly string _path;
    private readonly HashSet<string> _keys = new HashSet<string>(StringComparer.Ordinal);

    internal HotMethodCache(string path) { _path = path; }

    internal int Count => _keys.Count;

    internal bool Contains(MethodBase method) => _keys.Contains(Key(method));

    internal bool Add(MethodBase method) => _keys.Add(Key(method));

    internal void Clear() {
      _keys.Clear();
      if (File.Exists(_path)) File.Delete(_path);
    }

    internal void Load() {
      _keys.Clear();
      if (!File.Exists(_path)) return;
      var lines = File.ReadAllLines(_path);
      if (lines.Length == 0 || lines[0] != Header) return;
      foreach (var key in lines.Skip(1)) if (!string.IsNullOrWhiteSpace(key)) _keys.Add(key);
    }

    internal void Save() {
      Directory.CreateDirectory(Path.GetDirectoryName(_path));
      File.WriteAllLines(_path, new[] { Header }.Concat(_keys.OrderBy(key => key)));
    }

    private static string Key(MethodBase method) => method.Module.ModuleVersionId.ToString("N")
        + ":" + method.MetadataToken.ToString("X8");
  }
}
