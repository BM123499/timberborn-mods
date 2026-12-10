using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Timberborn.Modding;

namespace TimberProfiler {
  internal sealed class SourceMap {
    internal const string CoreSource = "Core";
    private readonly Dictionary<Assembly, string> _sources = new Dictionary<Assembly, string>();
    private readonly HashSet<Assembly> _modAssemblies = new HashSet<Assembly>();

    public SourceMap(ModRepository repository) {
      foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies()) {
        var name = assembly.GetName().Name;
        if (name.StartsWith("Timberborn.")) {
          _sources[assembly] = CoreSource;
          continue;
        }
        if (name.StartsWith("Unity") || name.StartsWith("System") || name.StartsWith("Mono")
            || name == "mscorlib" || name == "netstandard" || name == "0Harmony") {
          _sources[assembly] = "Engine";
          continue;
        }
        string location;
        try { location = assembly.Location; } catch { location = null; }
        if (!string.IsNullOrEmpty(location)) {
          foreach (var mod in repository.EnabledMods) {
            var folder = Path.GetFullPath(mod.ModDirectory.Path).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (Path.GetFullPath(location).StartsWith(folder, StringComparison.OrdinalIgnoreCase)) {
              _sources[assembly] = mod.DisplayName;
              _modAssemblies.Add(assembly);
              break;
            }
          }
        }
        if (!_sources.ContainsKey(assembly)) {
          foreach (var mod in repository.EnabledMods) {
            if (name.Equals(mod.Manifest.Id, StringComparison.OrdinalIgnoreCase)
                || Normalize(name) == Normalize(mod.DisplayName)) {
              _sources[assembly] = mod.DisplayName;
              _modAssemblies.Add(assembly);
              break;
            }
          }
        }
        if (!_sources.ContainsKey(assembly)) _sources[assembly] = name;
      }
    }

    public string Of(Assembly assembly) => _sources.TryGetValue(assembly, out var source)
        ? source : assembly.GetName().Name;

    public bool IsModAssembly(Assembly assembly) => _modAssemblies.Contains(assembly);

    public bool IsGameOrModAssembly(Assembly assembly) =>
        assembly.GetName().Name.StartsWith("Timberborn.", StringComparison.Ordinal) || IsModAssembly(assembly);

    private static string Normalize(string value) =>
        new string(value.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
  }
}
