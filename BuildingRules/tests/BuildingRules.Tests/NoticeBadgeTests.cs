using BuildingRules.Core.Blocks;
using Xunit;

namespace BuildingRules.Tests {
  public class NoticeBadgeTests {

    [Theory]
    [InlineData("@circle.red.light.")]
    [InlineData("@diamond.blue.dark.g:Plank")]
    [InlineData("@square.grey.light.s:Hunger")]
    [InlineData("@square.green.dark.g:Mod.Good.With.Dots")]
    public void RoundTrip(string sprite) {
      Assert.True(NoticeBadge.TryParse(sprite, out var badge));
      Assert.Equal(sprite, badge.ToString());
    }

    [Fact]
    public void GameSpritesAreNotBadges() {
      Assert.False(NoticeBadge.TryParse("Hunger", out _));
      Assert.False(NoticeBadge.TryParse("", out _));
      Assert.False(NoticeBadge.TryParse(null, out _));
    }

    [Fact]
    public void OddPartsFallBack() {
      Assert.True(NoticeBadge.TryParse("@hexagon.pink", out var badge));
      Assert.Equal("@circle.red.light.", badge.ToString());
      Assert.Equal("", new NoticeBadge("circle", "red", "light", "x:Plank").Symbol);
      Assert.Equal("", new NoticeBadge("circle", "red", "light", "g:").Symbol);
    }

    [Fact]
    public void Symbols() {
      var badge = NoticeBadge.Default.WithSymbol("g:Plank").WithRing("blue");
      Assert.Equal("Plank", badge.Good);
      Assert.Null(badge.Status);
      Assert.Equal("NoPower", badge.WithSymbol("s:NoPower").Status);
    }

    [Fact]
    public void InANoticeState() {
      var state = NoticeState.Parse("alert||Low planks").WithSprite("@diamond.blue.dark.g:Plank");
      var read = NoticeState.Parse(state.ToString());
      Assert.Equal("Low planks", read.Text);
      Assert.True(NoticeBadge.TryParse(read.Sprite, out var badge));
      Assert.Equal("Plank", badge.Good);
    }
  }
}
