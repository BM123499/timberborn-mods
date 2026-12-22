using BuildingRules.Core;
using BuildingRules.Core.Blocks;
using Xunit;

namespace BuildingRules.Tests {
  public class HexColorTests {
    [Theory]
    [InlineData("#3FA7D6", "3fa7d6")]
    [InlineData(" 00FF00 ", "00ff00")]
    [InlineData("000000", "000000")]
    public void AcceptsSixDigitRgb(string text, string expected) {
      Assert.True(HexColor.TryNormalize(text, out var actual));
      Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("#FFF")]
    [InlineData("#12345678")]
    [InlineData("#GG0000")]
    [InlineData("##123456")]
    public void RejectsInvalidRgb(string text) {
      Assert.False(HexColor.TryNormalize(text, out _));
    }

    [Fact]
    public void CustomColorRemainsCustomWhenSavedAndCopied() {
      var program = RuleText.Read("v3\nR|color=custom%2F00ff00|S[2]\nO|color=default");
      var copy = RuleText.Copy(program);
      Assert.Equal("custom/00ff00", copy.Rules[0].Actions[0].State);
      Assert.Equal("custom/00ff00", RuleEvaluator.Evaluate(copy,
          new FakeReadings { Season = Season.Drought }).Results[Settings.Color].State);
    }
  }
}
