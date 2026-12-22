using System;
using BeaverCurrents.Core;
using Xunit;

namespace BeaverCurrents.Tests {
  public class WheelBetzTests {

    [Fact]
    public void CpPeaksAtTheBetzLimitAtOneThird() {
      Assert.Equal(WheelBetz.BetzLimit, WheelBetz.Cp(1f / 3f), 5);
      Assert.True(WheelBetz.Cp(0.3f) < WheelBetz.BetzLimit);
      Assert.True(WheelBetz.Cp(0.36f) < WheelBetz.BetzLimit);
      Assert.Equal(0f, WheelBetz.Cp(0f));
    }

    [Fact]
    public void CtAtOneThirdIsEightNinths() => Assert.Equal(8f / 9f, WheelBetz.Ct(1f / 3f), 5);

    [Fact]
    public void FreeStreamUndoesTheSlowdown() => Assert.Equal(3f, WheelBetz.FreeStream(2f, 1f / 3f), 5);

    [Fact]
    public void HeadLossIsCtTimesTheFreeStreamHead() {
      // 4a/(1-a) v^2/2g = Ct U^2/2g with U = v/(1-a).
      const float a = 1f / 3f, v = 1.82f;
      var u = WheelBetz.FreeStream(v, a);
      Assert.Equal(WheelBetz.Ct(a) * u * u / (2f * WheelBetz.Gravity), WheelBetz.HeadLoss(a, v), 5);
      // CurrentsLab lane at full load (tools/wheel_betz_1d.js): v 1.82 m/s -> 0.338 m.
      Assert.Equal(0.338f, WheelBetz.HeadLoss(a, v), 2);
      Assert.Equal(0f, WheelBetz.HeadLoss(a, 0f));
    }

    [Fact]
    public void SmoothMovesHalfway() => Assert.Equal(0.3f, WheelBetz.Smooth(0.2f, 0.4f), 5);

    [Fact]
    public void SpeedIsFlowOverDepthWithAFloor() {
      Assert.Equal(2.5f, WheelBetz.Speed(1f, 0.4f), 5);
      Assert.Equal(2.5f, WheelBetz.Speed(-1f, 0.4f), 5);
      Assert.Equal(1f / WheelBetz.MinDepth, WheelBetz.Speed(1f, 0f), 3);
    }

    [Fact]
    public void PowerFractionIsTheCappedCubeTimesDepth() {
      const float a = WheelBetz.Induction;
      Assert.Equal(1f, WheelBetz.PowerFraction(2.7f, 0.5f, a, 2.7f, 1.5f), 4);
      Assert.Equal(0.125f, WheelBetz.PowerFraction(1.35f, 0.5f, a, 2.7f, 1.5f), 4);
      Assert.Equal(0.25f, WheelBetz.PowerFraction(1.35f, 1f, a, 2.7f, 1.5f), 4);
      Assert.Equal(1.5f, WheelBetz.PowerFraction(5f, 0.5f, a, 2.7f, 1.5f), 4);
      Assert.Equal(0f, WheelBetz.PowerFraction(0f, 0.5f, a, 2.7f, 1.5f));
      Assert.Equal(0f, WheelBetz.PowerFraction(2.7f, 0f, a, 2.7f, 1.5f));
    }

    [Fact]
    public void WheelTurnsWithTheMiddleOfItsWetPaddles() {
      // Radius 1.5 m, 1 m wet from the base: the push acts at 0.5 m, 1 m from the axle, so 1 m/s turns it at 1 rad/s.
      Assert.Equal(0.5f, WheelBetz.PaddleWetMiddle(0f, 1.2f, 0f, 1f), 5);
      Assert.Equal(1f, WheelBetz.TurningRate(1f, 0.5f, 1.5f), 5);
      Assert.Equal(1f / 1.25f, WheelBetz.TurningRate(1f, 0.25f, 1.5f), 5);
      // Floor below the base: only the water above the base counts, its middle measured from the base.
      Assert.Equal(0.25f, WheelBetz.PaddleWetMiddle(-1f, 1.5f, 0f, 1f), 5);
      // Floor above the base (0.5 m of water on a floor 1 m up, paddles 2 m): the water sits at 1-1.5 m, middle 1.25 m.
      Assert.Equal(0.5f, WheelBetz.PaddleWetHeight(1f, 0.5f, 0f, 2f), 5);
      Assert.Equal(1.25f, WheelBetz.PaddleWetMiddle(1f, 0.5f, 0f, 2f), 5);
      Assert.Equal(1f / (2.5f - 1.25f), WheelBetz.TurningRate(1f, 1.25f, 2.5f), 5);
      Assert.Equal(0f, WheelBetz.PaddleWetMiddle(0f, 0f, 0f, 1f));
      Assert.Equal(1.5f, WheelBetz.RadiusFor(3), 5);
      Assert.Equal(2.5f, WheelBetz.RadiusFor(5), 5);
    }

