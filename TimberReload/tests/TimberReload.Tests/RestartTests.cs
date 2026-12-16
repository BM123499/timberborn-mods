using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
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

    // Run for real: the game refuses to start while the old one is still there.
    [Fact]
    public void WaitThenStart_StartsOnlyOnceTheProcessIsGone()
    {
        var marker = Path.Combine(Path.GetTempPath(), "TimberReload test (" + Guid.NewGuid().ToString("N") + ") & more");
        var cmd = Environment.GetEnvironmentVariable("ComSpec");
        using var old = Process.Start(new ProcessStartInfo("ping", "-n 30 127.0.0.1")
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true });
        try
        {
            using var waiter = Process.Start(new ProcessStartInfo(cmd,
                    RestartCommand.WaitThenStart(old.Id, cmd, new[] { "/c", "mkdir", marker }))
                { UseShellExecute = false, CreateNoWindow = true });

            Thread.Sleep(3000);
            Assert.False(Directory.Exists(marker), "started while the old process was running");
            old.Kill();

            Assert.True(SpinWait.SpinUntil(() => Directory.Exists(marker), 15000), "never started");
            Assert.True(waiter.WaitForExit(10000), "the waiting command stayed behind");
        }
        finally
        {
            if (!old.HasExited)
            {
                old.Kill();
            }

            if (Directory.Exists(marker))
            {
                Directory.Delete(marker);
            }
        }
    }

    [Fact]
    public void WaitThenStart_RefusesAQuoteInAnArgument()
    {
        Assert.Throws<ArgumentException>(() =>
            RestartCommand.WaitThenStart(1, "C:\\G\\T.exe", new[] { "say \"hi\"" }));
    }
}
