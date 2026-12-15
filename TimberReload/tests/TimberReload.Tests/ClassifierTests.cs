using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TimberReload.Core;
using Xunit;

public class ClassifierTests
{
    private static Dictionary<string, string> Snapshot(params (string path, string hash)[] files) =>
        files.ToDictionary(f => f.path, f => f.hash);

    private static readonly Dictionary<string, string> Baseline = Snapshot(
        ("manifest.json", "m1"), ("Scripts/Mod.dll", "d1"), ("Data/Blueprints/A.blueprint.json", "a1"),
        ("Data/Localizations/enUS.csv", "l1"), ("AssetBundles/x_win", "b1"));

    private static Dictionary<string, string> Changed(string path, string hash)
    {
        var copy = new Dictionary<string, string>(Baseline) { [path] = hash };
        if (hash == null)
        {
            copy.Remove(path);
        }

        return copy;
    }

    [Fact]
    public void NothingChanged_NeedsNothing()
    {
        var verdict = ChangeClassifier.Classify(Baseline, new Dictionary<string, string>(Baseline));

        Assert.Equal(ReloadLevel.None, verdict.Level);
        Assert.Empty(verdict.Reasons);
    }

    [Theory]
    [InlineData("Scripts/Mod.dll", "d2", ReloadLevel.Load, true)]
    [InlineData("Data/Blueprints/A.blueprint.json", "a2", ReloadLevel.Load, false)]
    [InlineData("Data/Blueprints/New.blueprint.json", "n", ReloadLevel.Load, false)]
    [InlineData("Data/Blueprints/A.blueprint.json", null, ReloadLevel.Load, false)]
    [InlineData("Scripts/Other.dll", "o", ReloadLevel.Restart, false)]
    [InlineData("Scripts/Mod.dll", null, ReloadLevel.Restart, false)]
    [InlineData("manifest.json", "m2", ReloadLevel.Restart, false)]
    [InlineData("manifest.json", null, ReloadLevel.Restart, false)]
    [InlineData("Data/Localizations/enUS.csv", "l2", ReloadLevel.Load, false)]
    [InlineData("Data/Localizations/ptBR.csv", "l2", ReloadLevel.Load, false)]
    [InlineData("Data/Localizations/enUS.csv", null, ReloadLevel.Load, false)]
    [InlineData("Data/Localizations/Notes.txt", "l2", ReloadLevel.Restart, false)]
    [InlineData("AssetBundles/x_win", "b2", ReloadLevel.Load, false)]
    [InlineData("AssetBundles/x_win", null, ReloadLevel.Load, false)]
    [InlineData("AssetBundles/new_win", "b2", ReloadLevel.Load, false)]
    [InlineData("version-1.0/AssetBundles/new_win.bundle", "b2", ReloadLevel.Load, false)]
    [InlineData("AssetBundles/Mod.dll", "b2", ReloadLevel.Restart, false)]
    [InlineData("AssetBundles/manifest.json", "b2", ReloadLevel.Restart, false)]
    [InlineData("Data/AssetBundles/new_win", "b2", ReloadLevel.Restart, false)]
    [InlineData("AssetBundles/Localizations/enUS.csv", "l2", ReloadLevel.Restart, false)]
    [InlineData("Data/Model.obj", "m2", ReloadLevel.Restart, false)]
    public void EachChange_NeedsItsAction(string path, string hash, ReloadLevel level, bool dll)
    {
        var verdict = ChangeClassifier.Classify(Baseline, Changed(path, hash));

        Assert.Equal(level, verdict.Level);
        Assert.Equal(dll, verdict.DllChanged);
        Assert.Contains(Path.GetFileName(path), Assert.Single(verdict.Reasons));
    }

    [Fact]
    public void HighestLevelWins()
    {
        var current = Changed("Scripts/Mod.dll", "d2");
        current["Data/Blueprints/New.blueprint.json"] = "n";
        current["manifest.json"] = "m2";

        var verdict = ChangeClassifier.Classify(Baseline, current);

        Assert.Equal(ReloadLevel.Restart, verdict.Level);
        Assert.True(verdict.DllChanged);
        Assert.False(verdict.RescanAssets);
        Assert.False(verdict.ReloadLocales);
        Assert.Equal(3, verdict.Reasons.Count);
    }

    [Theory]
    [InlineData("Data/Blueprints/New.blueprint.json")]
    [InlineData("Data/Icons/Icon.png")]
    [InlineData("Data/Icons/Icon.jpg")]
    [InlineData("Data/Models/Building.timbermesh")]
    [InlineData("Data/Icons/Icon.png.meta.json")]
    public void ALooseAssetRename_RequiresAnIndexRefreshAndLoad(string oldPath)
    {
        var newPath = oldPath.Replace("Data/", "NewData/");
        var verdict = ChangeClassifier.Classify(Snapshot((oldPath, "asset")), Snapshot((newPath, "asset")));

        Assert.Equal(ReloadLevel.Load, verdict.Level);
        Assert.True(verdict.RescanAssets);
        Assert.False(verdict.CodeOnly);
        Assert.False(verdict.DllChanged);
        Assert.Equal(2, verdict.Reasons.Count);
    }

