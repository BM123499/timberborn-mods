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

    [Theory]
    [InlineData(new[] { "-saveName", "Save1" }, "-saveName Save1")]
    [InlineData(new[] { "-settlementName", "Ana's Colony" }, "-settlementName \"Ana's Colony\"")]
    [InlineData(new[] { "100%&^" }, "100%&^")]
    [InlineData(new[] { "" }, "\"\"")]
    [InlineData(new[] { "say \"hi\"" }, "\"say \\\"hi\\\"\"")]
    [InlineData(new[] { "C:\\x y\\" }, "\"C:\\x y\\\\\"")]
    [InlineData(new[] { "a\\\"b" }, "\"a\\\\\\\"b\"")]
    [InlineData(new[] { "C:\\plain\\" }, "C:\\plain\\")]
    public void CommandLine_ReachesTheGameAsTheSameArguments(string[] arguments, string expected)
    {
        Assert.Equal(expected, RestartCommand.CommandLine(arguments));
    }
}
