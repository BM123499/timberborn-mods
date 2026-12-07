using BeaverLogic.Core.Blocks;
using Xunit;

namespace BeaverLogic.Tests {
  public class NoticeStateTests {

    [Theory]
    [InlineData("icon")]
    [InlineData("none")]
    [InlineData("alert|Hunger|Logs low: 50 | 40, again")]
    [InlineData("icon||Only a text")]
    [InlineData("icon|NoStorage|")]
    public void RoundTrip(string state) {
      Assert.Equal(state, NoticeState.Parse(state).ToString());
    }

    [Fact]
    public void OldAndOddStates() {
      Assert.Equal(NoticeState.Icon, NoticeState.Parse("icon").Kind);
      Assert.Equal(NoticeState.None, NoticeState.Parse("").Kind);
      Assert.Equal(NoticeState.None, NoticeState.Parse("blink|x|y").Kind);
      Assert.False(NoticeState.Parse(null).Shown);
    }

    [Fact]
    public void Changes() {
      var state = NoticeState.Parse("alert|Hunger|Eat!").WithText("Low food").WithKind(NoticeState.Icon);
      Assert.Equal("icon|Hunger|Low food", state.ToString());
      Assert.Equal("icon", state.WithText("").WithSprite("").ToString());
    }

    [Fact]
    public void SurvivesTheRuleText() {
      var rules = new RuleSet();
      var rule = new Rule(new Group(GroupKind.All));
      rule.Put(new RuleAction(Settings.Notice, "alert|Hunger|50% = low, a|b"));
      rules.Rules.Add(rule);
      var read = RuleText.Read(RuleText.Write(rules));
      Assert.Equal("alert|Hunger|50% = low, a|b", read.Rules[0].Actions[0].State);
    }
  }
}
