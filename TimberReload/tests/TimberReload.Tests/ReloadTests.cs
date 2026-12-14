using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using TimberReload.Core;
using Xunit;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

public class ReloadTests
{
    private static Assembly LoadSample(ushort revision) =>
        Assembly.Load(VersionStamp.Stamp(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Sample.dll")), revision));

    [Fact]
    public void Stamp_GivesASecondDistinctAssembly()
    {
        var first = Assembly.Load(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Sample.dll")));
        var second = LoadSample(61001);

        Assert.NotSame(first, second);
        Assert.Equal(61001, second.GetName().Version.Revision);
        Assert.Equal(1, second.GetName().Version.Major);
    }

    [Fact]
    public void Stamp_GivesEveryCopyItsOwnModuleId()
    {
        // Harmony finds a patch method again by module id: two copies sharing one would run each other's code.
        var first = LoadSample(61007);
        var second = LoadSample(61007);

        Assert.NotEqual(first.ManifestModule.ModuleVersionId, second.ManifestModule.ModuleVersionId);
    }

    [Fact]
    public void Stamp_RejectsNonAssembly() =>
        Assert.Throws<InvalidDataException>(() => VersionStamp.Stamp(new byte[100], 1));

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Assembly[] Scan() => AppDomain.CurrentDomain.GetAssemblies();

    [Fact]
    public void FilterScan_HidesRetiredCopies()
    {
        var first = LoadSample(61002);
        var second = LoadSample(61003);
        var newest = LoadSample(61004);
        var harmony = new Harmony("test.filter");
        Retired.FilterScan(harmony, AccessTools.Method(typeof(ReloadTests), nameof(Scan)));
        try
        {
            Retired.Add(first);
            Retired.Add(second);
            var found = Scan();

            Assert.DoesNotContain(first, found);
            Assert.DoesNotContain(second, found);
            Assert.Contains(newest, found);
            Assert.True(Retired.Contains(first));
            Assert.False(Retired.Contains(newest));
        }
        finally
        {
            harmony.UnpatchAll("test.filter");
        }
    }

    [Fact]
    public void Restore_ShowsACopyAgain()
    {
        var copy = LoadSample(61008);
        Retired.Add(copy);
        Assert.DoesNotContain(copy, Retired.LiveAssemblies(AppDomain.CurrentDomain));

        Retired.Restore(copy);

        Assert.Contains(copy, Retired.LiveAssemblies(AppDomain.CurrentDomain));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int NoScan() => 1;

    [Fact]
    public void FilterScan_ThrowsWhenTheMethodHasNoScan() =>
        Assert.ThrowsAny<Exception>(() =>
            Retired.FilterScan(new Harmony("test.noscan"), AccessTools.Method(typeof(ReloadTests), nameof(NoScan))));

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static string Target() => "game";

    [Fact]
    public void RemoveAll_RemovesOnlyThatCopysPatches()
    {
        var first = LoadSample(61005);
        var second = LoadSample(61006);
        var harmony = new Harmony("Sample");
        var target = AccessTools.Method(typeof(ReloadTests), nameof(Target));
        foreach (var copy in new[] { first, second })
            harmony.Patch(target, postfix: new HarmonyMethod(copy.GetType("Sample.Patches").GetMethod("Postfix")));
        try
        {
            Assert.Equal(new[] { "61005", "61006" }, Target().Split('+').Skip(1).OrderBy(x => x).ToArray());

            Assert.Equal(1, PatchRemover.RemoveAll(first));

            Assert.Equal("game+61006", Target());
        }
        finally
        {
            harmony.UnpatchAll("Sample");
        }
    }
}
