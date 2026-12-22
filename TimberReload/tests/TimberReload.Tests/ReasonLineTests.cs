using System.Linq;
using TimberReload.Core;
using Xunit;

public class ReasonLineTests
{
    [Theory]
    [InlineData("a.png added", ReasonKind.Added, "a.png")]
    [InlineData("my icon.png added", ReasonKind.Added, "my icon.png")]
    [InlineData("old icon.png removed", ReasonKind.Removed, "old icon.png")]
    [InlineData("a.png removed", ReasonKind.Removed, "a.png")]
    [InlineData("a.blueprint.json changed", ReasonKind.Changed, "a.blueprint.json")]
    [InlineData("A.dll rebuilt", ReasonKind.Changed, "A.dll")]
    [InlineData("manifest.json changed, and the game reads it only at startup", ReasonKind.Changed,
        "manifest.json, read only at startup")]
    public void FileReasons_KeepTheNameAndTheirKind(string reason, ReasonKind kind, string text)
    {
        var line = ReasonLine.Parse(reason);
        Assert.Equal(kind, line.Kind);
        Assert.Equal(text, line.Text);
    }

    [Theory]
    [InlineData("and 3 more")]
    [InlineData("Hot reload unavailable: more than code changed.")]
    [InlineData("A previous reload failed partway.")]
    public void OtherReasons_AreNotes(string reason)
    {
        var line = ReasonLine.Parse(reason);
        Assert.Equal(ReasonKind.Note, line.Kind);
        Assert.Equal(reason, line.Text);
    }

    [Fact]
    public void Count_SkipsNotes()
    {
        var reasons = new[] { "Hot reload unavailable: x.", "a.png added", "b.png added", "c.json changed", "d.png removed" };
        var (added, changed, removed) = ReasonLine.Count(reasons);
        Assert.Equal((2, 1, 1), (added, changed, removed));
    }
}
