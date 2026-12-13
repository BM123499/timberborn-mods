using BuildingRules.Core.Blocks;
using Xunit;

namespace BuildingRules.Tests {
  public class EvaluatorTests {

    private static MeasureCondition DistrictPlanksBelow(float threshold, float? restart = null) =>
        new(Measure.DistrictStock, "Plank", Direction.Below, threshold, restart);

    /// <summary>One rule "when <paramref name="condition"/>, work", else pause.</summary>
    private static RuleSet When(Node condition) {
      var set = new RuleSet();
      set.Rules.Add(new Rule(condition, new RuleAction(Settings.Works, Settings.Work)));
      set.Otherwise.Add(new RuleAction(Settings.Works, Settings.Pause));
      return set;
    }

    private static bool Matches(RuleSet set, IReadings readings) => RuleEvaluator.Evaluate(set, readings).RuleValues[0];

    [Fact]
    public void EmptyConditionNeverMatches() {
      var result = RuleEvaluator.Evaluate(When(null), new FakeReadings());
      Assert.False(result.RuleValues[0]);
      Assert.Equal(Settings.Pause, result.Results[Settings.Works].State);
    }

    [Theory]
    [InlineData(GroupKind.All)]
    [InlineData(GroupKind.Any)]
    [InlineData(GroupKind.None)]
    public void EmptyGroupsAreSkipped(GroupKind kind) {
      // Alone: nothing filled in, so it never matches and has no light.
      var empty = new Group(kind, new Group(GroupKind.Any));
      var alone = RuleEvaluator.Evaluate(When(empty), new FakeReadings());
      Assert.False(alone.RuleValues[0]);
      Assert.False(alone.Values.ContainsKey(empty));
      // Inside a container: left out of the count.
      var planks = DistrictPlanksBelow(300);
      var readings = new FakeReadings().Set(Measure.DistrictStock, "Plank", 100);
      foreach (var outer in new[] { GroupKind.All, GroupKind.Any }) {
        Assert.True(Matches(When(new Group(outer, planks, new Group(kind))), readings));
      }
      Assert.False(Matches(When(new Group(GroupKind.None, planks, new Group(kind))), readings));
    }

    [Fact]
    public void NestedGroupsFromTheCanvas() {
      // ALL( inputs, NONE(badtide, drought), ANY( planks below 300 again under 200, ALL( wire on, NONE(logs below 100) ) ) )
      var planks = DistrictPlanksBelow(300, 200);
      var wire = new WireCondition(true);
      var lowLogs = new MeasureCondition(Measure.DistrictStock, "Log", Direction.Below, 100);
      var any = new Group(GroupKind.Any, planks, new Group(GroupKind.All, wire, new Group(GroupKind.None, lowLogs)));
      var program = When(new Group(GroupKind.All,
          new InputsCondition(),
          new Group(GroupKind.None, new SeasonCondition(Season.Badtide), new SeasonCondition(Season.Drought)),
          any));
      var readings = new FakeReadings().Set(Measure.DistrictStock, "Plank", 412).Set(Measure.DistrictStock, "Log", 840);

      var off = RuleEvaluator.Evaluate(program, readings);
      Assert.False(off.RuleValues[0]);
      Assert.False(off.Values[any]);
      Assert.Equal(412f, off.Readings[planks]);

      readings.Wire = WireState.On;
      Assert.True(Matches(program, readings));

      readings.Set(Measure.DistrictStock, "Log", 50);
      var lowOnLogs = RuleEvaluator.Evaluate(program, readings);
      Assert.False(lowOnLogs.RuleValues[0]);
      Assert.False(lowOnLogs.Values[any]);

      readings.Season = Season.Badtide;
      Assert.False(Matches(program, readings));
    }

    [Fact]
    public void LatchStopsAtThresholdAndRestartsUnderRestart() {
      var planks = DistrictPlanksBelow(300, 200);
      var program = When(planks);
      var readings = new FakeReadings();
      bool At(float v) => Matches(program, readings.Set(Measure.DistrictStock, "Plank", v));

      Assert.True(At(100));
      Assert.True(At(299));
      Assert.False(At(300));
      Assert.False(At(250));
      Assert.False(At(201));
      Assert.True(At(200));
      Assert.True(At(299));
      Assert.False(At(310));
    }

