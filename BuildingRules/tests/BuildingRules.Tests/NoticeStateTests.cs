using BuildingRules.Core.Blocks;
using Xunit;

namespace BuildingRules.Tests {
  public class NoticeStateTests {

    [Theory]
    [InlineData("icon")]
    [InlineData("none")]
    [InlineData("alert|Hunger|Logs low: 50 | 40, again")]
    [InlineData("icon||Only a text")]
    [InlineData("icon|NoStorage|")]
    [InlineData("alert|Hunger~once.all.Environment.Buildings.Speaker.Alarm|Low | food")]
    [InlineData("icon|@circle.red.light.g:Plank~repeat.near.my%20alarm%7C~.wav|")]
    [InlineData("icon|~once.near.Environment.Buildings.Speaker.Buzz|")]
    [InlineData("alert!")]
    [InlineData("icon!|Hunger|Eat")]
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
  
    [Fact]
    public void Sounds() {
      var sound = new NoticeSound("my alarm|~.wav", true, true);
      var state = NoticeState.Parse("alert|Hunger|Eat").WithSound(sound);
      var read = NoticeState.Parse(state.ToString());
      Assert.Equal(sound, read.Sound);
      Assert.Equal("Hunger", read.Sprite);
      Assert.Equal("Eat", read.Text);
      Assert.False(NoticeState.Parse("alert|Hunger|Eat").Sound.Plays);
      Assert.Equal("alert|Hunger|Eat", read.WithSound(NoticeSound.None).ToString());
      Assert.False(NoticeState.Parse("icon|Hunger~garbage|").Sound.Plays);
    }

    [Fact]
    public void OnTop() {
      Assert.True(NoticeState.Parse("alert!|Hunger|Eat").OnTop);
      Assert.Equal(NoticeState.Alert, NoticeState.Parse("alert!|Hunger|Eat").Kind);
      Assert.False(NoticeState.Parse("alert|Hunger|Eat").OnTop);
      Assert.False(NoticeState.Parse("none!").OnTop);
      Assert.Equal("icon!", NoticeState.Parse("alert!").WithKind(NoticeState.Icon).ToString());
    }
  }
}
