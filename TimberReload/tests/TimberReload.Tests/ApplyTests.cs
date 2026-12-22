using System.IO;
using System.Linq;
using TimberReload.Core;
using Xunit;

public class ApplyTests
{
    private static string TempMod()
    {
        var dir = Directory.CreateTempSubdirectory("timberreload").FullName;
        File.WriteAllText(Path.Combine(dir, "Mod.dll"), "checked build");
        return dir;
    }

    [Fact]
    public void ReadChecked_GivesTheBytesThePollSaw()
    {
        var dir = TempMod();
        var bytes = ModSnapshot.ReadChecked(dir, "Mod.dll", ModSnapshot.Take(dir));
        Directory.Delete(dir, true);

        Assert.Equal("checked build", System.Text.Encoding.UTF8.GetString(bytes));
    }

    [Fact]
    public void ReadChecked_RefusesAFileRebuiltSinceThePoll()
    {
        var dir = TempMod();
        var seen = ModSnapshot.Take(dir);
        File.WriteAllText(Path.Combine(dir, "Mod.dll"), "a newer build");

        Assert.Throws<BuildInProgressException>(() => ModSnapshot.ReadChecked(dir, "Mod.dll", seen));
        Directory.Delete(dir, true);
    }

    [Fact]
    public void ReadChecked_RefusesAFileBeingWritten()
    {
        var dir = TempMod();
        var seen = ModSnapshot.Take(dir);
        using (new FileStream(Path.Combine(dir, "Mod.dll"), FileMode.Open, FileAccess.Write, FileShare.None))
        {
            Assert.Throws<BuildInProgressException>(() => ModSnapshot.ReadChecked(dir, "Mod.dll", seen));
        }

        Directory.Delete(dir, true);
    }

    [Fact]
    public void Load_AppliesEveryLoadableChange_PostponedOnesToo()
    {
        var changes = new[]
        {
            (name: "postponed", level: ReloadLevel.Load),
            (name: "shown", level: ReloadLevel.Load),
            (name: "needs restart", level: ReloadLevel.Restart),
        };

        var applied = Selection.ToApply(changes, c => c.level);

        Assert.Equal(new[] { "postponed", "shown" }, applied.Select(c => c.name));
    }
}
