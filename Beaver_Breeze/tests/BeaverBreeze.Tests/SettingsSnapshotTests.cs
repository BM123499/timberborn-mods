using System.Globalization;
using BeaverBreeze.Core;
using Xunit;

namespace BeaverBreeze.Tests {
  public class SettingsSnapshotTests {

    [Fact]
    public void Entries_RoundTrip() {
      var a = new SettingsSnapshot();
      a.SetInt("ModSetting.BeaverBreeze.X.Speed", 200);
      a.SetBool("ModSetting.BeaverBreeze.X.Smog", false);
      a.SetFloat("ModSetting.BeaverBreeze.X.Scale", 0.125f);
      a.SetString("ModSetting.BeaverBreeze.X.Text", "a=b");
      var b = SettingsSnapshot.FromEntries(a.ToEntries());
      Assert.Equal(4, b.Count);
      Assert.True(b.TryGetInt("ModSetting.BeaverBreeze.X.Speed", out var speed));
      Assert.Equal(200, speed);
      Assert.True(b.TryGetBool("ModSetting.BeaverBreeze.X.Smog", out var smog));
      Assert.False(smog);
      Assert.True(b.TryGetFloat("ModSetting.BeaverBreeze.X.Scale", out var scale));
      Assert.Equal(0.125f, scale);
      Assert.True(b.TryGetString("ModSetting.BeaverBreeze.X.Text", out var text));
      Assert.Equal("a=b", text);
    }

    [Fact]
    public void Floats_IgnoreTheCulture() {
      var previous = CultureInfo.CurrentCulture;
      try {
        CultureInfo.CurrentCulture = new CultureInfo("de-DE");
        var a = new SettingsSnapshot();
        a.SetFloat("k", 1.5f);
        Assert.Equal("k=1.5", Assert.Single(a.ToEntries()));
        Assert.True(SettingsSnapshot.FromEntries(new[] { "k=2.25" }).TryGetFloat("k", out var v));
        Assert.Equal(2.25f, v);
      } finally {
        CultureInfo.CurrentCulture = previous;
      }
    }

    [Fact]
    public void MissingOrBadValues_AreNotRead() {
      var s = SettingsSnapshot.FromEntries(new[] { "n=abc", "b=maybe", "=orphan", "noequals", null });
      Assert.Equal(2, s.Count);
      Assert.False(s.TryGetInt("n", out _));
      Assert.False(s.TryGetBool("b", out _));
      Assert.False(s.TryGetInt("missing", out _));
      Assert.False(s.Has("noequals"));
    }
  }
}
