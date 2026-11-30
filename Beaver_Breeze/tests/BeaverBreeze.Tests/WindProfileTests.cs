using BeaverBreeze.Core;
using Xunit;

namespace BeaverBreeze.Tests {
  public class WindProfileTests {

    [Fact]
    public void Target_IncreasesWithHeight() {
      Assert.Equal(0.45f, WindProfile.Target(1f, 0f, 10f), 4);
      Assert.Equal(1f, WindProfile.Target(1f, 10f, 10f), 4);
      Assert.True(WindProfile.Target(1f, 5f, 10f) > WindProfile.Target(1f, 2f, 10f));
    }

    [Fact]
    public void Target_ScalesWithGlobalWind() {
      Assert.Equal(0.5f * WindProfile.Target(1f, 3f, 10f), WindProfile.Target(0.5f, 3f, 10f), 4);
    }

  }
}
