using System.Linq;
using TimberReload.Core;
using Xunit;

public class PanelViewTests
{
    private static ModChange Load(string name, bool later = false) =>
        new ModChange(name, ReloadLevel.Load, new[] { name + ".dll rebuilt" }, later);

    private static ModChange Restart(string name, bool later = false) =>
        new ModChange(name, ReloadLevel.Restart, new[] { "enUS.csv changed" }, later);

    private static PanelView View(ModChange[] mods, bool inGame = true, bool neverSaved = false, bool ready = true,
        string message = null, bool canRestart = false) =>
        PanelView.Build(mods, inGame, neverSaved, ready, message, canRestart);

    [Fact]
    public void NothingChanged_NoPanel()
    {
        Assert.False(View(new ModChange[0]).Visible);
    }

    [Fact]
    public void InGame_OffersLoad()
    {
        var view = View(new[] { Load("A") });

        Assert.Equal("Load 1 mod", view.LoadText);
        Assert.True(view.LoadEnabled);
        Assert.Equal("Later", view.LaterText);
        Assert.Null(view.Note);
    }

    [Fact]
    public void RestartMod_DoesNotStopTheOthersFromLoading()
    {
        var view = View(new[] { Load("A"), Restart("B"), Load("C") });

        Assert.Equal("Load 2 mods", view.LoadText);
        Assert.Equal("B needs a restart.", view.Note);
    }

    [Fact]
    public void OnlyRestarts_NothingToLoad()
    {
        var view = View(new[] { Restart("A"), Restart("B") });

        Assert.Null(view.LoadText);
        Assert.Equal("A, B need a restart.", view.Note);
    }

    [Fact]
    public void MainMenu_Applies()
    {
        var view = View(new[] { Load("A") }, inGame: false);

        Assert.Equal("Apply 1 mod", view.LoadText);
    }

    [Fact]
    public void GameNotOpenedFromASave_LoadIsOff()
    {
        var view = View(new[] { Load("A") }, neverSaved: true);

        Assert.False(view.LoadEnabled);
        Assert.Equal("Load is off: this game wasn't opened from a save.", view.Note);
    }

    [Fact]
    public void ReloadingUnavailable_NoLoad()
    {
        Assert.Null(View(new[] { Load("A") }, ready: false).LoadText);
    }

    [Fact]
    public void Message_ShowsWithNothingToLoad()
    {
        var view = View(new ModChange[0], message: "Applied");

        Assert.True(view.Visible);
        Assert.Equal("Applied", view.Message);
        Assert.Equal("OK", view.LaterText);
    }

    [Fact]
    public void AllPutOff_ShrinksToATab()
    {
        var view = View(new[] { Load("A", later: true), Restart("B", later: true) });

        Assert.True(view.Collapsed);
        Assert.Equal("Timber Reload · 2", view.TabText);
    }

    [Theory]
    [InlineData(false, null)]
    [InlineData(true, "Not applied")]
    public void ANewBuildOrAMessage_OpensItAgain(bool otherPutOff, string message)
    {
        var view = View(new[] { Load("A", later: true), Load("B", later: otherPutOff) }, message: message);

        Assert.False(view.Collapsed);
        Assert.Equal(2, view.Mods.Count);
    }

    [Fact]
    public void LongReasonLists_AreCut()
    {
        var reasons = Enumerable.Range(1, 12).Select(i => $"file{i} changed").ToArray();
        var view = View(new[] { new ModChange("A", ReloadLevel.Load, reasons, false) });

        Assert.Equal(reasons.Take(10).Append("and 2 more"), view.Mods[0].Reasons);
    }

    [Fact]
    public void AnOpenedMod_StaysOpenWhenItsReasonsAreCut()
    {
        var reasons = Enumerable.Range(1, 12).Select(i => $"file{i} changed").ToArray();

        var view = View(new[] { new ModChange("A", ReloadLevel.Load, reasons, false, open: true), Load("B") });

        Assert.True(view.Mods[0].Open);
        Assert.False(view.Mods[1].Open);
    }

    private static ModChange CompatibleBuild(string name) =>
        new ModChange(name, ReloadLevel.Load, new[] { name + ".dll rebuilt" }, false, canHotReload: true);

    [Fact]
    public void CompatibleBuilds_OfferHotReload_AlsoInAGameNeverSaved()
    {
        var view = View(new[] { Load("A"), CompatibleBuild("B") });
        Assert.True(view.HotReload);
        Assert.False(view.Mods[0].CanHotReload);
        Assert.True(view.Mods[1].CanHotReload);
        Assert.True(View(new[] { CompatibleBuild("A") }, neverSaved: true).HotReload);
    }

    [Fact]
    public void NoHotReload_WithoutACompatibleBuildInARunningGame()
    {
        Assert.False(View(new[] { Load("A"), Restart("B") }).HotReload);
        Assert.False(View(new[] { CompatibleBuild("A") }, inGame: false).HotReload);
        Assert.False(View(new[] { CompatibleBuild("A") }, ready: false).HotReload);
    }

    [Fact]
    public void IncompatibleCodeBuild_StillOffersLoad()
    {
        var change = new ModChange("A", ReloadLevel.Load,
            new[] { "Hot reload unavailable: new or changed field C.Added.", "A.dll rebuilt" }, false, open: true);
        var view = View(new[] { change });

        Assert.False(view.HotReload);
        Assert.Equal("Load 1 mod", view.LoadText);
        Assert.Equal(change.Reasons, view.Mods[0].Reasons);
    }

    [Fact]
    public void RestartMod_OffersRestart_WhenTheGameCanRestart()
    {
        var view = View(new[] { Load("A"), Restart("B") }, canRestart: true);

        Assert.Equal("Restart", view.RestartText);
        Assert.Equal("Load 1 mod", view.LoadText);
    }

    [Fact]
    public void RestartMod_NoRestartButton_WhenTheGameCannotRestart()
    {
        Assert.Null(View(new[] { Restart("B") }, canRestart: false).RestartText);
    }

    [Fact]
    public void OnlyLoadable_NoRestartButton()
    {
        Assert.Null(View(new[] { Load("A") }, canRestart: true).RestartText);
    }

    [Fact]
    public void Restart_TakesTheHotReloadButtonsPlace()
    {
        var hot = new ModChange("A", ReloadLevel.Load, new[] { "A.dll rebuilt" }, false, canHotReload: true);

        Assert.True(View(new[] { hot }, canRestart: true).HotReload);
        Assert.False(View(new[] { hot, Restart("B") }, canRestart: true).HotReload);
    }
}
