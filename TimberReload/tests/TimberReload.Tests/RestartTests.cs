using System;
using System.Linq;
using TimberReload.Core;
using Xunit;

public class RestartTests
{
    [Fact]
    public void Arguments_ReplaceTheSaveOfThisRun_AndKeepTheRest()
    {
        var args = RestartCommand.Arguments(
            new[] { "C:\\Game\\Timberborn.exe", "-experimental", "-saveName", "Old", "-settlementName", "Old Town" },
            "New", "New Town");

        Assert.Equal(new[] { "-experimental", "-skipModManager", "-saveName", "New", "-settlementName", "New Town" }, args);
    }

    [Fact]
    public void Arguments_WithoutASave_DropTheOldOneAndOpenTheMenu()
    {
        var args = RestartCommand.Arguments(
            new[] { "Timberborn.exe", "-saveName", "Old", "-settlementName", "Town", "-popupwindow" }, null, null);

        Assert.Equal(new[] { "-popupwindow", "-skipModManager" }, args);
    }

    [Fact]
    public void Arguments_OfAPlainLaunch_JustGetTheSave()
    {
        var args = RestartCommand.Arguments(new[] { "Timberborn.exe" }, "Save 1", "Town");

        Assert.Equal(new[] { "-skipModManager", "-saveName", "Save 1", "-settlementName", "Town" }, args);
    }

    [Fact]
    public void Arguments_SkipTheModWindowOnce()
    {
        var args = RestartCommand.Arguments(new[] { "Timberborn.exe", "-skipModManager" }, "S", "T");

        Assert.Single(args, a => a == "-skipModManager");
    }

    [Theory]
    [InlineData("C:\\Docs\\Timberborn\\Saves", "C:\\Docs\\Timberborn", false, true)]
    [InlineData("c:\\docs\\timberborn\\saves\\", "C:\\Docs\\Timberborn", false, true)]
    [InlineData("C:\\Docs\\Timberborn\\ExperimentalSaves", "C:\\Docs\\Timberborn", true, true)]
    [InlineData("C:\\Docs\\Timberborn\\ExperimentalSaves", "C:\\Docs\\Timberborn", false, false)]
    [InlineData("C:\\Docs\\Timberborn\\Saves", "C:\\Docs\\Timberborn", true, false)]
    [InlineData("D:\\Elsewhere\\Saves", "C:\\Docs\\Timberborn", false, false)]
    [InlineData(null, "C:\\Docs\\Timberborn", false, false)]
    public void TheGameCanOnlyOpenSavesFromItsOwnFolder(string saveDirectory, string userData, bool experimental,
        bool expected)
    {
        Assert.Equal(expected, RestartCommand.CanOpen(saveDirectory, userData, experimental));
    }

    [Fact]
    public void Script_WaitsForTheGameToExit_ThenStartsItWithTheArguments()
    {
        var script = RestartCommand.Script(4242, "C:\\Game Dir\\Timberborn.exe",
            new[] { "-saveName", "My Save", "-settlementName", "Ana's Colony" });

        var lines = script.Split(new[] { "\r\n" }, StringSplitOptions.RemoveEmptyEntries);
        Assert.Contains(lines, l => l.Contains("\"PID eq 4242\""));
        var start = Array.FindIndex(lines, l => l.StartsWith("start ", StringComparison.Ordinal));
        Assert.True(start > Array.FindIndex(lines, l => l.Contains("PID eq 4242")));
        Assert.Equal(
            "start \"\" \"C:\\Game Dir\\Timberborn.exe\" \"-saveName\" \"My Save\" \"-settlementName\" \"Ana's Colony\"",
            lines[start]);
    }

    [Fact]
    public void Script_KeepsPercentSignsLiteral()
    {
        var script = RestartCommand.Script(1, "C:\\G\\T.exe", new[] { "-saveName", "100%" });

        Assert.Contains("\"100%%\"", script);
    }

    [Fact]
    public void Script_RefusesAQuoteInAnArgument()
    {
        Assert.Throws<ArgumentException>(() =>
            RestartCommand.Script(1, "C:\\G\\T.exe", new[] { "-saveName", "say \"hi\"" }));
    }
}
