using BeaverCurrents.Core;
using Xunit;

namespace BeaverCurrents.Tests {
  public class WheelDemandTests {

    [Fact]
    public void ABatteryThatIsNotFullTakesEverything() {
      Assert.Equal(1f, WheelDemand.Share(0, 0, 500f, charging: true));
      Assert.Equal(1f, WheelDemand.Share(100, 400, 500f, charging: true));
    }

    [Fact]
    public void NothingUsedNothingGiven() {
      Assert.Equal(0f, WheelDemand.Share(0, 0, 500f, charging: false));
    }

    [Fact]
    public void WheelsGiveOnlyWhatTheConsumersUse() {
      Assert.Equal(0.4f, WheelDemand.Share(200, 0, 500f, charging: false), 5);
    }

    [Fact]
    public void OtherGeneratorsGoFirst() {
      Assert.Equal(0.2f, WheelDemand.Share(200, 100, 500f, charging: false), 5);
      Assert.Equal(0f, WheelDemand.Share(200, 300, 500f, charging: false));
    }

    [Fact]
    public void ADemandAboveTheWaterTakesItAll() {
      Assert.Equal(1f, WheelDemand.Share(900, 0, 500f, charging: false));
    }

    [Fact]
    public void AWheelGivesAtLeastTheMinimum() {
      Assert.Equal(0.05f, WheelDemand.Share(0, 0, 500f, charging: false, minimum: 0.05f), 5);
      Assert.Equal(0.05f, WheelDemand.Share(200, 300, 500f, charging: false, minimum: 0.05f), 5);
      Assert.Equal(0.4f, WheelDemand.Share(200, 0, 500f, charging: false, minimum: 0.05f), 5);
      Assert.Equal(1f, WheelDemand.Share(0, 0, 500f, charging: false, minimum: 2f));
    }

    [Fact]
    public void NoWaterNoDivisionByZero() {
      Assert.Equal(1f, WheelDemand.Share(200, 0, 0f, charging: false));
    }
  }
}