    [Fact]
    public void UpdatingAnExistingAsset_DoesNotRequireAnIndexRefresh()
    {
        var verdict = ChangeClassifier.Classify(Baseline, Changed("Data/Blueprints/A.blueprint.json", "a2"));

        Assert.Equal(ReloadLevel.Load, verdict.Level);
        Assert.False(verdict.RescanAssets);
        Assert.False(verdict.ReloadLocales);
    }

    [Theory]
    [InlineData("Data/Localizations/enUS.csv", "l2", false)]
    [InlineData("Data/Localizations/enUS.csv", null, true)]
    [InlineData("Data/Localizations/ptBR.csv", "new", true)]
    public void LocaleCsvChanges_ReloadTheLanguageAndRescanOnlyWhenPathsChange(string path, string hash, bool rescan)
    {
        var verdict = ChangeClassifier.Classify(Baseline, Changed(path, hash));

        Assert.Equal(ReloadLevel.Load, verdict.Level);
        Assert.True(verdict.ReloadLocales);
        Assert.Equal(rescan, verdict.RescanAssets);
        Assert.False(verdict.CodeOnly);
    }

    [Fact]
    public void ALocaleAndRebuiltDll_BothApplyOnLoad()
    {
        var current = Changed("Scripts/Mod.dll", "d2");
        current["Data/Localizations/enUS.csv"] = "l2";

        var verdict = ChangeClassifier.Classify(Baseline, current);

        Assert.Equal(ReloadLevel.Load, verdict.Level);
        Assert.True(verdict.DllChanged);
        Assert.True(verdict.ReloadLocales);
        Assert.False(verdict.CodeOnly);
    }

    [Fact]
    public void ABundleAndItsUnityManifest_UseTheGamesSceneReload()
    {
        var current = Changed("AssetBundles/x_win", "b2");
        current["AssetBundles/x_win.manifest"] = "manifest";
        var verdict = ChangeClassifier.Classify(Baseline, current);

        Assert.Equal(ReloadLevel.Load, verdict.Level);
        Assert.False(verdict.RescanAssets);
        Assert.False(verdict.CodeOnly);
        Assert.False(verdict.DllChanged);
        Assert.Contains("x_win", Assert.Single(verdict.Reasons));
        Assert.Equal(ReloadLevel.None, ChangeClassifier.Classify(Baseline,
            Changed("AssetBundles/x_win.manifest", "manifest")).Level);
    }

    [Fact]
    public void Settle_NeedsTwoEqualObservations()
    {
        var detector = new SettleDetector();
        var a = Snapshot(("f", "1"));
        var b = Snapshot(("f", "2"));

        Assert.False(detector.Observe(a));
        Assert.False(detector.Observe(b));
        Assert.True(detector.Observe(Snapshot(("f", "2"))));
        Assert.False(detector.Observe(null));
        Assert.False(detector.Observe(b));
    }

    private static string TempMod()
    {
        var dir = Directory.CreateTempSubdirectory("timberreload").FullName;
        Directory.CreateDirectory(Path.Combine(dir, "Scripts"));
        File.WriteAllText(Path.Combine(dir, "manifest.json"), "{}");
        File.WriteAllText(Path.Combine(dir, "Scripts", "Mod.dll"), "one");
        File.WriteAllText(Path.Combine(dir, "Scripts", "Mod.pdb"), "symbols");
        return dir;
    }

    [Fact]
    public void Take_ListsFilesWithoutSymbolsAndSeesNewContent()
    {
        var dir = TempMod();
        var before = ModSnapshot.Take(dir);
        File.WriteAllText(Path.Combine(dir, "Scripts", "Mod.dll"), "other content");
        var after = ModSnapshot.Take(dir);
        Directory.Delete(dir, true);

        Assert.Equal(new[] { "Scripts/Mod.dll", "manifest.json" }, before.Keys.OrderBy(k => k, StringComparer.Ordinal));
        Assert.NotEqual(before["Scripts/Mod.dll"], after["Scripts/Mod.dll"]);
        Assert.Equal(before["manifest.json"], after["manifest.json"]);
    }

    [Fact]
    public void Take_ReturnsNullWhileAFileIsLocked()
    {
        var dir = TempMod();
        using (new FileStream(Path.Combine(dir, "Scripts", "Mod.dll"), FileMode.Open, FileAccess.Write, FileShare.None))
        {
            Assert.Null(ModSnapshot.Take(dir));
        }

        Directory.Delete(dir, true);
    }

    [Theory]
    [InlineData("Scripts/Mod.dll", true)]
    [InlineData("Data/Blueprints/A.blueprint.json", false)]
    public void OnlyRebuiltDlls_CanBeHotReloaded(string changed, bool expected)
    {
        Assert.Equal(expected, ChangeClassifier.Classify(Baseline, Changed(changed, "new")).CodeOnly);
    }

    [Fact]
    public void ADllAndData_CannotBeHotReloaded()
    {
        var current = Changed("Scripts/Mod.dll", "d2");
        current["Data/Blueprints/A.blueprint.json"] = "a2";

        Assert.False(ChangeClassifier.Classify(Baseline, current).CodeOnly);
    }
}