    [Fact]
    public void TorqueLimitCapsPowerInStepWithTheTurningRate() {
      const float fp = 2.7f, radius = 1.5f;
      var rated = WheelBetz.RatedSpeedAtWheel(fp);
      Assert.Equal(1.8f, rated, 4);
      // At its rating the wheel gives full power at exactly its rated torque.
      WheelBetz.TilePower(rated, WheelBetz.RatedDepth, WheelBetz.RatedDepth / 2f, radius, fp, 1f, true, out var full, out var capped);
      Assert.Equal(1f, full, 4);
      Assert.Equal(1f, capped, 4);
      // Past the limit, power grows in step with the speed (not its cube).
      WheelBetz.TilePower(2.4f, 1f, 0.5f, radius, fp, 1.5f, true, out var full24, out var capped24);
      WheelBetz.TilePower(3.2f, 1f, 0.5f, radius, fp, 1.5f, true, out var full32, out var capped32);
      Assert.True(full24 > capped24 && full32 > capped32);
      Assert.Equal(3.2f / 2.4f, capped32 / capped24, 4);
      Assert.Equal(1.5f * WheelBetz.TurningRate(3.2f, 0.5f, radius) / WheelBetz.TurningRate(rated, 0.25f, radius), capped32, 4);
    }

    [Fact]
    public void LighterLoadingHoldsBackExactlyItsShare() {
      Assert.Equal(1f / 3f, WheelBetz.InductionForShare(1f), 5);
      Assert.Equal(0.2f, WheelBetz.InductionForShare(0.5f), 5);
      Assert.Equal(0f, WheelBetz.InductionForShare(0f), 5);
      const float v = 1.4f;
      foreach (var share in new[] {0.25f, 0.5f, 0.8f}) {
        var a = WheelBetz.InductionForShare(share);
        // Head loss and power at the same speed at the wheel both scale by the share.
        Assert.Equal(WheelBetz.HeadLoss(WheelBetz.Induction, v) * share, WheelBetz.HeadLoss(a, v), 5);
        var power = WheelBetz.PowerFraction(WheelBetz.FreeStream(v, a), 1f, a, 2.7f, float.PositiveInfinity);
        var fullPower = WheelBetz.PowerFraction(WheelBetz.FreeStream(v, WheelBetz.Induction), 1f, WheelBetz.Induction,
                                                2.7f, float.PositiveInfinity);
        Assert.Equal(fullPower * share, power, 4);
      }
      // From a lighter set loading the same rule holds: power and head loss at the same v both scale by the share.
      const float set = 0.2f;
      var a2 = WheelBetz.InductionForShare(0.5f, set);
      Assert.Equal(WheelBetz.HeadLoss(set, v) * 0.5f, WheelBetz.HeadLoss(a2, v), 5);
      Assert.Equal(set, WheelBetz.InductionForShare(1f, set), 5);
    }

    [Fact]
    public void LoadingTradesPowerForWaterHeldBack() {
      Assert.Equal(1f / 3f, WheelBetz.InductionForLoading(100), 5);
      Assert.Equal(0.2f, WheelBetz.InductionForLoading(60), 5);
      Assert.Equal(0.5f, WheelBetz.InductionForLoading(150), 5);
      Assert.Equal(0.5f, WheelBetz.InductionForLoading(400), 5);
      // The same stream U ahead of the wheel: power ~ Cp(a), water held back ~ Ct(a) (drop Ct U^2 / 2g).
      const float u = 2.4f;
      float Power(float a) {
        WheelBetz.TilePower(u * (1f - a), 1f, 0.5f, 1.5f, 2.5f, float.PositiveInfinity, true, out var full, out _, a);
        return full;
      }
      float Drop(float a) => WheelBetz.HeadLoss(a, u * (1f - a));
      var betzPower = Power(1f / 3f);
      var betzDrop = Drop(1f / 3f);
      Assert.Equal(0.864f, Power(0.2f) / betzPower, 3);
      Assert.Equal(0.72f, Drop(0.2f) / betzDrop, 3);
      Assert.Equal(0.84375f, Power(0.5f) / betzPower, 4);
      Assert.Equal(1.125f, Drop(0.5f) / betzDrop, 4);
      // Energy: rho g (v x 1 m) x drop = 1/2 rho U^3 Cp(a) per metre of paddle, at any loading.
      foreach (var a in new[] {0.1f, 0.2f, 1f / 3f, 0.5f}) {
        var v = u * (1f - a);
        Assert.Equal(0.5f * u * u * u * WheelBetz.Cp(a), WheelBetz.Gravity * v * Drop(a), 3);
      }
    }

    [Fact]
    public void PaddlesReachHalfTheBuildingHeight() {
      Assert.Equal(1f, WheelBetz.PaddleHeightFor(3));  // WaterWheel.Folktails, CompactWaterWheel.IronTeeth
      Assert.Equal(2f, WheelBetz.PaddleHeightFor(5));  // LargeWaterWheel.IronTeeth
      Assert.Equal(1f, WheelBetz.PaddleHeightFor(1));
      // 3 m of water: 1 m on the paddles of a 3-high wheel, 2 m on a 5-high one (twice the power).
      Assert.Equal(1f, WheelBetz.PaddleWetHeight(0f, 3f, 0f, WheelBetz.PaddleHeightFor(3)), 5);
      Assert.Equal(2f, WheelBetz.PaddleWetHeight(0f, 3f, 0f, WheelBetz.PaddleHeightFor(5)), 5);
      const float a = WheelBetz.Induction;
      Assert.Equal(2f * WheelBetz.PowerFraction(1f, 1f, a, 2.7f, 9f), WheelBetz.PowerFraction(1f, 2f, a, 2.7f, 9f), 5);
    }

