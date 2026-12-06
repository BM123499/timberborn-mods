using System.Globalization;
using BeaverCurrents.Core;
using Xunit;

namespace BeaverCurrents.Tests {
  public class SettingsSnapshotTests {

    [Fact]
    public void Entries_RoundTrip() {
      var a = new SettingsSnapshot();
      a.SetInt("ModSetting.BeaverCurrents.X.Speed", 200);
      a.SetBool("ModSetting.BeaverCurrents.X.Smog", false);
      a.SetFloat("ModSetting.BeaverCurrents.X.Scale", 0.125f);
      a.SetString("ModSetting.BeaverCurrents.X.Text", "a=b");
      var b = SettingsSnapshot.FromEntries(a.ToEntries());
      Assert.Equal(4, b.Count);
      Assert.True(b.TryGetInt("ModSetting.BeaverCurrents.X.Speed", out var speed));
      Assert.Equal(200, speed);
      Assert.True(b.TryGetBool("ModSetting.BeaverCurrents.X.Smog", out var smog));
      Assert.False(smog);
      Assert.True(b.TryGetFloat("ModSetting.BeaverCurrents.X.Scale", out var scale));
      Assert.Equal(0.125f, scale);
      Assert.True(b.TryGetString("ModSetting.BeaverCurrents.X.Text", out var text));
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