    [Fact]
    public void AboveLatch() {
      var program = When(new MeasureCondition(Measure.WaterDepth, "", Direction.Above, 1, 1.5f));
      var readings = new FakeReadings();
      bool At(float v) => Matches(program, readings.Set(Measure.WaterDepth, "", v));

      Assert.True(At(2));
      Assert.True(At(1.1f));
      Assert.False(At(1));
      Assert.False(At(1.4f));
      Assert.True(At(1.5f));
    }

    [Fact]
    public void UnreadableMeasureIsFalseAndKeepsItsLatch() {
      var planks = DistrictPlanksBelow(300, 200);
      planks.Latched = false;
      var result = RuleEvaluator.Evaluate(When(planks), new FakeReadings());
      Assert.False(result.RuleValues[0]);
      Assert.Null(result.Readings[planks]);
      Assert.False(planks.Latched);
    }

    [Fact]
    public void HoursWrapPastMidnight() {
      var night = When(new HoursCondition(20, 6));
      Assert.True(Matches(night, new FakeReadings { HoursToday = 23 }));
      Assert.True(Matches(night, new FakeReadings { HoursToday = 3 }));
      Assert.False(Matches(night, new FakeReadings { HoursToday = 12 }));
    }

    [Fact]
    public void WorkingHours() {
      var working = When(new WorkingHoursCondition(true));
      Assert.True(Matches(working, new FakeReadings { HoursToday = 10, WorkEndHours = 16 }));
      Assert.False(Matches(working, new FakeReadings { HoursToday = 17, WorkEndHours = 16 }));
    }

    [Fact]
    public void WireNotConnectedMatchesOnlyDisconnected() {
      var none = When(new WireCondition(false, notWired: true));
      Assert.True(Matches(none, new FakeReadings { Wire = WireState.Disconnected }));
      Assert.False(Matches(none, new FakeReadings { Wire = WireState.Off }));
      Assert.False(Matches(none, new FakeReadings { Wire = WireState.On }));
    }

    [Fact]
    public void WireOffIsNotDisconnected() {
      var off = When(new WireCondition(false));
      Assert.False(Matches(off, new FakeReadings { Wire = WireState.Disconnected }));
      Assert.True(Matches(off, new FakeReadings { Wire = WireState.Off }));
    }

    [Fact]
    public void InputsUnknownIsFalse() {
      var inputs = When(new InputsCondition());
      Assert.False(Matches(inputs, new FakeReadings { InputsAvailable = null }));
    }

    [Fact]
    public void FirstMatchingRuleWinsElseDefault() {
      var drought = new SeasonCondition(Season.Drought);
      var set = new RuleSet();
      set.Rules.Add(new Rule(new Group(GroupKind.Any, drought, new MeasureCondition(Measure.WaterDepth, "", Direction.Below, 0.5f)),
          new RuleAction(Settings.Floodgate, "0")));
      set.Rules.Add(new Rule(new SeasonCondition(Season.Temperate | Season.Drought), new RuleAction(Settings.Floodgate, "1.5")));
      set.Rules.Add(new Rule(null, new RuleAction(Settings.Floodgate, "2.5")));
      set.Otherwise.Add(new RuleAction(Settings.Floodgate, "0.5"));
      SettingResult At(Season season) => RuleEvaluator.Evaluate(set,
          new FakeReadings { Season = season }.Set(Measure.WaterDepth, "", 1)).Results[Settings.Floodgate];

      var dry = At(Season.Drought);
      Assert.Equal("0", dry.State);
      Assert.Equal(0, dry.Rule);
      Assert.Same(drought, dry.Reason);

      var temperate = At(Season.Temperate);
      Assert.Equal("1.5", temperate.State);
      Assert.Equal(1, temperate.Rule);

      var badtide = At(Season.Badtide);
      Assert.Equal("0.5", badtide.State);
      Assert.Equal(-1, badtide.Rule);
    }
  }
}
