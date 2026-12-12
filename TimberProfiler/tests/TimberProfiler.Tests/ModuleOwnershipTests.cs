using TimberProfiler.Core;
using Xunit;

namespace TimberProfiler.Tests;

public sealed class ModuleOwnershipTests {
  [Fact]
  public void ReadsPayloadIdentityWithoutLoadingAnotherAssembly() {
    var assembly = typeof(ModuleOwnershipTests).Assembly;
    var before = AppDomain.CurrentDomain.GetAssemblies().Where(a => a.FullName == assembly.FullName).Count();
    var actual = ModuleIdentity.Read(assembly.Location);
    Assert.Equal(assembly.GetName().Name, actual.Name);
    Assert.Equal(assembly.GetName().Version, actual.Version);
    Assert.Equal(assembly.ManifestModule.ModuleVersionId, actual.Mvid);
    Assert.Equal(before, AppDomain.CurrentDomain.GetAssemblies().Where(a => a.FullName == assembly.FullName).Count());
  }

  [Fact]
  public void SecondaryDllUsesPayloadIdentityRatherThanModDisplayName() {
    var identity = new ModuleIdentity("Unrelated.Helper", new Version(1, 2), Guid.NewGuid());
    var catalog = new ModuleOwnership();
    catalog.Add(identity, "manifest-id|directory-a");
    Assert.Equal(new[] { "manifest-id|directory-a" }, catalog.Owners(identity));
    Assert.Empty(catalog.Owners(new ModuleIdentity(identity.Name, identity.Version, Guid.NewGuid())));
    Assert.Empty(catalog.Owners(new ModuleIdentity(identity.Name, new Version(1, 3), identity.Mvid)));
  }

  [Fact]
  public void DuplicatePayloadNeverSelectsTheFirstModAndRepeatedCopiesDoNotAddOwners() {
    var identity = new ModuleIdentity("Shared", new Version(1, 0), Guid.NewGuid());
    var catalog = new ModuleOwnership();
    catalog.Add(identity, "mod-b|directory-b");
    catalog.Add(identity, "mod-a|directory-a");
    catalog.Add(identity, "mod-b|directory-b");
    Assert.Equal(new[] { "mod-a|directory-a", "mod-b|directory-b" }, catalog.Owners(identity));
    catalog.Add(new ModuleIdentity("Missing", new Version(1, 0), Guid.Empty), "mod-a|directory-a");
    Assert.Empty(catalog.Owners(new ModuleIdentity("Missing", new Version(1, 0), Guid.Empty)));
  }

  [Fact]
  public void InvalidPayloadIsRejected() {
    var path = Path.GetTempFileName();
    try { File.WriteAllText(path, "not an assembly"); Assert.Throws<BadImageFormatException>(() => ModuleIdentity.Read(path)); }
    finally { File.Delete(path); }
  }
}
