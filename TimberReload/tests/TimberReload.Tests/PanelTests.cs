using System.Collections.Generic;
using TimberReload.Core;
using Xunit;

public class PanelTests
{
    private readonly List<string> _calls = new List<string>();

    private Hold<string> NewHold() => new Hold<string>(t => _calls.Add("take " + t), t => _calls.Add("release " + t));

    [Fact]
    public void Hold_TakesOnce_HoweverOftenItIsAsked()
    {
        var hold = NewHold();

        hold.Set("game");
        hold.Set("game");

        Assert.Equal(new[] { "take game" }, _calls);
    }

    [Fact]
    public void Hold_ReleasesOnce_AndOnlyWhatItTook()
    {
        var hold = NewHold();

        hold.Set(null);
        hold.Set("game");
        hold.Set(null);
        hold.Set(null);

        Assert.Equal(new[] { "take game", "release game" }, _calls);
    }

    [Fact]
    public void Hold_MovesToTheNewScene()
    {
        var hold = NewHold();

        hold.Set("menu");
        hold.Set("game");

        Assert.Equal(new[] { "take menu", "release menu", "take game" }, _calls);
    }

    [Theory]
    // over the panel, button held, already blocking -> block
    [InlineData(true, false, false, true)]
    [InlineData(false, false, false, false)]
    [InlineData(false, false, true, false)]
    // A drag that started on the map keeps its release.
    [InlineData(true, true, false, false)]
    // A press that started on the panel stays blocked.
    [InlineData(true, true, true, true)]
    public void PointerBlocksTheGame(bool over, bool held, bool blocking, bool expected)
    {
        Assert.Equal(expected, PanelRules.Blocks(over, held, blocking));
    }

    [Fact]
    public void ReasonLines_NameTheirMod_AndStopAtTheLimit()
    {
        var changes = new[]
        {
            ("Beaver Currents", (IReadOnlyList<string>)new[] { "BeaverCurrents.dll rebuilt", "a.json added" }),
            ("Building Rules", new[] { "BuildingRules.dll rebuilt" }),
        };

        var lines = PanelRules.ReasonLines(changes, 2);

        Assert.Equal(new[] { "Beaver Currents: BeaverCurrents.dll rebuilt", "Beaver Currents: a.json added" }, lines);
    }
}
