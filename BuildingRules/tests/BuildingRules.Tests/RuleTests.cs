using System.Linq;
using BuildingRules.Core.Blocks;
using Xunit;

namespace BuildingRules.Tests {
  public class RuleTests {

    [Fact]
    public void SignalOutputAndColorSurviveSaveAndFollowConditions() {
      var set = RuleText.Read("v3\nR|lever=on,color=00ff00|S[2]\nO|lever=off,color=ff0000");
      var copy = RuleText.Read(RuleText.Write(set));
      var prepared = new PreparedRules(copy);
      var drought = RuleEvaluator.Evaluate(prepared, new FakeReadings { Season = Season.Drought });
      var temperate = RuleEvaluator.Evaluate(prepared, new FakeReadings());
      Assert.Equal("on", drought.Results[Settings.Lever].State);
      Assert.Equal("00ff00", drought.Results[Settings.Color].State);
      Assert.Equal("off", temperate.Results[Settings.Lever].State);
      Assert.Equal("ff0000", temperate.Results[Settings.Color].State);
    }

    /// <summary>The grill on the design canvas (option A).</summary>
    private static RuleSet Grill() {
      var set = new RuleSet();
      set.Rules.Add(new Rule(new Group(GroupKind.None, new InputsCondition()),
          new RuleAction(Settings.Works, Settings.Pause), new RuleAction(Settings.Haulers, "on")));
      set.Rules.Add(new Rule(new MeasureCondition(Measure.DistrictStock, "GrilledPotato", Direction.Below, 50),
          new RuleAction(Settings.Recipe, "GrilledPotato"), new RuleAction(Settings.Priority, "VeryHigh")));
      set.Rules.Add(new Rule(new MeasureCondition(Measure.DistrictStock, "GrilledChestnut", Direction.Below, 50),
          new RuleAction(Settings.Recipe, "GrilledChestnut")));
      set.Otherwise.Add(new RuleAction(Settings.Works, Settings.Work));
      set.Otherwise.Add(new RuleAction(Settings.Recipe, "GrilledPotato"));
      set.Otherwise.Add(new RuleAction(Settings.Priority, "Normal"));
      set.Otherwise.Add(new RuleAction(Settings.Haulers, "off"));
      return set;
    }

    private static FakeReadings Stock(float potatoes, float chestnuts, bool inputs = true) =>
        new FakeReadings { InputsAvailable = inputs }
            .Set(Measure.DistrictStock, "GrilledPotato", potatoes)
            .Set(Measure.DistrictStock, "GrilledChestnut", chestnuts);

    [Fact]
    public void FirstTrueRuleThatNamesASettingSetsIt() {
      var result = RuleEvaluator.Evaluate(Grill(), Stock(32, 10));
      Assert.Equal(new[] { false, true, true }, result.RuleValues);
      Assert.Equal("GrilledPotato", result.Results[Settings.Recipe].State);
      Assert.Equal(1, result.Results[Settings.Recipe].Rule);  // rule 3 is true too, but comes later
      Assert.Equal("VeryHigh", result.Results[Settings.Priority].State);
      Assert.Equal(Settings.Work, result.Results[Settings.Works].State);
      Assert.Equal(-1, result.Results[Settings.Works].Rule);
      Assert.IsType<MeasureCondition>(result.Results[Settings.Recipe].Reason);
    }

    [Fact]
    public void SettingsNoRuleSetsTakeTheirDefault() {
      var result = RuleEvaluator.Evaluate(Grill(), Stock(80, 30));
      Assert.Equal("GrilledChestnut", result.Results[Settings.Recipe].State);
      Assert.Equal(2, result.Results[Settings.Recipe].Rule);
      Assert.Equal("Normal", result.Results[Settings.Priority].State);  // rule 3 doesn't name priority
      Assert.Equal(-1, result.Results[Settings.Priority].Rule);
    }

