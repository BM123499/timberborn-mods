using BeaverCurrents.Core;
using Xunit;

namespace BeaverCurrents.Tests {
  public class WheelDemandTests {

    private static readonly float[] One = { 500f };
    private static readonly float[] NoMinimum = { 0f };

    private static float Share(int demand, int others, float[] available, float[] minimum, bool charging = false) =>
        WheelDemand.Share(demand, others, available, minimum, charging);

    [Fact]
    public void ABatteryThatIsNotFullTakesEverything() {
      Assert.Equal(1f, Share(0, 0, One, NoMinimum, charging: true));
      Assert.Equal(1f, Share(100, 400, One, NoMinimum, charging: true));
    }

    [Fact]
    public void NothingUsedNothingGiven() {
      Assert.Equal(0f, Share(0, 0, One, NoMinimum));
    }

    [Fact]
    public void WheelsGiveOnlyWhatTheConsumersUse() {
      Assert.Equal(0.4f, Share(200, 0, One, NoMinimum), 4);
    }

    [Fact]
    public void OtherGeneratorsGoFirst() {
      Assert.Equal(0.2f, Share(200, 100, One, NoMinimum), 4);
      Assert.Equal(0f, Share(200, 300, One, NoMinimum));
    }

    [Fact]
    public void ADemandAboveTheWaterTakesItAll() {
      Assert.Equal(1f, Share(900, 0, One, NoMinimum));
    }

    [Fact]
    public void NoWaterNoDivisionByZero() {
      Assert.Equal(1f, Share(200, 0, new[] { 0f }, NoMinimum));
    }

    [Fact]
    public void AWheelGivesAtLeastItsMinimum() {
      Assert.Equal(0f, Share(0, 0, One, new[] { 0.05f }));
      Assert.Equal(0.05f, WheelDemand.WheelShare(0f, 0.05f), 5);
      Assert.Equal(0.4f, WheelDemand.WheelShare(Share(200, 0, One, new[] { 0.05f }), 0.05f), 4);
      Assert.Equal(1f, WheelDemand.WheelShare(0f, 2f));
    }

    [Fact]
    public void TheOtherWheelsGiveOnlyWhatTheMinimumsLeave() {
      // Two wheels of 500 hp, one held at 60% at least: it gives 300 of the 400 used, the other the last 100.
      var available = new[] { 500f, 500f };
      var minimum = new[] { 0.6f, 0f };
      var s = Share(400, 0, available, minimum);
      Assert.Equal(0.2f, s, 3);
      Assert.Equal(400f, WheelDemand.Given(s, available, minimum), 0);
      // Past the minimum both give the same share.
      s = Share(800, 0, available, minimum);
      Assert.Equal(0.8f, s, 3);
    }

    [Fact]
    public void MinimumsAboveTheDemandAreStillGiven() {
      var available = new[] { 500f, 500f };
      var minimum = new[] { 0.6f, 0f };
      Assert.Equal(0f, Share(100, 0, available, minimum));
      Assert.Equal(300f, WheelDemand.Given(0f, available, minimum), 0);
    }
  }
}
