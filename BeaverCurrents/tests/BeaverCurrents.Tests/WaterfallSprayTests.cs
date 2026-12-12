using BeaverCurrents.Core;
using Xunit;

namespace BeaverCurrents.Tests {
  public class WaterfallSprayTests {

    [Theory]
    [InlineData(0f, 3f)]
    [InlineData(1f, 0f)]
    [InlineData(1f, 0.2f)]
    [InlineData(0.02f, 3f)]
    [InlineData(-1f, 3f)]
    public void NoSprayWithoutBothFlowAndDrop(float flow, float drop) {
      Assert.False(WaterfallSpray.IsFall(flow, drop));
      Assert.Equal(0f, WaterfallSpray.Strength(flow, drop));
    }

    [Theory]
    [InlineData(1, 1.5f, 1, 1.01f, false, 0f)]   // a front spreading over flat dry ground
    [InlineData(0, 1.5f, 1, 1f, false, 0f)]      // a river spilling up onto its bank
    [InlineData(2, 2.4f, 0, 0.5f, false, 1.9f)]  // a ledge
    [InlineData(1, 2.4f, 0, 1.5f, false, 0f)]    // a drowned ledge: the pool covers the lip
    [InlineData(0, 1.2f, 0, 0.3f, true, 0.9f)]   // over a gate on one floor
    [InlineData(0, 0.3f, 0, 1.2f, true, 0f)]     // a gate with the higher water on the other side
    public void OnlyLedgesAndGatesDropWater(int fromFloor, float fromSurface, int toFloor, float toSurface,
                                            bool gated, float expected) {
      Assert.Equal(expected, WaterfallSpray.Drop(fromFloor, fromSurface, toFloor, toSurface, gated), 4);
    }

    [Fact]
    public void StrengthGrowsWithFlowAndDropUpToTheMost() {
      Assert.True(WaterfallSpray.Strength(1f, 2f) > WaterfallSpray.Strength(1f, 1f));
      Assert.True(WaterfallSpray.Strength(2f, 1f) > WaterfallSpray.Strength(1f, 1f));
      Assert.Equal(WaterfallSpray.MaxStrength, WaterfallSpray.Strength(20f, 20f));
    }

    [Fact]
    public void LowStepsMistLessThanHighFalls() {
      var strength = WaterfallSpray.Strength(1f, 0.5f);
      Assert.True(WaterfallSpray.SprayRate(strength) > 0f);
      Assert.True(WaterfallSpray.MistRate(strength, 0.5f) > 0f);
      Assert.True(WaterfallSpray.MistRate(strength, 2f) > WaterfallSpray.MistRate(strength, 0.5f));
    }

    [Fact]
    public void TheBudgetScalesOnlyWhatGoesPastIt() {
      Assert.Equal(1f, WaterfallSpray.BudgetShare(0f, 100));
      Assert.Equal(1f, WaterfallSpray.BudgetShare(100f, 100));
      Assert.Equal(0.25f, WaterfallSpray.BudgetShare(400f, 100));
    }
  }
}