    [Fact]
    public void OneRuleSetsSeveralSettings() {
      var result = RuleEvaluator.Evaluate(Grill(), Stock(80, 80, inputs: false));
      Assert.Equal(Settings.Pause, result.Results[Settings.Works].State);
      Assert.Equal("on", result.Results[Settings.Haulers].State);
      Assert.Equal(0, result.Results[Settings.Haulers].Rule);
    }

    [Fact]
    public void EmptyConditionNeverMatches() {
      var set = new RuleSet();
      set.Rules.Add(new Rule(null, new RuleAction(Settings.Gate, "closed")));
      set.Otherwise.Add(new RuleAction(Settings.Gate, "open"));
      var result = RuleEvaluator.Evaluate(set, new FakeReadings());
      Assert.Equal("open", result.Results[Settings.Gate].State);
    }

    [Fact]
    public void EmptyContainerNeverMatches() {
      var set = new RuleSet();
      set.Rules.Add(new Rule(new Group(GroupKind.None), new RuleAction(Settings.Gate, "closed")));
      set.Otherwise.Add(new RuleAction(Settings.Gate, "open"));
      var result = RuleEvaluator.Evaluate(set, new FakeReadings());
      Assert.Equal(new[] { false }, result.RuleValues);
      Assert.Equal("open", result.Results[Settings.Gate].State);
    }

    [Fact]
    public void LoneBlockInAllOfIsTheReason() {
      var hours = new HoursCondition(0, 24);
      var set = new RuleSet();
      set.Rules.Add(new Rule(new Group(GroupKind.All, hours, new Group(GroupKind.Any)), new RuleAction(Settings.Gate, "closed")));
      var result = RuleEvaluator.Evaluate(set, new FakeReadings());
      Assert.Same(hours, result.Results[Settings.Gate].Reason);
    }

    [Fact]
    public void TidyAddsAndDropsDefaults() {
      var set = new RuleSet();
      set.Rules.Add(new Rule(null, new RuleAction(Settings.Workers, "2"), new RuleAction(Settings.Works, Settings.Pause)));
      set.Otherwise.Add(new RuleAction(Settings.Gate, "open"));
      set.Tidy(s => s == Settings.Workers ? "1" : Settings.Work);
      Assert.Equal(new[] { Settings.Works, Settings.Workers }, set.Otherwise.Select(a => a.Setting));
      Assert.Equal("1", set.Default(Settings.Workers).State);
    }

    [Fact]
    public void PutReplacesTheSameSetting() {
      var rule = new Rule(null, new RuleAction(Settings.Recipe, "a"));
      rule.Put(new RuleAction(Settings.Recipe, "b"));
      rule.Put(new RuleAction(Settings.Works, Settings.Pause));
      Assert.Equal(new[] { Settings.Works, Settings.Recipe }, rule.Actions.Select(a => a.Setting));
      Assert.Equal("b", rule.Find(Settings.Recipe).State);
    }

    [Fact]
    public void RuleNamesRoundTrip() {
      var set = Grill();
      set.Rules[0].Name = "Save | the = fuel, 100%";
      set.Rules[1].Enabled = false;
      set.Rules[1].Name = "Café";
      var read = RuleText.Read(RuleText.Write(set));
      Assert.Equal("Save | the = fuel, 100%", read.Rules[0].Name);
      Assert.Equal("Café", read.Rules[1].Name);
      Assert.False(read.Rules[1].Enabled);
      Assert.Equal("", read.Rules[2].Name);
      Assert.Equal(RuleText.Write(set), RuleText.Write(read));
    }

    [Fact]
    public void TextRoundTrip() {
      var set = Grill();
      set.Rules.Add(new Rule(null, new RuleAction(Settings.Floodgate, "a|b,c=d")));
      var text = RuleText.Write(set);
      var read = RuleText.Read(text);
      Assert.Equal(text, RuleText.Write(read));
      Assert.Equal(4, read.Rules.Count);
      Assert.Null(read.Rules[3].Condition);
      Assert.Equal("a|b,c=d", read.Rules[3].Actions[0].State);
      Assert.Equal(4, read.Otherwise.Count);
    }

