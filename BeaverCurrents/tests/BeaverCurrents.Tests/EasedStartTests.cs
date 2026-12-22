using BeaverCurrents.Core;
using Xunit;

namespace BeaverCurrents.Tests {
  public class EasedStartTests {

    [Fact]
    public void StartsAtTheStartShareAndReachesFullOnTheDay() {
      Assert.Equal(0.5f, EasedStart.Multiplier(1f, 0.5f, 30f), 4);
      Assert.Equal(0.75f, EasedStart.Multiplier(15.5f, 0.5f, 30f), 4);
      Assert.Equal(1f, EasedStart.Multiplier(30f, 0.5f, 30f), 4);
      Assert.Equal(1f, EasedStart.Multiplier(200f, 0.5f, 30f), 4);
    }

    [Fact]
    public void GrowsEveryDay() {
      var last = 0f;
      for (var day = 1f; day <= 40f; day += 0.25f) {
        var m = EasedStart.Multiplier(day, 0.2f, 40f);
        Assert.True(m > last || m == 1f);
        last = m;
      }
    }

    [Fact]
    public void NeverKeepsTheStartShare() {
      Assert.Equal(0.4f, EasedStart.Multiplier(1f, 0.4f, float.PositiveInfinity), 4);
      Assert.Equal(0.4f, EasedStart.Multiplier(5000f, 0.4f, float.PositiveInfinity), 4);
    }

    [Fact]
    public void OddInputsStayInRange() {
      Assert.Equal(0.3f, EasedStart.Multiplier(0f, 0.3f, 10f), 4);
      Assert.Equal(1f, EasedStart.Multiplier(5f, 0.3f, 1f), 4);
      Assert.Equal(0f, EasedStart.Multiplier(1f, -2f, 10f), 4);
    }
  }
}
