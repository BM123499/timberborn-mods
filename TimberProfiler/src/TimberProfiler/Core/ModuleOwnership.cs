using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace TimberProfiler.Core {
  internal readonly struct ModuleIdentity : IEquatable<ModuleIdentity> {
    public readonly string Name;
    public readonly Version Version;
    public readonly Guid Mvid;
    public ModuleIdentity(string name, Version version, Guid mvid) { Name = name; Version = version; Mvid = mvid; }
    public bool Equals(ModuleIdentity other) => Name == other.Name && Equals(Version, other.Version) && Mvid == other.Mvid;
    public override bool Equals(object obj) => obj is ModuleIdentity other && Equals(other);
    public override int GetHashCode() => (Name?.GetHashCode() ?? 0) ^ (Version?.GetHashCode() ?? 0) ^ Mvid.GetHashCode();

    public static ModuleIdentity Read(string path) {
      // Read metadata only. Loading candidate DLLs would execute loader logic and could pollute the game domain.
      using var stream = File.OpenRead(path);
      using var pe = new PEReader(stream);
      if (!pe.HasMetadata) throw new BadImageFormatException("No managed metadata");
      var reader = pe.GetMetadataReader();
      if (!reader.IsAssembly) throw new BadImageFormatException("Not an assembly");
      var assembly = reader.GetAssemblyDefinition();
      var mvid = reader.GetGuid(reader.GetModuleDefinition().Mvid);
      if (mvid == Guid.Empty) throw new BadImageFormatException("Missing module identity");
      return new ModuleIdentity(reader.GetString(assembly.Name), assembly.Version, mvid);
    }
  }

  internal sealed class ModuleOwnership {
    private readonly Dictionary<ModuleIdentity, HashSet<string>> _owners = new();
    public void Add(ModuleIdentity identity, string owner) {
      if (identity.Mvid == Guid.Empty) return;
      if (!_owners.TryGetValue(identity, out var owners)) _owners[identity] = owners = new HashSet<string>(StringComparer.Ordinal);
      owners.Add(owner);
    }
    public string[] Owners(ModuleIdentity identity) => _owners.TryGetValue(identity, out var owners)
        ? owners.OrderBy(owner => owner, StringComparer.Ordinal).ToArray() : Array.Empty<string>();
  }
}