    [Fact]
    public void FirstSavesBecomeRules() {
      var works = RuleText.Read("v1|W|A(I[])", _ => Settings.Works);
      var rule = Assert.Single(works.Rules);
      Assert.Equal(Settings.Work, rule.Find(Settings.Works).State);
      Assert.Equal(Settings.Pause, works.Default(Settings.Works).State);

      var recipe = RuleText.Read("v1|S|b|a=S[2]|c=", _ => Settings.Recipe);
      Assert.Equal(new[] { "a", "c" }, recipe.Rules.Select(r => r.Find(Settings.Recipe).State));
      Assert.Equal("b", recipe.Default(Settings.Recipe).State);
      // Same meaning: drought → a, else b.
      Assert.Equal("a", RuleEvaluator.Evaluate(recipe, new FakeReadings { Season = Season.Drought }).Results[Settings.Recipe].State);
      Assert.Equal("b", RuleEvaluator.Evaluate(recipe, new FakeReadings()).Results[Settings.Recipe].State);
    }

    /// <summary>The rules tools/make_logic_lab.py writes into the test map.</summary>
    [Theory]
    [InlineData("v3\nR|works=pause,haulers=on|N(I[])\nR|recipe=GrilledPotato,priority=VeryHigh|M[DistrictStock;GrilledPotato;B;50;;1]\nR|recipe=GrilledChestnut|M[DistrictStock;GrilledChestnut;B;50;;1]\nO|works=work,recipe=GrilledPotato,priority=Normal,haulers=off")]
    [InlineData("v3\nR|works=work|A(X[1],N(S[6]))\nR|haulers=on|N(I[])\nO|works=pause,haulers=off")]
    [InlineData("v3\nR|works=work|H[6;18]\nR|priority=VeryHigh|M[DistrictStock;Plank;A;80;;1]\nO|works=pause,priority=Low")]
    [InlineData("v3\nR|emptying=empty|M[DistrictFillRate;Plank;A;90;70;1]\nO|emptying=keep")]
    [InlineData("v3\nR|works=work,workers=1|M[DistrictStock;Log;B;200;160;1]\nR>|workers=2|M[DistrictStock;Log;B;100;;1]\nO|works=pause,workers=1")]
    [InlineData("v3\nR|works=work|A(K[1],N(S[4]))\nO|works=pause")]
    [InlineData("v3\nR|gate=closed|Y(H[21;5],S[4])\nO|gate=open")]
    [InlineData("v3\nR|floodgate=1.0|S[2]\nO|floodgate=0.0")]
    [InlineData("v3\nR|floodgate=1.0|M[DaysUntilHazard;;B;3;;1]\nO|floodgate=0.0")]
    public void MapExamplesRead(string text) {
      var set = RuleText.Read(text);
      Assert.NotEmpty(set.Rules);
      Assert.Equal(text, RuleText.Write(set));
      Assert.Equal(set.UsedSettings(), set.Otherwise.Select(a => a.Setting).OrderBy(Settings.Rank).ThenBy(x => x, System.StringComparer.Ordinal).ToList());
    }

    /// <summary>Logs below 200 → work, 1 worker; inside it, logs below 100 → 2 workers. Otherwise pause.</summary>
    private static RuleSet Lumberjack() {
      var set = new RuleSet();
      var outer = new Rule(new MeasureCondition(Measure.DistrictStock, "Log", Direction.Below, 200),
          new RuleAction(Settings.Works, Settings.Work), new RuleAction(Settings.Workers, "1"));
      outer.Children.Add(new Rule(new MeasureCondition(Measure.DistrictStock, "Log", Direction.Below, 100),
          new RuleAction(Settings.Workers, "2")));
      set.Rules.Add(outer);
      set.Rules.Add(new Rule(new SeasonCondition(Season.Drought), new RuleAction(Settings.Workers, "3")));
      set.Otherwise.Add(new RuleAction(Settings.Works, Settings.Pause));
      set.Otherwise.Add(new RuleAction(Settings.Workers, "1"));
      return set;
    }