    [Fact]
    public void PaddleWetHeightIsTheWaterInTheBottomTile() {
      // Ground at the wheel's base (floor 1, base 1).
      Assert.Equal(0.6f, WheelBetz.PaddleWetHeight(1f, 0.6f, 1f), 5);
      Assert.Equal(1f, WheelBetz.PaddleWetHeight(1f, 1.1f, 1f), 5);
      Assert.Equal(0f, WheelBetz.PaddleWetHeight(1f, 0f, 1f));
      // Base above a deeper channel's floor (floor 0, base 1): only the water above the base.
      Assert.Equal(0.5f, WheelBetz.PaddleWetHeight(0f, 1.5f, 1f), 5);
      Assert.Equal(0f, WheelBetz.PaddleWetHeight(0f, 0.8f, 1f));
    }

    [Fact]
    public void SameSpeedSamePowerAtOneAndOnePointOneMetres() {
      const float a = WheelBetz.Induction;
      var u = WheelBetz.FreeStream(1f, a);
      var at1 = WheelBetz.PowerFraction(u, WheelBetz.PaddleWetHeight(1f, 1.0f, 1f), a, 2.7f, 1.5f);
      var at11 = WheelBetz.PowerFraction(u, WheelBetz.PaddleWetHeight(1f, 1.1f, 1f), a, 2.7f, 1.5f);
      Assert.Equal(at1, at11, 6);
      Assert.Equal(0.343f, at1, 3);
    }

    [Fact]
    public void HeadLossScalesWithTheWetShare() {
      const float a = WheelBetz.Induction, v = 1.5f;
      Assert.Equal(WheelBetz.HeadLoss(a, v) * 0.5f, WheelBetz.HeadLoss(a, v, 0.5f), 6);
      Assert.Equal(WheelBetz.HeadLoss(a, v), WheelBetz.HeadLoss(a, v, 2f), 6);
      Assert.Equal(1f / 1.5f, WheelBetz.WetShare(1f, 1.5f), 6);
    }

    [Fact]
    public void DeepWaterLosesWhatThePaddlesGet() {
      // 1.5 m deep: the paddles get 1 m of it; the water loses rho g Q dh = 1/2 rho wet U^3 Cp.
      const float a = WheelBetz.Induction, depth = 1.5f, v = 1.2f;
      var wet = WheelBetz.PaddleWetHeight(1f, depth, 1f);
      var u = WheelBetz.FreeStream(v, a);
      var lost = WheelBetz.Gravity * (v * depth) * WheelBetz.HeadLoss(a, v, WheelBetz.WetShare(wet, depth));
      Assert.Equal(0.5f * wet * u * u * u * WheelBetz.Cp(a), lost, 3);
    }

    [Fact]
    public void PowerMatchesTheEnergyTheHeadLossTakes() {
      // rho g Q dh = 1/2 rho h U^3 Cp (per metre of width): the power's depth x cube is the water's lost energy.
      const float a = WheelBetz.Induction, h = 0.8f, v = 1.5f;
      var u = WheelBetz.FreeStream(v, a);
      var lost = WheelBetz.Gravity * (v * h) * WheelBetz.HeadLoss(a, v);
      Assert.Equal(0.5f * h * u * u * u * WheelBetz.Cp(a), lost, 3);
    }
  }

  public class FlowScaleTests {

    [Fact]
    public void PositionIsSquareRootOfShareClamped() {
      Assert.Equal(0f, FlowScale.Position(0f, 2f));
      Assert.Equal(0.5f, FlowScale.Position(0.5f, 2f), 4);
      Assert.Equal(1f, FlowScale.Position(10f, 2f));
      Assert.Equal(0f, FlowScale.Position(float.NaN, 2f));
    }

    [Fact]
    public void ArrowLengthStaysInRange() {
      Assert.Equal(0.35f, FlowScale.ArrowLength(0f, 2f), 4);
      Assert.Equal(0.9f, FlowScale.ArrowLength(100f, 2f), 4);
    }
  }

  public class DepthScaleTests {

    [Fact]
    public void DepthFallsIntoEightBands() {
      Assert.Equal(0, DepthScale.Band(0.1f, 2f));
      Assert.Equal(1, DepthScale.Band(0.3f, 2f));
      Assert.Equal(7, DepthScale.Band(1.9f, 2f));
      Assert.Equal(7, DepthScale.Band(5f, 2f));
      Assert.Equal(0, DepthScale.Band(float.NaN, 2f));
      Assert.Equal(1f, DepthScale.Position(3f, 2f));
    }
  }
}
