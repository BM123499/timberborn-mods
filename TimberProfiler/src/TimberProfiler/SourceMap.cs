using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Timberborn.Modding;
using TimberProfiler.Core;

namespace TimberProfiler {
  internal sealed class SourceMap {
    private readonly Dictionary<Assembly, string> _sources = new();
    private readonly HashSet<Assembly> _modAssemblies = new();
    private readonly ModuleOwnership _modules = new();
    private readonly Dictionary<string, string> _ownerLabels = new();
    private readonly List<string> _issues = new();
    private readonly List<string> _evidence = new();
    private readonly string _managedRoot = Path.GetDirectoryName(typeof(ModRepository).Assembly.Location);
    public readonly Dictionary<Mod, string> Labels;
    internal string[] Evidence => _issues.Concat(_evidence).ToArray();

    // Labels are presentation keys; candidates use manifest ID + directory identity.
    internal static Dictionary<Mod, string> BuildLabels(IEnumerable<Mod> mods) {
      var all = mods.OrderBy(mod => mod.Manifest.Id).ThenBy(mod => mod.ModDirectory.Path).ToArray();
      var used = new HashSet<string>(StringComparer.Ordinal) { "Game", "Engine", "Unknown/other", "Shared phases (game + mods)" };
      var result = new Dictionary<Mod, string>();
      foreach (var mod in all) {
        var name = mod.DisplayName;
        if (all.Count(other => other.DisplayName == name) > 1 || used.Contains(name)) name += " [" + mod.Manifest.Id + "]";
        var label = name;
        for (var suffix = 2; !used.Add(label); suffix++) label = name + " #" + suffix;
        result[mod] = label;
      }
      return result;
    }

    public SourceMap(ModRepository repository) {
      Labels = BuildLabels(repository.EnabledMods);
      foreach (var item in Labels) {
        var mod = item.Key;
        var owner = mod.Manifest.Id + "|" + Path.GetFullPath(mod.ModDirectory.Path);
        _ownerLabels[owner] = item.Value;
        try {
          // Mirrors ModCodeStarter's selected directory and recursive DLL enumeration.
          foreach (var file in mod.ModDirectory.Directory.GetFiles("*.dll", SearchOption.AllDirectories)) {
            try { _modules.Add(ModuleIdentity.Read(file.FullName), owner); }
            catch (Exception e) { _issues.Add("Unreadable module " + item.Value + "/" + file.Name + ": " + e.GetType().Name); }
          }
        } catch (Exception e) { _issues.Add("Module enumeration failed: " + item.Value + ": " + e.GetType().Name); }
      }
      Refresh();
    }

    public void Refresh() {
      _evidence.Clear();
      foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies()) {
        var name = assembly.GetName();
        string source;
        try {
          var identity = new ModuleIdentity(name.Name, name.Version, assembly.ManifestModule.ModuleVersionId);
          var owners = _modules.Owners(identity);
          if (owners.Length > 0) {
            _modAssemblies.Add(assembly);
            source = owners.Length == 1 ? _ownerLabels[owners[0]]
                : "Ambiguous: " + string.Join(" / ", owners.Select(owner => _ownerLabels[owner]));
            _evidence.Add(name.Name + " " + name.Version + " MVID " + identity.Mvid + " -> " + source
                + (owners.Length == 1 ? " (unique module match)" : " (duplicate payload; owner unresolved)")
                + "; manifest IDs " + string.Join(", ", owners.Select(owner => owner.Substring(0, owner.IndexOf('|')))));
          } else {
            var location = assembly.IsDynamic ? "" : assembly.Location;
            var stock = !string.IsNullOrEmpty(location) && !string.IsNullOrEmpty(_managedRoot)
                && Path.GetFullPath(location).StartsWith(Path.GetFullPath(_managedRoot).TrimEnd(Path.DirectorySeparatorChar)
                    + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
            source = stock ? name.Name.StartsWith("Timberborn.", StringComparison.Ordinal) ? "Game" : "Engine"
                : "Unknown: " + name.Name;
            if (!stock) _evidence.Add(name.Name + " " + name.Version + " -> " + source + " (no verified enabled-mod payload)");
          }
        } catch (Exception e) {
          source = "Unknown: " + name.Name;
          _evidence.Add(name.Name + " -> " + source + " (" + e.GetType().Name + ")");
        }
        _sources[assembly] = source;
      }
    }

    public string Of(Assembly assembly) => _sources.TryGetValue(assembly, out var source) ? source : "Unknown: " + assembly.GetName().Name;
    public bool IsModAssembly(Assembly assembly) => _modAssemblies.Contains(assembly);
    public bool IsGameOrModAssembly(Assembly assembly) => Of(assembly) == "Game" || IsModAssembly(assembly);
  }
}