    [Fact]
    public void InnerRuleWinsOverItsRule() {
      var result = RuleEvaluator.Evaluate(Lumberjack(), new FakeReadings { Season = Season.Drought }.Set(Measure.DistrictStock, "Log", 50));
      Assert.Equal("2", result.Results[Settings.Workers].State);
      Assert.Equal(1, result.Results[Settings.Workers].Rule);
      Assert.Equal("1.1", result.Results[Settings.Workers].Number);
      Assert.Equal(Settings.Work, result.Results[Settings.Works].State);
      Assert.Equal("1", result.Results[Settings.Works].Number);
    }

    [Fact]
    public void PreparedRulesMatchOrdinaryEvaluationAcrossChangesInReadings() {
      var set = Lumberjack();
      var prepared = new PreparedRules(set);
      foreach (var logs in new[] { 50, 150, 250 }) {
        var readings = new FakeReadings().Set(Measure.DistrictStock, "Log", logs);
        var ordinary = RuleEvaluator.Evaluate(set, readings);
        var cached = RuleEvaluator.Evaluate(prepared, readings);
        Assert.Equal(ordinary.RuleValues, cached.RuleValues);
        Assert.Equal(ordinary.Active, cached.Active);
        Assert.Equal(ordinary.Results.Keys.OrderBy(x => x), cached.Results.Keys.OrderBy(x => x));
        foreach (var setting in ordinary.Results.Keys) {
          Assert.Equal(ordinary.Results[setting].State, cached.Results[setting].State);
          Assert.Equal(ordinary.Results[setting].Rule, cached.Results[setting].Rule);
          Assert.Equal(ordinary.Results[setting].Number, cached.Results[setting].Number);
        }
      }
    }

    [Fact]
    public void FalseRulesInnerRulesDontCount() {
      // Logs 50 make the inner rule true, but its rule is checked with a different good: it is false.
      var set = Lumberjack();
      ((MeasureCondition) set.Rules[0].Condition).Good = "Plank";
      var result = RuleEvaluator.Evaluate(set, new FakeReadings { Season = Season.Drought }.Set(Measure.DistrictStock, "Log", 50));
      Assert.Equal(new[] { false, true, true }, result.RuleValues);
      Assert.Equal(new[] { false, false, true }, result.Active);
      Assert.Equal("3", result.Results[Settings.Workers].State);
      Assert.Equal("2", result.Results[Settings.Workers].Number);
      Assert.Equal(Settings.Pause, result.Results[Settings.Works].State);
    }

    [Fact]
    public void RuleKeepsItsActionsWhenItsInnerRulesAreFalse() {
      var result = RuleEvaluator.Evaluate(Lumberjack(), new FakeReadings().Set(Measure.DistrictStock, "Log", 150));
      Assert.Equal("1", result.Results[Settings.Workers].State);
      Assert.Equal(0, result.Results[Settings.Workers].Rule);
    }

    [Fact]
    public void NestedRulesRoundTrip() {
      var set = Lumberjack();
      set.Rules[0].Children[0].Children.Add(new Rule(null, new RuleAction(Settings.Priority, "High")));
      set.Rules[1].Children.Add(new Rule(new InputsCondition()));
      var text = RuleText.Write(set);
      Assert.Contains("\nR>>|priority=High|", text);
      var read = RuleText.Read(text);
      Assert.Equal(text, RuleText.Write(read));
      Assert.Equal(new[] { "1", "1.1", "1.1.1", "2", "2.1" }, read.Walk().Select(e => e.Number));
      Assert.Contains(Settings.Priority, read.UsedSettings());
      Assert.Same(read.Rules[1].Children, read.ListOf(read.Rules[1].Children[0]));
    }

