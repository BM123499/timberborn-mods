using BuildingRules.Core;
using Xunit;

namespace BuildingRules.Tests {
  public class NumberInputTests {

    [Theory]
    [InlineData("0.3", false, 0.3f)]
    [InlineData("0,3", false, 0.3f)]
    [InlineData("0.3 m", false, 0.3f)]
    [InlineData(" 12 % ", false, 12f)]
    [InlineData("1.5 m³/s", false, 1.5f)]
    [InlineData("300", true, 300f)]
    [InlineData("1,200", true, 1200f)]
    [InlineData("1.200", true, 1200f)]
    [InlineData("1 200", true, 1200f)]
    public void ReadsTypedNumbers(string text, bool whole, float expected) {
      Assert.True(NumberInput.TryParse(text, whole, out var value));
      Assert.Equal(expected, value, 3);
    }

    [Theory]
    [InlineData("", false)]
    [InlineData("abc", false)]
    [InlineData("1.2.3", false)]
    [InlineData("1+2", false)]
    public void RefusesWhatIsNotANumber(string text, bool whole) {
      Assert.False(NumberInput.TryParse(text, whole, out _));
    }

    [Theory]
    [InlineData("7", 7f)]
    [InlineData("7:30", 7.5f)]
    [InlineData("07h30", 7.5f)]
    [InlineData("18h", 18f)]
    [InlineData("7.5", 7.5f)]
    [InlineData("24", 0f)]
    public void ReadsTimes(string text, float expected) {
      Assert.True(NumberInput.TryParseHours(text, out var hours));
      Assert.Equal(expected, hours, 3);
    }

    [Theory]
    [InlineData("25")]
    [InlineData("7:75")]
    [InlineData("noon")]
    public void RefusesBadTimes(string text) {
      Assert.False(NumberInput.TryParseHours(text, out _));
    }

    [Fact]
    public void TidiesToRangeAndShownPrecision() {
      Assert.Equal(100f, NumberInput.Tidy(150f, 100f, 0));
      Assert.Equal(0f, NumberInput.Tidy(-3f, 100f, 0));
      Assert.Equal(0.4f, NumberInput.Tidy(0.35f, 30f, 1), 3);
      Assert.Equal(13f, NumberInput.Tidy(12.5f, 100f, 0));
      Assert.Equal(0.25f, NumberInput.Tidy(0.25f, 30f, 2), 3);
      Assert.Equal(0.3f, NumberInput.Tidy(0.1f + 0.2f, 30f, 2), 5);
    }
  }
}
