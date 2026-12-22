using System;
using BeaverCurrents.Core;
using Xunit;

namespace BeaverCurrents.Tests {
  public class WheelCurveTests {

    // The large wheel (5 high): paddles 2 m, radius 2.5 m; full power at 2.5 m/s, torque limit 150%, loading 100%.
    private static WheelCurve Large(bool heldBack = true, float a = WheelBetz.Induction) =>
        new WheelCurve(2.5f, 1.5f, a, heldBack, 2f, 2.5f);

    [Fact]
    public void FullPowerAtTheRatedCurrentInHalfAMetre() {
      Assert.Equal(1f, Large().Power(2.5f, 0.5f), 4);
      Assert.Equal(1f, Large(heldBack: false).Power(2.5f, 0.5f), 4);
      Assert.Equal(1f / 8f, Large().Power(1.25f, 0.5f), 4);
    }

    [Fact]
    public void TorqueLimitIsReachedAtRootOfTheLimitTimesRated() {
      var speed = Large().TorqueLimitSpeed(0.5f);
      Assert.Equal(2.5f * (float) Math.Sqrt(1.5), speed, 3);
      // There the cube rule meets the cap, which has grown with the speed: 1.5 x √1.5.
      Assert.Equal(1.5f * (float) Math.Sqrt(1.5), Large().Power(speed, 0.5f), 3);
      Assert.False(Large().TorqueLimited(speed - 0.05f, 0.5f));
      Assert.True(Large().TorqueLimited(speed + 0.05f, 0.5f));
    }

    [Fact]
    public void PastTheTorqueLimitPowerGrowsInStepWithTheCurrent() {
      var c = Large();
      Assert.Equal(c.Power(4f, 0.5f) / 4f, c.Power(5f, 0.5f) / 5f, 4);
      Assert.Equal(1.5f * 4f / 2.5f, c.Power(4f, 0.5f), 3);
    }

    [Fact]
    public void LighterLoadingGivesLessAtTheRatedCurrent() {
      var a = WheelBetz.InductionForLoading(60f);
      Assert.Equal(WheelBetz.Cp(a) / WheelBetz.BetzLimit, Large(a: a).Power(2.5f, 0.5f), 4);
    }

    [Fact]
    public void MinCurrentIsTheGamesMinimumFlowAheadOfTheWheel() {
      Assert.Equal(0.1f / 0.5f * 1.5f, Large().MinCurrent(0.1f, 0.5f), 4);
      Assert.Equal(0.1f / 0.5f, Large(heldBack: false).MinCurrent(0.1f, 0.5f), 4);
    }

    [Fact]
    public void RateIsMaxOverRatedCubed() {
      Assert.Equal(540f / 15.625f, WheelCurve.Rate(540f, 2.5f), 3);
    }
  }
}