    [Fact]
    public void SharedTextSurvivesChatsAndEditors() {
      var set = Lumberjack();
      set.Rules[0].Children[0].Children.Add(new Rule(null, new RuleAction(Settings.Priority, "High")));
      var text = RuleText.Share(set, "Building Rules: Lumberjack\nflag", "second");
      Assert.StartsWith("# Building Rules: Lumberjack flag\n# second\nv3\n", text);
      // Pasted back through a chat: Windows line ends, indents, blank lines, a comment in the middle.
      var mangled = "\r\n  " + text.Replace("\n", "\r\n  ").Replace("\r\n  R>|", "\r\n\r\n# note\r\n  R>|") + "  \r\n";
      Assert.True(RuleText.TryReadShared(mangled, out var read));
      Assert.Equal(RuleText.Write(set), RuleText.Write(read));
      Assert.False(RuleText.TryReadShared("", out _));
      Assert.False(RuleText.TryReadShared("hello", out _));
      Assert.False(RuleText.TryReadShared("# only a comment", out _));
      Assert.False(RuleText.TryReadShared("v1|W|I[]", out _));  // a lone first-save program
      Assert.False(RuleText.TryReadShared("v3\nR|works=work|A(nope", out _));
    }

    [Fact]
    public void GarbageIsRefused() {
      Assert.False(RuleText.TryRead("v3\nR>|works=work|", out _));
      Assert.False(RuleText.TryRead("v3\nR|works=work|\nR>>|works=work|", out _));
      Assert.False(RuleText.TryRead("v3\nRx|works=work|", out _));
      Assert.False(RuleText.TryRead("v3\nR|works", out _));
      Assert.False(RuleText.TryRead("v3\nX|works=work", out _));
      Assert.False(RuleText.TryRead("hello", out _));
    }
      [Fact]
    public void SettingsPerGood() {
      var water = Settings.ForGood(Settings.Import, "Water");
      Assert.Equal("import/Water", water);
      Assert.Equal(Settings.Import, Settings.Base(water));
      Assert.Equal("Water", Settings.GoodOf(water));
      Assert.Null(Settings.GoodOf(Settings.Recipe));
      // Ordered by kind, then by good; after the building's own settings.
      var list = new System.Collections.Generic.List<string> { "export/Log", "import/Water", Settings.Works, "import/Log" };
      list.Sort(Settings.Compare);
      Assert.Equal(new[] { Settings.Works, "import/Log", "import/Water", "export/Log" }, list);

      var set = new RuleSet();
      set.Rules.Add(new Rule(new SeasonCondition(Season.Drought), new RuleAction(water, "forced"), new RuleAction("export/Water", "none")));
      set.Tidy(_ => "auto");
      var text = RuleText.Write(set);
      var read = RuleText.Read(text);
      Assert.Equal(text, RuleText.Write(read));
      Assert.Equal("forced", read.Rules[0].Find(water).State);
      Assert.Equal(new[] { water, "export/Water" }, read.UsedSettings());
    }
    [Fact]
    public void DisabledRulesAndTheirChildrenStayInactiveAfterReload() {
      var set = new RuleSet();
      var parent = new Rule(new HoursCondition(0, 24), new RuleAction(Settings.Works, Settings.Pause));
      parent.Children.Add(new Rule(new HoursCondition(0, 24), new RuleAction(Settings.Works, Settings.Pause)));
      parent.Enabled = false;
      set.Rules.Add(parent);
      set.Otherwise.Add(new RuleAction(Settings.Works, Settings.Work));

      var loaded = RuleText.Read(RuleText.Write(set));
      var result = RuleEvaluator.Evaluate(loaded, new FakeReadings());

      Assert.False(loaded.Rules[0].Enabled);
      Assert.Equal(new[] { true, true }, result.RuleValues);
      Assert.Equal(new[] { false, false }, result.Active);
      Assert.Equal(Settings.Work, result.Results[Settings.Works].State);
    }
  }
}
